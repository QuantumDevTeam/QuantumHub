namespace QuantumHub.Plugin.DiscordRemote;

/// <summary>Что удалось достать из поля scope.</summary>
/// <param name="Scopes">Разрешения по порядку, без повторов.</param>
/// <param name="ClientId">Client ID, если вставлена ссылка из генератора.</param>
/// <param name="RedirectUri">Redirect URI, если вставлена ссылка из генератора.</param>
public sealed record ParsedScopes(IReadOnlyList<string> Scopes, string? ClientId, string? RedirectUri);

/// <summary>
/// Разбирает scope в том виде, в каком их выдаёт Discord Developer Portal: ссылку из OAuth2 → URL Generator целиком,
/// строку <c>rpc+rpc.voice.read</c> из неё или просто список через пробел, запятую или с новой строки.
/// </summary>
public static class AppCredentials
{
    private static readonly char[] Separators = [' ', '+', ',', ';', '\n', '\r', '\t'];

    /// <summary>Разбирает текст.</summary>
    /// <param name="text">Что вставил пользователь.</param>
    public static ParsedScopes Parse(string? text)
    {
        var value = text?.Trim() ?? string.Empty;
        string? clientId = null;
        string? redirect = null;

        var query = value.IndexOf('?') is var at and >= 0 ? value[(at + 1)..] : value.Contains("scope=", StringComparison.Ordinal) ? value : null;
        if (query is not null)
        {
            var scope = string.Empty;
            foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = pair.Split('=', 2);
                var decoded = parts.Length > 1 ? Uri.UnescapeDataString(parts[1].Replace('+', ' ')) : string.Empty;
                switch (parts[0])
                {
                    case "scope": scope = decoded; break;
                    case "client_id": clientId = decoded; break;
                    case "redirect_uri": redirect = decoded; break;
                }
            }

            value = scope;
        }

        var scopes = value.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal).ToList();
        return new ParsedScopes(scopes, string.IsNullOrWhiteSpace(clientId) ? null : clientId, string.IsNullOrWhiteSpace(redirect) ? null : redirect);
    }
}
