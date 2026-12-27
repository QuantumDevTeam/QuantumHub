// #<UNRV>
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Gui.Rendering;

/// <summary>
/// Страница плагина внутри GUI: настоящий вид виджета вместо похожей картинки. Пускает только на <c>http://localhost</c>. Браузер живёт, пока
/// открыта страница плагина.
/// </summary>
/// <param name="node">Узел.</param>
public sealed class WebPreview(UiNode node)
{
    private readonly Border _host = new()
    {
        Height = node.Props.TryGetValue("height", out var text) && double.TryParse(text, CultureInfo.InvariantCulture, out var height) ? height : 200,
        CornerRadius = new CornerRadius(8),
        Background = Fluent.Resource("ControlAltFillColorSecondaryBrush"),
    };

    private WebView2? _web;
    private string _url = string.Empty;
    private bool _loaded;

    /// <summary>Папка браузера. Рядом с программой, как по умолчанию, ей не место.</summary>
    private static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuantumHub", "webview");

    /// <summary>Подключает адрес и отдаёт контрол.</summary>
    /// <param name="bind">Привязывает функцию, которая получает адрес.</param>
    public FrameworkElement Attach(Action<Action<string>> bind)
    {
        _host.Loaded += (_, _) =>
        {
            _loaded = true;
            _ = OpenAsync();
        };
        _host.Unloaded += (_, _) =>
        {
            _loaded = false;
            Close();
        };
        bind(url =>
        {
            _url = url;
            _host.Visibility = IsLocal(url) ? Visibility.Visible : Visibility.Collapsed;
            if (_loaded) _ = OpenAsync();
        });
        return _host;
    }

    private static bool IsLocal(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri is { Scheme: "http", Host: "localhost" };

    private async Task OpenAsync()
    {
        Close();
        if (!IsLocal(_url)) return;

        var url = _url;
        var web = _web = new WebView2 { DefaultBackgroundColor = Microsoft.UI.Colors.Transparent };
        _host.Child = web;
        try
        {
            var environment = await CoreWebView2Environment.CreateWithOptionsAsync(null, DataDir, new CoreWebView2EnvironmentOptions());
            if (_web != web) return;
            await web.EnsureCoreWebView2Async(environment);
            if (_web != web) return;

            web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            web.CoreWebView2.NavigationStarting += (_, e) => e.Cancel = !IsLocal(e.Uri);
            web.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = true;
            web.CoreWebView2.Navigate(url);
        }
        catch (Exception ex)
        {
            // Без WebView2 в Windows страница остаётся рабочей: не хватает только предпросмотра.
            if (_web != web) return;
            Close();
            _host.Child = new TextBlock
            {
                Text = Loc.T($"Предпросмотр недоступен: {ex.Message}", $"No preview: {ex.Message}"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(12),
            };
        }
    }

    private void Close()
    {
        _host.Child = null;
        _web?.Close();
        _web = null;
    }
}
