// #<UNRV>
using System.Net;

namespace QuantumHub.Plugin.Obs;

/// <summary>
/// Маленький веб-сервер для источника «Браузер». Слушает только localhost и только отдаёт: команд у него нет, а прочитать ответы чужой сайт
/// не может, потому что разрешения на это сервер не даёт.
/// </summary>
/// <param name="reply">Отвечает на запрос по пути и параметру id. <see langword="null"/> — такого адреса нет.</param>
/// <param name="failed">Куда сообщить об ошибке запроса.</param>
public sealed class WidgetServer(Func<string, string?, Task<WidgetReply?>> reply, Action<string> failed) : IAsyncDisposable
{
    private HttpListener? _listener;
    private Task _loop = Task.CompletedTask;

    /// <summary>Начинает слушать порт.</summary>
    /// <param name="port">Порт.</param>
    /// <exception cref="HttpListenerException">Порт занят.</exception>
    public void Start(int port)
    {
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        try
        {
            listener.Start();
        }
        catch
        {
            listener.Close();
            throw;
        }

        _listener = listener;
        _loop = Task.Run(() => RunAsync(listener));
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _listener?.Close();
        _listener = null;
        await _loop;
    }

    private async Task RunAsync(HttpListener listener)
    {
        while (true)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return; // Сервер закрыли.
            }

            _ = AnswerAsync(context);
        }
    }

    private async Task AnswerAsync(HttpListenerContext context)
    {
        var response = context.Response;
        try
        {
            var answer = context.Request.HttpMethod == "GET" ? await reply(context.Request.Url!.AbsolutePath, context.Request.QueryString["id"]) : null;
            response.StatusCode = answer is null ? 404 : 200;
            response.Headers["Cache-Control"] = "no-store";
            response.Headers["X-Content-Type-Options"] = "nosniff";
            if (answer is not null)
            {
                response.ContentType = answer.ContentType;
                response.ContentLength64 = answer.Body.Length;
                await response.OutputStream.WriteAsync(answer.Body);
            }

            response.Close();
        }
        catch (Exception ex)
        {
            // Источник закрыли на полуслове или сломался один запрос: остальным виджетам это не мешает.
            if (ex is not (HttpListenerException or ObjectDisposedException)) failed(ex.Message);
            response.Abort();
        }
    }
}
