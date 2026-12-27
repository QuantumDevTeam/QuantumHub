// #<UNRV>
using System.Buffers.Binary;

namespace QuantumHub.Plugin.Icons;

/// <summary>Файл .ico: оглавление и картинки разных размеров подряд.</summary>
public static class IcoFile
{
    private const int HeaderSize = 6;
    private const int EntrySize = 16;
    /// <summary>Заголовок картинки без сжатия.</summary>
    private const int BitmapHeaderSize = 40;

    /// <summary>Собирает .ico из PNG. Windows понимает такие с Vista.</summary>
    /// <param name="images">Сторона и PNG.</param>
    public static byte[] Build(IReadOnlyList<(int Size, byte[] Png)> images)
    {
        var result = new byte[HeaderSize + EntrySize * images.Count + images.Sum(image => image.Png.Length)];
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(4), (ushort)images.Count);

        var offset = HeaderSize + EntrySize * images.Count;
        for (var i = 0; i < images.Count; i++)
        {
            var (size, png) = images[i];
            var entry = result.AsSpan(HeaderSize + EntrySize * i, EntrySize);
            // Сторона 256 записывается нулём: в байт она не помещается.
            entry[0] = entry[1] = (byte)size;
            BinaryPrimitives.WriteUInt16LittleEndian(entry[4..], 1);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[6..], 32);
            BinaryPrimitives.WriteInt32LittleEndian(entry[8..], png.Length);
            BinaryPrimitives.WriteInt32LittleEndian(entry[12..], offset);
            png.CopyTo(result, offset);
            offset += png.Length;
        }

        return result;
    }

    /// <summary>Похожи ли данные на .ico.</summary>
    /// <param name="data">Содержимое файла.</param>
    public static bool Is(ReadOnlySpan<byte> data) => data.Length > HeaderSize && data[..4].SequenceEqual((ReadOnlySpan<byte>)[0, 0, 1, 0]);

    /// <summary>Достаёт самую крупную картинку: данные PNG или одну картинку в отдельном .ico.</summary>
    /// <param name="data">Файл .ico.</param>
    /// <exception cref="InvalidDataException">Файл испорчен.</exception>
    public static byte[] Largest(byte[] data)
    {
        var count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4));
        if (count == 0 || data.Length < HeaderSize + EntrySize * count) throw new InvalidDataException("ICO");

        var best = Enumerable.Range(0, count).Select(i => data.AsMemory(HeaderSize + EntrySize * i, EntrySize))
            .OrderByDescending(entry => entry.Span[0] == 0 ? 256 : entry.Span[0])
            .ThenByDescending(entry => BinaryPrimitives.ReadUInt16LittleEndian(entry.Span[6..])).First();
        var length = BinaryPrimitives.ReadInt32LittleEndian(best.Span[8..]);
        var offset = BinaryPrimitives.ReadInt32LittleEndian(best.Span[12..]);
        if (length < BitmapHeaderSize || offset < 0 || offset > data.Length - length) throw new InvalidDataException("ICO");

        var image = data.AsSpan(offset, length);
        return image.ToArray();
    }

    /// <summary>
    /// Точки картинки без сжатия, если в ней 32 бита на точку. Обычный загрузчик теряет у таких прозрачность.
    /// </summary>
    /// <param name="image">Картинка из <see cref="Largest"/>.</param>
    /// <returns>Стороны и точки BGRA сверху вниз либо null.</returns>
    public static (int Width, int Height, byte[] Pixels)? Pixels(byte[] image)
    {
        if (image.Length < BitmapHeaderSize || BinaryPrimitives.ReadInt32LittleEndian(image) != BitmapHeaderSize) return null;
        var width = BinaryPrimitives.ReadInt32LittleEndian(image.AsSpan(4));
        // Высота удвоена: под картинкой лежит маска.
        var height = BinaryPrimitives.ReadInt32LittleEndian(image.AsSpan(8)) / 2;
        var bits = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(14));
        if (bits != 32 || width is <= 0 or > 1024 || height is <= 0 or > 1024 || image.Length < BitmapHeaderSize + width * height * 4) return null;

        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            image.AsSpan(BitmapHeaderSize + (height - 1 - y) * width * 4, width * 4).CopyTo(pixels.AsSpan(y * width * 4));
        return (width, height, pixels);
    }
}
