using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Sound;

/// <summary>Находит поставщика по <see cref="SoundSourceSpec.Kind"/>.</summary>
public sealed class SoundSourceRegistry
{
    private readonly Dictionary<string, ISoundSourceProvider> _providers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Добавляет поставщика. Один вид источника — один поставщик.</summary>
    /// <param name="provider">Поставщик.</param>
    /// <returns>Тот же реестр, чтобы вызовы шли цепочкой.</returns>
    /// <exception cref="ArgumentException">Такой вид уже зарегистрирован.</exception>
    public SoundSourceRegistry Add(ISoundSourceProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (!_providers.TryAdd(provider.Kind, provider))
            throw new ArgumentException($"A source provider for \"{provider.Kind}\" is already registered.", nameof(provider));
        return this;
    }

    /// <summary>Создаёт источник описанного вида.</summary>
    /// <param name="spec">Что просили.</param>
    /// <param name="token">Отмена.</param>
    /// <exception cref="HubCallException">Вид не указан, неизвестен или описание неверное.</exception>
    public ValueTask<ISoundSource> CreateAsync(SoundSourceSpec? spec, CancellationToken token)
    {
        if (spec is null || string.IsNullOrWhiteSpace(spec.Kind))
            throw new HubCallException(StatusCode.InvalidArgument,
                Loc.T("Нужен источник звука: kind = \"file\" или \"data\".", "A sound source is required: kind = \"file\" or \"data\"."));

        if (!_providers.TryGetValue(spec.Kind, out var provider))
            throw new HubCallException(StatusCode.InvalidArgument,
                Loc.T($"Неизвестный вид источника \"{spec.Kind}\".", $"Unknown sound source kind \"{spec.Kind}\"."));

        return provider.CreateAsync(spec, token);
    }
}

/// <summary>Звук из WAV-файла. Относительный путь считается от папки данных плагина.</summary>
public sealed class FileSoundSourceProvider(string baseDirectory) : ISoundSourceProvider
{
    /// <inheritdoc/>
    public string Kind => "file";

    /// <inheritdoc/>
    public ValueTask<ISoundSource> CreateAsync(SoundSourceSpec spec, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(spec.Path))
            throw new HubCallException(StatusCode.InvalidArgument,
                Loc.T("Для источника \"file\" нужен путь.", "A path is required for the \"file\" source."));

        var path = Path.IsPathRooted(spec.Path) ? spec.Path : Path.Combine(baseDirectory, spec.Path);
        path = Path.GetFullPath(path);

        if (!File.Exists(path))
            throw new HubCallException(StatusCode.NotFound,
                Loc.T($"Файл не найден: {path}", $"File not found: {path}"));

        return ValueTask.FromResult<ISoundSource>(new FileSoundSource(path));
    }
}

/// <summary>Звук, переданный прямо в запросе: звуковой файл в base64. Поток наружу не нужен.</summary>
public sealed class DataSoundSourceProvider : ISoundSourceProvider
{
    /// <summary>Больше этого объёма данные не принимаются: запрос не должен съесть память хаба.</summary>
    public const int MaxBytes = 32 * 1024 * 1024;

    private const string DataUrlPrefix = "data:";

    /// <inheritdoc/>
    public string Kind => "data";

    /// <inheritdoc/>
    public ValueTask<ISoundSource> CreateAsync(SoundSourceSpec spec, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(spec.DataBase64))
            throw new HubCallException(StatusCode.InvalidArgument,
                Loc.T("Для источника \"data\" нужны данные в base64.", "Base64 data is required for the \"data\" source."));

        var text = spec.DataBase64.Trim();
        if (text.StartsWith(DataUrlPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var comma = text.IndexOf(',');
            if (comma < 0)
                throw new HubCallException(StatusCode.InvalidArgument,
                    Loc.T("В data-ссылке нет запятой перед данными.", "The data URL has no comma before the data."));
            text = text[(comma + 1)..];
        }

        byte[] data;
        try
        {
            data = Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            throw new HubCallException(StatusCode.InvalidArgument,
                Loc.T("Данные звука — не корректный base64.", "The sound data is not valid base64."));
        }

        if (data.Length == 0)
            throw new HubCallException(StatusCode.InvalidArgument,
                Loc.T("Пустые данные звука.", "The sound data is empty."));

        if (data.Length > MaxBytes)
            throw new HubCallException(StatusCode.InvalidArgument,
                Loc.T($"Данные звука больше {MaxBytes} байт.", $"The sound data is larger than {MaxBytes} bytes."));

        return ValueTask.FromResult<ISoundSource>(new DataSoundSource(data));
    }
}

/// <summary>Файл на диске. Проверка существования осталась у поставщика.</summary>
internal sealed class FileSoundSource(string path) : ISoundSource
{
    public string Name => path;

    public ValueTask<Stream> OpenAsync(CancellationToken token) =>
        ValueTask.FromResult<Stream>(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan));
}

/// <summary>Данные в памяти. Каждое открытие отдаёт новый поток над одними и теми же байтами.</summary>
internal sealed class DataSoundSource(byte[] data) : ISoundSource
{
    public string Name => Loc.T($"данные ({data.Length} байт)", $"data ({data.Length} bytes)");

    public ValueTask<Stream> OpenAsync(CancellationToken token) =>
        ValueTask.FromResult<Stream>(new MemoryStream(data, writable: false));
}
