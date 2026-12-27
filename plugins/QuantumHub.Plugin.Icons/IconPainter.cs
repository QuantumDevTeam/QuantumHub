// #<UNRV>
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using static QuantumHub.Plugin.Icons.GdiPlus;

namespace QuantumHub.Plugin.Icons;

/// <summary>Рисует иконки общего набора и подгоняет чужие картинки под нужный размер. На выходе всегда PNG.</summary>
public sealed class IconPainter : IDisposable
{
    /// <summary>Шрифты с символами: первый есть в Windows 11, второй и в Windows 10. Коды у них общие.</summary>
    private static readonly string[] Fonts = ["Segoe Fluent Icons", "Segoe MDL2 Assets"];

    /// <summary>Какую часть плитки занимает символ.</summary>
    private const float GlyphShare = 0.56f;
    /// <summary>То же у мелких иконок: иначе в списке символ не разобрать.</summary>
    private const float SmallGlyphShare = 0.72f;
    /// <summary>До какой стороны иконка считается мелкой.</summary>
    private const int SmallSize = 32;
    /// <summary>Скругление плитки, доля стороны.</summary>
    private const float CornerShare = 0.22f;
    /// <summary>Размер, в котором строится контур символа: чем он крупнее, тем точнее кривые.</summary>
    private const float OutlineSize = 1000;
    /// <summary>Больше этой стороны картинку не читаем: иначе она займёт сотни мегабайт памяти.</summary>
    private const int MaxSource = 8192;

    private readonly nint _token;

    /// <summary>Включает GDI+ для плагина.</summary>
    public IconPainter() => Check(GdiplusStartup(out _token, new StartupInput { Version = 1 }, 0));

    /// <summary>Рисует символ на плитке.</summary>
    /// <param name="glyph">Код символа.</param>
    /// <param name="color">Цвет плитки, RGB.</param>
    /// <param name="size">Сторона в пикселях.</param>
    public byte[] Glyph(int glyph, int color, int size) => Draw(size, graphics =>
    {
        FillPath(graphics, color, path =>
        {
            var arc = size * CornerShare * 2;
            var far = size - arc;
            Check(GdipAddPathArc(path, 0, 0, arc, arc, 180, 90));
            Check(GdipAddPathArc(path, far, 0, arc, arc, 270, 90));
            Check(GdipAddPathArc(path, far, far, arc, arc, 0, 90));
            Check(GdipAddPathArc(path, 0, far, arc, arc, 90, 90));
            Check(GdipClosePathFigure(path));
        });
        FillPath(graphics, 0xFFFFFF, path => AddGlyph(path, char.ConvertFromUtf32(glyph), size));
    });

    /// <summary>Вписывает картинку в квадрат, не меняя пропорций.</summary>
    /// <param name="data">Файл картинки: PNG, SVG, ICO, JPEG, BMP или GIF.</param>
    /// <param name="size">Сторона в пикселях.</param>
    /// <exception cref="InvalidDataException">Это не картинка.</exception>
    public byte[] Resize(byte[] data, int size)
    {
        if (SvgFile.Is(data)) return FitPixels(SvgPainter.Draw(SvgFile.Prepare(data), size), size, size, PremultipliedArgb, size);
        if (IcoFile.Is(data))
        {
            var image = IcoFile.Largest(data);
            if (IcoFile.Pixels(image) is { } raw) return FitPixels(raw.Pixels, raw.Width, raw.Height, Argb, size);

            // Внутри либо PNG, либо старая картинка с палитрой: её целиком разберёт сама GDI+.
            if (image.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47])) data = image;
        }

        var stream = ToStream(data);
        try
        {
            Check(GdipCreateBitmapFromStream(stream, out var source));
            return Fit(source, size);
        }
        finally
        {
            // Картинка читает поток до самого удаления, поэтому он закрывается последним.
            Marshal.ReleaseComObject(stream);
        }
    }

    /// <summary>Выключает GDI+.</summary>
    public void Dispose() => GdiplusShutdown(_token);

    /// <summary>То же, что <see cref="Fit"/>, но из готовых точек.</summary>
    private static byte[] FitPixels(byte[] pixels, int width, int height, int format, int size)
    {
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            Check(GdipCreateBitmapFromScan0(width, height, width * 4, format, pin.AddrOfPinnedObject(), out var bitmap));
            return Fit(bitmap, size);
        }
        finally
        {
            pin.Free();
        }
    }

    /// <summary>Рисует картинку в центре квадрата и удаляет исходную.</summary>
    private static byte[] Fit(nint source, int size)
    {
        try
        {
            Check(GdipGetImageWidth(source, out var width));
            Check(GdipGetImageHeight(source, out var height));
            if (width is 0 or > MaxSource || height is 0 or > MaxSource) throw new InvalidDataException($"{width}x{height}");

            var scale = Math.Min((float)size / width, (float)size / height);
            var (w, h) = (width * scale, height * scale);
            return Draw(size, graphics =>
            {
                Check(GdipCreateImageAttributes(out var attributes));
                try
                {
                    Check(GdipSetImageAttributesWrapMode(attributes, WrapTileFlipXy, 0, 0));
                    Check(GdipDrawImageRectRect(graphics, source, (size - w) / 2, (size - h) / 2, w, h, 0, 0, width, height, UnitPixel, attributes, 0, 0));
                }
                finally
                {
                    GdipDisposeImageAttributes(attributes);
                }
            });
        }
        finally
        {
            GdipDisposeImage(source);
        }
    }

    /// <summary>Создаёт прозрачный квадрат, даёт на нём порисовать и сохраняет в PNG.</summary>
    private static byte[] Draw(int size, Action<nint> paint)
    {
        Check(GdipCreateBitmapFromScan0(size, size, 0, Argb, 0, out var bitmap));
        try
        {
            Check(GdipGetImageGraphicsContext(bitmap, out var graphics));
            try
            {
                Check(GdipSetSmoothingMode(graphics, AntiAlias));
                Check(GdipSetInterpolationMode(graphics, HighQualityBicubic));
                Check(GdipSetPixelOffsetMode(graphics, PixelOffsetHalf));
                paint(graphics);
            }
            finally
            {
                GdipDeleteGraphics(graphics);
            }

            CreateStreamOnHGlobal(0, true, out var stream);
            try
            {
                Check(GdipSaveImageToStream(bitmap, stream, PngEncoder, 0));
                return ToArray(stream);
            }
            finally
            {
                Marshal.ReleaseComObject(stream);
            }
        }
        finally
        {
            GdipDisposeImage(bitmap);
        }
    }

    private static void FillPath(nint graphics, int color, Action<nint> build)
    {
        Check(GdipCreatePath(0, out var path));
        try
        {
            build(path);
            Check(GdipCreateSolidFill(0xFF000000 | (uint)color, out var brush));
            try
            {
                Check(GdipFillPath(graphics, brush, path));
            }
            finally
            {
                GdipDeleteBrush(brush);
            }
        }
        finally
        {
            GdipDeletePath(path);
        }
    }

    /// <summary>Добавляет контур символа и ставит его ровно в центр: в шрифте у символов разные поля.</summary>
    private static void AddGlyph(nint path, string text, int size)
    {
        nint family = 0;
        if (!Fonts.Any(name => GdipCreateFontFamilyFromName(name, 0, out family) == 0)) throw new InvalidDataException(Fonts[0]);
        try
        {
            Check(GdipAddPathString(path, text, text.Length, family, 0, OutlineSize, new RectF(), 0));
        }
        finally
        {
            GdipDeleteFontFamily(family);
        }

        Check(GdipFlattenPath(path, 0, 0.5f));
        Check(GdipGetPathWorldBounds(path, out var bounds, 0, 0));
        var side = Math.Max(bounds.Width, bounds.Height);
        if (side <= 0) return;

        var scale = size * (size <= SmallSize ? SmallGlyphShare : GlyphShare) / side;
        Check(GdipCreateMatrix2(scale, 0, 0, scale, size / 2f - (bounds.X + bounds.Width / 2) * scale, size / 2f - (bounds.Y + bounds.Height / 2) * scale, out var matrix));
        Check(GdipTransformPath(path, matrix));
        GdipDeleteMatrix(matrix);
    }

    private static IStream ToStream(byte[] data)
    {
        CreateStreamOnHGlobal(0, true, out var stream);
        stream.Write(data, data.Length, 0);
        stream.Seek(0, 0, 0);
        return stream;
    }

    private static byte[] ToArray(IStream stream)
    {
        stream.Stat(out var stat, 1);
        var data = new byte[stat.cbSize];
        stream.Seek(0, 0, 0);
        stream.Read(data, data.Length, 0);
        return data;
    }
}
