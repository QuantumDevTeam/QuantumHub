// #<UNRV>
using NAudio.Wave;

namespace QuantumHub.Plugin.AudioDevices;

/// <summary>
/// Повторяет звук без щелчка: последние миллисекунды плавно переходят в первые. Стоит до ресемплера, чтобы тот
/// видел один непрерывный звук.
/// </summary>
/// <param name="source">Звук, который умеет перематываться.</param>
/// <param name="rewind">Перематывает <paramref name="source"/> на начало.</param>
internal sealed class LoopSampleProvider(ISampleProvider source, Action rewind) : ISampleProvider
{
    private const double FadeSeconds = 0.005;

    private readonly int _channels = source.WaveFormat.Channels;
    /// <summary>Длина перехода в выборках всех каналов.</summary>
    private readonly int _fade = (int)(source.WaveFormat.SampleRate * FadeSeconds) * source.WaveFormat.Channels;
    private readonly float[] _block = new float[4096 * source.WaveFormat.Channels];
    /// <summary>Готовые выборки.</summary>
    private readonly Queue<float> _ready = new();
    /// <summary>Последние прочитанные: если звук на них кончится, они пойдут в переход.</summary>
    private readonly Queue<float> _tail = new();

    /// <inheritdoc/>
    public WaveFormat WaveFormat => source.WaveFormat;

    /// <inheritdoc/>
    public int Read(float[] buffer, int offset, int count)
    {
        for (var i = 0; i < count; i++)
        {
            while (_ready.Count == 0)
            {
                if (!ReadMore()) return i;
            }

            buffer[offset + i] = _ready.Dequeue();
        }

        return count;
    }

    /// <summary>Читает следующий кусок, а в конце звука начинает его сначала.</summary>
    /// <returns><see langword="false"/>, если звук пуст.</returns>
    private bool ReadMore()
    {
        var read = source.Read(_block, 0, _block.Length);
        if (read > 0)
        {
            Keep(_block.AsSpan(0, read));
            return true;
        }

        rewind();
        var head = 0;
        while (head < _fade && (read = source.Read(_block, head, _fade - head)) > 0) head += read;
        if (head == 0) return false;

        // Звук короче перехода склеивается как есть: от него самого иначе ничего не останется.
        var mixed = head < _fade || _tail.Count < _fade ? 0 : _fade;
        if (mixed == 0) Release(0);
        for (var i = 0; i < mixed; i++)
        {
            var share = (float)(i / _channels + 1) / (mixed / _channels + 1);
            _ready.Enqueue(_tail.Dequeue() * (1 - share) + _block[i] * share);
        }

        Keep(_block.AsSpan(mixed, head - mixed));
        return true;
    }

    private void Keep(ReadOnlySpan<float> samples)
    {
        foreach (var sample in samples) _tail.Enqueue(sample);
        Release(_fade);
    }

    /// <summary>Отдаёт всё, кроме последних <paramref name="keep"/> выборок.</summary>
    private void Release(int keep)
    {
        while (_tail.Count > keep) _ready.Enqueue(_tail.Dequeue());
    }
}
