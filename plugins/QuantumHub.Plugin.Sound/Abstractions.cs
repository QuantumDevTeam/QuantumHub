namespace QuantumHub.Plugin.Sound;

/// <summary>
/// Откуда взять звук. Формат — часть договорённости плагина-библиотеки с вызывающим:
/// <c>kind</c> выбирает поставщика, остальные поля он читает сам.
/// </summary>
/// <param name="Kind">"file" — файл на диске, "data" — звук в base64. Новые виды добавляются поставщиками.</param>
/// <param name="Path">Путь к файлу. Абсолютный или относительно папки данных этого плагина.</param>
/// <param name="DataBase64">Содержимое звукового файла в base64, можно с префиксом <c>data:audio/...;base64,</c>.</param>
public sealed record SoundSourceSpec(string? Kind = null, string? Path = null, string? DataBase64 = null);

/// <summary>Запрос <c>sound.play</c>.</summary>
/// <param name="Source">Что проиграть.</param>
/// <param name="Volume">Громкость этого звука в процентах от общей. По умолчанию 100.</param>
/// <param name="Loop">Повторять, пока звук не остановят или не начнётся другой.</param>
public sealed record PlaySoundRequest(SoundSourceSpec? Source = null, double? Volume = null, bool Loop = false);

/// <summary>Ответ <c>sound.play</c>.</summary>
/// <param name="Id">Id запущенного звука для <c>sound.stop</c>. Пусто, если звук не заиграл.</param>
/// <param name="Source">Понятное имя источника: путь к файлу или размер данных.</param>
/// <param name="Played">Зазвучало ли что-нибудь. <see langword="false"/>, когда звуки выключены в настройках.</param>
/// <param name="Reason">Почему не зазвучало, если <paramref name="Played"/> равно <see langword="false"/>.</param>
public sealed record PlaySoundResponse(string? Id, string Source, bool Played, string? Reason);

/// <summary>Запрос <c>sound.stop</c>.</summary>
/// <param name="Id">Что остановить. Пусто значит всё, что играет сейчас.</param>
public sealed record StopSoundRequest(string? Id = null);

/// <summary>Запрос <c>sound.beep</c>. Значения вне диапазона отвергаются.</summary>
/// <param name="Frequency">Частота в герцах, от 37 до 32767.</param>
/// <param name="DurationMs">Длительность в миллисекундах, от 1 до 10000.</param>
public sealed record BeepRequest(int Frequency = 880, int DurationMs = 200);

/// <summary>Настройки одного воспроизведения.</summary>
/// <param name="Gain">Громкость этого звука от 0 до 1. Общая громкость применяется отдельно, ко всему миксу.</param>
/// <param name="Loop">Повторять до остановки.</param>
public sealed record PlaybackSettings(double Gain, bool Loop);

/// <summary>Настройки системного бипа.</summary>
/// <param name="Frequency">Частота в герцах.</param>
/// <param name="DurationMs">Длительность в миллисекундах.</param>
public sealed record BeepSettings(int Frequency, int DurationMs);

/// <summary>
/// Готовый к чтению звук. Отдаёт поток, поэтому будущий проигрыватель сможет читать его по частям,
/// не загружая целиком в память.
/// </summary>
public interface ISoundSource
{
    /// <summary>Имя для журнала и ответа.</summary>
    string Name { get; }

    /// <summary>Открывает поток с данными. Поток закрывает вызывающий.</summary>
    /// <param name="token">Отмена открытия.</param>
    ValueTask<Stream> OpenAsync(CancellationToken token);
}

/// <summary>
/// Умеет делать <see cref="ISoundSource"/> из описания. Новый вид источника — новый поставщик,
/// существующие от этого не меняются.
/// </summary>
public interface ISoundSourceProvider
{
    /// <summary>Значение поля <see cref="SoundSourceSpec.Kind"/>, за которое отвечает поставщик.</summary>
    string Kind { get; }

    /// <summary>Проверяет описание и создаёт источник. Неверное описание — <see cref="QuantumHub.Contracts.Bus.HubCallException"/>.</summary>
    /// <param name="spec">Что просили.</param>
    /// <param name="token">Отмена.</param>
    ValueTask<ISoundSource> CreateAsync(SoundSourceSpec spec, CancellationToken token);
}

/// <summary>Проигрыватель со своим миксером: звуки не заменяют друг друга, а звучат вместе.</summary>
public interface IAudioOutput : IDisposable
{
    /// <summary>Общая громкость от 0 до 1. Меняется на лету, в том числе у уже играющих звуков.</summary>
    double MasterGain { get; set; }

    /// <summary>Начинает воспроизведение и возвращает управление, не дожидаясь конца.</summary>
    /// <param name="source">Что играть.</param>
    /// <param name="settings">Громкость этого звука и повтор.</param>
    /// <param name="token">Отмена подготовки.</param>
    ValueTask<IPlayback> PlayAsync(ISoundSource source, PlaybackSettings settings, CancellationToken token);

    /// <summary>Пищит системным динамиком. Как у <see cref="Console.Beep(int, int)"/>, прерывать нечем.</summary>
    /// <param name="settings">Частота и длительность.</param>
    /// <param name="token">Отмена до начала.</param>
    ValueTask BeepAsync(BeepSettings settings, CancellationToken token);

    /// <summary>Останавливает всё, что играет.</summary>
    void StopAll();
}

/// <summary>Запущенный звук.</summary>
public interface IPlayback
{
    /// <summary>Id для <c>sound.stop</c>.</summary>
    string Id { get; }

    /// <summary>Играет ли ещё. Становится <see langword="false"/>, когда файл доиграл, его остановили или выгрузили плагин.</summary>
    bool IsPlaying { get; }

    /// <summary>Останавливает этот звук. Остальные звуки продолжают играть.</summary>
    void Stop();
}
