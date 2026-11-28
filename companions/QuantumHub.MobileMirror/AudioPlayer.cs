using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace QuantumHub.MobileMirror;

/// <summary>
/// Звук телефона на устройстве вывода по умолчанию. Сеть отдаёт куски неровно, поэтому есть небольшой запас, но не
/// больше <see cref="MaxLag"/>: иначе звук начнёт отставать от картинки, и тогда лишнее выбрасывается.
/// </summary>
internal sealed class AudioPlayer : IDisposable
{
    private static readonly TimeSpan MaxLag = TimeSpan.FromMilliseconds(250);

    private readonly Lock _gate = new();
    private WasapiOut? _output;
    private BufferedWaveProvider? _buffer;
    private string? _format;

    /// <summary>Выключен ли звук. Поток при этом идёт дальше, просто не играет.</summary>
    public bool Muted { get; set; }

    /// <summary>Начинает играть формат вида audio/pcm;rate=48000;channels=2;bits=16. Тот же формат повторно ничего не делает.</summary>
    public void Start(string? format)
    {
        lock (_gate)
        {
            if (_output is not null && format == _format) return;
            StopLocked();

            var (rate, channels) = Parse(format);
            _format = format;
            _buffer = new BufferedWaveProvider(new WaveFormat(rate, 16, channels))
            {
                BufferDuration = TimeSpan.FromSeconds(1),
                DiscardOnBufferOverflow = true,
            };
            try
            {
                _output = new WasapiOut(AudioClientShareMode.Shared, useEventSync: true, latency: 60);
                _output.Init(_buffer);
                _output.Play();
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
            {
                // Нет устройства вывода: окно работает и без звука.
                Program.Log(ex.ToString());
                _output?.Dispose();
                _output = null;
            }
        }
    }

    public void Feed(ReadOnlySpan<byte> pcm)
    {
        lock (_gate)
        {
            if (_buffer is null || _output is null || pcm.IsEmpty) return;
            if (Muted)
            {
                _buffer.ClearBuffer();
                return;
            }
            if (_buffer.BufferedDuration > MaxLag) _buffer.ClearBuffer();
            var bytes = pcm.ToArray();
            _buffer.AddSamples(bytes, 0, bytes.Length);
        }
    }

    public void Stop()
    {
        lock (_gate) StopLocked();
    }

    public void Dispose() => Stop();

    private void StopLocked()
    {
        _output?.Stop();
        _output?.Dispose();
        _output = null;
        _buffer = null;
        _format = null;
    }

    private static (int Rate, int Channels) Parse(string? format)
    {
        int rate = 48000, channels = 2;
        foreach (var part in (format ?? string.Empty).Split(';'))
        {
            var pair = part.Split('=', 2);
            if (pair.Length != 2) continue;
            if (pair[0].Trim() == "rate" && int.TryParse(pair[1], out var r)) rate = r;
            if (pair[0].Trim() == "channels" && int.TryParse(pair[1], out var c)) channels = c;
        }
        return (rate, channels);
    }
}
