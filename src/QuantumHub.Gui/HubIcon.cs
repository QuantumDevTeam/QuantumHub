// #<UNRV>
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using QuantumHub.Gui.Services;

namespace QuantumHub.Gui;

/// <summary>Иконка с хаба. Пока она загружается или если её нет, виден обычный символ.</summary>
internal sealed partial class HubIcon : ContentControl
{
    /// <summary>Создаёт иконку.</summary>
    /// <param name="hub">Связь с хабом.</param>
    /// <param name="icon">Имя из хранилища, ресурс плагина или пустая строка.</param>
    /// <param name="plugin">Чей ресурс.</param>
    /// <param name="glyph">Обычный символ.</param>
    /// <param name="size">Сторона.</param>
    public HubIcon(HubConnection hub, string icon, string plugin, string glyph, double size)
    {
        Width = size;
        Height = size;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
        IsTabStop = false;
        Content = Fluent.Icon(glyph, size * 0.7);
        if (icon.Length > 0) _ = LoadAsync(hub, icon, plugin, size);
    }

    private async Task LoadAsync(HubConnection hub, string icon, string plugin, double size)
    {
        if (await PluginIcons.GlyphAsync(hub, icon) is { } symbol) Content = Fluent.Icon(symbol, size * 0.7);
        else if (await PluginIcons.LoadAsync(hub, icon, plugin, (int)size * 2) is { } image)
            Content = new Image { Source = image, Width = size, Height = size };
    }
}
