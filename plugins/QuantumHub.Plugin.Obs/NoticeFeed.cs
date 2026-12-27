// #<UNRV>
using QuantumHub.Contracts.Plugin;

namespace QuantumHub.Plugin.Obs;

/// <summary>Уведомления, которые сейчас видны в виджете.</summary>
/// <param name="time">Часы.</param>
public sealed class NoticeFeed(TimeProvider time)
{
    /// <summary>Больше в кадр не помещается.</summary>
    private const int MaxNotices = 4;

    private readonly Lock _gate = new();
    private readonly List<WidgetNotice> _notices = [];
    private int _next;

    /// <summary>Добавляет уведомление. Прежнее с тем же ключом оно заменяет.</summary>
    /// <param name="notification">Уведомление с ПК.</param>
    public void Add(PcNotification? notification)
    {
        // Общая настройка Notifications прячет сами окошки: виджет нужен как раз вместо них. А просьбу плагина надо уважать.
        if (notification?.Request is not { } request || request.Capture is CaptureGuard.Always or CaptureGuard.WithObs) return;

        lock (_gate)
        {
            Remove(request.Key);
            _notices.Add(new WidgetNotice(++_next, request.Key, request.Title, request.Subtitle, Decode(request.ImageBase64),
                time.GetUtcNow().AddMilliseconds(notification.DurationMs), request.ImagePending));
            if (_notices.Count > MaxNotices) _notices.RemoveAt(0);
        }
    }

    // #<UNRV>
    /// <summary>Картинка пришла позже: ставит её в то же уведомление, не показывая его заново.</summary>
    /// <param name="image">Ключ и картинка.</param>
    public void SetImage(PcImage? image)
    {
        if (string.IsNullOrEmpty(image?.Key) || Decode(image.ImageBase64) is not { } data) return;
        lock (_gate)
        {
            var index = _notices.FindIndex(notice => notice.Key == image.Key);
            if (index >= 0) _notices[index] = _notices[index] with { Image = data, ImageVersion = _notices[index].ImageVersion + 1 };
        }
    }

    /// <summary>Убирает уведомление раньше срока.</summary>
    /// <param name="key">Ключ окошка.</param>
    public void Hide(string? key)
    {
        lock (_gate) Remove(key);
    }

    /// <summary>Что показывать сейчас, старые первыми.</summary>
    public IReadOnlyList<WidgetNotice> Current()
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            _notices.RemoveAll(notice => notice.Until <= now);
            return [.. _notices];
        }
    }

    private void Remove(string? key)
    {
        if (!string.IsNullOrEmpty(key)) _notices.RemoveAll(notice => notice.Key == key);
    }

    private static byte[]? Decode(string? base64)
    {
        if (string.IsNullOrEmpty(base64)) return null;
        var image = new byte[base64.Length];
        return Convert.TryFromBase64String(base64, image, out var length) ? image[..length] : null;
    }
}
