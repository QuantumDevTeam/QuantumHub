// #<UNRV>
using System.Text.Json;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using QuantumHub.MarkdownViewer.Documents;

namespace QuantumHub.MarkdownViewer;

/// <summary>Содержимое вкладки: оглавление, страница и история переходов.</summary>
internal sealed partial class DocumentTab : Grid
{
    /// <summary>В окне уже этого оглавление не стоит рядом с текстом, а открывается поверх.</summary>
    private const double NarrowWidth = 760;
    private const double OutlineWidth = 280;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ViewerServices _services;
    private readonly TabHistory _history;
    private readonly OutlinePane _outline = new();
    private readonly SplitView _split;
    private readonly InfoBar _problem = new() { IsOpen = false, CornerRadius = new CornerRadius(0) };
    private readonly CrashCounter _crashes = new();

    private WebView2 _web = NewBrowser();
    private TaskCompletionSource _ready = NewSignal();

    private DocumentWatcher? _watcher;
    private string _watched = string.Empty;
    private RenderedDocument? _shown;
    private int _version;
    private double _scroll;
    private bool _wantsOutline;
    private bool _started;
    private bool _closed;

    /// <summary>Создаёт вкладку. Документ загрузится, когда её покажут.</summary>
    /// <param name="services">Общее для всех вкладок.</param>
    /// <param name="first">Что открыть.</param>
    /// <param name="hasOutline">Показывать ли оглавление.</param>
    public DocumentTab(ViewerServices services, HistoryEntry first, bool hasOutline)
    {
        (_services, _history, _wantsOutline) = (services, new TabHistory(first), hasOutline);
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        _split = new SplitView
        {
            Pane = _outline, Content = _web, OpenPaneLength = OutlineWidth, DisplayMode = SplitViewDisplayMode.Inline,
            PaneBackground = new SolidColorBrush(Colors.Transparent),
        };
        SetRow(_split, 1);
        Children.Add(_problem);
        Children.Add(_split);

        _outline.Chosen += id =>
        {
            if (_split.DisplayMode == SplitViewDisplayMode.Overlay) _split.IsPaneOpen = false;
            GoToAnchor(id);
        };
        SizeChanged += (_, _) => PlaceOutline();
        Loaded += async (_, _) =>
        {
            if (_started) return;
            await StartAsync();
        };
    }

    /// <summary>Документ сменился или изменилось, куда можно перейти.</summary>
    public event Action? Changed;
    /// <summary>Просят открыть документ в новой вкладке.</summary>
    public event Action<HistoryEntry>? NewTabRequested;
    /// <summary>Нажали сочетание, которое касается всего окна.</summary>
    public event Action<string>? KeyPressed;

    /// <summary>Открытый документ.</summary>
    public string Path => _history.Current.Path;
    /// <summary>Есть ли куда вернуться.</summary>
    public bool CanGoBack => _history.CanGoBack;
    /// <summary>Есть ли куда пойти вперёд.</summary>
    public bool CanGoForward => _history.CanGoForward;

    /// <summary>Назад или вперёд.</summary>
    /// <param name="step">-1 или 1.</param>
    public void Move(int step)
    {
        if (_history.Move(step, _scroll) is { } entry) _ = ShowAsync(entry);
    }

    /// <summary>Читает файл заново и остаётся на том же месте.</summary>
    public void Reload()
    {
        if (_started) _ = ShowAsync(_history.Current with { Scroll = _scroll });
        else if (IsLoaded)
        {
            _problem.IsOpen = false;
            _ = StartAsync(); // после нескольких падений браузер ждёт, пока его попросят
        }
    }

    /// <summary>Показывает или прячет оглавление.</summary>
    /// <param name="wanted">Нужно ли оно в широком окне.</param>
    /// <param name="open">Открыть ли его поверх текста в узком.</param>
    public void SetOutline(bool wanted, bool open = false)
    {
        _wantsOutline = wanted;
        PlaceOutline();
        if (open && _split.DisplayMode == SplitViewDisplayMode.Overlay) _split.IsPaneOpen = true;
    }

    /// <summary>Помещается ли оглавление рядом с текстом.</summary>
    public bool IsWide => ActualWidth >= NarrowWidth;

    /// <summary>Ставит курсор в документ, чтобы работали клавиши прокрутки.</summary>
    public void FocusPage() => _web.Focus(FocusState.Programmatic);

    /// <summary>Освобождает браузер и файл.</summary>
    public void Close()
    {
        _closed = true;
        _watcher?.Dispose();
        _web.Close();
    }

    private static WebView2 NewBrowser() => new() { DefaultBackgroundColor = Colors.Transparent };
    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task StartAsync()
    {
        _started = true;
        var browser = _web;
        // Разметка готовится, пока запускается браузер. Показа она дождётся сама. После падения место остаётся прежним.
        _ = ShowAsync(_shown is null ? _history.Current : _history.Current with { Scroll = _scroll });
        try
        {
            var environment = await _services.EnvironmentAsync();
            if (_closed) return;
            await browser.EnsureCoreWebView2Async(environment);
            if (_closed || browser != _web) return;
            Setup(browser.CoreWebView2, environment);
        }
        catch (Exception ex)
        {
            _services.Log($"WebView2: {ex}");
            if (_closed || browser != _web) return;
            if (HasBrowser()) Restart();
            else ShowNoBrowser();
        }
    }

    private static bool HasBrowser()
    {
        try
        {
            return CoreWebView2Environment.GetAvailableBrowserVersionString() is { Length: > 0 };
        }
        catch (Exception)
        {
            return false; // так WebView2 сообщает, что его нет
        }
    }

    /// <summary>Поднимает упавший браузер. Если он падает снова и снова, останавливается и объясняет.</summary>
    private void Restart()
    {
        var broken = _web;
        (_web, _ready) = (NewBrowser(), NewSignal());
        _split.Content = _web;
        try
        {
            broken.Close();
        }
        catch (Exception ex)
        {
            _services.Log($"WebView2: {ex.Message}"); // закрывать уже нечего
        }

        _started = false;
        if (!_crashes.Add(DateTime.UtcNow)) ShowBroken();
        else if (IsLoaded) _ = StartAsync();
        // Иначе вкладка сейчас не видна и поднимется, когда на неё перейдут.
    }

    private void Setup(CoreWebView2 web, CoreWebView2Environment environment)
    {
        var browser = _web;
        var settings = web.Settings;
        settings.AreDevToolsEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsReputationCheckingRequired = false;
        settings.IsSwipeNavigationEnabled = false;

        web.Profile.PreferredColorScheme = _services.Look.Theme switch
        {
            "light" => CoreWebView2PreferredColorScheme.Light,
            "dark" => CoreWebView2PreferredColorScheme.Dark,
            _ => CoreWebView2PreferredColorScheme.Auto,
        };

        var server = new ResourceServer(environment, _services.Misl, ImagePath);
        web.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        web.WebResourceRequested += async (_, e) => await server.AnswerAsync(e);
        web.NavigationStarting += (_, e) => e.Cancel = e.Uri != ResourceServer.Page;
        web.NewWindowRequested += (_, e) => e.Handled = true;
        web.DownloadStarting += (_, e) => e.Cancel = true;
        web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        web.ContextMenuRequested += (_, e) => KeepSafeItems(e.MenuItems);
        web.WebMessageReceived += (_, e) => Take(JsonSerializer.Deserialize<PageMessage>(e.WebMessageAsJson, Json)!);
        web.ProcessFailed += (_, e) =>
        {
            _services.Log($"WebView2: {e.ProcessFailedKind}, {e.Reason}");
            var isDead = e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited;
            // Внутри события сам браузер закрывать нельзя.
            if (isDead) DispatcherQueue.TryEnqueue(() =>
            {
                if (!_closed && browser == _web) Restart();
            });
        };
        web.Navigate(ResourceServer.Page);
    }

    /// <summary>В меню остаётся то, что полезно при чтении. Адрес страницы придуманный, сохранять его или пересылать незачем.</summary>
    private static void KeepSafeItems(IList<CoreWebView2ContextMenuItem> items)
    {
        string[] useful = ["copy", "selectAll", "print"];
        for (var i = items.Count - 1; i >= 0; i--)
        {
            if (!useful.Contains(items[i].Name)) items.RemoveAt(i);
        }
    }

    private void Take(PageMessage message)
    {
        switch (message.Type)
        {
            case "ready": _ready.TrySetResult(); break;
            case "scroll": _scroll = message.Top; break;
            case "heading": _outline.Mark(message.Id); break;
            case "link": _ = FollowAsync(message.Address, message.NewTab); break;
            case "misl": _ = NameAsync(message); break;
            case "key" when message.Name == "back": Move(-1); break;
            case "key" when message.Name == "forward": Move(1); break;
            case "key" when message.Name == "reload": Reload(); break;
            case "key": KeyPressed?.Invoke(message.Name); break;
        }
    }

    private async Task ShowAsync(HistoryEntry entry)
    {
        var version = ++_version;
        Changed?.Invoke();
        Watch(entry.Path);
        try
        {
            var rendered = await Task.Run(async () => MarkdownPage.Render(entry.Path, await DocumentText.ReadAsync(entry.Path), $"/image/{version}/"));
            await _ready.Task;
            if (_closed || version != _version) return;

            _shown = rendered;
            _scroll = entry.Scroll ?? 0;
            _problem.IsOpen = false;
            _outline.Show(rendered.Outline);
            PlaceOutline();
            Post(new
            {
                type = "show", html = rendered.Html, title = System.IO.Path.GetFileName(entry.Path), scroll = entry.Scroll,
                anchor = AnchorOf(entry.Anchor), misl = _services.Misl.Installation?.MainScope,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            if (_closed || version != _version) return;
            Warn(Text.T("Не удалось открыть документ", "Could not open the document"), $"{entry.Path}\n{ex.Message}", InfoBarSeverity.Error);
        }
    }

    private async Task FollowAsync(string address, bool newTab)
    {
        var from = Path;
        var target = await Task.Run(() => LinkPolicy.Resolve(from, address));
        if (_closed || from != Path) return;
        switch (target.Kind)
        {
            case LinkKind.Document when newTab:
                NewTabRequested?.Invoke(new HistoryEntry(target.Address, target.Anchor));
                break;
            case LinkKind.Anchor:
            case LinkKind.Document when string.Equals(target.Address, from, StringComparison.OrdinalIgnoreCase):
                GoToAnchor(target.Anchor);
                break;
            case LinkKind.Document:
                _history.Go(new HistoryEntry(target.Address, target.Anchor), _scroll);
                await ShowAsync(_history.Current);
                break;
            case LinkKind.External when Shell.Browse(target.Address):
            case LinkKind.Reveal when Shell.Reveal(target.Address):
                break;
            case LinkKind.Missing:
                Warn(Text.T("Такого файла нет", "There is no such file"), target.Address);
                break;
            default:
                Warn(Text.T("Эту ссылку открыть нельзя", "This link cannot be opened"), target.Address);
                break;
        }
    }

    private void GoToAnchor(string anchor)
    {
        _history.Go(new HistoryEntry(Path, anchor), _scroll);
        Post(new { type = "place", anchor = AnchorOf(anchor) });
        Changed?.Invoke();
    }

    /// <summary>Имя заголовка на странице. Сноски в оглавлении не числятся, их имя остаётся как есть.</summary>
    private string AnchorOf(string anchor) => _shown is null ? anchor : Outline.Find(_shown.Outline, anchor) ?? anchor;

    private async Task NameAsync(PageMessage message)
    {
        var names = await _services.Misl.NamesAsync(message.Language, message.Code);
        if (!_closed && names.Count > 0) Post(new { type = "names", key = message.Key, names });
    }

    private void Post(object message)
    {
        if (!_closed && _web.CoreWebView2 is { } web) web.PostWebMessageAsJson(JsonSerializer.Serialize(message, Json));
    }

    /// <summary>Картинка по концу адреса: номер показа и номер картинки. Спрашивают и из других потоков.</summary>
    private string? ImagePath(string address) =>
        address.Split('/') is [var version, var number] && version == $"{_version}" && int.TryParse(number, out var index) &&
        _shown?.Images is { } images && index >= 0 && index < images.Count ? images[index] : null;

    private void Watch(string path)
    {
        if (_watched == path) return;
        _watcher?.Dispose();
        _watched = path;
        _watcher = Directory.Exists(System.IO.Path.GetDirectoryName(path)) ? new DocumentWatcher(path, () => DispatcherQueue.TryEnqueue(Reload)) : null;
    }

    private void PlaceOutline()
    {
        var useful = _shown is { Outline.Count: > 1 };
        _split.DisplayMode = IsWide ? SplitViewDisplayMode.Inline : SplitViewDisplayMode.Overlay;
        _split.IsPaneOpen = IsWide && _wantsOutline && useful;
        _split.PaneBackground = IsWide
            ? new SolidColorBrush(Colors.Transparent)
            : (Brush)Application.Current.Resources["AcrylicInAppFillColorDefaultBrush"];
    }

    private void Warn(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Warning)
    {
        (_problem.Title, _problem.Message, _problem.Severity, _problem.ActionButton) = (title, message, severity, null);
        _problem.IsOpen = true;
    }

    private void ShowNoBrowser()
    {
        Warn(Text.T("Нужен WebView2", "WebView2 is needed"), Text.T(
            "Это часть Windows, которая показывает страницы. Её можно поставить с сайта Microsoft.",
            "It is the part of Windows that shows pages. You can install it from the Microsoft site."), InfoBarSeverity.Error);
        AddNotepad();
    }

    private void ShowBroken()
    {
        var reason = Overlay.IsHere
            ? Text.T(
                "Скорее всего, мешает RivaTuner Statistics Server. Добавь в нём программу msedgewebview2.exe и поставь ей Application detection level: None.",
                "Most likely RivaTuner Statistics Server is in the way. Add msedgewebview2.exe there and set its Application detection level to None.")
            : Text.T("Подробности записаны в журнал.", "The details are in the log.");
        Warn(Text.T("WebView2 всё время падает", "WebView2 keeps crashing"), $"{reason}\n{Text.T("Попробовать ещё раз: F5.", "Press F5 to try again.")}", InfoBarSeverity.Error);
        AddNotepad();
    }

    private void AddNotepad()
    {
        var notepad = new Button { Content = Text.T("Открыть в Блокноте", "Open in Notepad") };
        notepad.Click += (_, _) => Shell.Notepad(Path);
        _problem.ActionButton = notepad;
    }
}
