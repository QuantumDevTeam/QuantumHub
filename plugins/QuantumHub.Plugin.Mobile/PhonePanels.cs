using System.Collections.Concurrent;
using System.Text.Json;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;
using QuantumHub.Mobile.Protocol;
using QuantumHub.Mobile.Protocol.Proto;

namespace QuantumHub.Plugin.Mobile;

/// <summary>Пульт, как его видит телефон в списке.</summary>
/// <param name="Owner">Id плагина, которому принадлежит пульт.</param>
/// <param name="Id">Id пульта у этого плагина.</param>
/// <param name="Title">Название.</param>
/// <param name="Icon">Иконка из хранилища: "icons:music/note". Пусто — без неё.</param>
/// <param name="Order">Порядок в списке: меньше — выше.</param>
public sealed record PanelInfo(string Owner, string Id, string Title, string? Icon, int Order);

/// <summary>Запрос panels.register.</summary>
/// <param name="Id">Id пульта.</param>
/// <param name="Title">Название.</param>
/// <param name="Icon">Иконка из хранилища.</param>
/// <param name="Order">Порядок.</param>
public sealed record PanelRegistration(string Id, string Title, string? Icon = null, int Order = 100);

/// <summary>
/// Пульты на телефоне: компаньоны плагинов, которые «переезжают» с ПК на телефон. Апп регистрирует пульт и отвечает на
/// panel.get, panel.press и panel.image, а ядро только пересылает. Телефон может звать у плагина лишь эти методы и лишь для
/// зарегистрированного пульта — больше ничего на ПК ему не доступно.
/// </summary>
/// <remarks>
/// Пульт — список плиток <see cref="QuantumHub.Contracts.Mobile.PanelTile"/>, как на панели SteamVR. Как они
/// выглядят, решает телефон; что на них и что делает нажатие, решает плагин.
/// </remarks>
internal sealed class PhonePanels(IHubBus bus, Func<IEnumerable<DeviceSession>> sessions)
{
    /// <summary>Топик, которым апп сообщает, что пульт поменялся. Тело: <c>{ id }</c>.</summary>
    public const string ChangedTopic = "mobile.panel.changed";

    /// <summary>Сторона иконки в пикселях: с запасом на плотный экран телефона.</summary>
    private const int IconSize = 144;
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(15);
    private readonly ConcurrentDictionary<(string Owner, string Id), PanelInfo> _panels = new();

    public IReadOnlyList<PanelInfo> All => _panels.Values.OrderBy(p => p.Order).ThenBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Методы шины для аппов.</summary>
    public async Task AttachAsync(CancellationToken token)
    {
        bus.Handle("panels.register", (request, _) =>
        {
            var registration = request.Payload.AsJson<PanelRegistration>();
            if (string.IsNullOrWhiteSpace(registration?.Id) || string.IsNullOrWhiteSpace(registration.Title))
                throw new HubCallException(StatusCode.InvalidArgument, Loc.T("Нужны id и название пульта.", "A panel id and title are required."));
            _panels[(request.Source, registration.Id)] = new PanelInfo(request.Source, registration.Id, registration.Title.Trim(), registration.Icon, registration.Order);
            Broadcast("panels.changed", new { });
            return ValueTask.FromResult(HubPayload.Empty);
        });
        bus.Handle("panels.unregister", (request, cancel) =>
        {
            if (request.Payload.AsJson<JsonElement>().TryGetProperty("id", out var id) && _panels.TryRemove((request.Source, id.GetString() ?? string.Empty), out _))
                Broadcast("panels.changed", new { });
            return ValueTask.FromResult(HubPayload.Empty);
        });
        bus.Handle("panels.list", (_, _) => ValueTask.FromResult(HubPayload.Json(All)));

        await bus.SubscribeAsync(ChangedTopic, e =>
        {
            if (e.Payload.AsJson<JsonElement>().TryGetProperty("id", out var id) && id.GetString() is { } panel && _panels.ContainsKey((e.Source, panel)))
                Broadcast("panel.changed", new { owner = e.Source, id = panel });
        }, token);

        // Плагин удалили или выключили — его пульты тоже уходят. Запустится снова — зарегистрирует их сам.
        await bus.SubscribeAsync("hub.plugin.removed", e => Remove(e.Payload.AsText()), token);
        await bus.SubscribeAsync("hub.plugin.state", e =>
        {
            var plugin = e.Payload.AsProto<PluginInfo>();
            if (plugin.State is not (PluginState.Starting or PluginState.Running)) Remove(plugin.Manifest.Id);
        }, token);
    }

    // #<UNRV>
    private void Remove(string owner)
    {
        var removed = _panels.Keys.Where(k => k.Owner == owner).Aggregate(false, (any, key) => _panels.TryRemove(key, out _) || any);
        if (removed) Broadcast("panels.changed", new { });
    }

    /// <summary>Методы на соединении телефона.</summary>
    public void Configure(LinkConnection link, string device)
    {
        link.Handle("panels.list", (_, _) => ValueTask.FromResult(LinkPayload.Json(All)));
        link.Handle("panel.get", (request, token) => ForwardAsync(request, "panel.get", device, token));
        link.Handle("panel.press", (request, token) => ForwardAsync(request, "panel.press", device, token));
        link.Handle("panel.image", (request, token) => ImageAsync(request, device, token));
    }

    // #<UNRV>
    /// <summary>Картинка плитки: из хранилища иконок или у плагина, которому принадлежит пульт.</summary>
    private async ValueTask<LinkPayload> ImageAsync(LinkRequest request, string device, CancellationToken token)
    {
        var body = request.Payload.AsJson<JsonElement>();
        if (!body.TryGetProperty("name", out var value) || value.GetString() is not { Length: > 0 } name) return LinkPayload.Empty;
        if (!name.StartsWith("icons:", StringComparison.Ordinal)) return await ForwardAsync(request, "panel.image", device, token);

        try
        {
            var icon = await bus.CallAsync("cap:ui.icons", "icons.get", HubPayload.Json(new { icon = name, size = IconSize }), CallTimeout, token);
            return new LinkPayload("image/png", icon.AsProto<AssetResponse>().Data.Memory);
        }
        catch (HubCallException)
        {
            // Без иконки пульт всё равно работает.
            return LinkPayload.Empty;
        }
    }

    private async ValueTask<LinkPayload> ForwardAsync(LinkRequest request, string method, string device, CancellationToken token)
    {
        var body = request.Payload.AsJson<JsonElement>();
        var owner = body.TryGetProperty("owner", out var o) ? o.GetString() ?? string.Empty : string.Empty;
        var id = body.TryGetProperty("id", out var i) ? i.GetString() ?? string.Empty : string.Empty;
        if (!_panels.ContainsKey((owner, id)))
            throw new LinkException(LinkStatus.LinkNotFound, Loc.T("Такого пульта нет.", "No such panel."));

        // Плагину уходит тело телефона как есть, плюс кто нажал: пульт может вести себя по-разному для разных телефонов.
        var forward = new Dictionary<string, JsonElement>();
        foreach (var property in body.EnumerateObject())
            if (property.Name != "owner") forward[property.Name] = property.Value.Clone();
        forward["device"] = JsonSerializer.SerializeToElement(device);

        try
        {
            var reply = await bus.CallAsync(owner, method, HubPayload.Json(forward), CallTimeout, token);
            return reply.IsEmpty ? LinkPayload.Empty : new LinkPayload(reply.ContentType, reply.Data);
        }
        catch (HubCallException ex)
        {
            throw new LinkException(ex.Status switch
            {
                StatusCode.NotFound => LinkStatus.LinkNotFound,
                StatusCode.InvalidArgument => LinkStatus.LinkInvalid,
                StatusCode.Timeout => LinkStatus.LinkTimeout,
                StatusCode.FailedPrecondition => LinkStatus.LinkDenied,
                _ => LinkStatus.LinkError,
            }, ex.Message);
        }
    }

    private void Broadcast(string topic, object body)
    {
        foreach (var session in sessions())
        {
            try { session.Link.Publish(topic, LinkPayload.Json(body)); }
            catch (LinkException) { }
        }
    }
}
