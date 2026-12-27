using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace QuantumHub.Plugin.AudioDevices;

/// <summary>Громкость устройства вывода по умолчанию.</summary>
public sealed class MasterVolume : IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly Lock _bindGate = new();
    private readonly Lock _gate = new();
    private MMDevice? _device;
    private double _level;
    private bool _muted;
    private bool _available;

    /// <summary>Создаёт объект и сразу подписывается на устройство по умолчанию, если оно есть.</summary>
    public MasterVolume() => Rebind();

    // #<UNRV>
    /// <summary>Громкость или mute поменялись, кто бы это ни сделал. Вызывается с потока Windows, задерживать его нельзя.</summary>
    public event Action? Changed;

    /// <summary>Текущая громкость. Читается с любого потока.</summary>
    public VolumeState Current
    {
        get
        {
            lock (_gate) return new VolumeState(_level, _muted, _available);
        }
    }

    // #<UNRV>
    /// <summary>Меняет громкость устройства по умолчанию.</summary>
    /// <param name="level">От 0 до 1.</param>
    public void Set(double level)
    {
        // _gate здесь брать нельзя: Windows сообщает о новой громкости с другого потока, и он ждал бы нас.
        lock (_bindGate)
        {
            if (_device is { } device) device.AudioEndpointVolume.MasterVolumeLevelScalar = (float)Math.Clamp(level, 0, 1);
        }
    }

    // #<UNRV>
    /// <summary>Выключает или включает звук устройства по умолчанию.</summary>
    /// <param name="muted">Выключить ли.</param>
    public void Mute(bool muted)
    {
        lock (_bindGate)
        {
            if (_device is { } device) device.AudioEndpointVolume.Mute = muted;
        }
    }

    /// <summary>Перечитывает устройство по умолчанию и подписывается на его громкость.</summary>
    public void Rebind()
    {
        lock (_bindGate)
        {
            Bind();
        }
    }

    private void Bind()
    {
        MMDevice? next = null;
        var level = 0d;
        var muted = false;

        try
        {
            if (_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                next = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

            if (next is not null)
            {
                level = next.AudioEndpointVolume.MasterVolumeLevelScalar;
                muted = next.AudioEndpointVolume.Mute;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            next?.Dispose();
            next = null;
        }

        MMDevice? old;
        lock (_gate)
        {
            old = _device;
            _device = next;
            _level = level;
            _muted = muted;
            _available = next is not null;
        }

        if (old is not null)
        {
            // Устройство могли выдернуть из системы раньше, чем мы отписались.
            try { old.AudioEndpointVolume.OnVolumeNotification -= OnNotification; }
            catch (COMException) { }
            old.Dispose();
        }

        if (next is null) return;

        try
        {
            next.AudioEndpointVolume.OnVolumeNotification += OnNotification;
        }
        catch (COMException)
        {
            next.Dispose();
            lock (_gate)
            {
                if (_device == next) _device = null;
                _available = false;
            }
        }
    }

    private void OnNotification(AudioVolumeNotificationData data)
    {
        lock (_gate)
        {
            _level = data.MasterVolume;
            _muted = data.Muted;
        }

        Changed?.Invoke();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_bindGate)
        {
            MMDevice? device;
            lock (_gate)
            {
                device = _device;
                _device = null;
                _available = false;
            }

            if (device is not null)
            {
                // Устройство могло исчезнуть само, это не ошибка остановки.
                try { device.AudioEndpointVolume.OnVolumeNotification -= OnNotification; }
                catch (COMException) { }
                device.Dispose();
            }

            _enumerator.Dispose();
        }
    }
}
