// #<UNRV>
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Mobile;
using QuantumHub.Contracts.Plugin;

namespace QuantumHub.Plugin.MobileNotify;

/// <summary>
/// Повторяет на телефоне уведомления плагинов, которые появились на ПК. По умолчанию только когда пользователь отошёл: за компьютером он видит их и так.
/// Кнопки работают: нажатие уходит тому же плагину.
/// </summary>
[HubPlugin]
public sealed class MobileNotifyPlugin : IHubPlugin
{
    private const string Phone = "cap:mobile.link";
    private readonly List<IDisposable> _subscriptions = [];
    private IPluginContext _context = null!;
    private int _next;

    /// <summary>Ответ idle.get.</summary>
    private sealed record Idle(bool IsIdle);

    /// <summary>Тело notify.hide.</summary>
    private sealed record Hide(string? Key);

    /// <inheritdoc/>
    public async Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        _subscriptions.Add(await context.Bus.SubscribeAsync("notify.display", e => Run(() => ShowAsync(e.Payload.AsJson<PcNotification>())), token));
        _subscriptions.Add(await context.Bus.SubscribeAsync("notify.hide", e => Run(() => HideAsync(e.Payload.AsJson<Hide>()?.Key)), token));
        _subscriptions.Add(await context.Bus.SubscribeAsync("notify.action", e => Run(() => HideAsync(e.Payload.AsJson<Hide>()?.Key)), token));
        _subscriptions.Add(await context.Bus.SubscribeAsync("mobile.notice.pressed", e => Run(() => PressAsync(e.Payload.AsJson<PhoneNoticePress>())), token));
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken token)
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        return Task.CompletedTask;
    }

    private async Task ShowAsync(PcNotification? notification)
    {
        if (notification?.Request is null || notification.Source is { } source && Skipped.Contains(source)) return;
        if (_context.Config.Get("when", "away") != "always" && !await IsAwayAsync()) return;

        // Окошки без ключа друг друга не заменяют, но и копить id бесконечно незачем.
        await _context.Bus.CallAsync(Phone, "notices.show", HubPayload.Json(notification.ToPhone($"pc-{Interlocked.Increment(ref _next) % 20}")));
    }

    private async Task HideAsync(string? key)
    {
        if (!string.IsNullOrEmpty(key)) await _context.Bus.CallAsync(Phone, "notices.hide", HubPayload.Json(new { id = key }));
    }

    private async Task PressAsync(PhoneNoticePress? press)
    {
        if (press?.Owner != _context.Manifest.Id || press.Action == "open") return;
        await _context.Bus.CallAsync("cap:ui.notifications", "notify.action", HubPayload.Json(new { key = press.Id, action = press.Action }));
    }

    private HashSet<string> Skipped => [.. _context.Config.Get<List<string>>("skip") ?? []];

    private async Task<bool> IsAwayAsync() => (await _context.Bus.CallAsync("cap:user.activity", "idle.get")).AsJson<Idle>()?.IsIdle == true;

    /// <summary>Уведомление — не та вещь, из-за которой стоит шуметь в журнале: телефона может просто не быть рядом.</summary>
    private void Run(Func<Task> action) => _ = Task.Run(async () =>
    {
        try
        {
            await action();
        }
        catch (HubCallException ex)
        {
            _context.Logger.Debug(ex.Message);
        }
    });
}
