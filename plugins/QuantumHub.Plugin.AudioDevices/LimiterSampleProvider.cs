// #<UNRV>
using NAudio.Wave;

namespace QuantumHub.Plugin.AudioDevices;

/// <summary>
/// Не даёт сумме звуков выйти за предел, на котором звуковая карта начинает хрипеть. Смотрит чуть вперёд и заранее
/// убавляет громкость, а потом плавно возвращает. Пока сумма в пределах, звук проходит без изменений.
/// </summary>
/// <param name="source">Что ограничивать.</param>
internal sealed class LimiterSampleProvider(ISampleProvider source) : ISampleProvider
{
    /// <summary>Наибольший уровень на выходе.</summary>
    public const float Ceiling = 0.98f;

    private const double LookAheadSeconds = 0.002;
    private const double ReleaseSeconds = 0.1;

    private readonly int _channels = source.WaveFormat.Channels;
    /// <summary>На сколько кадров смотрим вперёд. На столько же задерживается звук.</summary>
    private readonly int _window = (int)(source.WaveFormat.SampleRate * LookAheadSeconds);
    private readonly double _release = 1 - Math.Exp(-1 / (source.WaveFormat.SampleRate * ReleaseSeconds));
    private readonly float[] _delayed = new float[(int)(source.WaveFormat.SampleRate * LookAheadSeconds) * source.WaveFormat.Channels];
    /// <summary>Нужная громкость для каждого кадра окна.</summary>
    private readonly double[] _wanted = Ones((int)(source.WaveFormat.SampleRate * LookAheadSeconds));
    /// <summary>Громкость после плавного возврата, тоже по кадрам окна. Её среднее и применяется.</summary>
    private readonly double[] _smoothed = Ones((int)(source.WaveFormat.SampleRate * LookAheadSeconds));
    private double _gain = 1;
    /// <summary>Сколько кадров подряд громкость не нужно менять.</summary>
    private int _calm;
    private int _position;

    /// <inheritdoc/>
    public WaveFormat WaveFormat => source.WaveFormat;

    /// <inheritdoc/>
    public int Read(float[] buffer, int offset, int count)
    {
        var read = source.Read(buffer, offset, count);
        for (var frame = offset; frame + _channels <= offset + read; frame += _channels) Process(buffer.AsSpan(frame, _channels));
        return read;
    }

    private void Process(Span<float> frame)
    {
        var peak = 0f;
        foreach (var sample in frame) peak = Math.Max(peak, Math.Abs(sample));
        var wanted = peak > Ceiling ? Ceiling / peak : 1.0;
        var average = 1.0;

        // Устройство играет и тишину, поэтому, когда во всём окне единицы, считать нечего.
        if (wanted < 1 || _calm < _window)
        {
            _wanted[_position] = wanted;
            // Громкость не выше самой низкой в окне, поэтому и среднее по окну не пропустит пик, ради которого убавляли.
            _gain = Math.Min(_wanted.Min(), _gain + (1 - _gain) * _release);
            if (_gain > 0.9999) _gain = 1;
            _smoothed[_position] = _gain;
            average = _smoothed.Average();
            _calm = wanted < 1 || _gain < 1 ? 0 : _calm + 1;
        }

        for (var channel = 0; channel < _channels; channel++)
        {
            // В кольце следующий за текущим кадр — самый старый: он и выходит.
            var oldest = (_position + 1) % _window * _channels + channel;
            _delayed[_position * _channels + channel] = frame[channel];
            frame[channel] = (float)(_delayed[oldest] * average);
        }

        _position = (_position + 1) % _window;
    }

    private static double[] Ones(int count)
    {
        var values = new double[count];
        Array.Fill(values, 1);
        return values;
    }
}
