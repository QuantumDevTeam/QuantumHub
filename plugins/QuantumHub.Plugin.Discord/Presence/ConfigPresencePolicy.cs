using QuantumHub.Contracts.Plugin;

namespace QuantumHub.Plugin.Discord.Presence;

/// <summary>
/// Выбор пользователя, сохранённый в настройках плагина Discord: выключенные аппы (и их показ, и их сессии), своё время показа для каждого и
/// время по умолчанию. Читается один раз и перечитывается, только когда настройка меняется.
/// </summary>
public sealed class ConfigPresencePolicy : IPresencePolicy
{
    /// <summary>Ключ списка выключенных аппов.</summary>
    public const string DisabledKey = "disabledApps";

    /// <summary>Ключ своего времени показа: объект "id аппа": секунды.</summary>
    public const string DurationsKey = "appDurations";

    /// <summary>Ключ времени по умолчанию.</summary>
    public const string DefaultKey = "rotationSeconds";

    private readonly IPluginConfig _config;
    private readonly Lock _gate = new();
    private HashSet<string> _disabled = [];
    private Dictionary<string, double> _durations = [];
    private double _default;

    /// <summary>Создаёт и читает настройки.</summary>
    /// <param name="config">Настройки плагина.</param>
    public ConfigPresencePolicy(IPluginConfig config)
    {
        _config = config;
        Reload();
    }

    /// <summary>Перечитывает настройки, если изменилась одна из них.</summary>
    /// <param name="key">Изменившийся ключ.</param>
    /// <returns>Касалось ли это конвейера.</returns>
    public bool OnChanged(string key)
    {
        if (key is not (DisabledKey or DurationsKey or DefaultKey)) return false;
        Reload();
        return true;
    }

    private void Reload()
    {
        var disabled = _config.Get(DisabledKey, new List<string>()) ?? [];
        var durations = _config.Get(DurationsKey, new Dictionary<string, double>()) ?? [];
        var fallback = _config.Get(DefaultKey, 20d);
        lock (_gate)
        {
            _disabled = [.. disabled];
            _durations = durations;
            _default = fallback;
        }
    }

    /// <inheritdoc/>
    public bool IsEnabled(PresenceApp app) => IsEnabled(app.Id);

    /// <summary>Не выключен ли апп. Касается и его показа, и его сессии IPC.</summary>
    /// <param name="appId">Id аппа.</param>
    public bool IsEnabled(string appId)
    {
        lock (_gate) return !_disabled.Contains(appId);
    }

    /// <inheritdoc/>
    public TimeSpan DurationOf(PresenceApp app)
    {
        lock (_gate)
        {
            if (_durations.TryGetValue(app.Id, out var own) && own > 0) return TimeSpan.FromSeconds(own);
            return app.Duration ?? TimeSpan.FromSeconds(_default);
        }
    }

    /// <summary>Своё время показа аппа, если пользователь его задал.</summary>
    /// <param name="appId">Id аппа.</param>
    public double? OverrideOf(string appId)
    {
        lock (_gate) return _durations.TryGetValue(appId, out var own) && own > 0 ? own : null;
    }

    /// <summary>Включает или выключает апп.</summary>
    /// <param name="appId">Id аппа.</param>
    /// <param name="enabled">Новое значение.</param>
    public void SetEnabled(string appId, bool enabled)
    {
        List<string> next;
        lock (_gate)
        {
            if (enabled != _disabled.Contains(appId)) return;
            next = enabled ? _disabled.Where(id => id != appId).ToList() : [.. _disabled, appId];
        }

        _config.Set(DisabledKey, next);
    }

    /// <summary>Задаёт своё время показа.</summary>
    /// <param name="appId">Id аппа.</param>
    /// <param name="seconds">Секунды. <see langword="null"/> или 0 возвращает время, которое просит апп.</param>
    public void SetDuration(string appId, double? seconds)
    {
        Dictionary<string, double> next;
        lock (_gate)
        {
            next = new Dictionary<string, double>(_durations);
            if (seconds is > 0) next[appId] = seconds.Value;
            else if (!next.Remove(appId)) return;
        }

        _config.Set(DurationsKey, next);
    }
}
