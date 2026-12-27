// #<UNRV>
namespace QuantumHub.Plugin.AudioDevices;

/// <summary>Открытое звуковое устройство, которое уже играет. Закрывается вместе с объектом.</summary>
internal interface IOutputDevice : IDisposable
{
    /// <summary>
    /// Устройство больше не подходит: его отключили или в Windows выбрали другое. Может прийти из любого потока
    /// и больше одного раза.
    /// </summary>
    event Action<IOutputDevice>? Lost;
}
