using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Sound;

/// <summary>
/// Проигрыватель на NAudio. Все звуки сводятся в один поток: они не мешают друг другу и звучат
/// одновременно. Формат файла разбирает Media Foundation, поэтому подходят WAV, MP3, AAC/M4A, WMA
/// и FLAC — те, для которых в Windows есть декодер.
/// </summary>
internal sealed class NaudioAudioOutput : IAudioOutput
{
    private const int DeviceLatencyMs = 50;

    private static readonly WaveFormat MixerFormat = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

    private readonly Lock _gate = new();
    private readonly MixingSampleProvider _mixer = new(MixerFormat) { ReadFully = true };
    private readonly VolumeSampleProvider _master;
    private readonly Dictionary<ISampleProvider, NaudioPlayback> _active = [];
    private WasapiOut? _device;
    private bool _disposed;
    private long _nextId;

    public NaudioAudioOutput()
    {
        _master = new VolumeSampleProvider(_mixer);
        _mixer.MixerInputEnded += OnMixerInputEnded;
    }

    /// <inheritdoc/>
    public double MasterGain
    {
        get => _master.Volume;
        set => _master.Volume = (float)Math.Clamp(value, 0, 1);
    }

    /// <inheritdoc/>
    public async ValueTask<IPlayback> PlayAsync(ISoundSource source, PlaybackSettings settings, CancellationToken token)
    {
        ThrowIfDisposed();

        var stream = await source.OpenAsync(token);
        WaveStream? reader = null;
        var handedOver = false;
        try
        {
            if (settings.Loop && !stream.CanSeek)
                throw new HubCallException(StatusCode.InvalidArgument,
                    Loc.T($"Повторять можно только звук, который умеет перематываться: {source.Name}.",
                        $"Only a seekable sound can loop: {source.Name}."));

            reader = new StreamMediaFoundationReader(stream);
            var input = BuildInput(reader, settings);
            var playback = new NaudioPlayback(this, $"snd-{Interlocked.Increment(ref _nextId)}", input, reader, stream);

            lock (_gate)
            {
                ThrowIfDisposed();
                EnsureDevice();
                _active.Add(input, playback);
                try
                {
                    _mixer.AddMixerInput(input);
                }
                catch
                {
                    _active.Remove(input);
                    throw;
                }
            }

            handedOver = true;
            return playback;
        }
        catch (Exception ex)
        {
            if (!handedOver)
            {
                reader?.Dispose();
                await stream.DisposeAsync();
            }

            if (ex is HubCallException or OperationCanceledException) throw;
            throw new HubCallException(StatusCode.InvalidArgument,
                Loc.T($"Не удалось прочитать {source.Name}: {ex.Message}", $"Could not read {source.Name}: {ex.Message}"));
        }
    }

    /// <inheritdoc/>
    public async ValueTask BeepAsync(BeepSettings settings, CancellationToken token)
    {
        try
        {
            // Console.Beep занимает системный динамик и не прерывается, поэтому уводим его с потока хаба.
            await Task.Run(() => Console.Beep(settings.Frequency, settings.DurationMs), token);
        }
        catch (PlatformNotSupportedException)
        {
            throw new HubCallException(StatusCode.FailedPrecondition,
                Loc.T("Системный бип на этой системе недоступен.", "The system beep is not available on this system."));
        }
    }

    /// <inheritdoc/>
    public void StopAll()
    {
        var active = TakeActive();
        _mixer.RemoveAllMixerInputs();
        foreach (var playback in active) playback.Finish();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        List<NaudioPlayback> active;
        WasapiOut? device;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            active = [.. _active.Values];
            _active.Clear();
            device = _device;
            _device = null;
        }

        _mixer.MixerInputEnded -= OnMixerInputEnded;
        _mixer.RemoveAllMixerInputs();
        foreach (var playback in active) playback.Finish();

        device?.Stop();
        device?.Dispose();
    }

    /// <summary>Собирает цепочку до формата микшера: каналы, частота, громкость, повтор.</summary>
    private static ISampleProvider BuildInput(WaveStream reader, PlaybackSettings settings)
    {
        var samples = reader.ToSampleProvider();
        if (samples.WaveFormat.Channels == 1)
            samples = new MonoToStereoSampleProvider(samples);
        else if (samples.WaveFormat.Channels != MixerFormat.Channels)
            throw new HubCallException(StatusCode.InvalidArgument,
                Loc.T($"Поддерживаются моно и стерео, а здесь {samples.WaveFormat.Channels} каналов.",
                    $"Only mono and stereo are supported, this has {samples.WaveFormat.Channels} channels."));

        if (samples.WaveFormat.SampleRate != MixerFormat.SampleRate)
            samples = new WdlResamplingSampleProvider(samples, MixerFormat.SampleRate);

        samples = new VolumeSampleProvider(samples) { Volume = (float)Math.Clamp(settings.Gain, 0, 1) };
        return settings.Loop
            ? new LoopSampleProvider(samples, () => reader.Position = 0)
            : new FillSampleProvider(samples);
    }

    /// <summary>Открывает устройство при первом звуке: без звуковой карты плагин всё равно должен загрузиться.</summary>
    private void EnsureDevice()
    {
        if (_device is not null) return;

        var device = new WasapiOut(AudioClientShareMode.Shared, useEventSync: true, DeviceLatencyMs);
        try
        {
            device.Init(_master);
            device.Play();
        }
        catch (Exception ex)
        {
            device.Dispose();
            throw new HubCallException(StatusCode.FailedPrecondition,
                Loc.T($"Не удалось открыть звуковое устройство: {ex.Message}", $"Could not open the audio device: {ex.Message}"));
        }

        _device = device;
    }

    private void OnMixerInputEnded(object? sender, SampleProviderEventArgs e)
    {
        NaudioPlayback? playback;
        lock (_gate)
        {
            if (_disposed || !_active.Remove(e.SampleProvider, out playback)) return;
        }

        playback.Finish();
    }

    /// <summary>Убирает звук из микшера, когда его останавливают снаружи.</summary>
    private void Detach(NaudioPlayback playback)
    {
        lock (_gate) _active.Remove(playback.Input);
        _mixer.RemoveMixerInput(playback.Input);
    }

    private List<NaudioPlayback> TakeActive()
    {
        lock (_gate)
        {
            var active = new List<NaudioPlayback>(_active.Values);
            _active.Clear();
            return active;
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>Звук, который уже играет в микшере.</summary>
    private sealed class NaudioPlayback(
        NaudioAudioOutput owner,
        string id,
        ISampleProvider input,
        WaveStream reader,
        Stream stream) : IPlayback
    {
        private int _stopped;
        private int _resourcesDisposed;

        public string Id => id;

        public bool IsPlaying => Volatile.Read(ref _stopped) == 0;

        internal ISampleProvider Input => input;

        public void Stop()
        {
            if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
            owner.Detach(this);
            DisposeResources();
        }

        /// <summary>Звук доиграл или его убрал <see cref="StopAll"/>: из микшера он уже удалён.</summary>
        internal void Finish()
        {
            if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
            DisposeResources();
        }

        private void DisposeResources()
        {
            if (Interlocked.Exchange(ref _resourcesDisposed, 1) != 0) return;
            reader.Dispose();
            stream.Dispose();
        }
    }

    /// <summary>Читает до полного буфера, чтобы микшер не считал звук закончившимся раньше времени.</summary>
    private sealed class FillSampleProvider(ISampleProvider source) : ISampleProvider
    {
        public WaveFormat WaveFormat => source.WaveFormat;

        public int Read(float[] buffer, int offset, int count)
        {
            var total = 0;
            while (total < count)
            {
                var read = source.Read(buffer, offset + total, count - total);
                if (read <= 0) break;
                total += read;
            }

            return total;
        }
    }

    /// <summary>Тот же полный буфер, но в конце источник перематывается на начало.</summary>
    private sealed class LoopSampleProvider(ISampleProvider source, Action rewind) : ISampleProvider
    {
        public WaveFormat WaveFormat => source.WaveFormat;

        public int Read(float[] buffer, int offset, int count)
        {
            var total = 0;
            while (total < count)
            {
                var read = source.Read(buffer, offset + total, count - total);
                if (read <= 0)
                {
                    rewind();
                    read = source.Read(buffer, offset + total, count - total);
                    if (read <= 0) break;
                }

                total += read;
            }

            return total;
        }
    }
}
