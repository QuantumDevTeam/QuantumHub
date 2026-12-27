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
/// <remarks>
/// Звуковой поток читает микшер, держа его внутренний замок, поэтому брать в нём <see cref="_gate"/> нельзя:
/// <see cref="PlayAsync"/> берёт те же замки в обратном порядке. Всё, что следует за концом звука, делается вне его.
/// </remarks>
internal sealed class NaudioAudioOutput : IAudioOutput
{
    private static readonly WaveFormat MixerFormat = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

    private readonly Lock _gate = new();
    private readonly MixingSampleProvider _mixer = new(MixerFormat) { ReadFully = true };
    private readonly VolumeSampleProvider _master;
    private readonly Dictionary<ISampleProvider, NaudioPlayback> _active = [];
    private readonly LimiterSampleProvider _limited;
    private readonly Func<ISampleProvider, IOutputDevice> _openDevice;
    private IOutputDevice? _device;
    private bool _disposed;
    private long _nextId;

    /// <summary>Создаёт проигрыватель для устройства вывода по умолчанию.</summary>
    public NaudioAudioOutput() : this(source => new WasapiOutputDevice(source))
    {
    }

    // #<UNRV>
    /// <summary>Создаёт проигрыватель.</summary>
    /// <param name="openDevice">Открывает устройство, которое сразу играет переданный звук.</param>
    public NaudioAudioOutput(Func<ISampleProvider, IOutputDevice> openDevice)
    {
        _openDevice = openDevice;
        _master = new VolumeSampleProvider(_mixer);
        // Ограничитель последний: общая громкость тоже влияет на то, есть ли что ограничивать.
        _limited = new LimiterSampleProvider(_master);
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
        // По одному, а не весь микс разом: звук, который добавили в этот миг, должен играть дальше.
        foreach (var playback in GetActive()) playback.Stop();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        List<NaudioPlayback> active;
        IOutputDevice? device;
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

        device?.Dispose();
    }

    // #<UNRV>
    /// <summary>Собирает цепочку до формата микшера: повтор, каналы, частота, громкость.</summary>
    private static ISampleProvider BuildInput(WaveStream reader, PlaybackSettings settings)
    {
        var samples = reader.ToSampleProvider();
        if (settings.Loop) samples = new LoopSampleProvider(samples, () => reader.Position = 0);
        if (samples.WaveFormat.Channels == 1)
            samples = new MonoToStereoSampleProvider(samples);
        else if (samples.WaveFormat.Channels != MixerFormat.Channels)
            throw new HubCallException(StatusCode.InvalidArgument,
                Loc.T($"Поддерживаются моно и стерео, а здесь {samples.WaveFormat.Channels} каналов.",
                    $"Only mono and stereo are supported, this has {samples.WaveFormat.Channels} channels."));

        if (samples.WaveFormat.SampleRate != MixerFormat.SampleRate)
            samples = new WdlResamplingSampleProvider(samples, MixerFormat.SampleRate);

        return new FillSampleProvider(new VolumeSampleProvider(samples) { Volume = (float)Math.Clamp(settings.Gain, 0, 1) });
    }

    // #<UNRV>
    /// <summary>
    /// Открывает устройство при первом звуке: без звуковой карты плагин всё равно должен загрузиться.
    /// Вызывается под <see cref="_gate"/>.
    /// </summary>
    private void EnsureDevice()
    {
        if (_device is not null) return;
        try
        {
            _device = _openDevice(_limited);
        }
        catch (Exception ex)
        {
            throw new HubCallException(StatusCode.FailedPrecondition,
                Loc.T($"Не удалось открыть звуковое устройство: {ex.Message}", $"Could not open the audio device: {ex.Message}"));
        }

        _device.Lost += OnDeviceLost;
    }

    /// <summary>Сообщить могли и из звукового потока, а закрывать устройство из него нельзя.</summary>
    private void OnDeviceLost(IOutputDevice device) => ThreadPool.QueueUserWorkItem(_ => ReplaceDevice(device));

    // #<UNRV>
    /// <summary>Переходит на новое устройство. Если ничего не играет, оно откроется со следующим звуком.</summary>
    private void ReplaceDevice(IOutputDevice lost)
    {
        lock (_gate)
        {
            if (_disposed || !ReferenceEquals(_device, lost)) return;
            _device = null;
            lost.Lost -= OnDeviceLost;
            lost.Dispose();
            if (_active.Count == 0) return;

            try
            {
                EnsureDevice();
                return;
            }
            catch (HubCallException)
            {
                // Играть не на чем. Следующий звук попробует открыть устройство снова и сам сообщит об ошибке.
            }
        }

        // Иначе эти звуки ждали бы нового устройства и зазвучали бы совсем не вовремя.
        StopAll();
    }

    // #<UNRV>
    /// <summary>Вызывается звуковым потоком под замком микшера, поэтому сам ничего не делает.</summary>
    private void OnMixerInputEnded(object? sender, SampleProviderEventArgs e) =>
        ThreadPool.QueueUserWorkItem(_ => Complete(e.SampleProvider));

    /// <summary>Звук доиграл: забывает его и закрывает файл.</summary>
    private void Complete(ISampleProvider input)
    {
        NaudioPlayback? playback;
        lock (_gate)
        {
            if (!_active.Remove(input, out playback)) return;
        }

        playback.Finish();
    }

    /// <summary>Убирает звук из микшера, когда его останавливают снаружи.</summary>
    private void Detach(NaudioPlayback playback)
    {
        lock (_gate) _active.Remove(playback.Input);
        _mixer.RemoveMixerInput(playback.Input);
    }

    private List<NaudioPlayback> GetActive()
    {
        lock (_gate) return [.. _active.Values];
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

        /// <summary>Звук доиграл или закрывается проигрыватель: из микшера он уже удалён.</summary>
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

    // #<UNRV>
    /// <summary>
    /// Читает до полного буфера, чтобы микшер не считал звук закончившимся раньше времени. Файл, который перестал
    /// читаться, на этом заканчивается: иначе ошибка остановила бы устройство вместе со всеми звуками.
    /// </summary>
    private sealed class FillSampleProvider(ISampleProvider source) : ISampleProvider
    {
        public WaveFormat WaveFormat => source.WaveFormat;

        public int Read(float[] buffer, int offset, int count)
        {
            var total = 0;
            while (total < count)
            {
                int read;
                try
                {
                    read = source.Read(buffer, offset + total, count - total);
                }
                catch (Exception)
                {
                    break;
                }

                if (read <= 0) break;
                total += read;
            }

            return total;
        }
    }
}
