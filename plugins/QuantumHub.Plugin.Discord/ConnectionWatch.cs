namespace QuantumHub.Plugin.Discord;

/// <summary>Что случилось со связью с Discord в целом.</summary>
public enum ConnectionChange
{
    /// <summary>Ничего, о чём стоит сообщать.</summary>
    None,

    /// <summary>Discord появился: подключилась первая сессия.</summary>
    Connected,

    /// <summary>Discord пропал: отключилась последняя сессия, хотя аппы хотели быть подключены.</summary>
    Disconnected,
}

/// <summary>
/// Решает, когда сказать человеку, что Discord подключился или пропал. Сообщает один раз на весь Discord, а не на каждый
/// апп: аппов много, а Discord один. Молчит, когда связь пропала по воле человека (апп или автоподключение выключены) или
/// потому, что апп закрыт, и не сообщает о том, что уже было при запуске хаба.
/// </summary>
public sealed class ConnectionWatch
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, bool> _connected = [];
    private bool? _any;

    /// <summary>Учитывает новое состояние сессии.</summary>
    /// <param name="id">Id аппа.</param>
    /// <param name="connected">Подключена ли его сессия.</param>
    /// <param name="wanted">Хочет ли хоть один апп быть подключённым прямо сейчас.</param>
    /// <returns>Что сообщить.</returns>
    public ConnectionChange Observe(string id, bool connected, bool wanted)
    {
        lock (_gate)
        {
            _connected[id] = connected;
            return Settle(wanted);
        }
    }

    /// <summary>Сессия закрыта вместе с аппом. Это не потеря связи, поэтому ничего не сообщается.</summary>
    /// <param name="id">Id аппа.</param>
    public void Forget(string id)
    {
        lock (_gate)
        {
            if (!_connected.Remove(id)) return;
            if (_any is not null) _any = _connected.Values.Any(value => value);
        }
    }

    private ConnectionChange Settle(bool wanted)
    {
        var any = _connected.Values.Any(value => value);
        var before = _any;
        _any = any;

        // Первое состояние только запоминается: Discord, запущенный раньше хаба, новостью не является.
        if (before is null || before == any) return ConnectionChange.None;
        if (any) return ConnectionChange.Connected;
        return wanted ? ConnectionChange.Disconnected : ConnectionChange.None;
    }
}
