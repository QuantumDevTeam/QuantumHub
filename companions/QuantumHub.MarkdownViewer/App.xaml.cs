// #<UNRV>
using Microsoft.UI.Xaml;

namespace QuantumHub.MarkdownViewer;

/// <summary>Приложение: одно окно на все документы.</summary>
public partial class App : Application
{
    private readonly LaunchOptions _options;
    private readonly SingleInstance _instance;
    private MainWindow? _window;

    /// <summary>Создаёт приложение.</summary>
    /// <param name="options">С чем запустили.</param>
    /// <param name="instance">Приём файлов от следующих запусков.</param>
    internal App(LaunchOptions options, SingleInstance instance)
    {
        (_options, _instance) = (options, instance);
        // Тему можно задать только до первого окна.
        if (options.Look.Theme == "light") RequestedTheme = ApplicationTheme.Light;
        if (options.Look.Theme == "dark") RequestedTheme = ApplicationTheme.Dark;
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            // Одна сломавшаяся вкладка не должна закрывать остальные.
            e.Handled = true;
            _options.Paths.Log(e.Exception.ToString());
        };
    }

    /// <inheritdoc/>
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow(_options);
        if (_options.File is { } file) _window.OpenFile(file);
        _window.Reveal(!_options.IsQuiet);
        _instance.Listen(file => _window.DispatcherQueue.TryEnqueue(() =>
        {
            if (file is not null) _window.OpenFile(file);
            _window.Reveal(!_options.IsQuiet);
        }));
    }
}
