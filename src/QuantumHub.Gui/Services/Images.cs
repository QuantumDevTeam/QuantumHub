// #<UNRV>
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace QuantumHub.Gui.Services;

/// <summary>Картинки, которые приходят от хаба как файл в памяти.</summary>
internal static class Images
{
    /// <summary>Читает картинку.</summary>
    /// <param name="data">Файл.</param>
    /// <returns>Изображение или <see langword="null"/>, если это не картинка.</returns>
    public static async Task<BitmapImage?> DecodeAsync(byte[] data)
    {
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(data);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }

        try
        {
            var image = new BitmapImage();
            await image.SetSourceAsync(stream);
            return image;
        }
        catch (Exception ex)
        {
            App.Log(ex.Message);
            return null;
        }
    }
}
