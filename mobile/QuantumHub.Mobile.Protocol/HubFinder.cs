// #<UNRV>
using System.Net.Sockets;
using QuantumHub.Mobile.Protocol.Proto;

namespace QuantumHub.Mobile.Protocol;

/// <summary>Подключается к своему ПК, даже если у него сменился адрес.</summary>
public static class HubFinder
{
    private const int Rounds = 2;
    private static readonly TimeSpan Round = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Пробует последний адрес, а если там никого или чужой компьютер, ищет хаб в сети по id. Доверие всё равно даёт
    /// отпечаток сертификата: ответ на поиск это только адрес.
    /// </summary>
    /// <param name="hub">Сопряжённый хаб.</param>
    /// <param name="deviceId">Id телефона.</param>
    /// <param name="device">Что за телефон.</param>
    /// <param name="configure">Здесь объявляются методы телефона. Может быть вызван дважды, для каждого соединения.</param>
    /// <param name="token">Отмена.</param>
    /// <param name="discoveryPort">Порт UDP хаба.</param>
    /// <returns>Соединение, приветствие и хаб с адресом, который сработал.</returns>
    /// <exception cref="LinkException">Со статусом <see cref="LinkStatus.LinkDenied"/>, если хаб забыл телефон.</exception>
    public static async Task<(LinkConnection Link, Welcome Welcome, PairedHub Hub)> OpenAsync(PairedHub hub, string deviceId, DeviceInfo device,
        Action<LinkConnection> configure, CancellationToken token, int discoveryPort = LinkDiscovery.DiscoveryPort)
    {
        try
        {
            var (link, welcome) = await PhoneLink.OpenAsync(hub, deviceId, device, configure, token);
            return (link, welcome, hub);
        }
        catch (Exception ex) when (!token.IsCancellationRequested && ex is not LinkException { Status: LinkStatus.LinkDenied })
        {
            var found = await FindAsync(hub.HubId, discoveryPort, token);
            if (found is null || (found.Host == hub.Host && found.Port == hub.Port)) throw;

            var moved = hub with { Host = found.Host, Port = found.Port };
            var (link, welcome) = await PhoneLink.OpenAsync(moved, deviceId, device, configure, token);
            return (link, welcome, moved);
        }
    }

    /// <summary>Ищет хаб по id. Запрос повторяется: сразу после входа в Wi-Fi первый часто теряется.</summary>
    private static async Task<DiscoveredHub?> FindAsync(string hubId, int port, CancellationToken token)
    {
        for (var i = 0; i < Rounds; i++)
        {
            try
            {
                var found = await LinkDiscovery.FindAsync(Round, token, port, hub => hub.HubId == hubId);
                if (found.FirstOrDefault(hub => hub.HubId == hubId) is { } same) return same;
            }
            catch (SocketException)
            {
                return null;
            }
        }

        return null;
    }
}
