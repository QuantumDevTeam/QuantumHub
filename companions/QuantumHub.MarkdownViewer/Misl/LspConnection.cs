// #<UNRV>
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace QuantumHub.MarkdownViewer.Misl;

/// <summary>Процесс языкового сервера и разговор с ним: JSON после заголовка <c>Content-Length</c>.</summary>
/// <remarks>Сервер сам закрывается, когда закрывается его ввод, поэтому не переживёт программу, даже если она упала.</remarks>
internal sealed class LspConnection : IDisposable
{
    private readonly Process _process;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonNode?>> _waiting = new();
    private readonly SemaphoreSlim _write = new(1, 1);
    private int _lastId;
    private volatile bool _closed;

    /// <summary>Запускает сервер.</summary>
    /// <param name="program">Полный путь программы.</param>
    /// <param name="arguments">Аргументы.</param>
    public LspConnection(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        _process = Process.Start(start)!;
        _process.ErrorDataReceived += (_, _) => { }; // читать надо, иначе сервер встанет на полном буфере
        _process.BeginErrorReadLine();
        _ = Task.Run(ReadAsync);
    }

    /// <summary>Работает ли сервер.</summary>
    public bool IsOpen => !_closed;

    /// <summary>Спрашивает и ждёт ответ.</summary>
    /// <param name="method">Метод.</param>
    /// <param name="parameters">Параметры.</param>
    /// <param name="timeout">Сколько ждать.</param>
    /// <exception cref="IOException">Сервер закрылся или ответил ошибкой.</exception>
    /// <exception cref="TimeoutException">Ответа нет.</exception>
    public async Task<JsonNode?> AskAsync(string method, JsonNode? parameters, TimeSpan timeout)
    {
        var id = Interlocked.Increment(ref _lastId);
        var answer = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[id] = answer;
        try
        {
            if (_closed) throw new IOException("The server is closed.");
            await SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters });
            return await answer.Task.WaitAsync(timeout);
        }
        finally
        {
            _waiting.TryRemove(id, out _);
        }
    }

    /// <summary>Сообщает, не ожидая ответа.</summary>
    /// <param name="method">Метод.</param>
    /// <param name="parameters">Параметры.</param>
    public Task TellAsync(string method, JsonNode? parameters) =>
        SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters });

    /// <summary>Закрывает сервер сразу: сохранять ему нечего.</summary>
    public void Dispose()
    {
        Close();
        try
        {
            _process.Kill();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Уже закрылся сам.
        }

        _process.Dispose();
    }

    private async Task SendAsync(JsonObject message)
    {
        var body = Encoding.UTF8.GetBytes(message.ToJsonString());
        await _write.WaitAsync();
        try
        {
            var input = _process.StandardInput.BaseStream;
            await input.WriteAsync(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"));
            await input.WriteAsync(body);
            await input.FlushAsync();
        }
        finally
        {
            _write.Release();
        }
    }

    private async Task ReadAsync()
    {
        try
        {
            var output = _process.StandardOutput.BaseStream;
            while (await ReadLengthAsync(output) is { } length)
            {
                var body = new byte[length];
                await output.ReadExactlyAsync(body);
                Take(JsonNode.Parse(body));
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or JsonException or FormatException or ObjectDisposedException)
        {
            // Дальше разговора нет: те, кто ждал ответа, узнают об этом ниже.
        }

        Close();
    }

    /// <summary>Читает заголовок до пустой строки.</summary>
    private static async Task<int?> ReadLengthAsync(Stream output)
    {
        const int longest = 4096;
        var header = new StringBuilder();
        var one = new byte[1];
        while (!header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            if (header.Length > longest || await output.ReadAsync(one) == 0) return null;
            header.Append((char)one[0]);
        }

        var line = header.ToString().Split("\r\n").First(text => text.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
        return int.Parse(line[(line.IndexOf(':') + 1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture);
    }

    /// <summary>Журнал и ошибки в коде не нужны, только ответы.</summary>
    private void Take(JsonNode? message)
    {
        if (message is null || message["method"] is not null || message["id"] is not { } id || !_waiting.TryRemove(id.GetValue<int>(), out var answer)) return;
        if (message["error"] is { } error) answer.TrySetException(new IOException(error["message"]?.ToString()));
        else answer.TrySetResult(message["result"]);
    }

    private void Close()
    {
        _closed = true;
        foreach (var answer in _waiting.Values) answer.TrySetException(new IOException("The server is closed."));
    }
}
