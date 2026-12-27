// #<UNRV>
using System.Collections.Concurrent;
using System.Text.Json;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Widget;
using QuantumHub.Mobile.Protocol;
using OperationCanceledException = System.OperationCanceledException;

namespace QuantumHub.Mobile.App;

/// <summary>
/// Держит <see cref="PanelWidget"/> свежими, пока работает служба связи: перерисовывает по событиям с ПК и пересылает нажатия.
/// Загрузки идут по одной, а события за это время складываются в одну.
/// </summary>
internal sealed class PanelWidgets : IDisposable
{
    public const string PressAction = "com.quantumdevteam.quantumhub.WIDGET_PRESS";
    public const string OwnerExtra = "owner";
    public const string IdExtra = "id";
    public const string TileExtra = "tile";
    public const string ValueExtra = "value";

    /// <summary>Чаще этого виджеты не перерисовываются.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(300);
    /// <summary>Как часто спрашивать пульты, которые сами о переменах не сообщают. Только при включённом экране.</summary>
    private static readonly TimeSpan PollStep = TimeSpan.FromSeconds(15);
    /// <summary>Сторона картинки в виджете: Android ограничивает их общий размер.</summary>
    private const int MaxImage = 160;

    private readonly LinkService _service;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly SemaphoreSlim _pressing = new(1, 1);
    private readonly ConcurrentDictionary<int, bool> _dirty = new();
    private readonly ConcurrentDictionary<int, PanelModel> _models = new();
    private bool _connected;

    /// <param name="service">Служба связи.</param>
    public PanelWidgets(LinkService service)
    {
        _service = service;
        LinkService.HubEvent += OnHubEvent;
        LinkService.StatusChanged += OnStatus;
        _ = Task.Run(() => LoopAsync(_stop.Token));
        _ = Task.Run(() => PollAsync(_stop.Token));
        Refresh(Ids);
    }

    private int[] Ids => WidgetHost.Ids(_service, typeof(PanelWidget));

    /// <inheritdoc/>
    public void Dispose()
    {
        LinkService.HubEvent -= OnHubEvent;
        LinkService.StatusChanged -= OnStatus;
        _stop.Cancel();
        // Служба уходит, и сказать о пропавшей связи больше некому.
        foreach (var id in Ids) PanelWidgetView.Render(_service, id, _models.GetValueOrDefault(id), null);
    }

    /// <summary>Просит перерисовать виджеты.</summary>
    /// <param name="ids">Номера.</param>
    public void Refresh(int[] ids)
    {
        if (ids.Length == 0) return;
        foreach (var id in ids) _dirty[id] = true;
        _wake.Release();
    }

    /// <summary>Нажатие из виджета. Приложение могло спать, поэтому сначала проверяется связь.</summary>
    /// <param name="intent">Намерение с <see cref="PressAction"/>.</param>
    public void OnPress(Intent intent)
    {
        var (owner, id) = (intent.GetStringExtra(OwnerExtra), intent.GetStringExtra(IdExtra));
        var (tile, value) = (intent.GetStringExtra(TileExtra), intent.GetStringExtra(ValueExtra));
        _ = Task.Run(async () =>
        {
            await _pressing.WaitAsync();
            try
            {
                if (!await _service.EnsureLinkAsync())
                {
                    Say(Text.T("Нет связи с ПК", "No link to the PC"));
                    return;
                }

                var reply = await _service.CallHubAsync("panel.press", new { owner, id, tile, value });
                if (!reply.IsEmpty && reply.AsJson<JsonElement>().TryGetProperty("message", out var message)) Say(message.GetString());
            }
            catch (LinkException ex)
            {
                Say(ex.Message);
            }
            finally
            {
                _pressing.Release();
            }

            Refresh(Showing(owner, id));
        });
    }

    private int[] Showing(string? owner, string? panel) =>
        Ids.Where(id => AppStore.Widget(_service, id) is { } shown && shown.Owner == owner && shown.Id == panel).ToArray();

    private void OnHubEvent(string topic, LinkPayload payload)
    {
        if (topic == "panels.changed")
        {
            Refresh(Ids);
        }
        else if (topic == "panel.changed")
        {
            var changed = payload.AsJson<JsonElement>();
            if (changed.TryGetProperty("owner", out var owner) && changed.TryGetProperty("id", out var id)) Refresh(Showing(owner.GetString(), id.GetString()));
        }
    }

    private void OnStatus()
    {
        if (_connected == LinkService.Connected) return;
        _connected = LinkService.Connected;
        Refresh(Ids);
    }

    private async Task LoopAsync(CancellationToken token)
    {
        try
        {
            while (true)
            {
                await _wake.WaitAsync(token);
                foreach (var id in _dirty.Keys)
                {
                    _dirty.TryRemove(id, out _);
                    try { await UpdateAsync(id); }
                    // Одна неудачная отрисовка не должна останавливать остальные виджеты.
                    catch (Exception ex) { Android.Util.Log.Warn("QuantumHub", ex.ToString()); }
                }

                await Task.Delay(Pause, token);
            }
        }
        catch (OperationCanceledException)
        {
            // Служба остановилась.
        }
    }

    private async Task PollAsync(CancellationToken token)
    {
        var power = SystemServices.Get<PowerManager>(_service, Context.PowerService);
        try
        {
            while (true)
            {
                await Task.Delay(PollStep, token);
                if (LinkService.Connected && power.IsInteractive) Refresh(_models.Where(pair => pair.Value.RefreshSeconds > 0).Select(pair => pair.Key).ToArray());
            }
        }
        catch (OperationCanceledException)
        {
            // Служба остановилась.
        }
    }

    private async Task UpdateAsync(int widget)
    {
        // Виджет убрали, пока он ждал очереди.
        if (!Ids.Contains(widget))
        {
            _models.TryRemove(widget, out _);
            return;
        }

        var panel = AppStore.Widget(_service, widget);
        if (panel is not null && LinkService.Connected)
        {
            try
            {
                var reply = await _service.CallHubAsync("panel.get", new { owner = panel.Owner, id = panel.Id });
                if (reply.AsJson<PanelModel>() is { } model) _models[widget] = model;
            }
            catch (LinkException ex)
            {
                // Плагин выключили или убрали: на его месте остаётся причина, а не старые кнопки.
                _models[widget] = new PanelModel(panel.Title, [new PanelTile(string.Empty, panel.Title, ex.Message, null, Size: "full")]);
            }
        }

        var shown = _models.GetValueOrDefault(widget);
        var images = panel is null ? [] : await ImagesAsync(panel, shown);
        PanelWidgetView.Render(_service, widget, shown, images.GetValueOrDefault);
    }

    /// <summary>Картинки виджета. Без связи остаются те, что уже загружены.</summary>
    private static async Task<Dictionary<string, Bitmap>> ImagesAsync(WidgetPanel panel, PanelModel? model)
    {
        var images = new Dictionary<string, Bitmap>();
        var names = WidgetCells.From(model?.Tiles ?? []).Select(cell => cell.Image).Append(panel.Icon);
        foreach (var name in names.OfType<string>().Where(name => name.Length > 0).Distinct())
            if (await PanelImages.LoadAsync(panel.Owner, panel.Id, name) is { } bitmap) images[name] = Shrink(bitmap);
        return images;
    }

    private static Bitmap Shrink(Bitmap bitmap)
    {
        var scale = (double)MaxImage / Math.Max(bitmap.Width, bitmap.Height);
        return scale >= 1 ? bitmap : Bitmap.CreateScaledBitmap(bitmap, Math.Max(1, (int)(bitmap.Width * scale)), Math.Max(1, (int)(bitmap.Height * scale)), true)!;
    }

    private void Say(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        new Handler(Looper.MainLooper!).Post(() => Toast.MakeText(_service, text, ToastLength.Short)!.Show());
    }
}
