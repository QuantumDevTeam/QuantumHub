using System.Text.Json.Nodes;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.DiscordRemote;

/// <summary>Участник голосового канала.</summary>
/// <param name="Id">Id пользователя.</param>
/// <param name="Name">Имя на сервере или имя пользователя.</param>
/// <param name="Muted">Микрофон выключен: сам или сервером.</param>
/// <param name="Deafened">Звук выключен: сам или сервером.</param>
/// <param name="Speaking">Говорит прямо сейчас.</param>
public sealed record RemoteMember(string Id, string Name, bool Muted, bool Deafened, bool Speaking);

/// <summary>Голосовой канал.</summary>
/// <param name="Id">Id канала.</param>
/// <param name="Name">Название.</param>
/// <param name="GuildId">Id сервера. Пусто в личных звонках.</param>
/// <param name="GuildName">Название сервера.</param>
/// <param name="Members">Участники.</param>
public sealed record RemoteChannel(string Id, string Name, string? GuildId, string? GuildName, IReadOnlyList<RemoteMember> Members);

/// <summary>Всё, что пульт знает о Discord. Ответ remote.state и тело события discord.remote.changed.</summary>
/// <param name="Connected">Есть ли связь с Discord.</param>
/// <param name="Authorized">Можно ли управлять голосом.</param>
/// <param name="User">Имя пользователя.</param>
/// <param name="UserId">Его id.</param>
/// <param name="Muted">Микрофон выключен.</param>
/// <param name="Deafened">Звук выключен.</param>
/// <param name="Channel">Голосовой канал.</param>
/// <param name="VoiceState">Состояние голосового соединения, например VOICE_CONNECTED.</param>
/// <param name="PingMs">Последний пинг голосового сервера.</param>
/// <param name="AveragePingMs">Средний пинг.</param>
/// <param name="Streaming">Идёт ли твоя демка. <see langword="null"/>, пока Discord об этом не сообщил.</param>
/// <param name="Status">Что происходит, для человека.</param>
/// <param name="StreamPid">Игра, которую показывает демка. <see langword="null"/>, если это экран, обычное окно или демки нет.</param>
/// <param name="NeedsAuthorization">Discord подключён, но без авторизации пультом не управлять.</param>
public sealed record RemoteState(
    bool Connected = false,
    bool Authorized = false,
    string? User = null,
    string? UserId = null,
    bool Muted = false,
    bool Deafened = false,
    RemoteChannel? Channel = null,
    string? VoiceState = null,
    double? PingMs = null,
    double? AveragePingMs = null,
    bool? Streaming = null,
    string Status = "",
    bool NeedsAuthorization = false,
    // #<UNRV>
    int? StreamPid = null);

/// <summary>
/// Собирает картину голоса из событий Discord: мьют, канал, участники, кто говорит, пинг и демка. После каждой авторизации
/// подписывается заново и перечитывает всё, а подписки на канал переносит, когда ты переходишь в другой.
/// </summary>
/// <param name="session">Сессия в ядре.</param>
/// <param name="log">Журнал.</param>
public sealed class VoiceTracker(IRemoteSession session, Action<string> log)
{
    /// <summary>События, на которые пульт подписан всегда.</summary>
    public static readonly string[] GlobalEvents = ["VOICE_SETTINGS_UPDATE", "VOICE_CHANNEL_SELECT", "VOICE_CONNECTION_STATUS", "SCREENSHARE_STATE_UPDATE"];

    /// <summary>События канала, в котором ты сейчас.</summary>
    public static readonly string[] ChannelEvents = ["VOICE_STATE_CREATE", "VOICE_STATE_UPDATE", "VOICE_STATE_DELETE", "SPEAKING_START", "SPEAKING_STOP"];

    private readonly Lock _gate = new();
    private readonly HashSet<string> _speaking = [];
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private RemoteState _state = new();
    private string? _subscribedChannel;

    /// <summary>Текущее состояние.</summary>
    public RemoteState State
    {
        get
        {
            lock (_gate) return _state;
        }
    }

    /// <summary>Состояние изменилось.</summary>
    public event Action? Changed;

    /// <summary>Нет сессии вовсе: например, не указан Client ID.</summary>
    /// <param name="status">Почему.</param>
    public void Reset(string status)
    {
        lock (_gate)
        {
            _speaking.Clear();
            _subscribedChannel = null;
        }

        Update(_ => new RemoteState(Status: status));
    }

    /// <summary>Сменилось состояние сессии в ядре.</summary>
    /// <param name="core">Состояние.</param>
    /// <returns>Задача начальной загрузки, если только что прошла авторизация.</returns>
    public Task OnSessionAsync(CoreSession core)
    {
        var before = State;
        Update(state => core.Connected
            ? state with
            {
                Connected = true, Authorized = core.Authorized, User = core.User, UserId = core.UserId, Status = core.Status ?? string.Empty,
                NeedsAuthorization = core.NeedsAuthorization && !core.Authorized,
            }
            : new RemoteState(Status: core.Status ?? string.Empty));

        return core.Authorized && !before.Authorized ? InitializeAsync() : Task.CompletedTask;
    }

    /// <summary>Подписывается и читает голос и канал. Подписка без нужного scope не мешает остальному.</summary>
    public async Task InitializeAsync()
    {
        foreach (var name in GlobalEvents)
        {
            try
            {
                await session.SubscribeAsync(name);
            }
            catch (RemoteException ex)
            {
                log(Loc.T($"Discord не дал подписаться на {name}: {ex.Message}", $"Discord refused the subscription to {name}: {ex.Message}"));
            }
        }

        try
        {
            ApplyVoice(await session.CommandAsync("GET_VOICE_SETTINGS"));
            await RefreshChannelAsync();
        }
        catch (RemoteException ex)
        {
            log(ex.Message);
        }
    }

    /// <summary>Событие Discord из сессии пульта.</summary>
    /// <param name="name">Имя.</param>
    /// <param name="data">Данные.</param>
    /// <returns>Задача, если для ответа надо спросить Discord.</returns>
    public Task OnEventAsync(string name, JsonNode? data)
    {
        switch (name)
        {
            case "VOICE_SETTINGS_UPDATE":
                ApplyVoice(data);
                break;
            case "VOICE_CONNECTION_STATUS":
                Update(state => state with
                {
                    VoiceState = Text(data?["state"]),
                    PingMs = Number(data?["last_ping"]),
                    AveragePingMs = Number(data?["average_ping"]),
                });
                break;
            case "SCREENSHARE_STATE_UPDATE":
                // #<UNRV>
                if (data?["active"] is JsonValue active && active.TryGetValue<bool>(out var live))
                    Update(state => state with { Streaming = live, StreamPid = live && Number(data["pid"]) is { } pid and > 0 ? (int)pid : null });
                break;
            case "VOICE_CHANNEL_SELECT" or "VOICE_STATE_CREATE" or "VOICE_STATE_UPDATE" or "VOICE_STATE_DELETE":
                return RefreshSafelyAsync();
            case "SPEAKING_START" or "SPEAKING_STOP":
                ApplySpeaking(Text(data?["user_id"]), name == "SPEAKING_START");
                break;
        }

        return Task.CompletedTask;
    }

    /// <summary>Ответ SET_VOICE_SETTINGS и GET_VOICE_SETTINGS уже несёт новое состояние.</summary>
    /// <param name="data">Данные ответа.</param>
    public void ApplyVoice(JsonNode? data)
    {
        if (data is null) return;
        Update(state => state with
        {
            Muted = Flag(data["mute"]) ?? state.Muted,
            Deafened = Flag(data["deaf"]) ?? state.Deafened,
        });
    }

    private async Task RefreshSafelyAsync()
    {
        try
        {
            await RefreshChannelAsync();
        }
        catch (RemoteException ex)
        {
            log(Loc.T($"Не удалось прочитать канал: {ex.Message}", $"Could not read the channel: {ex.Message}"));
        }
    }

    /// <summary>Перечитывает канал. События приходят пачками, поэтому чтения идут по одному.</summary>
    public async Task RefreshChannelAsync()
    {
        await _refresh.WaitAsync();
        try
        {
            var data = await session.CommandAsync("GET_SELECTED_VOICE_CHANNEL");
            var id = Text(data?["id"]);

            string? previous;
            lock (_gate) previous = _subscribedChannel;
            if (id != previous)
            {
                lock (_gate)
                {
                    _speaking.Clear();
                    _subscribedChannel = id;
                }

                if (previous is not null) await SwitchChannelEventsAsync(unsubscribe: true, previous);
                if (id is not null) await SwitchChannelEventsAsync(unsubscribe: false, id);
            }

            if (id is null)
            {
                Update(state => state with { Channel = null, VoiceState = null, PingMs = null, AveragePingMs = null });
                return;
            }

            var guildId = Text(data?["guild_id"]);
            var known = State.Channel;
            var guildName = id == known?.Id ? known.GuildName : await ReadGuildNameAsync(guildId);
            var members = new List<RemoteMember>();
            foreach (var voice in data?["voice_states"]?.AsArray() ?? [])
            {
                var userId = Text(voice?["user"]?["id"]);
                if (userId is null) continue;

                var name = Text(voice?["nick"]) ?? Text(voice?["user"]?["global_name"]) ?? Text(voice?["user"]?["username"]) ?? userId;
                var state = voice?["voice_state"];
                var muted = Flag(state?["mute"]) == true || Flag(state?["self_mute"]) == true;
                var deafened = Flag(state?["deaf"]) == true || Flag(state?["self_deaf"]) == true;
                lock (_gate) members.Add(new RemoteMember(userId, name, muted, deafened, _speaking.Contains(userId)));
            }

            var channel = new RemoteChannel(id, Text(data?["name"]) ?? id, guildId, guildName, members);
            Update(state => state with { Channel = channel });
        }
        finally
        {
            _refresh.Release();
        }
    }

    private async Task SwitchChannelEventsAsync(bool unsubscribe, string channelId)
    {
        foreach (var name in ChannelEvents)
        {
            var arguments = new JsonObject { ["channel_id"] = channelId };
            try
            {
                await (unsubscribe ? session.UnsubscribeAsync(name, arguments) : session.SubscribeAsync(name, arguments));
            }
            catch (RemoteException ex)
            {
                log(Loc.T($"Подписка на {name}: {ex.Message}", $"Subscription to {name}: {ex.Message}"));
            }
        }
    }

    private async Task<string?> ReadGuildNameAsync(string? guildId)
    {
        if (guildId is null) return null;
        try
        {
            return Text((await session.CommandAsync("GET_GUILD", new JsonObject { ["guild_id"] = guildId }))?["name"]);
        }
        catch (RemoteException)
        {
            return null; // Название сервера не стоит потери всего канала.
        }
    }

    private void ApplySpeaking(string? userId, bool speaking)
    {
        if (userId is null) return;
        Update(state =>
        {
            if (speaking) _speaking.Add(userId);
            else _speaking.Remove(userId);

            return state.Channel is not { } channel
                ? state
                : state with { Channel = channel with { Members = channel.Members.Select(member => member with { Speaking = _speaking.Contains(member.Id) }).ToList() } };
        });
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static bool? Flag(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : null;

    private static double? Number(JsonNode? node) => node is not JsonValue value ? null
        : value.TryGetValue<double>(out var number) ? number
        : value.TryGetValue<long>(out var whole) ? whole
        : value.TryGetValue<int>(out var small) ? small
        : null;

    private void Update(Func<RemoteState, RemoteState> change)
    {
        lock (_gate)
        {
            var next = change(_state);
            if (next == _state) return;
            _state = next;
        }

        Changed?.Invoke();
    }
}
