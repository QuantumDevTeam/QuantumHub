// #<UNRV>
using System.Runtime.InteropServices;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using QuantumHub.MarkdownViewer.Documents;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace QuantumHub.MarkdownViewer;

/// <summary>Окно с вкладками.</summary>
public sealed partial class MainWindow : Window
{
    private readonly LaunchOptions _options;
    private readonly ViewerServices _services;
    private WindowState _state;

    /// <summary>Создаёт окно. Показывает его <see cref="Reveal"/>.</summary>
    /// <param name="options">С чем запустили.</param>
    internal MainWindow(LaunchOptions options)
    {
        (_options, _services, _state) = (options, new ViewerServices(options.Paths, options.Look), WindowState.Load(options.Paths.Window));
        _ = _services.EnvironmentAsync(); // браузер стартует дольше окна, поэтому начинаем с него
        InitializeComponent();

        Handle = WindowNative.GetWindowHandle(this);
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragArea);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
        ApplyLook(options.Look);
        AppWindow.Closing += (_, _) => Remember();
        Closed += (_, _) => _services.Dispose();

        Name(OutlineButton, Text.T("Оглавление", "Contents"));
        Name(BackButton, Text.T("Назад (Alt+←)", "Back (Alt+←)"));
        Name(ForwardButton, Text.T("Вперёд (Alt+→)", "Forward (Alt+→)"));
        WelcomeText.Text = Text.T("Здесь появится документ", "Your document will be here");
        WelcomeButton.Content = Text.T("Открыть файл", "Open a file");

        AddKey(VirtualKey.W, VirtualKeyModifiers.Control, "close");
        AddKey(VirtualKey.O, VirtualKeyModifiers.Control, "open");
        AddKey(VirtualKey.T, VirtualKeyModifiers.Control, "open");
        AddKey(VirtualKey.F5, VirtualKeyModifiers.None, "reload");
        AddKey(VirtualKey.Left, VirtualKeyModifiers.Menu, "back");
        AddKey(VirtualKey.Right, VirtualKeyModifiers.Menu, "forward");
        Place();
        Refresh();
    }

    private nint Handle { get; }
    private double Scale => GetDpiForWindow(Handle) / 96.0;
    private DocumentTab? Active => (Tabs.SelectedItem as TabViewItem)?.Content as DocumentTab;

    /// <summary>Открывает документ. Если он уже открыт, переходит к его вкладке.</summary>
    /// <param name="path">Полный путь.</param>
    internal void OpenFile(string path)
    {
        var open = Tabs.TabItems.OfType<TabViewItem>()
            .FirstOrDefault(item => item.Content is DocumentTab tab && string.Equals(tab.Path, path, StringComparison.OrdinalIgnoreCase));
        Tabs.SelectedItem = open ?? AddTab(new HistoryEntry(path));
    }

    /// <summary>Показывает окно.</summary>
    /// <param name="activate">Выйти ли вперёд. Иначе окно появится, не забирая фокус.</param>
    internal void Reveal(bool activate)
    {
        if (!activate)
        {
            AppWindow.Show(false);
            return;
        }

        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        Activate();
        SetForegroundWindow(Handle);
    }

    /// <summary>Оформляет окно, как хаб.</summary>
    private void ApplyLook(HubLook look)
    {
        AppWindow.TitleBar.PreferredTheme = look.Theme switch
        {
            "light" => TitleBarTheme.Light,
            "dark" => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
        SystemBackdrop = look.Backdrop switch
        {
            "micaAlt" => new MicaBackdrop { Kind = MicaKind.BaseAlt },
            "acrylic" => new DesktopAcrylicBackdrop(),
            "none" => null,
            _ => new MicaBackdrop(),
        };
        if (SystemBackdrop is null) Root.Background = (Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"];
    }

    private static void Name(Button button, string text)
    {
        ToolTipService.SetToolTip(button, text);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, text);
    }

    private TabViewItem AddTab(HistoryEntry entry)
    {
        var tab = new DocumentTab(_services, entry, _state.HasOutline);
        var item = new TabViewItem { Content = tab, IconSource = new FontIconSource { Glyph = "\uE8A5" } };
        Label(item, tab);
        tab.Changed += () =>
        {
            Label(item, tab);
            Refresh();
        };
        tab.NewTabRequested += next => AddTab(next);
        tab.KeyPressed += Run;
        Tabs.TabItems.Add(item);
        return item;
    }

    private static void Label(TabViewItem item, DocumentTab tab)
    {
        item.Header = Path.GetFileName(tab.Path);
        ToolTipService.SetToolTip(item, tab.Path);
    }

    private void CloseTab(TabViewItem item)
    {
        Tabs.TabItems.Remove(item);
        (item.Content as DocumentTab)?.Close();
        if (Tabs.TabItems.Count > 0) return;
        Remember();
        Close();
    }

    private void Refresh()
    {
        var tab = Active;
        BackButton.IsEnabled = tab?.CanGoBack == true;
        ForwardButton.IsEnabled = tab?.CanGoForward == true;
        OutlineButton.IsEnabled = tab is not null;
        Welcome.Visibility = Tabs.TabItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Title = tab is null ? "Markdown" : $"{Path.GetFileName(tab.Path)} – Markdown";
    }

    /// <summary>Выполняет сочетание клавиш.</summary>
    private void Run(string name)
    {
        switch (name)
        {
            case "close" when Tabs.SelectedItem is TabViewItem item: CloseTab(item); break;
            case "open": _ = PickAsync(); break;
            case "reload": Active?.Reload(); break;
            case "back": Active?.Move(-1); break;
            case "forward": Active?.Move(1); break;
            case "next" or "previous" when Tabs.TabItems.Count > 1:
                Tabs.SelectedIndex = (Tabs.SelectedIndex + (name == "next" ? 1 : Tabs.TabItems.Count - 1)) % Tabs.TabItems.Count;
                break;
        }
    }

    private void AddKey(VirtualKey key, VirtualKeyModifiers modifiers, string name)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += (_, e) =>
        {
            e.Handled = true;
            Run(name);
        };
        Root.KeyboardAccelerators.Add(accelerator);
        Root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }

    private async Task PickAsync()
    {
        var picker = new FileOpenPicker { FileTypeFilter = { ".md", ".markdown" } };
        InitializeWithWindow.Initialize(picker, Handle);
        foreach (var file in await picker.PickMultipleFilesAsync()) OpenFile(file.Path);
    }

    private void Place()
    {
        var area = (_state is { X: { } x, Y: { } y }
            ? DisplayArea.GetFromPoint(new PointInt32(x, y), DisplayAreaFallback.Nearest)
            : DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary)).WorkArea;
        var place = _state.Fit((area.X, area.Y, area.Width, area.Height), Scale);
        AppWindow.MoveAndResize(new RectInt32(place.X, place.Y, place.Width, place.Height));
        if (AppWindow.Presenter is not OverlappedPresenter presenter) return;
        presenter.PreferredMinimumWidth = (int)(WindowState.MinWidth * Scale);
        presenter.PreferredMinimumHeight = (int)(WindowState.MinHeight * Scale);
        if (_state.IsMaximized) presenter.Maximize();
    }

    private void Remember()
    {
        var shape = (AppWindow.Presenter as OverlappedPresenter)?.State;
        // Размер развёрнутого и свёрнутого окна запоминать незачем: обычный тогда потерялся бы.
        _state = shape == OverlappedPresenterState.Restored
            ? _state with
            {
                X = AppWindow.Position.X, Y = AppWindow.Position.Y, IsMaximized = false,
                Width = AppWindow.Size.Width / Scale, Height = AppWindow.Size.Height / Scale,
            }
            : _state with { IsMaximized = shape == OverlappedPresenterState.Maximized };
        _state.Save(_options.Paths.Window);
    }

    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        Active?.SetOutline(_state.HasOutline);
        Refresh();
        if (!_options.IsQuiet) DispatcherQueue.TryEnqueue(() => Active?.FocusPage());
    }

    private void OnOutline(object sender, RoutedEventArgs e)
    {
        if (Active is not { } tab) return;
        if (tab.IsWide) _state = _state with { HasOutline = !_state.HasOutline };
        tab.SetOutline(_state.HasOutline, true);
    }

    private void OnTabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs e) => CloseTab(e.Tab);
    private void OnAddTab(TabView sender, object e) => _ = PickAsync();
    private void OnOpen(object sender, RoutedEventArgs e) => _ = PickAsync();
    private void OnBack(object sender, RoutedEventArgs e) => Active?.Move(-1);
    private void OnForward(object sender, RoutedEventArgs e) => Active?.Move(1);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);
}
