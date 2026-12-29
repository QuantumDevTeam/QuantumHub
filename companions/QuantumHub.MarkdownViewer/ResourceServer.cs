// #<UNRV>
using Microsoft.Web.WebView2.Core;
using QuantumHub.MarkdownViewer.Misl;

namespace QuantumHub.MarkdownViewer;

/// <summary>
/// Отвечает на запросы страницы. Она живёт на придуманном адресе, и всё, чего нет здесь, получает отказ: в сеть не уходит
/// ни один запрос.
/// </summary>
/// <param name="environment">Среда WebView2.</param>
/// <param name="misl">Где взять грамматику MiSL.</param>
/// <param name="image">Полный путь картинки по концу её адреса.</param>
internal sealed class ResourceServer(CoreWebView2Environment environment, MislLanguage misl, Func<string, string?> image)
{
    /// <summary>Адрес, которого нет и быть не может: домен invalid зарезервирован.</summary>
    public const string Origin = "https://markdown.invalid";
    /// <summary>Адрес страницы.</summary>
    public const string Page = Origin + "/assets/page.html";

    private const string Policy =
        $"default-src 'none'; script-src {Origin}/assets/ 'wasm-unsafe-eval'; style-src {Origin}/assets/ 'unsafe-inline'; " +
        $"img-src {Origin}/image/; connect-src {Origin}/assets/ {Origin}/misl/; base-uri 'none'; form-action 'none'";

    private static readonly string Assets = Path.Combine(AppContext.BaseDirectory, "Assets");

    /// <summary>Отвечает на запрос.</summary>
    /// <param name="e">Запрос.</param>
    public async Task AnswerAsync(CoreWebView2WebResourceRequestedEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            var file = FileOf(e.Request.Uri);
            // Ответ отдаётся целиком, поэтому файл сразу свободен: картинку можно заменить, а плагин обновить.
            e.Response = file is null ? Refuse() : Give(await File.ReadAllBytesAsync(file), TypeOf(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            e.Response = Refuse();
        }
        finally
        {
            deferral.Complete();
        }
    }

    private string? FileOf(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.GetLeftPart(UriPartial.Authority) != Origin) return null;
        var parts = Uri.UnescapeDataString(uri.AbsolutePath).Split('/', 3);
        if (parts.Length < 3) return null;
        return parts[1] switch
        {
            "assets" => Path.GetFullPath(Path.Combine(Assets, parts[2])) is var path && path.StartsWith(Assets + '\\', StringComparison.Ordinal) ? path : null,
            "image" => image(parts[2]),
            "misl" => misl.Installation?.Grammars.GetValueOrDefault(parts[2]),
            _ => null,
        };
    }

    private CoreWebView2WebResourceResponse Give(byte[] bytes, string type) => environment.CreateWebResourceResponse(
        new MemoryStream(bytes).AsRandomAccessStream(), 200, "OK",
        $"Content-Type: {type}\r\nContent-Security-Policy: {Policy}\r\nX-Content-Type-Options: nosniff\r\nCache-Control: no-store");

    private CoreWebView2WebResourceResponse Refuse() => environment.CreateWebResourceResponse(null, 403, "Forbidden", string.Empty);

    private static string TypeOf(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".js" => "text/javascript; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".wasm" => "application/wasm",
        ".svg" => "image/svg+xml",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".ico" => "image/x-icon",
        var other => "image/" + other.TrimStart('.'),
    };
}
