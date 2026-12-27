// #<UNRV>
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Mobile;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;
using QuantumHub.Mobile.Protocol;

namespace QuantumHub.Plugin.Mobile;

/// <summary>
/// Уведомления плагинов в шторке телефона. Постоянные ядро помнит и показывает каждому телефону, который подключился, а обычные отправляет один раз.
/// </summary>
internal sealed class PhoneNotices(IHubBus bus, Func<IEnumerable<DeviceSession>> sessions)
{
    /// <summary>Нажатие на телефоне. Тело: <see cref="PhoneNoticePress"/>.</summary>
    public const string PressedTopic = "mobile.notice.pressed";

    private readonly Lock _gate = new();
    private readonly Dictionary<(string Owner, string Id), Shown> _ongoing = [];

    /// <summary>Методы шины для плагинов.</summary>
    public async Task AttachAsync(CancellationToken token)
    {
        bus.Handle("notices.show", (request, _) =>
        {
            var notice = request.Payload.AsJson<PhoneNotice>();
            if (string.IsNullOrWhiteSpace(notice?.Id) || string.IsNullOrWhiteSpace(notice.Title))
                throw new HubCallException(StatusCode.InvalidArgument, Loc.T("Нужны id и заголовок уведомления.", "A notice id and a title are required."));
            lock (_gate)
            {
                if (notice.Ongoing) _ongoing[(request.Source, notice.Id)] = new Shown(notice, DateTimeOffset.UtcNow);
                else _ongoing.Remove((request.Source, notice.Id));
            }

            var shown = Send(notice.Device, "notice.show", new { owner = request.Source, notice });
            return ValueTask.FromResult(HubPayload.Json(new { phones = shown }));
        });
        bus.Handle("notices.hide", (request, _) =>
        {
            var id = request.Payload.AsJson<NoticeRef>()?.Id ?? string.Empty;
            lock (_gate) _ongoing.Remove((request.Source, id));
            Send(null, "notice.hide", new { owner = request.Source, id });
            return ValueTask.FromResult(HubPayload.Empty);
        });

        // Плагин остановился: убирать своё уведомление больше некому.
        await bus.SubscribeAsync("hub.plugin.state", e =>
        {
            var plugin = e.Payload.AsProto<PluginInfo>();
            if (plugin.State is not (PluginState.Starting or PluginState.Running)) Forget(plugin.Manifest.Id);
        }, token);
        await bus.SubscribeAsync("hub.plugin.removed", e => Forget(e.Payload.AsText()), token);
    }

    /// <summary>Нажатия с телефона.</summary>
    /// <param name="link">Соединение.</param>
    /// <param name="device">Id телефона.</param>
    public void Configure(LinkConnection link, string device) => link.Handle("notice.press", async (request, token) =>
    {
        var press = request.Payload.AsJson<PhoneNoticePress>();
        if (!string.IsNullOrEmpty(press?.Owner) && !string.IsNullOrEmpty(press.Action))
            await bus.PublishAsync(PressedTopic, HubPayload.Json(press with { Device = device }), token);
        return LinkPayload.Empty;
    });

    /// <summary>Показывает подключившемуся телефону всё, что сейчас должно быть в шторке.</summary>
    /// <param name="session">Телефон.</param>
    public void Restore(DeviceSession session)
    {
        KeyValuePair<(string Owner, string Id), Shown>[] all;
        lock (_gate) all = [.. _ongoing];
        foreach (var (key, shown) in all)
        {
            var notice = shown.At(DateTimeOffset.UtcNow);
            if (Fits(notice.Device, session)) TrySend(session, "notice.show", new { owner = key.Owner, notice });
        }
    }

    private void Forget(string owner)
    {
        string[] ids;
        lock (_gate)
        {
            ids = [.. _ongoing.Keys.Where(key => key.Owner == owner).Select(key => key.Id)];
            foreach (var id in ids) _ongoing.Remove((owner, id));
        }

        foreach (var id in ids) Send(null, "notice.hide", new { owner, id });
    }

    /// <returns>Скольким телефонам ушло.</returns>
    private int Send(string? device, string topic, object body) => sessions().Where(session => Fits(device, session)).Count(session => TrySend(session, topic, body));

    private static bool Fits(string? device, DeviceSession session) => string.IsNullOrEmpty(device) || session.Id == device;

    private static bool TrySend(DeviceSession session, string topic, object body)
    {
        try
        {
            session.Link.Publish(topic, LinkPayload.Json(body));
            return true;
        }
        catch (LinkException)
        {
            return false;
        }
    }

    private sealed record NoticeRef(string? Id);

    /// <summary>Уведомление и когда плагин его прислал: пока телефона не было, трек играл дальше.</summary>
    private sealed record Shown(PhoneNotice Notice, DateTimeOffset Since)
    {
        /// <summary>То же уведомление, но время трека на указанный момент.</summary>
        public PhoneNotice At(DateTimeOffset now)
        {
            if (Notice.Media is not { Playing: true } media) return Notice;
            var position = media.PositionSec + (now - Since).TotalSeconds;
            return Notice with { Media = media with { PositionSec = media.DurationSec > 0 ? Math.Min(position, media.DurationSec) : position } };
        }
    }
}
