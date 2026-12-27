using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.AudioDevices;

/// <summary>
/// Проигрыватель на NAudio. Все звуки сводятся в один поток: они не мешают друг другу и звучат
/// одновременно. Формат файла разбирает Media Foundation, поэтому подходят WAV, MP3, AAC/M4A, WMA
/// и FLAC — те, для которых в Windows есть декодер. У каждого владельца свои звуки и своя громкость.
/// </summary>
/// <remarks>
/// Звуковой поток читает микшер, держа его внутренний замок, поэтому брать в нём <see cref="_gate"/> нельзя:
/// <see cref="Play"/> берёт те же замки в обратном порядке. Всё, что следует за концом звука, делается вне его.
/// </remarks>
internal sealed class PlaybackMixer : IDisposable
{
    private static readonly WaveFormat MixerFormat = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

    private readonly Lock _gate = new();
    private readonly MixingSampleProvider _mixer = new(MixerFormat) { ReadFully = true };
    private readonly Dictionary<ISampleProvider, Playback> _active = [];
    /// <summary>Громкость владельцев. Кого здесь нет, у того она полная.</summary>
    private readonly Dictionary<string, double> _gains = new(StringComparer.Ordinal);
    private readonly LimiterSampleProvider _limited;
    private readonly Func<ISampleProvider, IOutputDevice> _openDevice;
    private IOutputDevice? _device;
    private bool _disposed;
    private long _nextId;

    /// <summary>Создаёт проигрыватель для устройства вывода по умолчанию.</summary>
    public PlaybackMixer() : this(source => new WasapiOutputDevice(source))
    {
    }

    // #<UNRV>
    /// <summary>Создаёт проигрыватель.</summary>
    /// <param name="openDevice">Открывает устройство, которое сразу играет переданный звук.</param>
    public PlaybackMixer(Func<ISampleProvider, IOutputDevice> openDevice)
    {
        _openDevice = openDevice;
        _limited = new LimiterSampleProvider(_mixer);
        _mixer.MixerInputEnded += OnMixerInputEnded;
    }

    // #<UNRV>
    /// <summary>Задаёт громкость всех звуков владельца, в том числе уже играющих.</summary>
    /// <param name="owner">Владелец.</param>
    /// <param name="gain">Громкость от 0 до 1.</param>
    public void SetGain(string owner, double gain)
    {
        lock (_gate)
        {
            if (gain >= 1) _gains.Remove(owner);
            else _gains[owner] = gain;
            foreach (var playback in _active.Values.Where(playback => playback.Owner == owner)) playback.SetOwnerGain(gain);
        }
    }

    // #<UNRV>
    /// <summary>Начинает воспроизведение и возвращает управление, не дожидаясь конца.</summary>
    /// <param name="source">Что играть.</param>
    /// <param name="settings">Владелец, громкость и повтор.</param>
    /// <exception cref="HubCallException">Звук не читается или нет устройства.</exception>
    public IPlayback Play(PlaybackSource source, PlaybackSettings settings)
    {
        ThrowIfDisposed();
        Stream? stream = null;
        WaveStream? reader = null;
        try
        {
            stream = source.Open();
            reader = new StreamMediaFoundationReader(stream);
            var volume = BuildInput(reader, settings.Loop);
            var input = new FillSampleProvider(volume);
            var playback = new Playback(this, $"snd-{Interlocked.Increment(ref _nextId)}", settings, volume, input, reader, stream);

            lock (_gate)
            {
                ThrowIfDisposed();
                EnsureDevice();
                playback.SetOwnerGain(_gains.GetValueOrDefault(settings.Owner, 1));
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

            return playback;
        }
        catch (Exception ex)
        {
            reader?.Dispose();
            stream?.Dispose();
            if (ex is HubCallException) throw;
            throw new HubCallException(StatusCode.InvalidArgument,
                Loc.T($"Не удалось прочитать {source.Name}: {ex.Message}", $"Could not read {source.Name}: {ex.Message}"));
        }
    }

    // #<UNRV>
    /// <summary>Останавливает звук. Чужой или уже закончившийся id ничего не делает.</summary>
    /// <param name="owner">Кто просит.</param>
    /// <param name="id">Id звука.</param>
    public void Stop(string owner, string id) =>
        GetActive().FirstOrDefault(playback => playback.Owner == owner && playback.Id == id)?.Stop();

    // #<UNRV>
    /// <summary>Останавливает все звуки владельца.</summary>
    /// <param name="owner">Чьи звуки.</param>
    public void StopAll(string owner) => Stop(GetActive().Where(playback => playback.Owner == owner));

    /// <inheritdoc/>
    public void Dispose()
    {
        List<Playback> active;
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
    private static VolumeSampleProvider BuildInput(WaveStream reader, bool loop)
    {
        var samples = reader.ToSampleProvider();
        if (loop) samples = new LoopSampleProvider(samples, () => reader.Position = 0);
        if (samples.WaveFormat.Channels == 1)
            samples = new MonoToStereoSampleProvider(samples);
        else if (samples.WaveFormat.Channels != MixerFormat.Channels)
            throw new HubCallException(StatusCode.InvalidArgument,
                Loc.T($"Поддерживаются моно и стерео, а здесь {samples.WaveFormat.Channels} каналов.",
                    $"Only mono and stereo are supported, this has {samples.WaveFormat.Channels} channels."));

        if (samples.WaveFormat.SampleRate != MixerFormat.SampleRate)
            samples = new WdlResamplingSampleProvider(samples, MixerFormat.SampleRate);

        return new VolumeSampleProvider(samples);
    }

    // #<UNRV>
    /// <summary>
    /// Открывает устройство при первом звуке: пока никто не играет, оно не занято.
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
        Stop(GetActive());
    }

    // #<UNRV>
    /// <summary>Вызывается звуковым потоком под замком микшера, поэтому сам ничего не делает.</summary>
    private void OnMixerInputEnded(object? sender, SampleProviderEventArgs e) =>
        ThreadPool.QueueUserWorkItem(_ => Complete(e.SampleProvider));

    /// <summary>Звук доиграл: забывает его и закрывает файл.</summary>
    private void Complete(ISampleProvider input)
    {
        Playback? playback;
        lock (_gate)
        {
            if (!_active.Remove(input, out playback)) return;
        }

        playback.Finish();
    }

    /// <summary>Убирает звук из микшера, когда его останавливают снаружи.</summary>
    private void Detach(Playback playback)
    {
        lock (_gate) _active.Remove(playback.Input);
        _mixer.RemoveMixerInput(playback.Input);
    }

    /// <summary>По одному, а не весь микс разом: звук, который добавили в этот миг, должен играть дальше.</summary>
    private static void Stop(IEnumerable<Playback> playbacks)
    {
        foreach (var playback in playbacks) playback.Stop();
    }

    private List<Playback> GetActive()
    {
        lock (_gate) return [.. _active.Values];
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>Звук, который уже играет в микшере.</summary>
    private sealed class Playback(
        PlaybackMixer owner,
        string id,
        PlaybackSettings settings,
        VolumeSampleProvider volume,
        ISampleProvider input,
        WaveStream reader,
        Stream stream) : IPlayback
    {
        private int _stopped;
        private int _resourcesDisposed;

        public string Id => id;

        public bool IsPlaying => Volatile.Read(ref _stopped) == 0;

        internal string Owner => settings.Owner;

        internal ISampleProvider Input => input;

        /// <summary>Применяет громкость владельца поверх громкости самого звука.</summary>
        internal void SetOwnerGain(double gain) => volume.Volume = (float)(settings.Gain * gain);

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
