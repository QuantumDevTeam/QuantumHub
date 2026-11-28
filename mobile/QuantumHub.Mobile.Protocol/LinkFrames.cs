using System.Buffers;
using System.Buffers.Binary;
using Google.Protobuf;
using QuantumHub.Mobile.Protocol.Proto;

namespace QuantumHub.Mobile.Protocol;

/// <summary>Кадры поверх потока: uint32 длина тела, little-endian, и за ним <see cref="LinkFrame"/>. Как у хаба.</summary>
public static class LinkFrames
{
    /// <summary>Больше не бывает: кадр экрана в JPEG весит сотни килобайт, а не десятки мегабайт.</summary>
    public const int MaxFrameSize = 32 * 1024 * 1024;

    /// <summary>Читает кадр.</summary>
    /// <param name="stream">Поток.</param>
    /// <param name="token">Отмена.</param>
    /// <returns>Кадр или <see langword="null"/>, если поток закончился ровно на границе кадра.</returns>
    /// <exception cref="InvalidDataException">Длина вне допустимого или поток оборвался посреди кадра.</exception>
    public static async ValueTask<LinkFrame?> ReadAsync(Stream stream, CancellationToken token)
    {
        var header = new byte[4];
        if (!await FillAsync(stream, header, token, allowEof: true)) return null;

        var length = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (length > MaxFrameSize) throw new InvalidDataException($"Frame of {length} bytes is too large.");

        var body = ArrayPool<byte>.Shared.Rent((int)length);
        try
        {
            await FillAsync(stream, body.AsMemory(0, (int)length), token, allowEof: false);
            return LinkFrame.Parser.ParseFrom(body, 0, (int)length);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(body);
        }
    }

    /// <summary>Пишет кадр одним вызовом, чтобы заголовок и тело ушли в одной записи TLS.</summary>
    /// <param name="stream">Поток.</param>
    /// <param name="frame">Кадр.</param>
    /// <param name="token">Отмена.</param>
    public static async ValueTask WriteAsync(Stream stream, LinkFrame frame, CancellationToken token)
    {
        var size = frame.CalculateSize();
        if (size > MaxFrameSize) throw new InvalidDataException($"Frame of {size} bytes is too large.");

        var buffer = ArrayPool<byte>.Shared.Rent(size + 4);
        try
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buffer, (uint)size);
            frame.WriteTo(buffer.AsSpan(4, size));
            await stream.WriteAsync(buffer.AsMemory(0, size + 4), token);
            await stream.FlushAsync(token);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static async ValueTask<bool> FillAsync(Stream stream, Memory<byte> buffer, CancellationToken token, bool allowEof)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer[read..], token);
            if (n == 0)
            {
                if (read == 0 && allowEof) return false;
                throw new InvalidDataException("The stream ended in the middle of a frame.");
            }
            read += n;
        }
        return true;
    }
}
