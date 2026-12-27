// #<UNRV>
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace QuantumHub.Plugin.FileTypes;

/// <summary>
/// Типы файлов и схемы в реестре, только для текущего пользователя. Всё вписанное запоминается в отдельном ключе,
/// и убирается только оно: чужие типы не трогаются. Этот же файл собирается в установщик, он чистит реестр при удалении.
/// </summary>
/// <param name="instance">Экземпляр хаба: у каждого свои типы.</param>
/// <param name="root">Ветка реестра. Другая нужна только тестам.</param>
internal sealed class WindowsTypes(string instance, string root = "Software")
{
    private const int AssociationsChanged = 0x08000000;
    private const string OpenWith = "OpenWithProgids";

    private readonly string _classes = root + @"\Classes";
    /// <summary>Список вписанного: имя класса и "экземпляр|расширение|отпечаток".</summary>
    private readonly string _list = root + @"\QuantumHub\FileTypes";

    /// <summary>Имя класса для типа файлов плагина.</summary>
    /// <param name="plugin">Id плагина.</param>
    /// <param name="extension">Расширение с точкой.</param>
    public string ClassOf(string plugin, string extension) =>
        $"QuantumHub.File.{plugin}{extension}" + (instance == "default" ? string.Empty : "@" + instance);

    /// <summary>Свободна ли схема: её могла раньше занять другая программа или другой экземпляр хаба.</summary>
    /// <param name="scheme">Имя схемы.</param>
    public bool CanTake(string scheme)
    {
        if (Read(scheme) is { } record) return record.Instance == instance;
        using var own = Registry.CurrentUser.OpenSubKey($@"{_classes}\{scheme}");
        using var any = Registry.ClassesRoot.OpenSubKey(scheme);
        return own is null && any is null;
    }

    /// <summary>Открывает ли Windows файлы этим классом. Выбор пользователя в самой Windows главнее нашего, менять его нельзя.</summary>
    /// <param name="className">Класс.</param>
    /// <param name="extension">Расширение.</param>
    public bool IsDefault(string className, string extension)
    {
        using var choice = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{extension}\UserChoice");
        if (choice?.GetValue("ProgId") is string chosen) return chosen == className;
        using var key = Registry.CurrentUser.OpenSubKey($@"{_classes}\{extension}");
        return key?.GetValue(null) as string == className;
    }

    /// <summary>Вписывает тип или обновляет его.</summary>
    /// <param name="type">Тип.</param>
    /// <returns>Поменялось ли что-нибудь.</returns>
    public bool Apply(TypeRegistration type)
    {
        var classKey = $@"{_classes}\{type.ClassName}";
        var print = Fingerprint(type);
        using (var existing = Registry.CurrentUser.OpenSubKey(classKey))
        {
            if (existing is not null && Read(type.ClassName) is { } record && record.Print == print && (type.Extension is null || IsLinked(type))) return false;
        }

        // Сначала запись в списке: если что-то сорвётся на середине, убрать начатое всё равно получится.
        using (var list = Registry.CurrentUser.CreateSubKey(_list)) list.SetValue(type.ClassName, $"{instance}|{type.Extension}|{print}");
        Registry.CurrentUser.DeleteSubKeyTree(classKey, false);
        using (var key = Registry.CurrentUser.CreateSubKey(classKey))
        {
            key.SetValue(null, type.Extension is null ? "URL:" + type.Title : type.Title);
            if (type.Extension is null) key.SetValue("URL Protocol", string.Empty);
            using (var icon = key.CreateSubKey("DefaultIcon")) icon.SetValue(null, type.Icon);
            for (var i = 0; i < type.Commands.Count; i++)
            {
                using var verb = key.CreateSubKey(i == 0 ? @"shell\open" : $@"shell\open{i + 1}");
                if (type.Extension is not null) verb.SetValue(null, type.Commands[i].Title);
                using var command = verb.CreateSubKey("command");
                command.SetValue(null, type.Commands[i].Line);
            }
        }

        if (type.Extension is not null) Link(type.ClassName, type.Extension);
        return true;
    }

    /// <summary>Убирает всё вписанное этим экземпляром, кроме перечисленного.</summary>
    /// <param name="keep">Имена классов, которые остаются.</param>
    /// <returns>Поменялось ли что-нибудь.</returns>
    public bool RemoveExcept(IReadOnlySet<string> keep)
    {
        var changed = false;
        using var list = Registry.CurrentUser.OpenSubKey(_list, true);
        foreach (var name in list?.GetValueNames() ?? [])
        {
            if (name.Length == 0 || keep.Contains(name) || Read(name) is not { } record || record.Instance != instance) continue;
            Registry.CurrentUser.DeleteSubKeyTree($@"{_classes}\{name}", false);
            if (record.Extension.Length > 0) Unlink(name, record.Extension);
            list!.DeleteValue(name, false);
            changed = true;
        }

        return changed;
    }

    /// <summary>Все экземпляры, которые что-нибудь вписали. Нужно установщику.</summary>
    /// <param name="root">Ветка реестра.</param>
    public static IReadOnlyList<string> Instances(string root = "Software")
    {
        using var list = Registry.CurrentUser.OpenSubKey(root + @"\QuantumHub\FileTypes");
        return [.. (list?.GetValueNames() ?? []).Select(name => ((string)list!.GetValue(name)!).Split('|')[0]).Distinct()];
    }

    /// <summary>Говорит проводнику, что типы поменялись: иначе новые иконки появились бы только после перезагрузки.</summary>
    public static void NotifyExplorer() => SHChangeNotify(AssociationsChanged, 0, 0, 0);

    private (string Instance, string Extension, string Print)? Read(string className)
    {
        using var list = Registry.CurrentUser.OpenSubKey(_list);
        return (list?.GetValue(className) as string)?.Split('|') is [var owner, var extension, var print] ? (owner, extension, print) : null;
    }

    private bool IsLinked(TypeRegistration type)
    {
        using var programs = Registry.CurrentUser.OpenSubKey($@"{_classes}\{type.Extension}\{OpenWith}");
        return programs?.GetValueNames().Contains(type.ClassName) == true;
    }

    /// <summary>Добавляет класс в «Открыть с помощью», а программой по умолчанию делает, только если её ещё нет.</summary>
    private void Link(string className, string extension)
    {
        using var key = Registry.CurrentUser.CreateSubKey($@"{_classes}\{extension}");
        using (var programs = key.CreateSubKey(OpenWith)) programs.SetValue(className, string.Empty);
        using var merged = Registry.ClassesRoot.OpenSubKey(extension);
        if (string.IsNullOrEmpty(key.GetValue(null) as string) && string.IsNullOrEmpty(merged?.GetValue(null) as string)) key.SetValue(null, className);
    }

    private void Unlink(string className, string extension)
    {
        var path = $@"{_classes}\{extension}";
        using (var key = Registry.CurrentUser.OpenSubKey(path, true))
        {
            if (key is null) return;
            if (key.GetValue(null) as string == className) key.DeleteValue(string.Empty, false);
            using (var programs = key.OpenSubKey(OpenWith, true)) programs?.DeleteValue(className, false);
            using (var programs = key.OpenSubKey(OpenWith))
            {
                if (programs is { ValueCount: 0, SubKeyCount: 0 }) key.DeleteSubKey(OpenWith, false);
            }

            if (key.ValueCount > 0 || key.SubKeyCount > 0) return;
        }

        // Ключ создали мы, и больше в нём ничего нет.
        Registry.CurrentUser.DeleteSubKey(path, false);
    }

    private static string Fingerprint(TypeRegistration type)
    {
        var text = string.Join('\n', [type.Title, type.Icon, .. type.Commands.SelectMany(command => new[] { command.Title, command.Line })]);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);
}
