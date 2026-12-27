// #<UNRV>
namespace QuantumHub.Plugin.MobileChatbox;

/// <summary>Ответ chatbox.state. Своя копия: общий с плагином Chatbox только JSON.</summary>
/// <param name="GameRunning">Запущен ли VRChat.</param>
/// <param name="Sending">Включена ли отправка.</param>
/// <param name="Status">Личный статус.</param>
/// <param name="Statuses">Сохранённые статусы.</param>
/// <param name="Preview">Что видно над головой.</param>
public sealed record ChatboxState(bool GameRunning, bool Sending, string Status, IReadOnlyList<string> Statuses, string Preview);
