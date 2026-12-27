using System.Text.Json.Nodes;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Discord.Presence;

/// <summary>
/// Позиция в профиле Discord. На одной позиции одновременно виден один апп, остальные ждут своей очереди в конвейере.
/// Значения совпадают с полем type активности Discord.
/// </summary>
public enum PresenceSlot
{
    /// <summary>«Играет в».</summary>
    Playing = 0,

    /// <summary>«Стримит». Discord требует ещё и ссылку на Twitch или YouTube.</summary>
    Streaming = 1,

    /// <summary>«Слушает».</summary>
    Listening = 2,

    /// <summary>«Смотрит».</summary>
    Watching = 3,

    /// <summary>«Соревнуется в».</summary>
    Competing = 5,
}

/// <summary>Имена позиций в API и их подписи.</summary>
public static class PresenceSlots
{
    /// <summary>Все позиции в порядке показа.</summary>
    public static readonly PresenceSlot[] All = [PresenceSlot.Playing, PresenceSlot.Streaming, PresenceSlot.Listening, PresenceSlot.Watching, PresenceSlot.Competing];

    /// <summary>Разбирает имя позиции из запроса.</summary>
    /// <param name="name">"playing", "streaming", "listening", "watching" или "competing". Пусто значит "playing".</param>
    /// <returns>Позиция.</returns>
    /// <exception cref="ArgumentException">Незнакомое имя.</exception>
    public static PresenceSlot Parse(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        null or "" or "playing" => PresenceSlot.Playing,
        "streaming" => PresenceSlot.Streaming,
        "listening" => PresenceSlot.Listening,
        "watching" => PresenceSlot.Watching,
        "competing" => PresenceSlot.Competing,
        _ => throw new ArgumentException(Loc.T(
            $"Позиция {name}: нужно playing, streaming, listening, watching или competing.",
            $"Slot {name}: use playing, streaming, listening, watching or competing.")),
    };

    /// <summary>Имя позиции для API.</summary>
    /// <param name="slot">Позиция.</param>
    public static string Name(PresenceSlot slot) => slot.ToString().ToLowerInvariant();

    /// <summary>Подпись для человека.</summary>
    /// <param name="slot">Позиция.</param>
    public static string Title(PresenceSlot slot) => slot switch
    {
        PresenceSlot.Playing => Loc.T("Играет", "Playing"),
        PresenceSlot.Streaming => Loc.T("Стримит", "Streaming"),
        PresenceSlot.Listening => Loc.T("Слушает", "Listening"),
        PresenceSlot.Watching => Loc.T("Смотрит", "Watching"),
        _ => Loc.T("Соревнуется", "Competing"),
    };
}

/// <summary>Запрос app.register.</summary>
/// <param name="Key">Имя аппа внутри плагина. Пусто значит "main". Один плагин может держать несколько аппов.</param>
/// <param name="Name">Имя для показа в списке.</param>
/// <param name="ClientId">Client ID приложения на discord.com/developers. От него Discord берёт название и картинки.</param>
/// <param name="Slot">Позиция: "playing", "listening", "watching", "competing" или "streaming".</param>
/// <param name="DurationSeconds">Сколько показывать в очереди с другими. Пусто значит как задано в плагине Discord.</param>
public sealed record PresenceRegistration(string? Key, string? Name, string ClientId, string? Slot = null, double? DurationSeconds = null);

/// <summary>Запрос app.update.</summary>
/// <param name="Key">Имя аппа внутри плагина.</param>
/// <param name="Activity">Активность в формате Discord: details, state, assets, timestamps, buttons. Поле type задаёт позиция.</param>
public sealed record PresenceUpdate(string? Key, JsonObject? Activity);

/// <summary>Запрос app.clear и app.unregister.</summary>
/// <param name="Key">Имя аппа внутри плагина.</param>
public sealed record PresenceKeyRequest(string? Key);

/// <summary>Зарегистрированный апп.</summary>
/// <param name="Id">Полный id: плагин и имя аппа через "/".</param>
/// <param name="Owner">Id плагина или клиента, который его зарегистрировал. Его заполняет хаб, подделать нельзя.</param>
/// <param name="Name">Имя для показа.</param>
/// <param name="ClientId">Client ID приложения Discord.</param>
/// <param name="Slot">Позиция.</param>
/// <param name="Duration">Сколько просит показывать сам апп.</param>
/// <param name="Activity">Что показывать сейчас. <see langword="null"/>, пока аппу нечего сказать: тогда его очередь пропускается.</param>
/// <param name="Order">Порядок регистрации: по нему идёт очередь.</param>
public sealed record PresenceApp(string Id, string Owner, string Name, string ClientId, PresenceSlot Slot, TimeSpan? Duration, JsonObject? Activity, long Order)
{
    /// <summary>Имя аппа по умолчанию.</summary>
    public const string DefaultKey = "main";

    /// <summary>Полный id аппа.</summary>
    /// <param name="owner">Владелец.</param>
    /// <param name="key">Имя внутри владельца.</param>
    public static string MakeId(string owner, string? key) => $"{owner}/{(string.IsNullOrWhiteSpace(key) ? DefaultKey : key.Trim())}";
}

/// <summary>Апп в списке apps.list и на странице плагина.</summary>
/// <param name="Id">Полный id.</param>
/// <param name="Owner">Кто зарегистрировал.</param>
/// <param name="Name">Имя.</param>
/// <param name="ClientId">Client ID.</param>
/// <param name="Slot">Позиция.</param>
/// <param name="Enabled">Не выключен ли он в плагине Discord.</param>
/// <param name="HasActivity">Есть ли ему что показать.</param>
/// <param name="Showing">Виден ли он в Discord прямо сейчас.</param>
/// <param name="DurationSeconds">Сколько он держит позицию с учётом настроек плагина Discord.</param>
/// <param name="RequestedSeconds">Сколько просит сам апп.</param>
/// <param name="Connection">Состояние соединения с Discord для его Client ID.</param>
/// <param name="Details">Первая строка активности.</param>
/// <param name="State">Вторая строка активности.</param>
public sealed record PresenceAppView(
    string Id,
    string Owner,
    string Name,
    string ClientId,
    string Slot,
    bool Enabled,
    bool HasActivity,
    bool Showing,
    double DurationSeconds,
    double? RequestedSeconds,
    string Connection,
    string? Details,
    string? State);

/// <summary>Позиция в конвейере: кто на ней и кто ждёт.</summary>
/// <param name="Slot">Позиция.</param>
/// <param name="Current">Id аппа, который на ней сейчас.</param>
/// <param name="RemainingSeconds">Сколько ему осталось, если его ждут другие.</param>
/// <param name="Waiting">Id аппов в очереди за ним по порядку.</param>
public sealed record PresenceSlotView(string Slot, string Current, double? RemainingSeconds, IReadOnlyList<string> Waiting);

/// <summary>Ответ apps.list и тело события discord.presence.changed.</summary>
/// <param name="Enabled">Включён ли показ вообще.</param>
/// <param name="Apps">Аппы в порядке регистрации.</param>
/// <param name="Slots">Занятые позиции.</param>
public sealed record PresenceSnapshot(bool Enabled, IReadOnlyList<PresenceAppView> Apps, IReadOnlyList<PresenceSlotView> Slots);
