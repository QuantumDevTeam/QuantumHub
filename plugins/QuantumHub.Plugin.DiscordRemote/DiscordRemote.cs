using System.Text.Json.Nodes;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.DiscordRemote;

/// <summary>Что сделал пульт.</summary>
public enum RemoteOutcome
{
    /// <summary>Сделано прямой командой.</summary>
    Done,

    /// <summary>Делать было нечего.</summary>
    Nothing,

    /// <summary>Пришлось перезайти в канал.</summary>
    Rejoined,
}

/// <summary>
/// Действия пульта: мьют, звук, вход и выход из канала, демка. Знает о Discord ровно то, что собрал <see cref="VoiceTracker"/>,
/// а команды шлёт через свою сессию в ядре.
/// <para>
/// Свою демку Discord выключает командой TOGGLE_SCREENSHARE (scope rpc.screenshare.write), а сообщает о ней событием
/// SCREENSHARE_STATE_UPDATE (rpc.screenshare.read). Команда переключает, поэтому пульт шлёт её, только когда точно знает,
/// что демка идёт: иначе она открыла бы окно выбора экрана. Для чужой демки у Discord нет ни команды, ни события, поэтому
/// остаётся выйти из канала и сразу зайти обратно: это закрывает и чужую демку, и твою.
/// </para>
/// </summary>
/// <param name="session">Сессия в ядре.</param>
/// <param name="voice">Что известно о голосе.</param>
/// <param name="allowRejoin">Разрешено ли перезаходить в канал.</param>
public sealed class DiscordRemote(IRemoteSession session, VoiceTracker voice, Func<bool> allowRejoin)
{
    /// <summary>Показывает окно разрешения в Discord.</summary>
    public async Task AuthorizeAsync()
    {
        if (!voice.State.Connected) throw NotConnected();
        await session.AuthorizeAsync();
    }

    /// <summary>Переподключается к Discord.</summary>
    public Task ReconnectAsync() => session.ReconnectAsync();

    /// <summary>Микрофон.</summary>
    /// <param name="value">Новое значение. <see langword="null"/> переключает.</param>
    public async Task MuteAsync(bool? value)
    {
        var state = Ready();
        voice.ApplyVoice(await session.CommandAsync("SET_VOICE_SETTINGS", new JsonObject { ["mute"] = value ?? !state.Muted }));
    }

    /// <summary>Звук.</summary>
    /// <param name="value">Новое значение. <see langword="null"/> переключает.</param>
    public async Task DeafenAsync(bool? value)
    {
        var state = Ready();
        voice.ApplyVoice(await session.CommandAsync("SET_VOICE_SETTINGS", new JsonObject { ["deaf"] = value ?? !state.Deafened }));
    }

    /// <summary>Заходит в голосовой канал.</summary>
    /// <param name="channelId">Id канала.</param>
    public async Task JoinAsync(string channelId)
    {
        Ready();
        await SelectAsync(channelId);
    }

    /// <summary>Выходит из голосового канала.</summary>
    public async Task<RemoteOutcome> LeaveAsync()
    {
        if (Ready().Channel is null) return RemoteOutcome.Nothing;

        await SelectAsync(null);
        return RemoteOutcome.Done;
    }

    /// <summary>Выключает твою демку.</summary>
    public async Task<RemoteOutcome> StopStreamAsync()
    {
        var state = Ready();
        if (state.Streaming == false) return RemoteOutcome.Nothing;

        if (state.Streaming == true)
        {
            try
            {
                await session.CommandAsync("TOGGLE_SCREENSHARE");
                return RemoteOutcome.Done;
            }
            catch (RemoteException ex)
            {
                // Чаще всего у авторизации нет rpc.screenshare.write: остаётся перезайти.
                if (state.Channel is null) throw;
                if (!allowRejoin()) throw new RemoteException(Loc.T($"Discord не выключил демку: {ex.Message}", $"Discord did not stop the stream: {ex.Message}"));
            }
        }

        return await RejoinAsync((state.Channel ?? throw NotInChannel()).Id);
    }

    /// <summary>Перестаёт смотреть чужую демку.</summary>
    public async Task<RemoteOutcome> StopWatchingAsync() =>
        await RejoinAsync((Ready().Channel ?? throw NotInChannel()).Id);

    private async Task<RemoteOutcome> RejoinAsync(string channelId)
    {
        if (!allowRejoin())
            throw new RemoteException(Loc.T(
                "Discord не даёт сделать это напрямую, а перезаход в канал выключен в настройках пульта.",
                "Discord does not allow this directly, and rejoining the channel is off in the remote settings."));

        await SelectAsync(null);
        await SelectAsync(channelId);
        return RemoteOutcome.Rejoined;
    }

    private Task SelectAsync(string? channelId) =>
        session.CommandAsync("SELECT_VOICE_CHANNEL", new JsonObject { ["channel_id"] = channelId, ["force"] = true });

    private RemoteState Ready()
    {
        var state = voice.State;
        if (!state.Connected) throw NotConnected();
        if (!state.Authorized)
            throw new RemoteException(Loc.T("Нужна авторизация: нажми «Авторизовать» на странице пульта.", "Authorization is needed: press Authorize on the remote page."));
        return state;
    }

    private RemoteException NotConnected() =>
        new(voice.State.Status is { Length: > 0 } status ? status : Loc.T("Нет связи с Discord.", "No connection to Discord."));

    private static RemoteException NotInChannel() =>
        new(Loc.T("Ты не в голосовом канале.", "You are not in a voice channel."));
}
