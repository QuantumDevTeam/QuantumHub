using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Channels;
using Google.Protobuf;
using QuantumHub.Mobile.Protocol.Proto;

namespace QuantumHub.Mobile.Protocol;

/// <summary>Тело запроса, ответа или события.</summary>
/// <param name="ContentType">Что внутри, обычно application/json.</param>
/// <param name="Data">Байты.</param>
public readonly record struct LinkPayload(string ContentType, ReadOnlyMemory<byte> Data)
{
    /// <summary>JSON.</summary>
    public const string JsonType = "application/json";
    /// <summary>protobuf.</summary>
    public const string ProtobufType = "application/x-protobuf";

    /// <summary>Пустое тело.</summary>
    public static LinkPayload Empty => new(string.Empty, ReadOnlyMemory<byte>.Empty);

    /// <summary>Пустое ли тело.</summary>
    public bool IsEmpty => Data.IsEmpty;

    /// <summary>Объект в JSON.</summary>
    /// <typeparam name="T">Тип.</typeparam>
    /// <param name="value">Значение.</param>
    public static LinkPayload Json<T>(T value) => new(JsonType, JsonSerializer.SerializeToUtf8Bytes(value, LinkJson.Options));

    /// <summary>Сообщение protobuf.</summary>
    /// <param name="message">Сообщение.</param>
    public static LinkPayload Proto(IMessage message) => new(ProtobufType, message.ToByteArray());

    /// <summary>Разбирает JSON.</summary>
    /// <typeparam name="T">Тип.</typeparam>
    public T? AsJson<T>() => Data.IsEmpty ? default : JsonSerializer.Deserialize<T>(Data.Span, LinkJson.Options);

    /// <summary>Разбирает protobuf.</summary>
    /// <typeparam name="T">Тип.</typeparam>
    public T AsProto<T>() where T : IMessage<T>, new() => new MessageParser<T>(() => new T()).ParseFrom(Data.Span);

    /// <summary>Текст в UTF-8.</summary>
    public string AsText() => Encoding.UTF8.GetString(Data.Span);
}

/// <summary>Общие настройки JSON: camelCase, как у хаба.</summary>
public static class LinkJson
{
    /// <summary>Настройки.</summary>
    // #<UNRV>
    // Свой resolver обязателен: одинаковые настройки делят один кеш типов на весь процесс, и он не дал бы хабу выгрузить плагин.
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
}

/// <summary>Вызов не удался: другая сторона вернула ошибку, ушла или не ответила вовремя.</summary>
/// <param name="status">Код.</param>
/// <param name="message">Описание для человека.</param>
public sealed class LinkException(LinkStatus status, string message) : Exception(message)
{
    /// <summary>Код.</summary>
    public LinkStatus Status { get; } = status;
}

/// <summary>Входящий запрос.</summary>
/// <param name="Method">Метод.</param>
/// <param name="Payload">Тело.</param>
public sealed record LinkRequest(string Method, LinkPayload Payload);

/// <summary>Обработчик метода.</summary>
/// <param name="request">Запрос.</param>
/// <param name="token">Отменяется, когда соединение закрылось.</param>
public delegate ValueTask<LinkPayload> LinkRequestHandler(LinkRequest request, CancellationToken token);

/// <summary>
/// Одно соединение телефона и хаба: запросы с ответами в обе стороны, события и потоки. Сторон «клиент» и
/// «сервер» здесь нет: хаб зовёт методы телефона так же, как телефон методы хаба.
/// </summary>
/// <remarks>
/// Пишет один поток, по очереди. Обычные кадры идут вперёд потоковых, а потоковых в очереди держится не больше
/// <see cref="StreamQueueLimit"/>: если сеть не успевает, лишние кадры видео выбрасываются, а не копятся.
/// </remarks>
public sealed class LinkConnection : IAsyncDisposable
{
    /// <summary>Метод проверки связи. Отвечает каждое соединение.</summary>
    public const string PingMethod = "link.ping";

    /// <summary>Сколько потоковых кадров может ждать отправки.</summary>
    public const int StreamQueueLimit = 3;

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    private readonly Stream _stream;
    private readonly ConcurrentDictionary<string, LinkRequestHandler> _handlers = new();
    private readonly ConcurrentDictionary<ulong, TaskCompletionSource<LinkFrame>> _pending = new();
    private readonly Channel<LinkFrame> _control = Channel.CreateUnbounded<LinkFrame>();
    private readonly Channel<LinkFrame> _streams = Channel.CreateBounded<LinkFrame>(new BoundedChannelOptions(StreamQueueLimit)
    {
        FullMode = BoundedChannelFullMode.Wait,
    });
    private readonly CancellationTokenSource _cts = new();
    private readonly TaskCompletionSource<Exception?> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _nextId;
    private int _started;

    /// <summary>Создаёт соединение поверх уже открытого потока, обычно <see cref="System.Net.Security.SslStream"/>.</summary>
    /// <param name="stream">Поток. Соединение закроет его само.</param>
    public LinkConnection(Stream stream)
    {
        _stream = stream;
        Handle(PingMethod, (request, _) => ValueTask.FromResult(request.Payload));
    }

    /// <summary>Пришло событие: топик и тело. Вызывается на потоке чтения, долго в нём сидеть нельзя.</summary>
    public event Action<string, LinkPayload>? EventReceived;

    /// <summary>Пришёл кусок потока: номер, тело и последний ли он. Вызывается на потоке чтения.</summary>
    public event Action<uint, LinkPayload, bool>? StreamReceived;

    /// <summary>Завершается, когда соединение закрыто. Результат — причина или <see langword="null"/>, если закрыли сами.</summary>
    public Task<Exception?> Closed => _closed.Task;

    /// <summary>Закрыто ли соединение.</summary>
    public bool IsClosed => _closed.Task.IsCompleted;

    /// <summary>Отменяется, когда соединение закрыто.</summary>
    public CancellationToken Lifetime => _cts.Token;

    /// <summary>Как часто проверять связь. <see langword="null"/> — не проверять, это делает другая сторона.</summary>
    public TimeSpan? KeepAlive { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Объявляет метод. Можно и после <see cref="Start"/>.</summary>
    /// <param name="method">Имя.</param>
    /// <param name="handler">Обработчик.</param>
    public void Handle(string method, LinkRequestHandler handler) => _handlers[method] = handler;

    /// <summary>Убирает метод.</summary>
    /// <param name="method">Имя.</param>
    public void Unhandle(string method) => _handlers.TryRemove(method, out _);

    /// <summary>Запускает чтение и запись.</summary>
    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0) return;
        _ = Task.Run(ReadLoopAsync);
        _ = Task.Run(WriteLoopAsync);
        if (KeepAlive is { } interval) _ = Task.Run(() => KeepAliveLoopAsync(interval));
    }

    /// <summary>Вызывает метод другой стороны и ждёт ответ.</summary>
    /// <param name="method">Метод.</param>
    /// <param name="payload">Тело.</param>
    /// <param name="timeout">Сколько ждать, по умолчанию 30 секунд.</param>
    /// <param name="token">Отмена.</param>
    /// <returns>Тело ответа.</returns>
    /// <exception cref="LinkException">Ошибка, обрыв или тайм-аут.</exception>
    public async Task<LinkPayload> CallAsync(string method, LinkPayload payload = default, TimeSpan? timeout = null,
        CancellationToken token = default)
    {
        var id = (ulong)Interlocked.Increment(ref _nextId);
        var reply = new TaskCompletionSource<LinkFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = reply;
        try
        {
            Enqueue(new LinkFrame
            {
                Kind = FrameKind.Request,
                Id = id,
                Method = method,
                ContentType = payload.ContentType ?? string.Empty,
                Payload = ByteString.CopyFrom(payload.Data.Span),
            });

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _cts.Token);
            linked.CancelAfter(timeout ?? DefaultTimeout);
            LinkFrame frame;
            try
            {
                frame = await reply.Task.WaitAsync(linked.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw IsClosed
                    ? new LinkException(LinkStatus.LinkError, "The connection is closed.")
                    : new LinkException(LinkStatus.LinkTimeout, $"No answer to {method}.");
            }

            if (frame.Status != LinkStatus.LinkOk) throw new LinkException(frame.Status, frame.Error);
            return new LinkPayload(frame.ContentType, frame.Payload.Memory);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    /// <summary>Отправляет событие.</summary>
    /// <param name="topic">Топик.</param>
    /// <param name="payload">Тело.</param>
    public void Publish(string topic, LinkPayload payload = default) => Enqueue(new LinkFrame
    {
        Kind = FrameKind.Event,
        Method = topic,
        ContentType = payload.ContentType ?? string.Empty,
        Payload = ByteString.CopyFrom(payload.Data.Span),
    });

    /// <summary>Ставит кусок потока в очередь, если в ней есть место.</summary>
    /// <param name="stream">Номер потока.</param>
    /// <param name="payload">Тело.</param>
    /// <param name="end">Последний ли кусок.</param>
    /// <param name="urgent">
    /// Не выбрасывать и пускать вперёд видео: для звука, который весит мало, а пропуски в нём слышны сразу.
    /// </param>
    /// <returns><see langword="false"/>, если сеть не успевает и кусок выброшен.</returns>
    public bool TrySendStream(uint stream, LinkPayload payload, bool end = false, bool urgent = false)
    {
        var frame = StreamFrame(stream, payload, end);
        // Конец потока выбрасывать нельзя: другая сторона так и будет ждать.
        if (end || urgent)
        {
            Enqueue(frame);
            return true;
        }
        return !IsClosed && _streams.Writer.TryWrite(frame);
    }

    /// <summary>Отправляет кусок потока, дожидаясь места в очереди.</summary>
    /// <param name="stream">Номер потока.</param>
    /// <param name="payload">Тело.</param>
    /// <param name="end">Последний ли кусок.</param>
    /// <param name="token">Отмена.</param>
    public async ValueTask SendStreamAsync(uint stream, LinkPayload payload, bool end = false, CancellationToken token = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _cts.Token);
        await _streams.Writer.WriteAsync(StreamFrame(stream, payload, end), linked.Token);
    }

    /// <summary>Закрывает соединение.</summary>
    public ValueTask DisposeAsync()
    {
        Close(null);
        return ValueTask.CompletedTask;
    }

    private static LinkFrame StreamFrame(uint stream, LinkPayload payload, bool end) => new()
    {
        Kind = FrameKind.Stream,
        Stream = stream,
        StreamEnd = end,
        ContentType = payload.ContentType ?? string.Empty,
        Payload = ByteString.CopyFrom(payload.Data.Span),
    };

    private void Enqueue(LinkFrame frame)
    {
        if (IsClosed || !_control.Writer.TryWrite(frame))
            throw new LinkException(LinkStatus.LinkError, "The connection is closed.");
    }

    private void Close(Exception? reason)
    {
        if (!_closed.TrySetResult(reason)) return;
        _cts.Cancel();
        _control.Writer.TryComplete();
        _streams.Writer.TryComplete();
        foreach (var pending in _pending.Values)
            pending.TrySetException(new LinkException(LinkStatus.LinkError, "The connection is closed."));
        try { _stream.Dispose(); } catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var frame = await LinkFrames.ReadAsync(_stream, _cts.Token);
                if (frame is null) break;
                Dispatch(frame);
            }
            Close(null);
        }
        catch (Exception ex)
        {
            Close(_cts.IsCancellationRequested ? null : ex);
        }
    }

    private void Dispatch(LinkFrame frame)
    {
        switch (frame.Kind)
        {
            case FrameKind.Response:
                if (_pending.TryGetValue(frame.Id, out var reply)) reply.TrySetResult(frame);
                break;
            case FrameKind.Request:
                _ = Task.Run(() => ServeAsync(frame));
                break;
            case FrameKind.Event:
                EventReceived?.Invoke(frame.Method, new LinkPayload(frame.ContentType, frame.Payload.Memory));
                break;
            case FrameKind.Stream:
                StreamReceived?.Invoke(frame.Stream, new LinkPayload(frame.ContentType, frame.Payload.Memory), frame.StreamEnd);
                break;
        }
    }

    private async Task ServeAsync(LinkFrame request)
    {
        var response = new LinkFrame { Kind = FrameKind.Response, Id = request.Id };
        try
        {
            if (!_handlers.TryGetValue(request.Method, out var handler))
                throw new LinkException(LinkStatus.LinkNotFound, $"No method {request.Method}.");

            var result = await handler(new LinkRequest(request.Method, new LinkPayload(request.ContentType, request.Payload.Memory)), _cts.Token);
            response.ContentType = result.ContentType ?? string.Empty;
            response.Payload = ByteString.CopyFrom(result.Data.Span);
        }
        catch (LinkException ex)
        {
            response.Status = ex.Status;
            response.Error = ex.Message;
        }
        catch (Exception ex) when (ex is JsonException or InvalidProtocolBufferException or ArgumentException)
        {
            response.Status = LinkStatus.LinkInvalid;
            response.Error = ex.Message;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            response.Status = LinkStatus.LinkError;
            response.Error = ex.Message;
        }

        try { Enqueue(response); }
        catch (LinkException) { }
    }

    private async Task WriteLoopAsync()
    {
        try
        {
            while (true)
            {
                while (_control.Reader.TryRead(out var frame) || _streams.Reader.TryRead(out frame))
                    await LinkFrames.WriteAsync(_stream, frame, _cts.Token);

                var control = _control.Reader.WaitToReadAsync(_cts.Token).AsTask();
                var streams = _streams.Reader.WaitToReadAsync(_cts.Token).AsTask();
                await Task.WhenAny(control, streams);
                if (control.IsCompleted && streams.IsCompleted && !control.Result && !streams.Result) break;
            }
        }
        catch (Exception ex)
        {
            Close(_cts.IsCancellationRequested ? null : ex);
        }
    }

    private async Task KeepAliveLoopAsync(TimeSpan interval)
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                await Task.Delay(interval, _cts.Token);
                await CallAsync(PingMethod, timeout: interval * 2, token: _cts.Token);
            }
        }
        catch (LinkException ex)
        {
            Close(ex);
        }
        catch (OperationCanceledException)
        {
        }
    }
}
