// #<UNRV>
using System.Buffers.Binary;
using QuantumHub.Client;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Gui.Services;
using QuantumHub.Plugin.Icons;
using Xunit;
using static QuantumHub.Tests.TestHub;

namespace QuantumHub.Tests;

/// <summary>Хранилище иконок: рисование, файлы .ico, картинки пользователя и ресурсы из DLL плагинов.</summary>
public sealed class IconTests
{
    [Fact]
    public void Every_common_icon_draws_something_of_its_own()
    {
        using var painter = new IconPainter();
        var icons = CommonIcons.All;

        Assert.Equal(icons.Count, icons.Select(icon => icon.Name).Distinct().Count());
        // Один цвет плитки у всех: одинаковые картинки значили бы одинаковый или пустой символ.
        var drawn = icons.Select(icon => Convert.ToHexString(painter.Glyph(icon.Glyph, CommonIcons.Tile, 32))).ToList();
        Assert.Equal(icons.Count, drawn.Distinct().Count());
        Assert.DoesNotContain(Convert.ToHexString(painter.Glyph(' ', CommonIcons.Tile, 32)), drawn);
    }

    [Fact]
    public void A_picture_of_any_kind_becomes_a_square_png()
    {
        using var painter = new IconPainter();
        var png = painter.Glyph(0xE8D6, 0x2F7DE1, 64);
        var ico = IcoFile.Build([(16, painter.Glyph(0xE8D6, 0x2F7DE1, 16)), (64, png)]);

        Assert.Equal(48, SideOf(painter.Resize(png, 48)));
        Assert.Equal(48, SideOf(painter.Resize(ico, 48)));
        Assert.Equal(48, SideOf(painter.Resize(PlainIcon(16), 48)));
        Assert.Throws<InvalidDataException>(() => painter.Resize("не картинка"u8.ToArray(), 48));
        Assert.Throws<InvalidDataException>(() => painter.Resize([0, 0, 1, 0, 9, 0, 1, 2], 48));
    }

    [Fact]
    public void Svg_keeps_its_colors_styles_and_transparency()
    {
        using var painter = new IconPainter();

        // Красный квадрат слева, правая половина пустая. Цвет задан классом, как делают редакторы.
        var styled = Pixels(painter.Resize("""
            <?xml version="1.0"?><!-- editor --><svg xmlns="http://www.w3.org/2000/svg" width="20px" height="20">
            <style>/* x */ .a, .b { fill: #ff0000 }</style><rect class="b" width="10" height="20"/></svg>
            """u8.ToArray(), 40));
        Assert.Equal((255, 0, 0, 255), At(styled, 40, 10, 20));
        Assert.Equal(0, At(styled, 40, 30, 20).A);

        // Символ без своего цвета не должен стать чёрным.
        var symbol = Pixels(painter.Resize("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 10"><path fill="currentColor" d="M0 0h10v10H0z"/></svg>"""u8.ToArray(), 16));
        Assert.Equal((0x8A, 0x91, 0x9C, 255), At(symbol, 16, 8, 8));

        // Широкая картинка вписывается, а не растягивается.
        var wide = Pixels(painter.Resize("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 20 10"><rect width="20" height="10" fill="#00f"/></svg>"""u8.ToArray(), 40));
        Assert.Equal((0, 0, 255, 255), At(wide, 40, 20, 20));
        Assert.Equal(0, At(wide, 40, 20, 4).A);

        // Полупрозрачный цвет не темнеет.
        var half = At(Pixels(painter.Resize("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 10"><rect width="10" height="10" fill="#fff" fill-opacity="0.5"/></svg>"""u8.ToArray(), 16)), 16, 8, 8);
        Assert.InRange(half.A, 126, 129);
        Assert.InRange(half.R, 250, 255);

        Assert.Throws<InvalidDataException>(() => painter.Resize("<svg xmlns=\"http://www.w3.org/2000/svg\"><rect"u8.ToArray(), 48));
        Assert.Throws<InvalidDataException>(() => painter.Resize("<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray(), 48));
    }

    private static byte[] Pixels(byte[] png)
    {
        var frame = System.Windows.Media.Imaging.BitmapFrame.Create(new MemoryStream(png));
        var pixels = new byte[frame.PixelWidth * frame.PixelHeight * 4];
        new System.Windows.Media.Imaging.FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgra32, null, 0).CopyPixels(pixels, frame.PixelWidth * 4, 0);
        return pixels;
    }

    private static (int R, int G, int B, int A) At(byte[] pixels, int side, int x, int y)
    {
        var i = (y * side + x) * 4;
        return (pixels[i + 2], pixels[i + 1], pixels[i], pixels[i + 3]);
    }

    [Theory]
    [InlineData("icons:music/note", "music", "note")]
    [InlineData("icons:my/Моя картинка", "my", "Моя картинка")]
    [InlineData("logo.png", null, null)]
    [InlineData("icons:music", null, null)]
    [InlineData("icons:a/b/c", null, null)]
    public void An_icon_name_is_parsed(string text, string? source, string? name)
    {
        var icon = IconRef.Parse(text);

        Assert.Equal((source, name), (icon?.Source, icon?.Name));
        if (icon is not null) Assert.Equal(text, icon.ToString());
    }

    [Fact]
    public async Task The_library_serves_common_own_and_plugin_icons()
    {
        await using var hub = await StartAsync(0, Icons);
        await using var client = await hub.ConnectAsync();

        Assert.Equal(48, SideOf(await GetAsync(client, new { icon = "icons:music/note", size = 48 })));
        Assert.True(IcoFile.Is(await GetAsync(client, new { icon = "icons:music/note", format = "ico" })));
        await FailsAsync(client, new { icon = "icons:music/nothing" });

        var file = Path.Combine(hub.Root, "Моя: 100%.png".Replace(":", ""));
        await File.WriteAllBytesAsync(file, await GetAsync(client, new { icon = "icons:symbol/star" }));
        var added = (await client.CallAsync("cap:ui.icons", "icons.add", HubPayload.Json(new { path = file }))).AsJson<IconNameRequest>()!.Icon;
        File.Delete(file);
        Assert.Equal(32, SideOf(await GetAsync(client, new { icon = added, size = 32 })));
        // Символ есть только у общего набора: картинку пользователя окну приходится загружать.
        var list = await ListAsync(client);
        Assert.Contains(list, icon => icon.Ref == added && icon.Mine && icon.Glyph is null);
        Assert.Contains(list, icon => icon.Ref == "icons:music/note" && icon.Glyph == "\uE8D6");

        await client.CallAsync("cap:ui.icons", "icons.remove", HubPayload.Json(new { icon = added }));
        await FailsAsync(client, new { icon = added });
        await Assert.ThrowsAsync<HubCallException>(async () => await client.CallAsync("cap:ui.icons", "icons.remove", HubPayload.Json(new { icon = "icons:my/../../data" })));
    }

    [Fact]
    public async Task A_plugin_without_code_shares_pictures_from_its_dll()
    {
        await using var hub = await StartAsync(0, Icons);
        await using var client = await hub.ConnectAsync();
        // В этой сборке уже есть встроенная картинка icon.png, своего кода из неё никто не запускает.
        var dll = typeof(IconTests).Assembly.Location;
        var pack = await PluginArchive.InstallAsync(hub, client, """
            { "id": "acme.pack", "version": "1.0.0", "icon": "Acme.Assets.dll!icon.png",
              "icons": { "logo": "Acme.Assets.dll!icon.png", "broken": "Acme.Assets.dll!missing.png", "outside": "../../data/hub.json" } }
            """, ("Acme.Assets.dll", dll));

        Assert.Equal((PluginState.Running, string.Empty), (pack.State, pack.Error));
        Assert.Equal(64, SideOf(await GetAsync(client, new { icon = "icons:acme.pack/logo", size = 64 })));
        Assert.Equal(64, SideOf(await GetAsync(client, new { icon = "Acme.Assets.dll!icon.png", plugin = "acme.pack", size = 64 })));
        Assert.Contains(await ListAsync(client), icon => icon.Ref == "icons:acme.pack/logo");
        await FailsAsync(client, new { icon = "icons:acme.pack/broken" });
        await FailsAsync(client, new { icon = "icons:acme.pack/outside" });

        var asset = await client.CallAsync<AssetResponse>("hub", "hub.plugins.asset", new AssetRequest { PluginId = "acme.pack" });
        Assert.Equal("icon.png", asset.FileName);
        foreach (var name in new[] { "../acme.pack.dll!icon.png", "plugin.jsonc!icon.png", "Missing.dll!icon.png" })
            await Assert.ThrowsAsync<HubCallException>(async () => await client.CallAsync<AssetResponse>("hub", "hub.plugins.asset", new AssetRequest { PluginId = "acme.pack", Name = name }));
    }

    [Fact]
    public void A_folder_keeps_its_icon()
    {
        var folders = PluginFolders.SetIcon(PluginFolders.Create([], "VR"), "VR", "icons:game/vr");
        folders = PluginFolders.Normalize(PluginFolders.Move(PluginFolders.Rename(folders, "VR", "Шлем"), "a", "Шлем"));

        Assert.Equal("icons:game/vr", PluginFolders.IconOf(folders, "Шлем"));
        Assert.Equal(string.Empty, PluginFolders.IconOf(PluginFolders.SetIcon(folders, "Шлем", string.Empty), "Шлем"));
    }

    private static async Task<byte[]> GetAsync(HubClient client, object request) =>
        (await client.CallAsync("cap:ui.icons", "icons.get", HubPayload.Json(request))).AsProto<AssetResponse>().Data.ToByteArray();

    private static async Task<List<Plugin.Icons.IconEntry>> ListAsync(HubClient client) =>
        (await client.CallAsync("cap:ui.icons", "icons.list")).AsJson<List<Plugin.Icons.IconEntry>>()!;

    private static Task FailsAsync(HubClient client, object request) =>
        Assert.ThrowsAsync<HubCallException>(() => GetAsync(client, request));

    /// <summary>Сторона PNG. Заодно проверяет, что это PNG и что он квадратный.</summary>
    private static int SideOf(byte[] png)
    {
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], png[..4]);
        var width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
        Assert.Equal(width, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
        return width;
    }

    /// <summary>Файл .ico старого вида: точки без сжатия и маска под ними.</summary>
    private static byte[] PlainIcon(int size)
    {
        var image = new byte[40 + size * size * 4 + size * 4];
        BinaryPrimitives.WriteInt32LittleEndian(image, 40);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(4), size);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(8), size * 2);
        BinaryPrimitives.WriteInt16LittleEndian(image.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(image.AsSpan(14), 32);
        image.AsSpan(40, size * size * 4).Fill(0x80);
        return IcoFile.Build([(size, image)]);
    }
}
