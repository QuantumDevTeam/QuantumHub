// #<UNRV>
using System.Text;

namespace QuantumHub.MarkdownViewer.Documents;

/// <summary>Читает текст документа.</summary>
internal static class DocumentText
{
    /// <summary>Больше этого размера страница уже не открылась бы за разумное время.</summary>
    public const long MaxBytes = 20 * 1024 * 1024;

    private const int Attempts = 5;
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(80);

    /// <summary>Читает файл. Редактор может как раз его сохранять, поэтому занятый файл пробуется ещё несколько раз.</summary>
    /// <param name="path">Полный путь.</param>
    /// <exception cref="IOException">Файл не прочитать или он слишком большой.</exception>
    public static async Task<string> ReadAsync(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, true);
                if (file.Length > MaxBytes) throw new InvalidDataException(Text.T("Файл слишком большой.", "The file is too large."));
                using var bytes = new MemoryStream();
                await file.CopyToAsync(bytes);
                return Decode(bytes.ToArray());
            }
            catch (IOException) when (attempt < Attempts && File.Exists(path))
            {
                await Task.Delay(Pause);
            }
        }
    }

    /// <summary>Узнаёт кодировку: по метке в начале, иначе UTF-8, а если это не он, то кодировка Windows.</summary>
    /// <param name="bytes">Содержимое файла.</param>
    public static string Decode(byte[] bytes)
    {
        try
        {
            using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true), true);
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(0).GetString(bytes);
        }
    }
}
