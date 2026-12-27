// #<UNRV>
namespace QuantumHub.Opener;

/// <summary>Что открыть и кому это отдать.</summary>
/// <param name="Plugin">Id плагина.</param>
/// <param name="Instance">Экземпляр хаба.</param>
/// <param name="IsUrl">Ссылка, а не файл.</param>
/// <param name="Target">Файл или ссылка.</param>
public sealed record OpenRequest(string Plugin, string Instance, bool IsUrl, string Target)
{
    /// <summary>
    /// Разбирает командную строку: <c>--plugin id [--instance имя] --file путь</c> или <c>--url ссылка</c>.
    /// Файл или ссылка всегда последние: ссылку пишет чужой сайт, и дописать после неё свой аргумент он не должен.
    /// </summary>
    /// <param name="args">Аргументы.</param>
    /// <param name="defaultInstance">Экземпляр, если он не указан.</param>
    /// <returns>Запрос или null, если строка неправильная.</returns>
    public static OpenRequest? Parse(string[] args, string defaultInstance)
    {
        if (args.Length < 4 || args[0] != "--plugin") return null;
        var (instance, next) = args[2] == "--instance" && args.Length > 4 ? (args[3], 4) : (defaultInstance, 2);
        if (args.Length != next + 2 || args[next] is not ("--file" or "--url")) return null;
        return new OpenRequest(args[1], instance, args[next] == "--url", args[next + 1]);
    }
}
