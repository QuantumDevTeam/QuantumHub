// #<UNRV>
namespace QuantumHub.Plugin.Icons;

/// <summary>Имя иконки в хранилище: <c>icons:источник/имя</c>.</summary>
/// <param name="Source">Группа общего набора, <see cref="MySource"/> или id плагина.</param>
/// <param name="Name">Имя внутри источника.</param>
public sealed record IconRef(string Source, string Name)
{
    /// <summary>С чего начинается имя. Без этого слова строка означает ресурс плагина.</summary>
    public const string Prefix = "icons:";

    /// <summary>Источник картинок пользователя.</summary>
    public const string MySource = "my";

    /// <summary>Разбирает имя.</summary>
    /// <param name="text">Текст из манифеста или настроек.</param>
    /// <returns>Имя или null, если это не имя из хранилища.</returns>
    public static IconRef? Parse(string text)
    {
        if (!text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var parts = text[Prefix.Length..].Split('/');
        return parts is [{ Length: > 0 } source, { Length: > 0 } name] ? new IconRef(source, name) : null;
    }

    /// <summary>Имя целиком.</summary>
    public override string ToString() => $"{Prefix}{Source}/{Name}";
}
