using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using Google.Protobuf;
using QuantumHub.Mobile.Protocol.Proto;

namespace QuantumHub.Mobile.Protocol;

/// <summary>Методы, которые хаб отвечает до сопряжения.</summary>
public static class LinkMethods
{
    /// <summary><see cref="Proto.Hello"/> → <see cref="Welcome"/>.</summary>
    public const string Hello = "link.hello";
    /// <summary><see cref="PairBegin"/> → <see cref="PairChallenge"/>.</summary>
    public const string PairBegin = "link.pair.begin";
    /// <summary><see cref="PairFinish"/> → <see cref="PairResult"/>, когда пользователь подтвердит код на ПК.</summary>
    public const string PairFinish = "link.pair.finish";
}

/// <summary>Хаб, с которым телефон сопряжён. Это всё, что телефону нужно хранить.</summary>
/// <param name="HubId">Id хаба.</param>
/// <param name="HubName">Имя.</param>
/// <param name="Host">Последний адрес.</param>
/// <param name="Port">Порт.</param>
/// <param name="Fingerprint">Отпечаток сертификата: другой значит не тот хаб.</param>
/// <param name="Token">Секрет телефона.</param>
public sealed record PairedHub(string HubId, string HubName, string Host, int Port, byte[] Fingerprint, byte[] Token);

/// <summary>Сертификат хаба не тот, что был при сопряжении.</summary>
/// <param name="message">Описание.</param>
public sealed class HubIdentityException(string message) : AuthenticationException(message);

/// <summary>Сторона телефона: подключение, сопряжение и приветствие.</summary>
public static class PhoneLink
{
    /// <summary>Сколько ждать, пока пользователь подтвердит код на ПК.</summary>
    public static readonly TimeSpan ConfirmTimeout = TimeSpan.FromMinutes(2);

    /// <summary>Сколько ждать ПК в своей сети.</summary>
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(8);
    /// <summary>Сколько ждать ответа на приветствие.</summary>
    private static readonly TimeSpan HelloTimeout = TimeSpan.FromSeconds(10);

    // #<UNRV>
    /// <summary>Открывает TLS к хабу.</summary>
    /// <param name="host">Адрес.</param>
    /// <param name="port">Порт.</param>
    /// <param name="pinned">Ожидаемый отпечаток или <see langword="null"/> для сопряжения.</param>
    /// <param name="token">Отмена.</param>
    /// <param name="timeout">Сколько ждать соединения вместе с TLS.</param>
    /// <returns>Поток и отпечаток сертификата, который показал хаб.</returns>
    /// <exception cref="TimeoutException">Никто не ответил вовремя.</exception>
    /// <exception cref="HubIdentityException">Отпечаток не совпал с <paramref name="pinned"/>.</exception>
    public static async Task<(SslStream Stream, byte[] Fingerprint)> ConnectTlsAsync(string host, int port, byte[]? pinned,
        CancellationToken token, TimeSpan? timeout = null)
    {
        var tcp = new TcpClient { NoDelay = true };
        // Срок общий и для TLS: если сеть пропала сразу после соединения, рукопожатие само не закончится никогда.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(timeout ?? ConnectTimeout);
        try
        {
            await tcp.ConnectAsync(host, port, limit.Token);

            byte[]? seen = null;
            var ssl = new SslStream(tcp.GetStream(), false, (_, certificate, _, _) =>
            {
                if (certificate is null) return false;
                seen = LinkSecurity.Fingerprint(certificate);
                // Цепочки у самоподписанного сертификата нет. Доверие даёт отпечаток, сверенный при сопряжении.
                return pinned is null || CryptographicOperations.FixedTimeEquals(seen, pinned);
            });

            try
            {
                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "quantumhub" }, limit.Token);
            }
            catch (AuthenticationException) when (pinned is not null && seen is not null)
            {
                await ssl.DisposeAsync();
                throw new HubIdentityException("The hub certificate changed since pairing.");
            }
            return (ssl, seen!);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            tcp.Dispose();
            throw new TimeoutException($"No answer from {host}:{port}.");
        }
        catch
        {
            tcp.Dispose();
            throw;
        }
    }

    /// <summary>Сопрягает телефон с хабом.</summary>
    /// <param name="host">Адрес.</param>
    /// <param name="port">Порт.</param>
    /// <param name="deviceId">Id телефона.</param>
    /// <param name="device">Что за телефон.</param>
    /// <param name="showCode">Показать пользователю код сверки. Тот же код хаб покажет на ПК.</param>
    /// <param name="token">Отмена.</param>
    /// <returns>Что сохранить.</returns>
    /// <exception cref="LinkException">Хаб отказал или пользователь не подтвердил.</exception>
    public static async Task<PairedHub> PairAsync(string host, int port, string deviceId, DeviceInfo device,
        Action<string> showCode, CancellationToken token)
    {
        var (stream, fingerprint) = await ConnectTlsAsync(host, port, null, token);
        await using var link = new LinkConnection(stream) { KeepAlive = null };
        link.Start();

        var nonce = LinkSecurity.NewSecret();
        var challenge = (await link.CallAsync(LinkMethods.PairBegin, LinkPayload.Proto(new PairBegin
        {
            Protocol = LinkSecurity.Protocol,
            DeviceId = deviceId,
            Device = device,
            Commitment = ByteString.CopyFrom(LinkSecurity.Commit(nonce)),
        }), token: token)).AsProto<PairChallenge>();

        showCode(LinkSecurity.Sas(fingerprint, deviceId, challenge.HubNonce.Span, nonce));

        var result = (await link.CallAsync(LinkMethods.PairFinish, LinkPayload.Proto(new PairFinish
        {
            PhoneNonce = ByteString.CopyFrom(nonce),
        }), ConfirmTimeout + TimeSpan.FromSeconds(10), token)).AsProto<PairResult>();

        return new PairedHub(result.HubId, result.HubName, host, port, fingerprint, result.Token.ToByteArray());
    }

    /// <summary>Подключается к сопряжённому хабу.</summary>
    /// <param name="hub">Хаб.</param>
    /// <param name="deviceId">Id телефона.</param>
    /// <param name="device">Что за телефон.</param>
    /// <param name="configure">Здесь объявляются методы телефона: хаб может позвать их сразу после приветствия.</param>
    /// <param name="token">Отмена.</param>
    /// <returns>Открытое соединение и приветствие хаба.</returns>
    /// <exception cref="LinkException">Со статусом <see cref="LinkStatus.LinkDenied"/>, если хаб забыл телефон.</exception>
    public static async Task<(LinkConnection Link, Welcome Welcome)> OpenAsync(PairedHub hub, string deviceId, DeviceInfo device,
        Action<LinkConnection> configure, CancellationToken token)
    {
        var (stream, _) = await ConnectTlsAsync(hub.Host, hub.Port, hub.Fingerprint, token);
        var link = new LinkConnection(stream);
        try
        {
            configure(link);
            link.Start();
            var welcome = (await link.CallAsync(LinkMethods.Hello, LinkPayload.Proto(new Hello
            {
                Protocol = LinkSecurity.Protocol,
                DeviceId = deviceId,
                Token = ByteString.CopyFrom(hub.Token),
                Device = device,
            }), HelloTimeout, token)).AsProto<Welcome>();
            return (link, welcome);
        }
        catch
        {
            await link.DisposeAsync();
            throw;
        }
    }
}
