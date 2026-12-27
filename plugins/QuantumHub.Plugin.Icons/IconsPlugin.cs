// #<UNRV>
using System.Collections.Concurrent;
using Google.Protobuf;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Icons;

/// <summary>
/// Хранилище иконок. Собирает под короткими именами общий набор, иконки из манифестов плагинов и картинки пользователя
/// и отдаёт их в нужном виде: PNG любого размера для окон и телефона, ICO для Windows.
/// </summary>
[HubPlugin]
public sealed class IconsPlugin : IHubPlugin, IUiProvider
{
    /// <summary>Отдать картинку. Тело: <see cref="IconRequest"/>, ответ: <c>AssetResponse</c>.</summary>
    public const string GetMethod = "icons.get";
    /// <summary>Всё, что есть в хранилище: список <see cref="IconEntry"/>.</summary>
    public const string ListMethod = "icons.list";
    /// <summary>Добавить файл. Тело: <see cref="IconAddRequest"/>, ответ: <see cref="IconNameRequest"/>.</summary>
    public const string AddMethod = "icons.add";
    /// <summary>Удалить картинку пользователя. Тело: <see cref="IconNameRequest"/>.</summary>
    public const string RemoveMethod = "icons.remove";
    /// <summary>Событие: хранилище запустилось или в нём что-то поменялось, иконки надо взять заново.</summary>
    public const string ChangedTopic = "icons.changed";

    /// <summary>Событие для окна: страницу плагина надо построить заново.</summary>
    private const string PagesTopic = "ui.pages.changed";
    /// <summary>Префикс кнопки «Удалить», дальше имя картинки.</summary>
    private const string RemovePrefix = "remove:";

    /// <summary>Размеры внутри .ico: от списка в проводнике до крупных значков.</summary>
    private static readonly int[] IcoSizes = [16, 20, 24, 32, 48, 64, 256];

    /// <summary>Нарисованное. Окно спрашивает одни и те же иконки при каждом изменении списка плагинов.</summary>
    private readonly ConcurrentDictionary<(string Name, int Size), byte[]> _drawn = new();
    private IPluginContext _context = null!;
    private IconPainter _painter = null!;
    private UserIcons _mine = null!;

    /// <inheritdoc/>
    public async Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        _painter = new IconPainter();
        _mine = new UserIcons(Path.Combine(context.Paths.DataDir, "icons"), _painter);
        context.Bus.Handle(GetMethod, async (request, t) => HubPayload.Proto(await GetAsync(Body<IconRequest>(request), t)));
        context.Bus.Handle(ListMethod, async (_, t) => HubPayload.Json(await ListAsync(t)));
        context.Bus.Handle(AddMethod, async (request, _) =>
        {
            var name = Add(Body<IconAddRequest>(request).Path);
            await ChangedAsync();
            return HubPayload.Json(new IconNameRequest(new IconRef(IconRef.MySource, name).ToString()));
        });
        context.Bus.Handle(RemoveMethod, async (request, _) =>
        {
            await RemoveAsync(IconRef.Parse(Body<IconNameRequest>(request).Icon));
            return HubPayload.Empty;
        });

        // Окно могло открыться раньше и остаться без иконок. Вызывать нас уже можно: запрос подождёт конца запуска.
        await context.Bus.PublishAsync(ChangedTopic, token: token);
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken token)
    {
        _painter.Dispose();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public IEnumerable<UiPage> GetPages()
    {
        List<UiNode> nodes =
        [
            Ui.Text(Loc.T(
                "Любую иконку отсюда можно поставить плагину или папке: правый щелчок по ним в меню слева, «Сменить иконку…». Картинки PNG, SVG, ICO и JPG добавляются там же.",
                "Any icon from here can be used for a plugin or a folder: right-click it in the menu on the left, \"Change icon…\". PNG, SVG, ICO and JPG pictures are added there too.")),
            Ui.Card(Loc.T("Всё хранилище", "The whole library"),
                Loc.T("Нажми, чтобы посмотреть иконки или добавить свою.", "Click to look through the icons or add yours."),
                Ui.IconPicker("browse").Prop("value", "icons:symbol/paint")),
            Ui.Text(Loc.T("Мои картинки", "My pictures"), "subtitle"),
        ];
        var names = _mine.Names;
        if (names.Count == 0) nodes.Add(Ui.Text(Loc.T("Пока пусто.", "Nothing yet."), "caption"));
        foreach (var name in names)
        {
            var icon = new IconRef(IconRef.MySource, name).ToString();
            nodes.Add(Ui.Card(name, icon, Ui.Row(Ui.Icon(icon), Ui.Button(RemovePrefix + name, Loc.T("Удалить", "Remove")))));
        }

        yield return Ui.Page("main", Loc.T("Иконки", "Icons"), "E790", [.. nodes]);
    }

    /// <inheritdoc/>
    public void OnUiEvent(UiEvent uiEvent)
    {
        if (!uiEvent.NodeId.StartsWith(RemovePrefix, StringComparison.Ordinal)) return;
        _ = RemoveSafelyAsync(new IconRef(IconRef.MySource, uiEvent.NodeId[RemovePrefix.Length..]));
    }

    private async Task<AssetResponse> GetAsync(IconRequest request, CancellationToken token)
    {
        if (request.Format == "ico")
        {
            var images = new List<(int, byte[])>();
            foreach (var size in IcoSizes) images.Add((size, await DrawAsync(request, size, token)));
            return new AssetResponse { Data = ByteString.CopyFrom(IcoFile.Build(images)), FileName = "icon.ico" };
        }

        var png = await DrawAsync(request, Math.Clamp(request.Size, 16, IconRequest.MaxSize), token);
        return new AssetResponse { Data = ByteString.CopyFrom(png), FileName = "icon.png" };
    }

    private async Task<byte[]> DrawAsync(IconRequest request, int size, CancellationToken token)
    {
        if (IconRef.Parse(request.Icon) is not { } icon)
            return Resize(await AssetAsync(request.Plugin ?? string.Empty, request.Icon, token), size, request.Icon);

        var full = $"{icon.Source}/{icon.Name}";
        if (CommonIcons.All.FirstOrDefault(common => common.Name == full) is { } found)
            return _drawn.GetOrAdd((full, size), _ => _painter.Glyph(found.Glyph, CommonIcons.Tile, size));

        if (icon.Source == IconRef.MySource)
            return Resize(_mine.Read(icon.Name) ?? throw Missing(request.Icon), size, request.Icon);

        // Иконка плагина. Её ресурс не может снова вести в хранилище: так можно было бы зациклиться.
        var owner = (await PluginsAsync(token)).FirstOrDefault(plugin => plugin.Manifest.Id == icon.Source);
        if (owner is null || !owner.Manifest.Icons.TryGetValue(icon.Name, out var resource)) throw Missing(request.Icon);
        return Resize(await AssetAsync(icon.Source, resource, token), size, request.Icon);
    }

    private async Task<IReadOnlyList<IconEntry>> ListAsync(CancellationToken token)
    {
        var result = _mine.Names.Select(name => new IconEntry(new IconRef(IconRef.MySource, name).ToString(), name, Loc.T("Мои картинки", "My pictures"), true)).ToList();
        result.AddRange(CommonIcons.All.Select(icon => new IconEntry(IconRef.Prefix + icon.Name, icon.Title, Loc.T("Общий набор", "Common set"), false, char.ConvertFromUtf32(icon.Glyph))));
        foreach (var plugin in await PluginsAsync(token))
        {
            var manifest = plugin.Manifest;
            var group = manifest.Name.Length > 0 ? manifest.Name : manifest.Id;
            result.AddRange(manifest.Icons.Keys.Order(StringComparer.Ordinal).Select(name => new IconEntry(new IconRef(manifest.Id, name).ToString(), name, group, false)));
        }

        return result;
    }

    private string Add(string path)
    {
        try
        {
            return _mine.Add(path);
        }
        catch (InvalidDataException)
        {
            throw new HubCallException(StatusCode.InvalidArgument, Loc.T($"Не удалось прочитать картинку {Path.GetFileName(path)}. Подходят PNG, SVG, ICO, JPG, BMP и GIF.", $"Could not read the picture {Path.GetFileName(path)}. PNG, SVG, ICO, JPG, BMP and GIF work."));
        }
    }

    private async Task RemoveAsync(IconRef? icon)
    {
        if (icon?.Source != IconRef.MySource || !_mine.Remove(icon.Name)) throw Missing(icon?.ToString() ?? string.Empty);
        await ChangedAsync();
    }

    /// <summary>Удаление с кнопки на странице: ответить об ошибке некому, поэтому она идёт в журнал.</summary>
    private async Task RemoveSafelyAsync(IconRef icon)
    {
        try
        {
            await RemoveAsync(icon);
        }
        catch (Exception ex) when (ex is HubCallException or IOException or UnauthorizedAccessException)
        {
            _context.Logger.Warning(ex.Message);
        }
    }

    private async Task ChangedAsync()
    {
        await _context.Bus.PublishAsync(ChangedTopic);
        await _context.Bus.PublishAsync(PagesTopic);
    }

    private byte[] Resize(byte[] data, int size, string name)
    {
        try
        {
            return _painter.Resize(data, size);
        }
        catch (InvalidDataException)
        {
            throw new HubCallException(StatusCode.InvalidArgument, Loc.T($"'{name}' не картинка.", $"'{name}' is not a picture."));
        }
    }

    private async Task<byte[]> AssetAsync(string plugin, string name, CancellationToken token) =>
        (await _context.Bus.CallAsync<AssetResponse>("hub", "hub.plugins.asset", new AssetRequest { PluginId = plugin, Name = name }, token)).Data.ToByteArray();

    private async Task<IReadOnlyList<PluginInfo>> PluginsAsync(CancellationToken token) =>
        (await _context.Bus.CallAsync<PluginList>("hub", "hub.plugins.list", new PluginRef(), token)).Plugins;

    private static HubCallException Missing(string icon) => new(StatusCode.NotFound, Loc.T($"Нет иконки '{icon}'.", $"No icon '{icon}'."));

    private static T Body<T>(HubRequest request) where T : class =>
        (request.Payload.IsEmpty ? null : request.Payload.AsJson<T>()) ?? throw new HubCallException(StatusCode.InvalidArgument, Loc.T("Пустой запрос.", "Empty request."));
}
