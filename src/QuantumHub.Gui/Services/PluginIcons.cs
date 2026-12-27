// #<UNRV>
using Microsoft.UI.Xaml.Media.Imaging;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using Windows.Storage.Streams;

namespace QuantumHub.Gui.Services;

/// <summary>
/// Иконки для окна. Рисует их плагин Icons, а без него видны только те, что лежат в самих плагинах.
/// </summary>
public static class PluginIcons
{
    /// <summary>Возможность хранилища иконок.</summary>
    public const string Library = "cap:ui.icons";
    /// <summary>Префикс имени из хранилища.</summary>
    private const string LibraryPrefix = "icons:";

    /// <summary>Уже полученное. Список плагинов перестраивается часто, а иконки в нём те же.</summary>
    private static readonly Dictionary<(string Plugin, string Icon, int Size), byte[]> Cache = [];

    /// <summary>Символы общего набора по именам или null, если их ещё не спрашивали.</summary>
    private static Dictionary<string, string>? _glyphs;

    /// <summary>Иконки надо показать заново. Срабатывает на потоке интерфейса.</summary>
    public static event Action? Changed;

    /// <summary>Какую иконку показывать у плагина: выбранную пользователем или его собственную.</summary>
    /// <param name="manifest">Манифест.</param>
    /// <returns>Иконка или пустая строка.</returns>
    public static string Of(PluginManifest manifest) =>
        GuiSettings.Current.PluginIcons.TryGetValue(manifest.Id, out var chosen) ? chosen : manifest.Icon;

    /// <summary>Забывает полученное: хранилище поменялось или запустилось.</summary>
    public static void Reset()
    {
        Cache.Clear();
        _glyphs = null;
        Changed?.Invoke();
    }

    /// <summary>Символ иконки из общего набора. В окне он лучше картинки: чёткий и в цвете темы, как остальные пункты меню.</summary>
    /// <param name="hub">Связь с хабом.</param>
    /// <param name="icon">Имя из хранилища или ресурс плагина.</param>
    /// <returns>Символ или <see langword="null"/>, если это картинка.</returns>
    public static async Task<string?> GlyphAsync(HubConnection hub, string icon)
    {
        if (!icon.StartsWith(LibraryPrefix, StringComparison.Ordinal)) return null;
        if (_glyphs is null)
        {
            if (hub.Client is not { IsConnected: true } client) return null;
            try
            {
                var entries = (await client.CallAsync(Library, "icons.list")).AsJson<List<IconEntry>>() ?? [];
                _glyphs = entries.Where(entry => entry.Glyph is not null).ToDictionary(entry => entry.Ref, entry => entry.Glyph!);
            }
            catch (HubCallException)
            {
                return null;
            }
        }

        return _glyphs.GetValueOrDefault(icon);
    }

    /// <summary>Загружает иконку плагина.</summary>
    /// <param name="hub">Связь с хабом.</param>
    /// <param name="manifest">Манифест.</param>
    /// <param name="size">Сторона в пикселях.</param>
    /// <returns>Изображение или <see langword="null"/>.</returns>
    public static Task<BitmapImage?> LoadAsync(HubConnection hub, PluginManifest manifest, int size) =>
        LoadAsync(hub, Of(manifest), manifest.Id, size);

    /// <summary>Загружает иконку.</summary>
    /// <param name="hub">Связь с хабом.</param>
    /// <param name="icon">Имя из хранилища или ресурс плагина.</param>
    /// <param name="plugin">Чей ресурс.</param>
    /// <param name="size">Сторона в пикселях.</param>
    /// <returns>Изображение или <see langword="null"/>.</returns>
    public static async Task<BitmapImage?> LoadAsync(HubConnection hub, string icon, string plugin, int size)
    {
        if (await BytesAsync(hub, icon, plugin, size) is not { } data) return null;

        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(data);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }

        try
        {
            var image = new BitmapImage();
            await image.SetSourceAsync(stream);
            return image;
        }
        catch (Exception ex)
        {
            // Без хранилища файл приходит как есть, и картинкой он может не оказаться.
            App.Log($"{plugin}, {icon}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Файл иконки: PNG нужного размера, а без хранилища то, что лежит в плагине.</summary>
    /// <param name="hub">Связь с хабом.</param>
    /// <param name="icon">Имя из хранилища или ресурс плагина.</param>
    /// <param name="plugin">Чей ресурс.</param>
    /// <param name="size">Сторона в пикселях.</param>
    public static async Task<byte[]?> BytesAsync(HubConnection hub, string icon, string plugin, int size)
    {
        if (icon.Length == 0 || hub.Client is not { IsConnected: true } client) return null;
        if (Cache.TryGetValue((plugin, icon, size), out var known)) return known;

        try
        {
            var answer = await client.CallAsync(Library, "icons.get", HubPayload.Json(new { icon, plugin, size }));
            return Cache[(plugin, icon, size)] = answer.AsProto<AssetResponse>().Data.ToByteArray();
        }
        catch (HubCallException)
        {
            // Хранилище выключено или такой иконки в нём нет.
            if (icon.StartsWith(LibraryPrefix, StringComparison.Ordinal)) return null;
        }

        var asset = await hub.TryCallAsync<AssetResponse>("hub.plugins.asset", new AssetRequest { PluginId = plugin, Name = icon });
        return asset is null || asset.Data.IsEmpty ? null : asset.Data.ToByteArray();
    }
}
