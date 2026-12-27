using System.Text.Json.Nodes;

namespace QuantumHub.Plugin.DiscordStatus;

/// <summary>Настройки статуса.</summary>
/// <param name="ClientId">Client ID приложения Discord. От него Discord берёт название и картинки.</param>
/// <param name="Slot">Позиция: playing, listening, watching или competing.</param>
/// <param name="Details">Первая строка.</param>
/// <param name="State">Вторая строка.</param>
/// <param name="LargeImage">Большая картинка: имя ассета приложения или ссылка.</param>
/// <param name="LargeText">Подсказка к большой картинке.</param>
/// <param name="SmallImage">Маленькая картинка.</param>
/// <param name="SmallText">Подсказка к маленькой картинке.</param>
/// <param name="ShowElapsed">Показывать, сколько прошло с запуска.</param>
/// <param name="DurationSeconds">Сколько держать позицию, если на ней ждут другие. 0 значит как в плагине Discord.</param>
public sealed record StatusOptions(
    string ClientId,
    string Slot = "playing",
    string Details = "",
    string State = "",
    string LargeImage = "",
    string LargeText = "",
    string SmallImage = "",
    string SmallText = "",
    bool ShowElapsed = true,
    double DurationSeconds = 0);

/// <summary>Переводит настройки в активность Discord. Только данные, без хаба и Discord, поэтому легко проверяется.</summary>
public static class StatusActivity
{
    /// <summary>Discord не принимает строки короче двух символов.</summary>
    private const int MinLength = 2;

    /// <summary>И длиннее 128.</summary>
    private const int MaxLength = 128;

    /// <summary>Строит активность.</summary>
    /// <param name="options">Настройки.</param>
    /// <param name="started">С какого момента считать прошедшее время.</param>
    /// <returns>Активность или <see langword="null"/>, если показывать нечего.</returns>
    public static JsonObject? Build(StatusOptions options, DateTimeOffset started)
    {
        var details = Clean(options.Details);
        var state = Clean(options.State);
        if (details is null && state is null) return null;

        var activity = new JsonObject();
        if (details is not null) activity["details"] = details;
        if (state is not null) activity["state"] = state;

        var assets = new JsonObject();
        Put(assets, "large_image", options.LargeImage);
        Put(assets, "large_text", Clean(options.LargeText));
        Put(assets, "small_image", options.SmallImage);
        Put(assets, "small_text", Clean(options.SmallText));
        if (assets.Count > 0) activity["assets"] = assets;

        if (options.ShowElapsed) activity["timestamps"] = new JsonObject { ["start"] = started.ToUnixTimeSeconds() };
        return activity;
    }

    private static string? Clean(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length == 0) return null;
        if (trimmed.Length < MinLength) trimmed = trimmed.PadRight(MinLength);
        return trimmed.Length > MaxLength ? trimmed[..MaxLength] : trimmed;
    }

    private static void Put(JsonObject target, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) target[key] = value.Trim();
    }
}
