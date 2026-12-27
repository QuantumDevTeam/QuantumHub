// #<UNRV>
namespace QuantumHub.Contracts.Plugin;

/// <summary>Методы, которыми плагин получает свои файлы и ссылки. Что именно он открывает, объявлено в манифесте.</summary>
public static class OpenMethods
{
    /// <summary>Открыли файл плагина. Тело: <c>FileOpenRequest</c>.</summary>
    public const string File = "file.open";

    /// <summary>Открыли ссылку плагина. Тело: <c>SchemeOpenRequest</c>. Ссылка могла прийти с любого сайта.</summary>
    public const string Scheme = "scheme.open";
}
