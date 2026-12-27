using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.RegularExpressions;
using Google.Protobuf;
using QuantumHub.Mobile.Protocol;
using QuantumHub.Mobile.Protocol.Proto;

namespace QuantumHub.Plugin.Mobile;

/// <summary>Просьба сопрячь телефон. Её подтверждает пользователь, сверив код с экраном телефона.</summary>
/// <param name="DeviceId">Id телефона.</param>
/// <param name="Name">Имя.</param>
/// <param name="Model">Модель.</param>
/// <param name="Code">Код сверки.</param>
/// <param name="Address">Откуда подключился.</param>
public sealed record PairingRequest(string DeviceId, string Name, string Model, string Code, string Address);

/// <summary>Подключённый телефон.</summary>
/// <param name="Id">Id.</param>
/// <param name="Info">Что о себе сообщил.</param>
/// <param name="Address">Адрес.</param>
/// <param name="Link">Соединение.</param>
public sealed record DeviceSession(string Id, DeviceInfo Info, string Address, LinkConnection Link);

/// <summary>Настройки сервера.</summary>
public sealed record MobileServerOptions
{
    /// <summary>Порт TCP. 0 — любой свободный.</summary>
    public int Port { get; init; } = LinkDiscovery.DefaultPort;
    /// <summary>Порт UDP для поиска. <see langword="null"/> — не отвечать на поиск.</summary>
    public int? DiscoveryPort { get; init; } = LinkDiscovery.DiscoveryPort;
    /// <summary>На каком адресе слушать.</summary>
    public IPAddress Address { get; init; } = IPAddress.Any;
    /// <summary>Как хаб называется на телефоне.</summary>
    public string HubName { get; init; } = Environment.MachineName;
    /// <summary>Версия хаба.</summary>
    public string HubVersion { get; init; } = "1.0.0";
    /// <summary>Сколько ждать подтверждения на ПК.</summary>
    public TimeSpan ConfirmTimeout { get; init; } = PhoneLink.ConfirmTimeout;
}

/// <summary>
/// Сетевая половина плагина: TLS, сопряжение, приветствие, поиск. От хаба ничего не знает, поэтому проверяется
/// тестами без него.
/// </summary>
public sealed partial class MobileServer : IAsyncDisposable
{
    private const int MaxAnonymous = 16;
    private static readonly TimeSpan HelloTimeout = TimeSpan.FromSeconds(30);

    private readonly MobileServerOptions _options;
    private readonly HubIdentity _identity;
    private readonly DeviceStore _store;
    private readonly ConcurrentDictionary<string, DeviceSession> _sessions = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _pairing = new(1, 1);
    private TcpListener? _listener;
    private UdpClient? _discovery;
    private int _anonymous;

    // #<UNRV>
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(3);
    private readonly ConcurrentDictionary<Task, bool> _running = new();

    /// <summary>Создаёт сервер. Слушать он начнёт в <see cref="Start"/>.</summary>
    /// <param name="options">Настройки.</param>
    /// <param name="identity">Id и сертификат хаба.</param>
    /// <param name="store">Сопряжённые телефоны.</param>
    public MobileServer(MobileServerOptions options, HubIdentity identity, DeviceStore store)
    {
        _options = options;
        _identity = identity;
        _store = store;
    }

    /// <summary>Решает, сопрягать ли телефон. По умолчанию всем отказ.</summary>
    public Func<PairingRequest, CancellationToken, Task<bool>> ApprovePairing { get; set; } = (_, _) => Task.FromResult(false);

    /// <summary>
    /// Объявить на соединении методы для телефона. Вызывается до ответа на приветствие: телефон может спросить сразу.
    /// </summary>
    public Action<LinkConnection, string>? ConfigureSession { get; set; }

    /// <summary>Телефон подключился и представился.</summary>
    public event Action<DeviceSession>? DeviceOnline;
    /// <summary>Телефон отключился.</summary>
    public event Action<DeviceSession>? DeviceOffline;
    /// <summary>Телефон прислал событие.</summary>
    public event Action<DeviceSession, string, LinkPayload>? EventReceived;
    /// <summary>Телефон прислал кусок потока.</summary>
    public event Action<DeviceSession, uint, LinkPayload, bool>? StreamReceived;
    /// <summary>Сопряжён новый телефон.</summary>
    public event Action<StoredDevice>? DevicePaired;

    /// <summary>Порт, который слушает сервер.</summary>
    public int Port => ((IPEndPoint?)_listener?.LocalEndpoint)?.Port ?? 0;

    /// <summary>Порт UDP, на который отвечает сервер.</summary>
    public int DiscoveryPort => ((IPEndPoint?)_discovery?.Client.LocalEndPoint)?.Port ?? 0;

    /// <summary>Подключённые телефоны.</summary>
    public IReadOnlyCollection<DeviceSession> Sessions => _sessions.Values.ToList();

    /// <summary>Подключённый телефон.</summary>
    /// <param name="deviceId">Id.</param>
    public DeviceSession? Session(string deviceId) => _sessions.GetValueOrDefault(deviceId);

    /// <summary>Начинает слушать.</summary>
    /// <exception cref="SocketException">Порт занят.</exception>
    public void Start()
    {
        _listener = new TcpListener(_options.Address, _options.Port);
        _listener.Start();
        Run(AcceptLoopAsync);

        if (_options.DiscoveryPort is { } discoveryPort)
        {
            _discovery = new UdpClient(AddressFamily.InterNetwork);
            _discovery.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _discovery.Client.Bind(new IPEndPoint(_options.Address, discoveryPort));
            Run(DiscoveryLoopAsync);
        }
    }

    /// <summary>Отключает телефон и забывает его: подключиться снова он сможет только после нового сопряжения.</summary>
    /// <param name="deviceId">Id.</param>
    /// <returns>Был ли такой.</returns>
    public async Task<bool> ForgetAsync(string deviceId)
    {
        var removed = _store.Remove(deviceId);
        if (_sessions.TryGetValue(deviceId, out var session)) await session.Link.DisposeAsync();
        return removed;
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener?.Stop();
        _discovery?.Dispose();
        foreach (var session in _sessions.Values) await session.Link.DisposeAsync();

        // #<UNRV>
        // Ждём конца всех соединений: прощальное событие, ушедшее уже после остановки, не дало бы хабу выгрузить плагин.
        // Застрявшее или упавшее соединение остановку не отменяет.
        await Task.WhenAll(_running.Keys).WaitAsync(StopTimeout).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    // #<UNRV>
    /// <summary>Запускает фоновую работу, конца которой дождётся остановка.</summary>
    private void Run(Func<Task> work)
    {
        var task = Task.Run(work);
        _running[task] = true;
        _ = task.ContinueWith(done => _running.TryRemove(done, out _), TaskContinuationOptions.ExecuteSynchronously);
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener!.AcceptTcpClientAsync(_cts.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                if (_cts.IsCancellationRequested) return;
                continue;
            }
            Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        // Пока телефон не представился, он никто: таких держим немного и недолго.
        if (Interlocked.Increment(ref _anonymous) > MaxAnonymous)
        {
            Interlocked.Decrement(ref _anonymous);
            client.Dispose();
            return;
        }

        var address = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";
        var anonymous = true;
        LinkConnection? link = null;
        try
        {
            client.NoDelay = true;
            var ssl = new SslStream(client.GetStream(), false);
            using (var handshake = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token))
            {
                handshake.CancelAfter(TimeSpan.FromSeconds(10));
                await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = _identity.Certificate,
                    ClientCertificateRequired = false,
                }, handshake.Token);
            }

            link = new LinkConnection(ssl) { KeepAlive = null };
            var welcomed = new TaskCompletionSource<DeviceSession>(TaskCreationOptions.RunContinuationsAsynchronously);
            var pairing = new PairingState();

            link.Handle(LinkMethods.PairBegin, (request, token) => PairBeginAsync(request, pairing));
            link.Handle(LinkMethods.PairFinish, (request, token) => PairFinishAsync(request, pairing, address, token));
            link.Handle(LinkMethods.Hello, (request, _) =>
            {
                var hello = request.Payload.AsProto<Hello>();
                var stored = _store.Find(hello.DeviceId);
                if (stored is null || !LinkSecurity.CheckToken(hello.Token.Span, stored.TokenHash))
                    throw new LinkException(LinkStatus.LinkDenied, "This phone is not paired with the hub.");
                if (welcomed.Task.IsCompleted) throw new LinkException(LinkStatus.LinkInvalid, "Already welcomed.");
                ConfigureSession?.Invoke(link!, hello.DeviceId);

                welcomed.TrySetResult(new DeviceSession(hello.DeviceId, hello.Device ?? new DeviceInfo(), address, link));
                _store.Save(stored with { Name = hello.Device?.Name ?? stored.Name, Model = hello.Device?.Model ?? stored.Model, LastSeen = DateTimeOffset.UtcNow });
                return ValueTask.FromResult(LinkPayload.Proto(new Welcome
                {
                    HubId = _identity.Id,
                    HubName = _options.HubName,
                    HubVersion = _options.HubVersion,
                }));
            });
            link.Start();

            using var helloTimeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            helloTimeout.CancelAfter(HelloTimeout + _options.ConfirmTimeout);
            var done = await Task.WhenAny(welcomed.Task, link.Closed, Task.Delay(Timeout.Infinite, helloTimeout.Token));
            if (done != welcomed.Task) return;

            var session = welcomed.Task.Result;
            Interlocked.Decrement(ref _anonymous);
            anonymous = false;
            await RunSessionAsync(session);
        }
        catch (Exception ex) when (ex is AuthenticationException or IOException or OperationCanceledException or SocketException)
        {
        }
        finally
        {
            if (anonymous) Interlocked.Decrement(ref _anonymous);
            if (link is not null) await link.DisposeAsync();
            client.Dispose();
        }
    }

    private async Task RunSessionAsync(DeviceSession session)
    {
        var link = session.Link;
        // После приветствия сопряжение не нужно, а потоки и события начинают что-то значить.
        link.Unhandle(LinkMethods.PairBegin);
        link.Unhandle(LinkMethods.PairFinish);
        link.EventReceived += (topic, payload) => EventReceived?.Invoke(session, topic, payload);
        link.StreamReceived += (stream, payload, end) => StreamReceived?.Invoke(session, stream, payload, end);

        // Тот же телефон с новым соединением: старое уже мертво, просто об этом ещё никто не знает.
        if (_sessions.TryRemove(session.Id, out var previous))
        {
            await previous.Link.DisposeAsync();
        }
        _sessions[session.Id] = session;
        DeviceOnline?.Invoke(session);

        // Проверку связи ведёт хаб: телефон в кармане может уснуть, не закрыв соединение.
        var keepAlive = Task.Run(async () =>
        {
            try
            {
                while (!link.IsClosed)
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), link.Lifetime);
                    await link.CallAsync(LinkConnection.PingMethod, timeout: TimeSpan.FromSeconds(30), token: link.Lifetime);
                }
            }
            catch (Exception ex) when (ex is LinkException or OperationCanceledException)
            {
                await link.DisposeAsync();
            }
        });

        await link.Closed;
        await keepAlive;
        if (_sessions.TryGetValue(session.Id, out var current) && current == session)
        {
            _sessions.TryRemove(session.Id, out _);
            DeviceOffline?.Invoke(session);
        }
    }

    private sealed class PairingState
    {
        public PairBegin? Begin;
        public byte[]? HubNonce;
        public bool Used;
    }

    [GeneratedRegex("^[A-Za-z0-9-]{8,64}$")]
    private static partial Regex DeviceIdPattern();

    private ValueTask<LinkPayload> PairBeginAsync(LinkRequest request, PairingState state)
    {
        var begin = request.Payload.AsProto<PairBegin>();
        if (state.Begin is not null) throw new LinkException(LinkStatus.LinkInvalid, "Pairing already started.");
        if (!DeviceIdPattern().IsMatch(begin.DeviceId)) throw new LinkException(LinkStatus.LinkInvalid, "Bad device id.");
        if (begin.Commitment.Length != 32) throw new LinkException(LinkStatus.LinkInvalid, "Bad commitment.");

        state.Begin = begin;
        state.HubNonce = LinkSecurity.NewSecret();
        return ValueTask.FromResult(LinkPayload.Proto(new PairChallenge
        {
            HubNonce = ByteString.CopyFrom(state.HubNonce),
            HubId = _identity.Id,
            HubName = _options.HubName,
        }));
    }

    private async ValueTask<LinkPayload> PairFinishAsync(LinkRequest request, PairingState state, string address, CancellationToken token)
    {
        var finish = request.Payload.AsProto<PairFinish>();
        if (state.Begin is not { } begin || state.HubNonce is null || state.Used)
            throw new LinkException(LinkStatus.LinkInvalid, "Pairing was not started.");
        state.Used = true;
        if (!LinkSecurity.Verify(begin.Commitment.Span, finish.PhoneNonce.Span))
            throw new LinkException(LinkStatus.LinkDenied, "The phone changed its number.");

        // Один запрос за раз: иначе любой в сети завалит пользователя окошками.
        if (!await _pairing.WaitAsync(0, token)) throw new LinkException(LinkStatus.LinkBusy, "Another phone is pairing.");
        try
        {
            var code = LinkSecurity.Sas(_identity.Fingerprint, begin.DeviceId, state.HubNonce, finish.PhoneNonce.Span);
            var pairing = new PairingRequest(begin.DeviceId, Name(begin.Device), begin.Device?.Model ?? string.Empty, code, address);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(_options.ConfirmTimeout);
            bool approved;
            try
            {
                approved = await ApprovePairing(pairing, timeout.Token);
            }
            catch (OperationCanceledException)
            {
                approved = false;
            }
            if (!approved) throw new LinkException(LinkStatus.LinkDenied, "Pairing was declined on the PC.");

            var secret = LinkSecurity.NewSecret();
            var stored = new StoredDevice(begin.DeviceId, pairing.Name, pairing.Model, LinkSecurity.HashToken(secret), DateTimeOffset.UtcNow, null);
            _store.Save(stored);
            DevicePaired?.Invoke(stored);
            return LinkPayload.Proto(new PairResult
            {
                Token = ByteString.CopyFrom(secret),
                HubId = _identity.Id,
                HubName = _options.HubName,
            });
        }
        finally
        {
            _pairing.Release();
        }
    }

    private static string Name(DeviceInfo? device) =>
        string.IsNullOrWhiteSpace(device?.Name) ? device?.Model is { Length: > 0 } model ? model : "Phone" : device.Name.Trim()[..Math.Min(64, device.Name.Trim().Length)];

    private async Task DiscoveryLoopAsync()
    {
        var reply = LinkDiscovery.Reply(_identity.Id, _options.HubName, Port, _identity.Fingerprint);
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                var packet = await _discovery!.ReceiveAsync(_cts.Token);
                if (LinkDiscovery.IsProbe(packet.Buffer)) await _discovery.SendAsync(reply, packet.RemoteEndPoint, _cts.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                // На Windows ICMP «порт недоступен» от прошлой отправки приходит сюда же. Слушаем дальше.
            }
        }
    }
}
