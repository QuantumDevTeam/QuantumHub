// #<UNRV>
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Icons;

/// <summary>
/// Общий набор. Сами символы берутся из шрифта, который уже есть в Windows, поэтому картинок в плагине нет.
/// Имена менять нельзя: на них ссылаются манифесты чужих плагинов.
/// </summary>
public static class CommonIcons
{
    /// <summary>Цвет плитки. Он один на весь набор: в списке иконки различаются рисунком, а не пестрят. Виден и на светлом, и на тёмном фоне.</summary>
    public const int Tile = 0x565B64;

    /// <summary>Весь набор на языке хаба.</summary>
    public static IReadOnlyList<CommonIcon> All =>
    [
        new("music/note", Loc.T("Нота", "Note"), 0xE8D6),
        new("music/play", Loc.T("Играть", "Play"), 0xE768),
        new("music/pause", Loc.T("Пауза", "Pause"), 0xE769),
        new("music/next", Loc.T("Дальше", "Next"), 0xE893),
        new("music/previous", Loc.T("Назад", "Previous"), 0xE892),

        new("sound/volume", Loc.T("Громкость", "Volume"), 0xE767),
        new("sound/mute", Loc.T("Без звука", "Muted"), 0xE74F),
        new("sound/mic", Loc.T("Микрофон", "Microphone"), 0xE720),
        new("sound/headphones", Loc.T("Наушники", "Headphones"), 0xE7F6),
        new("sound/speakers", Loc.T("Колонки", "Speakers"), 0xE7F5),

        new("media/video", Loc.T("Видео", "Video"), 0xE714),
        new("media/camera", Loc.T("Камера", "Camera"), 0xE722),
        new("media/picture", Loc.T("Картинка", "Picture"), 0xE8B9),
        new("media/record", Loc.T("Запись", "Record"), 0xE7C8),
        new("media/screen", Loc.T("Экран", "Screen"), 0xE7F4),

        new("chat/message", Loc.T("Сообщение", "Message"), 0xE8BD),
        new("chat/people", Loc.T("Люди", "People"), 0xE716),
        new("chat/contact", Loc.T("Человек", "Person"), 0xE77B),
        new("chat/call", Loc.T("Звонок", "Call"), 0xE717),
        new("chat/mail", Loc.T("Письмо", "Mail"), 0xE715),

        new("files/file", Loc.T("Файл", "File"), 0xE7C3),
        new("files/document", Loc.T("Документ", "Document"), 0xE9F9),
        new("files/folder", Loc.T("Папка", "Folder"), 0xE8B7),
        new("files/open", Loc.T("Открыть файл", "Open file"), 0xE8E5),
        new("files/save", Loc.T("Сохранить", "Save"), 0xE74E),
        new("files/package", Loc.T("Пакет", "Package"), 0xE7B8),
        new("files/download", Loc.T("Загрузка", "Download"), 0xE896),
        new("files/link", Loc.T("Ссылка", "Link"), 0xE71B),

        new("system/settings", Loc.T("Настройки", "Settings"), 0xE713),
        new("system/plugin", Loc.T("Плагин", "Plugin"), 0xEA86),
        new("system/apps", Loc.T("Приложения", "Apps"), 0xE71D),
        new("system/chip", Loc.T("Процессор", "Processor"), 0xE950),
        new("system/disk", Loc.T("Диск", "Disk"), 0xEDA2),
        new("system/battery", Loc.T("Батарея", "Battery"), 0xE83F),
        new("system/power", Loc.T("Питание", "Power"), 0xE7E8),
        new("system/network", Loc.T("Сеть", "Network"), 0xE968),
        new("system/wifi", Loc.T("Wi-Fi", "Wi-Fi"), 0xE701),
        new("system/bluetooth", Loc.T("Bluetooth", "Bluetooth"), 0xE702),
        new("system/phone", Loc.T("Телефон", "Phone"), 0xE8EA),
        new("system/laptop", Loc.T("Ноутбук", "Laptop"), 0xE7F8),
        new("system/keyboard", Loc.T("Клавиатура", "Keyboard"), 0xE765),
        new("system/mouse", Loc.T("Мышь", "Mouse"), 0xE962),
        new("system/printer", Loc.T("Принтер", "Printer"), 0xE749),
        new("system/lock", Loc.T("Замок", "Lock"), 0xE72E),
        new("system/shield", Loc.T("Защита", "Shield"), 0xEA18),
        new("system/search", Loc.T("Поиск", "Search"), 0xE721),

        new("code/console", Loc.T("Консоль", "Console"), 0xE756),
        new("code/brackets", Loc.T("Код", "Code"), 0xE943),
        new("code/bug", Loc.T("Жук", "Bug"), 0xEBE8),
        new("code/bot", Loc.T("Робот", "Robot"), 0xE99A),

        new("game/controller", Loc.T("Геймпад", "Gamepad"), 0xE7FC),
        new("game/headset", Loc.T("Гарнитура", "Headset"), 0xE95B),
        new("game/vr", Loc.T("Шлем VR", "VR headset"), 0xF119),

        new("symbol/star", Loc.T("Звезда", "Star"), 0xE735),
        new("symbol/heart", Loc.T("Сердце", "Heart"), 0xEB52),
        new("symbol/bell", Loc.T("Колокольчик", "Bell"), 0xEA8F),
        new("symbol/clock", Loc.T("Часы", "Clock"), 0xE917),
        new("symbol/calendar", Loc.T("Календарь", "Calendar"), 0xE787),
        new("symbol/flag", Loc.T("Флаг", "Flag"), 0xE7C1),
        new("symbol/pin", Loc.T("Булавка", "Pin"), 0xE718),
        new("symbol/home", Loc.T("Дом", "Home"), 0xE80F),
        new("symbol/globe", Loc.T("Планета", "Globe"), 0xE774),
        new("symbol/map", Loc.T("Карта", "Map"), 0xE707),
        new("symbol/moon", Loc.T("Луна", "Moon"), 0xE708),
        new("symbol/sun", Loc.T("Солнце", "Sun"), 0xE706),
        new("symbol/lightning", Loc.T("Молния", "Lightning"), 0xE945),
        new("symbol/bulb", Loc.T("Лампочка", "Bulb"), 0xEA80),
        new("symbol/tag", Loc.T("Метка", "Tag"), 0xE8EC),
        new("symbol/edit", Loc.T("Карандаш", "Pencil"), 0xE70F),
        new("symbol/paint", Loc.T("Краски", "Paint"), 0xE790),
    ];
}
