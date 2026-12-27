// #<UNRV>
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace QuantumHub.Plugin.Icons;

/// <summary>Функции GDI+, рисовалки из состава Windows. Хаб работает без WPF и WinForms, поэтому зовём её напрямую.</summary>
internal static class GdiPlus
{
    /// <summary>32 бита на точку с прозрачностью.</summary>
    public const int Argb = 0x26200A;
    /// <summary>То же, но цвета уже умножены на прозрачность: так отдаёт Direct2D.</summary>
    public const int PremultipliedArgb = 0xE200B;
    /// <summary>Сглаживать края.</summary>
    public const int AntiAlias = 4;
    /// <summary>Лучшее качество уменьшения.</summary>
    public const int HighQualityBicubic = 7;
    /// <summary>Центр точки, а не её угол: иначе по краю видна полоска.</summary>
    public const int PixelOffsetHalf = 4;
    /// <summary>Единица измерения: точка.</summary>
    public const int UnitPixel = 2;
    /// <summary>Повтор картинки зеркально, чтобы край не смешивался с пустотой.</summary>
    public const int WrapTileFlipXy = 3;

    /// <summary>Кодировщик PNG.</summary>
    public static readonly Guid PngEncoder = new("557CF406-1A04-11D3-9A73-0000F81EF32E");

    [StructLayout(LayoutKind.Sequential)]
    public struct StartupInput
    {
        public uint Version;
        public nint DebugCallback;
        public int SuppressBackgroundThread;
        public int SuppressExternalCodecs;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RectF
    {
        public float X;
        public float Y;
        public float Width;
        public float Height;
    }

    /// <summary>Превращает код ошибки в исключение.</summary>
    /// <param name="status">Ответ функции.</param>
    public static void Check(int status)
    {
        if (status != 0) throw new InvalidDataException($"GDI+ {status}");
    }

    [DllImport("gdiplus")] public static extern int GdiplusStartup(out nint token, in StartupInput input, nint output);
    [DllImport("gdiplus")] public static extern void GdiplusShutdown(nint token);
    [DllImport("gdiplus")] public static extern int GdipCreateBitmapFromScan0(int width, int height, int stride, int format, nint scan0, out nint bitmap);
    [DllImport("gdiplus")] public static extern int GdipCreateBitmapFromStream(IStream stream, out nint bitmap);
    [DllImport("gdiplus")] public static extern int GdipSaveImageToStream(nint image, IStream stream, in Guid encoder, nint parameters);
    [DllImport("gdiplus")] public static extern int GdipGetImageWidth(nint image, out uint width);
    [DllImport("gdiplus")] public static extern int GdipGetImageHeight(nint image, out uint height);
    [DllImport("gdiplus")] public static extern int GdipDisposeImage(nint image);
    [DllImport("gdiplus")] public static extern int GdipGetImageGraphicsContext(nint image, out nint graphics);
    [DllImport("gdiplus")] public static extern int GdipDeleteGraphics(nint graphics);
    [DllImport("gdiplus")] public static extern int GdipSetSmoothingMode(nint graphics, int mode);
    [DllImport("gdiplus")] public static extern int GdipSetInterpolationMode(nint graphics, int mode);
    [DllImport("gdiplus")] public static extern int GdipSetPixelOffsetMode(nint graphics, int mode);
    [DllImport("gdiplus")] public static extern int GdipCreateImageAttributes(out nint attributes);
    [DllImport("gdiplus")] public static extern int GdipSetImageAttributesWrapMode(nint attributes, int mode, uint color, int clamp);
    [DllImport("gdiplus")] public static extern int GdipDisposeImageAttributes(nint attributes);
    [DllImport("gdiplus")] public static extern int GdipDrawImageRectRect(nint graphics, nint image, float x, float y, float width, float height, float srcX, float srcY, float srcWidth, float srcHeight, int unit, nint attributes, nint callback, nint data);
    [DllImport("gdiplus")] public static extern int GdipCreatePath(int fillMode, out nint path);
    [DllImport("gdiplus")] public static extern int GdipDeletePath(nint path);
    [DllImport("gdiplus")] public static extern int GdipAddPathArc(nint path, float x, float y, float width, float height, float start, float sweep);
    [DllImport("gdiplus")] public static extern int GdipClosePathFigure(nint path);
    [DllImport("gdiplus", CharSet = CharSet.Unicode)] public static extern int GdipAddPathString(nint path, string text, int length, nint family, int style, float size, in RectF layout, nint format);
    [DllImport("gdiplus")] public static extern int GdipFlattenPath(nint path, nint matrix, float flatness);
    [DllImport("gdiplus")] public static extern int GdipGetPathWorldBounds(nint path, out RectF bounds, nint matrix, nint pen);
    [DllImport("gdiplus")] public static extern int GdipTransformPath(nint path, nint matrix);
    [DllImport("gdiplus")] public static extern int GdipFillPath(nint graphics, nint brush, nint path);
    [DllImport("gdiplus")] public static extern int GdipCreateMatrix2(float m11, float m12, float m21, float m22, float dx, float dy, out nint matrix);
    [DllImport("gdiplus")] public static extern int GdipDeleteMatrix(nint matrix);
    [DllImport("gdiplus")] public static extern int GdipCreateSolidFill(uint color, out nint brush);
    [DllImport("gdiplus")] public static extern int GdipDeleteBrush(nint brush);
    [DllImport("gdiplus", CharSet = CharSet.Unicode)] public static extern int GdipCreateFontFamilyFromName(string name, nint collection, out nint family);
    [DllImport("gdiplus")] public static extern int GdipDeleteFontFamily(nint family);

    [DllImport("ole32", PreserveSig = false)] public static extern void CreateStreamOnHGlobal(nint memory, bool deleteOnRelease, out IStream stream);
}
