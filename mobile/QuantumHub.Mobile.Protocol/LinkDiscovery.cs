using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Google.Protobuf;
using QuantumHub.Mobile.Protocol.Proto;

namespace QuantumHub.Mobile.Protocol;

/// <summary>Найденный в сети хаб. Ничему здесь нельзя верить до сверки кода: это только адрес.</summary>
/// <param name="HubId">Id хаба.</param>
/// <param name="Name">Имя компьютера или то, что задал пользователь.</param>
/// <param name="Host">Откуда пришёл ответ.</param>
/// <param name="Port">Порт TCP.</param>
/// <param name="Fingerprint">Отпечаток сертификата, как его назвал хаб.</param>
public sealed record DiscoveredHub(string HubId, string Name, string Host, int Port, byte[] Fingerprint);

/// <summary>Поиск хаба широковещательным UDP.</summary>
public static class LinkDiscovery
{
    /// <summary>Порт TCP по умолчанию.</summary>
    public const int DefaultPort = 47820;

    /// <summary>Порт UDP, который слушает хаб.</summary>
    public const int DiscoveryPort = 47821;

    /// <summary>«QHMB»: чтобы чужие пакеты на этом порту не принимались за запрос.</summary>
    public const uint Magic = 0x424D4851;

    /// <summary>Пакет запроса.</summary>
    public static byte[] Probe() => new DiscoveryProbe { Magic = Magic, Protocol = LinkSecurity.Protocol }.ToByteArray();

    /// <summary>Разбирает запрос.</summary>
    /// <param name="packet">Пакет.</param>
    /// <returns>Это наш запрос.</returns>
    public static bool IsProbe(ReadOnlySpan<byte> packet)
    {
        try
        {
            return DiscoveryProbe.Parser.ParseFrom(packet).Magic == Magic;
        }
        catch (InvalidProtocolBufferException)
        {
            return false;
        }
    }

    /// <summary>Пакет ответа.</summary>
    /// <param name="hubId">Id хаба.</param>
    /// <param name="name">Имя.</param>
    /// <param name="port">Порт TCP.</param>
    /// <param name="fingerprint">Отпечаток сертификата.</param>
    public static byte[] Reply(string hubId, string name, int port, byte[] fingerprint) => new DiscoveryReply
    {
        Magic = Magic,
        HubId = hubId,
        HubName = name,
        Port = (uint)port,
        Fingerprint = ByteString.CopyFrom(fingerprint),
    }.ToByteArray();

    /// <summary>Ищет хабы: шлёт запрос на все широковещательные адреса и собирает ответы.</summary>
    /// <param name="duration">Сколько ждать ответов.</param>
    /// <param name="token">Отмена.</param>
    /// <param name="port">Порт UDP хаба.</param>
    /// <param name="enough">Нашёлся тот, кого искали: остальных можно не ждать.</param>
    public static async Task<IReadOnlyList<DiscoveredHub>> FindAsync(TimeSpan duration, CancellationToken token, int port = DiscoveryPort,
        Func<DiscoveredHub, bool>? enough = null)
    {
        using var socket = new UdpClient(AddressFamily.InterNetwork);
        socket.EnableBroadcast = true;
        socket.Client.Bind(new IPEndPoint(IPAddress.Any, 0));

        var probe = Probe();
        foreach (var target in Targets())
        {
            try
            {
                await socket.SendAsync(probe, new IPEndPoint(target, port), token);
            }
            catch (SocketException)
            {
                // Интерфейс без широковещания или без сети: остальные всё равно попробуем.
            }
        }

        var found = new Dictionary<string, DiscoveredHub>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(duration);
        try
        {
            while (true)
            {
                UdpReceiveResult result;
                try
                {
                    result = await socket.ReceiveAsync(timeout.Token);
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionReset)
                {
                    // Windows: ICMP «порт недоступен» в ответ на одну из рассылок. Остальные ответы ещё придут.
                    continue;
                }
                DiscoveryReply reply;
                try
                {
                    reply = DiscoveryReply.Parser.ParseFrom(result.Buffer);
                }
                catch (InvalidProtocolBufferException)
                {
                    continue;
                }
                if (reply.Magic != Magic || reply.Port is 0 or > 65535) continue;
                var hub = new DiscoveredHub(reply.HubId, reply.HubName, result.RemoteEndPoint.Address.ToString(),
                    (int)reply.Port, reply.Fingerprint.ToByteArray());
                found[reply.HubId] = hub;
                if (enough?.Invoke(hub) == true) break;
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
        }
        return found.Values.ToList();
    }

    /// <summary>Общий широковещательный адрес и адреса подсетей: на некоторых роутерах работает только второй.</summary>
    private static IEnumerable<IPAddress> Targets()
    {
        var targets = new HashSet<IPAddress> { IPAddress.Broadcast, IPAddress.Loopback };
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || unicast.IPv4Mask is null) continue;
                    var address = unicast.Address.GetAddressBytes();
                    var mask = unicast.IPv4Mask.GetAddressBytes();
                    if (mask.All(b => b == 0)) continue;
                    var broadcast = new byte[4];
                    for (var i = 0; i < 4; i++) broadcast[i] = (byte)(address[i] | ~mask[i]);
                    targets.Add(new IPAddress(broadcast));
                }
            }
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException or UnauthorizedAccessException)
        {
            // На новых Android список интерфейсов бывает недоступен: остаётся общий адрес.
        }
        return targets;
    }
}
