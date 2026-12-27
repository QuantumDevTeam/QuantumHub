// #<UNRV>
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.FileTypes;

/// <summary>
/// Вписывает в Windows типы файлов и схемы ссылок из манифестов плагинов. Решает пользователь: пока он не включил тип
/// на странице, в реестре ничего не меняется. Записи остаются и при выключенном хабе, иначе файлы нечем было бы открыть.
/// </summary>
[HubPlugin]
public sealed class FileTypesPlugin : IHubPlugin, IUiProvider
{
    private const string TypesKey = "types";
    private const string PagesTopic = "ui.pages.changed";
    private const string OnPrefix = "on:";
    private const string OpenPrefix = "open:";
    private const string IconPrefix = "icon:";
    private const string StatusPrefix = "status:";

    /// <summary>Плагины запускаются пачкой, и на каждый приходит несколько событий: сверяемся один раз после всех.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(700);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stopping = new();
    private IPluginContext _context = null!;
    private WindowsTypes _windows = null!;
    private IconFiles _icons = null!;
    private IReadOnlyList<TypeEntry> _entries = [];
    private Dictionary<string, TypeChoice> _choices = [];
    /// <summary>Сверка уже ждёт своей очереди.</summary>
    private int _pending;

    /// <summary>Программа, которая отдаёт файл хабу. Живёт отдельно: в момент щелчка хаб может быть выключен.</summary>
    private string Opener => Path.Combine(_context.Paths.InstallDir, "companion", "QuantumHub.Opener.exe");

    /// <inheritdoc/>
    public async Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        _windows = new WindowsTypes(context.HubInstance);
        _icons = new IconFiles(Path.Combine(context.Paths.DataDir, "icons"), context.Bus);
        _choices = context.Config.Get<Dictionary<string, TypeChoice>>(TypesKey) ?? [];
        foreach (var topic in new[] { "hub.plugin.state", "hub.plugin.removed", "icons.changed" })
            await context.Bus.SubscribeAsync(topic, _ => ScheduleSync(), token);
        ScheduleSync();
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken token)
    {
        _stopping.Cancel();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public IEnumerable<UiPage> GetPages()
    {
        List<UiNode> nodes =
        [
            Ui.Text(Loc.T(
                "Какие файлы и ссылки умеют открывать плагины. Включи нужные, и они появятся в Windows.",
                "The files and links plugins can open. Turn on the ones you need and they appear in Windows.")),
        ];
        var entries = _entries;
        if (entries.Count == 0) nodes.Add(Ui.Text(Loc.T("Пока ни один плагин своих типов не объявил.", "No plugin has declared its own types yet."), "caption"));
        foreach (var group in entries.GroupBy(entry => entry.PluginId))
        {
            nodes.Add(Ui.Text(group.First().PluginName, "subtitle"));
            nodes.AddRange(group.Select(Card));
        }

        yield return Ui.Page("main", Loc.T("Файлы и ссылки", "Files and links"), "E8A5", [.. nodes]);
    }

    /// <inheritdoc/>
    public void OnUiEvent(UiEvent uiEvent)
    {
        if (uiEvent.Event != "changed") return;
        var (id, value) = (uiEvent.NodeId, uiEvent.Value);
        if (id.StartsWith(OnPrefix, StringComparison.Ordinal)) Choose(id[OnPrefix.Length..], choice => choice with { On = value == "true" });
        else if (id.StartsWith(OpenPrefix, StringComparison.Ordinal)) Choose(id[OpenPrefix.Length..], choice => choice with { Open = value });
        else if (id.StartsWith(IconPrefix, StringComparison.Ordinal)) Choose(id[IconPrefix.Length..], choice => choice with { Icon = value.Length > 0 ? value : null });
    }

    private UiNode Card(TypeEntry entry)
    {
        ShowChoice(entry);
        var row = Ui.Row(
            Ui.IconPicker(IconPrefix + entry.Key).Prop("reset", Loc.T("Как у плагина", "Plugin's own")).Bind("value", IconPrefix + entry.Key),
            Ui.Toggle(OnPrefix + entry.Key).Bind("value", OnPrefix + entry.Key));
        if (entry is { HasHub: true, AppPath.Length: > 0 })
        {
            row.Children.Add(Ui.Node("choice", OpenPrefix + entry.Key)
                .Prop("options", $"{TypeEntry.Hub}\n{TypeEntry.App}")
                .Prop("labels", $"{entry.PluginName}\n{entry.AppTitle}")
                .Bind("value", OpenPrefix + entry.Key));
        }

        var title = entry.IsScheme ? $"{entry.Name}:// · {entry.Title}" : $"{entry.Name} · {entry.Title}";
        return Ui.Card(title, null, Ui.Stack(Ui.BoundText(StatusPrefix + entry.Key, "caption"), row));
    }

    /// <summary>Показывает выбранное на странице.</summary>
    private void ShowChoice(TypeEntry entry)
    {
        var choice = ChoiceOf(entry);
        _context.Ui.Set(OnPrefix + entry.Key, choice.On ? "true" : "false");
        _context.Ui.Set(OpenPrefix + entry.Key, OpenOf(entry, choice));
        _context.Ui.Set(IconPrefix + entry.Key, IconOf(entry, choice));
        _context.Ui.Set(StatusPrefix + entry.Key, Status(entry, choice));
    }

    private string Status(TypeEntry entry, TypeChoice choice)
    {
        if (Problem(entry) is { } problem) return problem;
        if (!choice.On) return Loc.T("Выключено.", "Off.");
        if (entry.IsScheme || _windows.IsDefault(_windows.ClassOf(entry.PluginId, entry.Name), entry.Name)) return Loc.T("Включено.", "On.");
        return Loc.T(
            "Включено, но в Windows для этих файлов выбрана другая программа. Поменять можно правым щелчком по файлу: «Открыть с помощью».",
            "On, but Windows has another program chosen for these files. Change it by right-clicking a file: \"Open with\".");
    }

    /// <summary>Почему тип не вписать, или null.</summary>
    private string? Problem(TypeEntry entry)
    {
        if (entry.IsScheme && !_windows.CanTake(entry.Name)) return Loc.T("Такие ссылки уже открывает другая программа.", "Another program already opens these links.");
        if (Commands(entry, TypeEntry.Hub).Count > 0) return null;
        return entry.AppPath.Length > 0 && !entry.HasHub
            ? Loc.T($"Не найдена программа: {entry.AppPath}", $"The program was not found: {entry.AppPath}")
            : Loc.T($"Не найдена программа: {Opener}", $"The program was not found: {Opener}");
    }

    private TypeChoice ChoiceOf(TypeEntry entry)
    {
        lock (_choices) return _choices.GetValueOrDefault(entry.Key) ?? new TypeChoice();
    }

    private static string OpenOf(TypeEntry entry, TypeChoice choice) =>
        choice.Open is TypeEntry.Hub or TypeEntry.App ? choice.Open : entry.DefaultOpen;

    private static string IconOf(TypeEntry entry, TypeChoice choice) => choice.Icon ?? entry.Icon;

    private void Choose(string key, Func<TypeChoice, TypeChoice> change)
    {
        if (_entries.FirstOrDefault(entry => entry.Key == key) is not { } entry) return;
        lock (_choices)
        {
            _choices[key] = change(_choices.GetValueOrDefault(key) ?? new TypeChoice());
            _context.Config.Set(TypesKey, _choices);
        }

        ShowChoice(entry);
        ScheduleSync();
    }

    private void ScheduleSync()
    {
        if (Interlocked.Exchange(ref _pending, 1) == 1) return;
        _ = SyncLaterAsync();
    }

    private async Task SyncLaterAsync()
    {
        try
        {
            await Task.Delay(Settle, _stopping.Token);
            await _gate.WaitAsync(_stopping.Token);
            try
            {
                // Снимаем отметку до работы: событие, пришедшее во время неё, запустит ещё одну сверку.
                Interlocked.Exchange(ref _pending, 0);
                await SyncAsync(_stopping.Token);
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            // Плагин останавливается.
        }
        catch (Exception ex)
        {
            _context.Logger.Error(Loc.T("Не удалось обновить типы файлов", "Could not update the file types"), ex);
        }
    }

    /// <summary>Приводит реестр к тому, что установлено и включено.</summary>
    private async Task SyncAsync(CancellationToken token)
    {
        var list = await _context.Bus.CallAsync<PluginList>("hub", "hub.plugins.list", new PluginRef(), token);
        var entries = TypeEntry.From(list.Plugins);
        var pagesChanged = !entries.SequenceEqual(_entries);
        _entries = entries;

        var wanted = new List<TypeRegistration>();
        foreach (var entry in entries)
        {
            if (ChoiceOf(entry).On && Problem(entry) is null) wanted.Add(await RegistrationAsync(entry, token));
        }

        var changed = _windows.RemoveExcept(wanted.Select(type => type.ClassName).ToHashSet());
        foreach (var type in wanted) changed |= _windows.Apply(type);
        if (changed) WindowsTypes.NotifyExplorer();
        _icons.Clean();

        foreach (var entry in entries) ShowChoice(entry);
        if (pagesChanged) await _context.Bus.PublishAsync(PagesTopic, token: token);
    }

    private async Task<TypeRegistration> RegistrationAsync(TypeEntry entry, CancellationToken token)
    {
        var choice = ChoiceOf(entry);
        var icon = await _icons.GetAsync(IconOf(entry, choice), entry.PluginId, token) ?? $"\"{Opener}\",0";
        return new TypeRegistration(
            entry.IsScheme ? entry.Name : _windows.ClassOf(entry.PluginId, entry.Name),
            entry.IsScheme ? null : entry.Name, entry.Title, icon, Commands(entry, OpenOf(entry, choice)));
    }

    /// <summary>Чем можно открыть, выбранное первым. То, чего нет на диске, пропускается.</summary>
    private List<TypeCommand> Commands(TypeEntry entry, string first)
    {
        var commands = new List<(string Kind, TypeCommand Command)>();
        if (entry.HasHub && File.Exists(Opener))
        {
            var instance = _context.HubInstance == "default" ? string.Empty : $" --instance \"{_context.HubInstance}\"";
            var what = entry.IsScheme ? "--url" : "--file";
            commands.Add((TypeEntry.Hub, new TypeCommand(Loc.T($"Открыть в {entry.PluginName}", $"Open in {entry.PluginName}"), $"\"{Opener}\" --plugin {entry.PluginId}{instance} {what} \"%1\"")));
        }

        // Программу Windows запускает сама, поэтому такие файлы открываются и без хаба.
        if (entry.AppPath.Length > 0 && File.Exists(entry.AppPath))
            commands.Add((TypeEntry.App, new TypeCommand(Loc.T($"Открыть в {entry.AppTitle}", $"Open in {entry.AppTitle}"), $"\"{entry.AppPath}\" {entry.AppArguments}")));
        return [.. commands.OrderBy(command => command.Kind == first ? 0 : 1).Select(command => command.Command)];
    }
}
