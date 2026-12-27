// #<UNRV>
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Mobile;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.MobileMusic;

/// <summary>Музыка с ПК на телефоне: пульт и плеер в шторке. Трек и команды берёт у <c>media.player</c>, сам с плеерами не говорит.</summary>
[HubPlugin]
public sealed class MobileMusicPlugin : PhonePanelPlugin
{
    private const string Player = "cap:media.player";
    private const string ChangedTopic = "media.player.changed";
    private const string NoticeId = "player";

    // Обновления идут по одному: иначе старое состояние могло бы прийти на телефон последним.
    private readonly SemaphoreSlim _noticeGate = new(1, 1);
    private bool _shown;

    /// <inheritdoc/>
    protected override string PanelId => "music";
    /// <inheritdoc/>
    protected override string Title => Loc.T("Музыка", "Music");
    /// <inheritdoc/>
    protected override int Order => 20;
    /// <inheritdoc/>
    protected override IReadOnlyList<string> Topics => [ChangedTopic];

    /// <inheritdoc/>
    protected override async Task OnStartedAsync(CancellationToken token)
    {
        await SubscribeAsync(ChangedTopic, e => _ = UpdateNoticeAsync(), token);
        await SubscribeAsync("mobile.notice.pressed", e => _ = OnNoticeAsync(e.Payload.AsJson<PhoneNoticePress>()), token);
        Context.Config.Changed += OnConfigChanged;
        await UpdateNoticeAsync();
    }

    /// <inheritdoc/>
    public override Task StopAsync(CancellationToken token)
    {
        Context.Config.Changed -= OnConfigChanged;
        return base.StopAsync(token);
    }

    /// <inheritdoc/>
    protected override Task OnPhoneRestartedAsync(CancellationToken token) => UpdateNoticeAsync();

    /// <inheritdoc/>
    protected override async Task<IReadOnlyList<PanelTile>> BuildAsync(CancellationToken token)
    {
        if (await ReadAsync<Track>(Player, "player.current", token) is not { } track)
            return [new PanelTile(string.Empty, Loc.T("Музыка", "Music"), Loc.T("Ничего не играет", "Nothing plays"), Loc.T("Включи музыку на ПК.", "Start some music on the PC."), Size: "full")];

        return [Tile(track)];
    }

    /// <summary>Плитка трека.</summary>
    /// <param name="track">Трек.</param>
    public static PanelTile Tile(Track track) => new("player", track.Album, track.Title, track.Artist, Size: "full")
    {
        Kind = PanelKind.Media,
        Image = track.Cover,
        PositionSec = track.PositionSec,
        DurationSec = track.DurationSec,
        Playing = track.Playing,
        Options =
        [
            new PanelOption("previous", Loc.T("Назад", "Previous"), Icon: "previous"),
            new PanelOption("toggle", track.Playing ? Loc.T("Пауза", "Pause") : Loc.T("Играть", "Play"), Icon: track.Playing ? "pause" : "play"),
            new PanelOption("next", Loc.T("Дальше", "Next"), Icon: "next"),
        ],
    };

    /// <inheritdoc/>
    protected override async Task<string?> PressAsync(PanelPress press, CancellationToken token)
    {
        if (press is { Tile: "player", Value: "toggle" or "next" or "previous" }) await ControlAsync(press.Value, token);
        return null;
    }

    /// <inheritdoc/>
    protected override async Task<HubPayload> ImageAsync(string name, CancellationToken token)
    {
        // Трек мог смениться, пока телефон просил обложку: чужую под этим именем отдавать нельзя.
        var track = await TryReadAsync<Track>(Player, "player.current", token);
        return track?.Cover == name ? await Context.Bus.CallAsync(Player, "player.thumbnail", token: token) : HubPayload.Empty;
    }

    private async Task ControlAsync(string command, CancellationToken token = default) =>
        await Context.Bus.CallAsync(Player, "player.control", HubPayload.Text(command), token: token);

    private void OnConfigChanged(string key) => _ = UpdateNoticeAsync();

    private async Task OnNoticeAsync(PhoneNoticePress? press)
    {
        if (press?.Owner != Context.Manifest.Id || press.Id != NoticeId) return;
        try
        {
            var playing = (await TryReadAsync<Track>(Player, "player.current", CancellationToken.None))?.Playing;
            var command = press.Action switch
            {
                "next" or "previous" => press.Action,
                // Шторка могла отстать: пауза на стоящем треке не должна его включить.
                "play" when playing == false => "toggle",
                "pause" when playing == true => "toggle",
                _ => null,
            };
            if (command is not null) await ControlAsync(command);
        }
        catch (HubCallException ex)
        {
            Context.Logger.Warning(ex.Message);
        }
    }

    private async Task UpdateNoticeAsync()
    {
        await _noticeGate.WaitAsync();
        try
        {
            var track = Context.Config.Get("notice", true) ? await TryReadAsync<Track>(Player, "player.current", CancellationToken.None) : null;
            if (track is null)
            {
                if (_shown) await Context.Bus.CallAsync(Phone, "notices.hide", HubPayload.Json(new { id = NoticeId }));
                _shown = false;
                return;
            }

            var cover = track.HasThumbnail ? await Context.Bus.CallAsync(Player, "player.thumbnail") : HubPayload.Empty;
            await Context.Bus.CallAsync(Phone, "notices.show", HubPayload.Json(new PhoneNotice(NoticeId, track.Title, track.Artist,
                cover.IsEmpty ? null : Convert.ToBase64String(cover.Data.Span), Ongoing: true, Silent: true,
                Media: new PhoneNoticeMedia(track.PositionSec, track.DurationSec, track.Playing))));
            _shown = true;
        }
        catch (HubCallException ex)
        {
            Context.Logger.Debug(ex.Message);
        }
        finally
        {
            _noticeGate.Release();
        }
    }
}
