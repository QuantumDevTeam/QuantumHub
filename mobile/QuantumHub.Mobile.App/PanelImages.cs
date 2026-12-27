// #<UNRV>
using Android.Graphics;
using Android.Util;
using QuantumHub.Mobile.Protocol;

namespace QuantumHub.Mobile.App;

/// <summary>Картинки пультов с ПК. Держит последние в памяти: обложка и иконки не должны мигать при каждом обновлении.</summary>
internal static class PanelImages
{
    /// <summary>Больше на экране телефона не разглядеть, а памяти занимает вчетверо больше.</summary>
    private const int MaxSide = 1024;
    private static readonly LruCache Cache = new(24);

    /// <summary>Уже загруженная картинка.</summary>
    public static Bitmap? Find(string owner, string name) => Cache.Get($"{owner}|{name}") as Bitmap;

    /// <summary>Просит картинку у ПК.</summary>
    /// <returns><see langword="null"/>, если связи нет или картинки не нашлось.</returns>
    public static async Task<Bitmap?> LoadAsync(string owner, string id, string name)
    {
        if (Find(owner, name) is { } known) return known;
        if (LinkService.Current is not { } service) return null;
        try
        {
            var reply = await Task.Run(() => service.CallHubAsync("panel.image", new { owner, id, name }));
            var bitmap = reply.IsEmpty ? null : await Task.Run(() => Decode(reply.Data.ToArray(), MaxSide));
            if (bitmap is not null) Cache.Put($"{owner}|{name}", bitmap);
            return bitmap;
        }
        catch (LinkException)
        {
            return null;
        }
    }

    /// <summary>Читает картинку, уменьшая её сразу при чтении.</summary>
    /// <param name="data">Файл.</param>
    /// <param name="side">Наибольшая сторона.</param>
    public static Bitmap? Decode(byte[] data, int side)
    {
        var options = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeByteArray(data, 0, data.Length, options);
        options.InSampleSize = 1;
        while (Math.Max(options.OutWidth, options.OutHeight) / (options.InSampleSize * 2) >= side) options.InSampleSize *= 2;
        options.InJustDecodeBounds = false;
        return BitmapFactory.DecodeByteArray(data, 0, data.Length, options);
    }
}
