// #<UNRV>
using System.Text.Json;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Contracts.Mobile;

/// <summary>
/// Основа плагина с пультом на телефоне: регистрирует пульт, перерисовывает его по событиям и превращает ошибки в понятные тексты.
/// Наследнику остаётся собрать плитки и ответить на нажатие.
/// </summary>
public abstract class PhonePanelPlugin : IHubPlugin, IDependencyAware
{
    /// <summary>Возможность, через которую плагины говорят с телефоном.</summary>
    protected const string Phone = "cap:mobile.link";

    private static readonly TimeSpan ShortCall = TimeSpan.FromSeconds(5);
    private readonly List<IDisposable> _subscriptions = [];

    /// <summary>Контекст плагина.</summary>
    protected IPluginContext Context { get; private set; } = null!;

    /// <summary>Id пульта у этого плагина.</summary>
    protected abstract string PanelId { get; }
    /// <summary>Название в списке пультов.</summary>
    protected abstract string Title { get; }
    /// <summary>Место в списке: меньше — выше.</summary>
    protected virtual int Order => 100;
    /// <summary>Топики, после которых пульт пора перерисовать.</summary>
    protected virtual IReadOnlyList<string> Topics => [];

    /// <summary>Собирает плитки. Отказ другого плагина ловить не нужно: пульт покажет его текст сам.</summary>
    /// <param name="token">Отмена.</param>
    protected abstract Task<IReadOnlyList<PanelTile>> BuildAsync(CancellationToken token);

    /// <summary>Выполняет нажатие.</summary>
    /// <param name="press">Что нажали.</param>
    /// <param name="token">Отмена.</param>
    /// <returns>Короткий текст, который телефон покажет, или <see langword="null"/>.</returns>
    protected abstract Task<string?> PressAsync(PanelPress press, CancellationToken token);

    /// <summary>Отдаёт картинку плитки по её имени.</summary>
    /// <param name="name">Имя из <see cref="PanelTile.Image"/>.</param>
    /// <param name="token">Отмена.</param>
    protected virtual Task<HubPayload> ImageAsync(string name, CancellationToken token) => Task.FromResult(HubPayload.Empty);

    /// <summary>Как часто открытый пульт спрашивает сам. Нужно, если о переменах никто не сообщает.</summary>
    protected virtual double RefreshSeconds => 0;

    /// <summary>Дополнительный запуск: подписки, уведомления.</summary>
    /// <param name="token">Отмена.</param>
    protected virtual Task OnStartedAsync(CancellationToken token) => Task.CompletedTask;

    /// <summary>Плагин телефона перезапустился и всё забыл.</summary>
    /// <param name="token">Отмена.</param>
    protected virtual Task OnPhoneRestartedAsync(CancellationToken token) => Task.CompletedTask;

    /// <inheritdoc/>
    public async Task StartAsync(IPluginContext context, CancellationToken token)
    {
        Context = context;
        context.Bus.Handle("panel.get", async (_, t) => HubPayload.Json(await ModelAsync(t)));
        context.Bus.Handle("panel.press", async (request, t) => HubPayload.Json(new { message = await RunAsync(request.Payload.AsJson<PanelPress>(), t) }));
        context.Bus.Handle("panel.image", async (request, t) =>
            await ImageAsync(request.Payload.AsJson<JsonElement>().TryGetProperty("name", out var name) ? name.GetString() ?? string.Empty : string.Empty, t));

        foreach (var topic in Topics) await SubscribeAsync(topic, _ => PanelChanged(), token);
        await RegisterAsync(token);
        await OnStartedAsync(token);
    }

    /// <inheritdoc/>
    public virtual Task StopAsync(CancellationToken token)
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public async Task OnDependencyRestartedAsync(string providerId, CancellationToken token)
    {
        // Что именно перезапустилось, неважно: зарегистрироваться лишний раз ничего не стоит, а данные могли поменяться.
        await RegisterAsync(token);
        await OnPhoneRestartedAsync(token);
        PanelChanged();
    }

    /// <summary>Просит открытый пульт перерисоваться.</summary>
    protected void PanelChanged() => _ = Context.Bus.PublishAsync("mobile.panel.changed", HubPayload.Json(new { id = PanelId }));

    /// <summary>Подписывается до остановки плагина.</summary>
    /// <param name="topic">Топик.</param>
    /// <param name="handler">Обработчик.</param>
    /// <param name="token">Отмена.</param>
    protected async Task SubscribeAsync(string topic, Action<HubEvent> handler, CancellationToken token) =>
        _subscriptions.Add(await Context.Bus.SubscribeAsync(topic, handler, token));

    /// <summary>Читает состояние другого плагина.</summary>
    /// <typeparam name="T">Своя копия ответа: общий у плагинов только JSON.</typeparam>
    /// <param name="target">Id плагина или "cap:возможность".</param>
    /// <param name="method">Метод.</param>
    /// <param name="token">Отмена.</param>
    /// <exception cref="HubCallException">Плагин отказал или его нет.</exception>
    protected async Task<T?> ReadAsync<T>(string target, string method, CancellationToken token)
    {
        var reply = await Context.Bus.CallAsync(target, method, timeout: ShortCall, token: token);
        return reply.IsEmpty ? default : reply.AsJson<T>();
    }

    /// <summary>То же, но без ошибки, если плагина нет: для необязательных зависимостей.</summary>
    /// <typeparam name="T">Своя копия ответа.</typeparam>
    /// <param name="target">Id плагина или "cap:возможность".</param>
    /// <param name="method">Метод.</param>
    /// <param name="token">Отмена.</param>
    protected async Task<T?> TryReadAsync<T>(string target, string method, CancellationToken token)
    {
        try
        {
            return await ReadAsync<T>(target, method, token);
        }
        catch (HubCallException)
        {
            return default;
        }
    }

    private async Task<PanelModel> ModelAsync(CancellationToken token)
    {
        try
        {
            return new PanelModel(Title, await BuildAsync(token), RefreshSeconds);
        }
        catch (HubCallException ex)
        {
            return new PanelModel(Title, [new PanelTile(string.Empty, Title, Loc.T("Пульт недоступен", "Remote unavailable"), ex.Message, "danger", false, "full")], RefreshSeconds);
        }
    }

    private async Task<string?> RunAsync(PanelPress? press, CancellationToken token)
    {
        if (string.IsNullOrEmpty(press?.Tile)) return null;
        try
        {
            return await PressAsync(press, token);
        }
        catch (HubCallException ex)
        {
            return ex.Message;
        }
    }

    private async Task RegisterAsync(CancellationToken token)
    {
        try
        {
            await Context.Bus.CallAsync(Phone, "panels.register", HubPayload.Json(new { id = PanelId, title = Title, icon = Context.Manifest.Icon, order = Order }), token: token);
        }
        catch (HubCallException ex)
        {
            Context.Logger.Warning(ex.Message);
        }
    }
}
