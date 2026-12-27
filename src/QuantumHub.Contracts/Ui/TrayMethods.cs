// #<UNRV>
namespace QuantumHub.Contracts.Ui;

/// <summary>Методы, которые реализует плагин с пунктом трея типа "list".</summary>
public static class TrayMethods
{
    /// <summary>
    /// Отдаёт строки меню: JSON-массив из <c>{ "id", "title", "checked" }</c>. <c>checked</c> нужен только строкам с галочкой.
    /// Меню ждёт ответа недолго, поэтому отвечать надо из памяти.
    /// </summary>
    public const string Items = "tray.items";

    /// <summary>Пользователь нажал строку. Тело: <see cref="Proto.TrayRunRequest"/>.</summary>
    public const string Run = "tray.run";
}
