// #<UNRV>
using Microsoft.Web.WebView2.Core;
using QuantumHub.MarkdownViewer.Misl;

namespace QuantumHub.MarkdownViewer;

/// <summary>Общее для всех вкладок.</summary>
/// <param name="paths">Где лежат данные программы.</param>
/// <param name="look">Оформление хаба.</param>
internal sealed class ViewerServices(ViewerPaths paths, HubLook look) : IDisposable
{
    private Task<CoreWebView2Environment>? _environment;

    /// <summary>Оформление хаба.</summary>
    public HubLook Look => look;
    /// <summary>Подсветка MiSL.</summary>
    public MislLanguage Misl { get; } = new();

    /// <summary>Среда WebView2. Готовится один раз: со второй вкладки браузер уже запущен.</summary>
    public Task<CoreWebView2Environment> EnvironmentAsync() => _environment ??=
        CoreWebView2Environment.CreateWithOptionsAsync(string.Empty, paths.Web, new CoreWebView2EnvironmentOptions()).AsTask();

    /// <summary>Пишет в журнал.</summary>
    /// <param name="message">Текст.</param>
    public void Log(string message) => paths.Log(message);

    /// <inheritdoc/>
    public void Dispose() => Misl.Dispose();
}
