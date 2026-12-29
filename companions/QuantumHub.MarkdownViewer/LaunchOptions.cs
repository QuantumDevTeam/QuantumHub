// #<UNRV>
namespace QuantumHub.MarkdownViewer;

/// <summary>С чем запустили программу.</summary>
/// <param name="File">Полный путь к документу, если он задан.</param>
/// <param name="Paths">Где лежат данные программы.</param>
/// <param name="IsQuiet">Не забирать фокус: нужно только для проверок.</param>
internal sealed record LaunchOptions(string? File, ViewerPaths Paths, bool IsQuiet)
{
    /// <summary>Оформление, которое пользователь выбрал в хабе.</summary>
    public HubLook Look { get; } = HubLook.Load(HubLook.Default);

    /// <summary>
    /// Разбирает аргументы: <c>[--data папка] [--quiet] [файл]</c>. Файл всегда последний. Проводник передаёт полный путь,
    /// поэтому имя файла за аргумент не сойдёт.
    /// </summary>
    /// <param name="arguments">Аргументы без имени программы.</param>
    public static LaunchOptions Parse(IReadOnlyList<string> arguments)
    {
        var (data, quiet, at) = ((string?)null, false, 0);
        for (; at < arguments.Count; at++)
        {
            if (arguments[at] == "--quiet") quiet = true;
            else if (arguments[at] == "--data" && at + 1 < arguments.Count) data = Path.GetFullPath(arguments[++at]);
            else break;
        }

        return new LaunchOptions(at < arguments.Count ? Path.GetFullPath(arguments[at]) : null, new ViewerPaths(data ?? ViewerPaths.Default), quiet);
    }
}
