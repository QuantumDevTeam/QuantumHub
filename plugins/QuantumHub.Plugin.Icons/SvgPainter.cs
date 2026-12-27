// #<UNRV>
using System.Runtime.InteropServices;

namespace QuantumHub.Plugin.Icons;

/// <summary>
/// Рисует SVG средствами Direct2D из состава Windows. Отдельная библиотека для значков не нужна, а интерфейсы COM здесь
/// вызываются по номеру метода: описывать их целиком ради восьми вызовов незачем.
/// </summary>
internal static unsafe class SvgPainter
{
    private const uint BgraFormat = 87;
    private const uint PremultipliedAlpha = 1;
    private const uint CacheOnLoad = 2;
    private const float Dpi = 96;

    private static readonly Guid Factory = new("06152247-6f50-465a-9245-118bfd3b6007");
    private static readonly Guid DeviceContext5 = new("7836d248-68cc-4df6-b9e8-de991bf62eb7");
    private static readonly Guid WicFactoryClass = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    private static readonly Guid WicFactory = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
    private static readonly Guid PremultipliedBgra = new("6fddc324-4e03-4bfe-b185-3d77768dc910");

    /// <summary>Номера методов в таблицах интерфейсов, считая три метода IUnknown.</summary>
    private static class Slot
    {
        public const int CopyPixels = 7;
        public const int CreateWicBitmapRenderTarget = 13;
        public const int CreateBitmap = 17;
        public const int Clear = 47;
        public const int BeginDraw = 48;
        public const int EndDraw = 49;
        public const int CreateSvgDocument = 115;
        public const int DrawSvgDocument = 116;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TargetProperties
    {
        public uint Type;
        public uint Format;
        public uint Alpha;
        public float DpiX;
        public float DpiY;
        public uint Usage;
        public uint MinLevel;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SizeF
    {
        public float Width;
        public float Height;
    }

    /// <summary>Рисует картинку в центре прозрачного квадрата.</summary>
    /// <param name="svg">Файл после <see cref="SvgFile.Prepare"/>.</param>
    /// <param name="size">Сторона в пикселях.</param>
    /// <returns>Точки по четыре байта: синий, зелёный, красный, прозрачность. Цвета уже умножены на прозрачность.</returns>
    /// <exception cref="InvalidDataException">Direct2D не понял файл.</exception>
    public static byte[] Draw(byte[] svg, int size)
    {
        nint factory = 0, wic = 0, bitmap = 0, target = 0, context = 0, stream = 0, document = 0;
        try
        {
            Check(D2D1CreateFactory(0, Factory, 0, out factory));
            wic = CreateWicFactory();

            var format = PremultipliedBgra;
            Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, Guid*, uint, nint*, int>)Method(wic, Slot.CreateBitmap))(wic, (uint)size, (uint)size, &format, CacheOnLoad, &bitmap));

            var properties = new TargetProperties { Format = BgraFormat, Alpha = PremultipliedAlpha, DpiX = Dpi, DpiY = Dpi };
            Check(((delegate* unmanaged[Stdcall]<nint, nint, TargetProperties*, nint*, int>)Method(factory, Slot.CreateWicBitmapRenderTarget))(factory, bitmap, &properties, &target));
            Check(Marshal.QueryInterface(target, DeviceContext5, out context));

            stream = SHCreateMemStream(svg, (uint)svg.Length);
            if (stream == 0) throw new InvalidDataException("SVG");
            var viewport = new SizeF { Width = size, Height = size };
            Check(((delegate* unmanaged[Stdcall]<nint, nint, SizeF, nint*, int>)Method(context, Slot.CreateSvgDocument))(context, stream, viewport, &document));

            ((delegate* unmanaged[Stdcall]<nint, void>)Method(context, Slot.BeginDraw))(context);
            ((delegate* unmanaged[Stdcall]<nint, float*, void>)Method(context, Slot.Clear))(context, null);
            ((delegate* unmanaged[Stdcall]<nint, nint, void>)Method(context, Slot.DrawSvgDocument))(context, document);
            Check(((delegate* unmanaged[Stdcall]<nint, ulong*, ulong*, int>)Method(context, Slot.EndDraw))(context, null, null));

            var stride = size * 4;
            var pixels = new byte[stride * size];
            fixed (byte* first = pixels)
            {
                Check(((delegate* unmanaged[Stdcall]<nint, int*, uint, uint, byte*, int>)Method(bitmap, Slot.CopyPixels))(bitmap, null, (uint)stride, (uint)pixels.Length, first));
            }

            return pixels;
        }
        finally
        {
            foreach (var pointer in (ReadOnlySpan<nint>)[document, stream, context, target, bitmap, wic, factory])
            {
                if (pointer != 0) Marshal.Release(pointer);
            }
        }
    }

    /// <summary>Создаёт фабрику через .NET, а не напрямую: он сам готовит поток к работе с COM.</summary>
    private static nint CreateWicFactory()
    {
        var instance = Activator.CreateInstance(Type.GetTypeFromCLSID(WicFactoryClass, true)!)!;
        var unknown = Marshal.GetIUnknownForObject(instance);
        try
        {
            Check(Marshal.QueryInterface(unknown, WicFactory, out var factory));
            return factory;
        }
        finally
        {
            Marshal.Release(unknown);
            Marshal.ReleaseComObject(instance);
        }
    }

    private static nint Method(nint pointer, int slot) => (*(nint**)pointer)[slot];

    private static void Check(int result)
    {
        if (result < 0) throw new InvalidDataException($"Direct2D 0x{result:X8}");
    }

    [DllImport("d2d1")] private static extern int D2D1CreateFactory(int type, in Guid iid, nint options, out nint factory);
    [DllImport("shlwapi")] private static extern nint SHCreateMemStream(byte[] data, uint size);
}
