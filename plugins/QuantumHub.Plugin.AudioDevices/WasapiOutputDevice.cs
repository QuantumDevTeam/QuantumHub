// #<UNRV>
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace QuantumHub.Plugin.AudioDevices;

/// <summary>Устройство вывода по умолчанию. Замечает, когда его отключают или выбирают в Windows другое.</summary>
internal sealed class WasapiOutputDevice : IOutputDevice, IMMNotificationClient
{
    private const int LatencyMs = 50;

    private readonly MMDeviceEnumerator _devices = new();
    private readonly WasapiOut? _output;
    private readonly string _id = string.Empty;
    private readonly Lock _gate = new();
    private Action<IOutputDevice>? _lostHandlers;
    private bool _lost;
    private volatile bool _disposed;

    /// <summary>Открывает устройство по умолчанию и начинает играть.</summary>
    /// <param name="source">Откуда брать звук.</param>
    public WasapiOutputDevice(ISampleProvider source)
    {
        try
        {
            // Подписка раньше выбора: иначе смена устройства между ними потерялась бы.
            _devices.RegisterEndpointNotificationCallback(this);
            var device = _devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
            _id = device.ID;
            _output = new WasapiOut(device, AudioClientShareMode.Shared, useEventSync: true, LatencyMs);
            _output.PlaybackStopped += OnStopped;
            _output.Init(source);
            _output.Play();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public event Action<IOutputDevice>? Lost
    {
        add
        {
            bool lost;
            lock (_gate)
            {
                _lostHandlers += value;
                lost = _lost;
            }

            // Устройство могли сменить, пока оно открывалось: тот, кто подписался позже, тоже должен узнать.
            if (lost) value?.Invoke(this);
        }
        remove
        {
            lock (_gate) _lostHandlers -= value;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _devices.UnregisterEndpointNotificationCallback(this);
        if (_output is not null)
        {
            _output.PlaybackStopped -= OnStopped;
            _output.Dispose();
        }

        _devices.Dispose();
    }

    private void OnStopped(object? sender, StoppedEventArgs e) => Report();

    private void Report()
    {
        if (_disposed) return;
        Action<IOutputDevice>? handlers;
        lock (_gate)
        {
            _lost = true;
            handlers = _lostHandlers;
        }

        handlers?.Invoke(this);
    }

    void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Render && role == Role.Console && defaultDeviceId != _id) Report();
    }

    void IMMNotificationClient.OnDeviceStateChanged(string deviceId, DeviceState newState)
    {
    }

    void IMMNotificationClient.OnDeviceAdded(string pwstrDeviceId)
    {
    }

    void IMMNotificationClient.OnDeviceRemoved(string deviceId)
    {
    }

    void IMMNotificationClient.OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
    {
    }
}
