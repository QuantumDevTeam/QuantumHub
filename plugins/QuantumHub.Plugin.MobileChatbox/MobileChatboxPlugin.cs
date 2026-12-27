// #<UNRV>
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Mobile;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.MobileChatbox;

/// <summary>Чатбокс VRChat с телефона: сообщение в чат, статус, отправка. Всё делает <c>vrchat.chatbox</c>.</summary>
[HubPlugin]
public sealed class MobileChatboxPlugin : PhonePanelPlugin
{
    private const string Chatbox = "cap:vrchat.chatbox";

    /// <inheritdoc/>
    protected override string PanelId => "chatbox";
    /// <inheritdoc/>
    protected override string Title => "VRChat";
    /// <inheritdoc/>
    protected override int Order => 40;
    /// <inheritdoc/>
    protected override IReadOnlyList<string> Topics => ["chatbox.changed"];

    /// <inheritdoc/>
    protected override async Task<IReadOnlyList<PanelTile>> BuildAsync(CancellationToken token) =>
        Tiles(await ReadAsync<ChatboxState>(Chatbox, "chatbox.state", token) ?? new(false, false, string.Empty, [], string.Empty));

    /// <summary>Плитки по состоянию чатбокса.</summary>
    /// <param name="state">Состояние.</param>
    public static IReadOnlyList<PanelTile> Tiles(ChatboxState state) =>
    [
        new(string.Empty, state.GameRunning ? Loc.T("Над головой", "Over your head") : Loc.T("VRChat не запущен", "VRChat is not running"), state.Preview.Length > 0 ? state.Preview : "—", Size: "full"),
        new("chat", Loc.T("Сообщение в чат", "Chat message"), Enabled: state.GameRunning, Size: "full") { Kind = PanelKind.Input, Hint = Loc.T("Увидят игроки рядом", "Players nearby will see it") },
        new("sending", Loc.T("Отправлять в VRChat", "Send to VRChat"), state.Sending ? Loc.T("Включено", "On") : Loc.T("Выключено", "Off"), Size: "full") { Kind = PanelKind.Toggle, Checked = state.Sending },
        new("status", Loc.T("Статус", "Status"), state.Status.Length > 0 ? state.Status : "—", Enabled: state.Statuses.Count > 0, Size: "full")
        {
            Kind = PanelKind.Choice,
            Options = [.. state.Statuses.Select(status => new PanelOption(status, status, status == state.Status))],
        },
        new("status.new", Loc.T("Новый статус", "New status"), Size: "full") { Kind = PanelKind.Input, Hint = Loc.T("Сохранится в списке", "Is saved to the list") },
    ];

    /// <inheritdoc/>
    protected override async Task<string?> PressAsync(PanelPress press, CancellationToken token)
    {
        var (method, text) = press switch
        {
            { Tile: "chat", Value: { Length: > 0 } message } => ("chatbox.chat.send", message),
            { Tile: "status" or "status.new", Value: { Length: > 0 } status } => ("chatbox.status.set", status),
            { Tile: "sending" } => ("chatbox.sending.set", press.IsOn ? "true" : "false"),
            _ => (string.Empty, string.Empty),
        };
        if (method.Length == 0) return null;

        await Context.Bus.CallAsync(Chatbox, method, HubPayload.Text(text), token: token);
        return press.Tile == "chat" ? Loc.T("Отправлено", "Sent") : null;
    }
}
