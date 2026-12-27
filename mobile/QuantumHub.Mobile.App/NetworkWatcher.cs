// #<UNRV>
using System.Collections.Concurrent;
using Android.Content;
using Android.Net;

namespace QuantumHub.Mobile.App;

/// <summary>Следит за Wi-Fi и проводной сетью: только в них может быть ПК. Система сообщает о них сама, опрос не нужен.</summary>
internal sealed class NetworkWatcher : ConnectivityManager.NetworkCallback
{
    private readonly ConcurrentDictionary<long, bool> _networks = new();
    private readonly ConnectivityManager _manager;

    /// <summary>Начинает следить.</summary>
    /// <param name="context">Контекст службы.</param>
    public NetworkWatcher(Context context)
    {
        _manager = SystemServices.Get<ConnectivityManager>(context, Context.ConnectivityService);
        // Интернет не важен: дома его может и не быть, а ПК рядом.
        var request = new NetworkRequest.Builder()
            .AddTransportType(TransportType.Wifi)!
            .AddTransportType(TransportType.Ethernet)!
            .RemoveCapability(NetCapability.Internet)!
            .Build()!;
        _manager.RegisterNetworkCallback(request, this);
    }

    /// <summary>Телефон вошёл в сеть. Вызывается не на главном потоке.</summary>
    public event Action? Joined;

    /// <summary>Телефон вышел из последней сети. Вызывается не на главном потоке.</summary>
    public event Action? LostAll;

    /// <inheritdoc/>
    public override void OnAvailable(Network network)
    {
        _networks[network.NetworkHandle] = true;
        Joined?.Invoke();
    }

    /// <inheritdoc/>
    public override void OnLost(Network network)
    {
        _networks.TryRemove(network.NetworkHandle, out _);
        if (_networks.IsEmpty) LostAll?.Invoke();
    }

    /// <summary>Перестаёт следить.</summary>
    public void Stop() => _manager.UnregisterNetworkCallback(this);
}
