// #<UNRV>
using System.Runtime.InteropServices;

namespace QuantumHub.Gui.Services;

/// <summary>Картинка для пункта меню Windows. Такому меню нужен HBITMAP с прозрачностью, а PNG оно не понимает.</summary>
internal static class MenuBitmap
{
    private const uint IconVersion = 0x00030000;
    private const int DrawNormal = 3;
    private const int SmallIconWidth = 49;
    private const uint ItemBitmap = 0x80;

    /// <summary>Сторона картинки в меню при нынешнем масштабе экрана.</summary>
    public static int Size => GetSystemMetrics(SmallIconWidth);

    /// <summary>Превращает PNG в HBITMAP.</summary>
    /// <param name="png">Файл PNG.</param>
    /// <returns>Картинка, которую надо удалить через <see cref="Delete"/>, или 0.</returns>
    public static nint Create(byte[] png)
    {
        var size = Size;
        var icon = CreateIconFromResourceEx(png, (uint)png.Length, true, IconVersion, size, size, 0);
        if (icon == 0) return 0;

        var screen = GetDC(0);
        var context = CreateCompatibleDC(screen);
        // Отрицательная высота: строки идут сверху вниз.
        var header = new BitmapHeader { Size = (uint)Marshal.SizeOf<BitmapHeader>(), Width = size, Height = -size, Planes = 1, BitCount = 32 };
        var bitmap = CreateDIBSection(context, in header, 0, out _, 0, 0);
        var previous = SelectObject(context, bitmap);
        DrawIconEx(context, 0, 0, icon, size, size, 0, 0, DrawNormal);
        SelectObject(context, previous);
        DeleteDC(context);
        ReleaseDC(0, screen);
        DestroyIcon(icon);
        return bitmap;
    }

    /// <summary>Ставит картинку пункту меню.</summary>
    /// <param name="menu">Меню.</param>
    /// <param name="position">Номер пункта.</param>
    /// <param name="bitmap">Картинка.</param>
    public static void Set(nint menu, int position, nint bitmap)
    {
        var info = new MenuItemInfo { Size = (uint)Marshal.SizeOf<MenuItemInfo>(), Mask = ItemBitmap, Bitmap = bitmap };
        SetMenuItemInfo(menu, (uint)position, true, in info);
    }

    /// <summary>Удаляет картинку. Меню само этого не делает.</summary>
    /// <param name="bitmap">Картинка.</param>
    public static void Delete(nint bitmap) => DeleteObject(bitmap);

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint ImageSize;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ColorsUsed;
        public uint ColorsImportant;
        public uint Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MenuItemInfo
    {
        public uint Size;
        public uint Mask;
        public uint Type;
        public uint State;
        public uint Id;
        public nint SubMenu;
        public nint Checked;
        public nint Unchecked;
        public nint ItemData;
        public nint TypeData;
        public uint TextLength;
        public nint Bitmap;
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern nint CreateIconFromResourceEx(byte[] data, uint size, bool icon, uint version, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(nint context, int x, int y, nint icon, int width, int height, uint step, nint brush, int flags);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint context);
    [DllImport("user32.dll", EntryPoint = "SetMenuItemInfoW")] private static extern bool SetMenuItemInfo(nint menu, uint item, bool byPosition, in MenuItemInfo info);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint context);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint context);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint context, in BitmapHeader header, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint context, nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
}
