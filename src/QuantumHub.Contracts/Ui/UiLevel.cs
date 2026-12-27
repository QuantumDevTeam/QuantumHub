// #<UNRV>
namespace QuantumHub.Contracts.Ui;

/// <summary>Цвет точки в строке состояния.</summary>
public static class UiLevel
{
    /// <summary>Работает.</summary>
    public const string Ok = "ok";
    /// <summary>Ждёт или подключается.</summary>
    public const string Busy = "busy";
    /// <summary>Нужно внимание пользователя.</summary>
    public const string Warning = "warning";
    /// <summary>Ошибка.</summary>
    public const string Error = "error";
    /// <summary>Выключено.</summary>
    public const string Off = "off";
}
