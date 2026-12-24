using System.Buffers.Binary;
using System.Text;

namespace QuantumHub.Plugin.Sound;

/// <summary>
/// Генерирует короткий WAV-сигнал в памяти. Нужен странице проверки, чтобы проверить весь путь
/// проигрывания без файла на диске.
/// </summary>
public static class WavAudio
{
    private const ushort PcmFormat = 1;

    /// <summary>Создаёт короткий синусоидальный сигнал в виде WAV PCM.</summary>
    /// <param name="frequency">Частота в герцах, от 37 до 32767.</param>
    /// <param name="durationMs">Длительность в миллисекундах, от 1 до 10000.</param>
    /// <param name="sampleRate">Частота дискретизации.</param>
    /// <param name="amplitude">Амплитуда от 0 до 1 от полной шкалы.</param>
    /// <returns>WAV-файл целиком.</returns>
    public static byte[] Tone(int frequency, int durationMs, int sampleRate = 44100, double amplitude = 0.25)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(frequency, 37);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(frequency, 32767);
        ArgumentOutOfRangeException.ThrowIfLessThan(durationMs, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(durationMs, 10000);
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 8000);
        amplitude = Math.Clamp(amplitude, 0, 1);

        var samples = (int)((long)sampleRate * durationMs / 1000);
        var dataSize = samples * 2;
        var wave = new byte[44 + dataSize];
        var span = wave.AsSpan();

        WriteTag(span, 0, "RIFF");
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], 36 + dataSize);
        WriteTag(span, 8, "WAVE");
        WriteTag(span, 12, "fmt ");
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(span[20..], PcmFormat);
        BinaryPrimitives.WriteUInt16LittleEndian(span[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], sampleRate * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(span[32..], 2);
        BinaryPrimitives.WriteUInt16LittleEndian(span[34..], 16);
        WriteTag(span, 36, "data");
        BinaryPrimitives.WriteInt32LittleEndian(span[40..], dataSize);

        // Плавное начало и конец убирают щелчки на краях.
        var fade = Math.Clamp(sampleRate * 5 / 1000, 1, Math.Max(1, samples / 2));
        for (var i = 0; i < samples; i++)
        {
            var envelope = i < fade ? (double)i / fade
                : i >= samples - fade ? (double)(samples - 1 - i) / fade
                : 1;
            var value = Math.Sin(2 * Math.PI * frequency * i / sampleRate) * amplitude * envelope * short.MaxValue;
            BinaryPrimitives.WriteInt16LittleEndian(span[(44 + i * 2)..], (short)Math.Round(value));
        }

        return wave;
    }

    private static void WriteTag(Span<byte> buffer, int offset, string tag) =>
        Encoding.ASCII.GetBytes(tag, buffer[offset..]);
}
