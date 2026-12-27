// #<UNRV>
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Icons;

/// <summary>Картинки пользователя. Лежат копиями в папке плагина: исходный файл потом можно удалить.</summary>
/// <param name="folder">Где хранить.</param>
/// <param name="painter">Приводит картинку к размеру иконки.</param>
public sealed class UserIcons(string folder, IconPainter painter)
{
    /// <summary>Наибольший размер исходного файла.</summary>
    private const long MaxFile = 20 * 1024 * 1024;
    /// <summary>Наибольшая длина имени.</summary>
    private const int MaxName = 60;

    /// <summary>Имена всех картинок.</summary>
    public IReadOnlyList<string> Names => !Directory.Exists(folder) ? [] :
        [.. Directory.EnumerateFiles(folder, "*.png").Select(file => Path.GetFileNameWithoutExtension(file)).Order(StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Добавляет картинку.</summary>
    /// <param name="path">Полный путь к файлу.</param>
    /// <returns>Имя в хранилище.</returns>
    public string Add(string path)
    {
        var file = new FileInfo(path);
        if (!Path.IsPathFullyQualified(path) || !file.Exists)
            throw new HubCallException(StatusCode.NotFound, Loc.T($"Нет файла '{path}'.", $"No file '{path}'."));
        if (file.Length > MaxFile)
            throw new HubCallException(StatusCode.InvalidArgument, Loc.T("Картинка больше 20 МБ.", "The picture is larger than 20 MB."));

        var png = painter.Resize(File.ReadAllBytes(path), IconRequest.MaxSize);
        Directory.CreateDirectory(folder);
        var name = FreeName(Path.GetFileNameWithoutExtension(path));
        File.WriteAllBytes(PathOf(name), png);
        return name;
    }

    /// <summary>Читает картинку или возвращает null, если её нет.</summary>
    /// <param name="name">Имя.</param>
    public byte[]? Read(string name) => Names.Contains(name) ? File.ReadAllBytes(PathOf(name)) : null;

    /// <summary>Удаляет картинку. Имя берётся только из списка, поэтому чужой файл так не стереть.</summary>
    /// <param name="name">Имя.</param>
    /// <returns>Была ли такая.</returns>
    public bool Remove(string name)
    {
        if (!Names.Contains(name)) return false;
        File.Delete(PathOf(name));
        return true;
    }

    private string PathOf(string name) => Path.Combine(folder, name + ".png");

    /// <summary>Имя без символов, у которых в "icons:my/имя" есть своё значение. Занятое получает номер.</summary>
    private string FreeName(string source)
    {
        var clean = new string([.. source.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or ' ' ? c : '-')]).Trim();
        if (clean.Length > MaxName) clean = clean[..MaxName].Trim();
        if (clean.Length == 0) clean = "icon";

        var taken = Names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = clean;
        for (var i = 2; taken.Contains(name); i++) name = $"{clean} {i}";
        return name;
    }
}
