using QuantumHub.Contracts.Proto;

namespace QuantumHub.Contracts.Ui;

/// <summary>Короткая запись для построения дерева <see cref="UiNode"/>.</summary>
/// <example>
/// <code>
/// yield return Ui.Page("main", "Звук", "E767",
///     Ui.KeyValue("Сейчас", "current"),
///     Ui.Button("vr", "На VR-гарнитуру", accent: true));
/// </code>
/// </example>
public static class Ui
{
    /// <summary>Создаёт страницу.</summary>
    /// <param name="id">Id страницы, приходит обратно в событиях.</param>
    /// <param name="title">Заголовок вкладки.</param>
    /// <param name="icon">Код символа Segoe Fluent Icons, например "E713".</param>
    /// <param name="content">Содержимое сверху вниз.</param>
    public static UiPage Page(string id, string title, string icon, params UiNode[] content) =>
        new() { Id = id, Title = title, Icon = icon, Root = Stack(content) };

    /// <summary>Вертикальный контейнер.</summary>
    /// <param name="children">Содержимое.</param>
    public static UiNode Stack(params UiNode[] children) => Node("stack").With(children);

    /// <summary>Горизонтальный контейнер.</summary>
    /// <param name="children">Содержимое.</param>
    public static UiNode Row(params UiNode[] children) =>
        Node("stack").Prop("orientation", "horizontal").With(children);

    /// <summary>Карточка в стиле параметров Windows.</summary>
    /// <param name="title">Заголовок.</param>
    /// <param name="description">Пояснение.</param>
    /// <param name="control">Контрол: встанет справа, а текст — под заголовком.</param>
    public static UiNode Card(string title, string? description = null, UiNode? control = null)
    {
        var card = Node("card").Prop("title", title);
        if (description is not null) card.Prop("description", description);
        if (control is not null) card.Children.Add(control);
        return card;
    }

    /// <summary>Постоянный текст.</summary>
    /// <param name="text">Текст.</param>
    /// <param name="style">"title", "subtitle", "body", "caption" или "mono".</param>
    public static UiNode Text(string text, string style = "body") =>
        Node("text").Prop("text", text).Prop("style", style);

    /// <summary>Текст, привязанный к ключу состояния.</summary>
    /// <param name="stateKey">Ключ состояния.</param>
    /// <param name="style">"title", "subtitle", "body", "caption" или "mono".</param>
    public static UiNode BoundText(string stateKey, string style = "body") =>
        Node("text").Prop("style", style).Bind("text", stateKey);

    /// <summary>Строка «название: значение».</summary>
    /// <param name="key">Название.</param>
    /// <param name="stateKey">Ключ состояния со значением.</param>
    public static UiNode KeyValue(string key, string stateKey) =>
        Node("keyvalue").Prop("key", key).Bind("value", stateKey);

    /// <summary>Кнопка. Нажатие приходит плагину с NodeId, равным <paramref name="id"/>.</summary>
    /// <param name="id">Id узла.</param>
    /// <param name="label">Надпись.</param>
    /// <param name="accent">Выделить цветом.</param>
    public static UiNode Button(string id, string label, bool accent = false) =>
        Node("button", id).Prop("label", label).Prop("style", accent ? "accent" : "default");

    /// <summary>Поле ввода.</summary>
    /// <param name="id">Id узла.</param>
    /// <param name="placeholder">Подсказка в пустом поле.</param>
    public static UiNode TextBox(string id, string placeholder = "") =>
        Node("textbox", id).Prop("placeholder", placeholder);

    /// <summary>Переключатель.</summary>
    /// <param name="id">Id узла.</param>
    public static UiNode Toggle(string id) => Node("toggle", id);

    // #<UNRV>
    /// <summary>Иконка: имя из хранилища ("icons:music/note") или ресурс плагина.</summary>
    /// <param name="icon">Иконка, как в манифесте.</param>
    public static UiNode Icon(string icon) => Node("icon").Prop("value", icon);

    // #<UNRV>
    /// <summary>Картинка плагина своего размера: например, QR-код.</summary>
    /// <param name="icon">Картинка, как в манифесте.</param>
    /// <param name="size">Сторона в точках, обычная иконка — 32.</param>
    public static UiNode Icon(string icon, int size) => Icon(icon).Prop("size", size.ToString(System.Globalization.CultureInfo.InvariantCulture));

    // #<UNRV>
    /// <summary>Иконка-кнопка: открывает хранилище. Выбор приходит событием "changed", значение по умолчанию — пустой строкой.</summary>
    /// <param name="id">Id узла.</param>
    public static UiNode IconPicker(string id) => Node("icon", id);

    // #<UNRV>
    /// <summary>Кнопка выбора файла: открывает окно Windows. Полный путь приходит событием "changed".</summary>
    /// <param name="id">Id узла.</param>
    /// <param name="label">Надпись.</param>
    /// <param name="extensions">Какие файлы показывать, например ".mp3". Без них — любые.</param>
    public static UiNode FilePicker(string id, string label, params string[] extensions) =>
        Node("file", id).Prop("label", label).Prop("extensions", string.Join(' ', extensions));

    // #<UNRV>
    /// <summary>Текст, который нужен в другой программе, и кнопка «Копировать». Пока значение пустое, кнопка не работает.</summary>
    /// <param name="stateKey">Ключ текста.</param>
    public static UiNode Copy(string stateKey) => Node("copy").Bind("text", stateKey);

    // #<UNRV>
    /// <summary>Страница, которую отдаёт сам плагин, например предпросмотр виджета. Открываются только адреса <c>http://localhost</c>.</summary>
    /// <param name="stateKey">Ключ адреса. Пустой прячет страницу.</param>
    /// <param name="height">Высота.</param>
    public static UiNode Web(string stateKey, int height) =>
        Node("web").Prop("height", height.ToString(System.Globalization.CultureInfo.InvariantCulture)).Bind("url", stateKey);

    // #<UNRV>
    /// <summary>Состояние в одну строку: цветная точка, текст и кнопки справа. Меняет её <see cref="UiStateExtensions.SetStatus"/>.</summary>
    /// <param name="stateKey">Ключ строки.</param>
    /// <param name="actions">Кнопки справа.</param>
    public static UiNode Status(string stateKey, params UiNode[] actions) =>
        Node("status").Bind("text", stateKey).Bind("detail", stateKey + ".detail").Bind("level", stateKey + ".level").With(actions);

    // #<UNRV>
    /// <summary>Список строк <see cref="UiItem"/> в одной карточке. Меняет его <see cref="UiStateExtensions.SetItems"/>.</summary>
    /// <param name="id">Id узла, с ним приходят нажатия и сдвиги ползунков.</param>
    /// <param name="stateKey">Ключ списка.</param>
    /// <param name="empty">Что написать, когда строк нет.</param>
    public static UiNode Items(string id, string stateKey, string empty) =>
        Node("items", id).Prop("empty", empty).Bind("items", stateKey);

    // #<UNRV>
    /// <summary>
    /// Карточка трека. Ключи состояния начинаются с <paramref name="stateKey"/>: title, subtitle, detail, state ("playing" или "paused"),
    /// position, duration и cover. Новое значение cover значит, что обложку пора загрузить заново.
    /// </summary>
    /// <param name="id">Id узла. Кнопки приходят событием "click" со значением "previous", "toggle" или "next".</param>
    /// <param name="stateKey">Начало ключей, например "track" даёт "track.title".</param>
    /// <param name="coverMethod">Метод плагина, который отдаёт файл обложки.</param>
    public static UiNode Media(string id, string stateKey, string coverMethod)
    {
        var node = Node("media", id).Prop("source", coverMethod);
        foreach (var part in new[] { "title", "subtitle", "detail", "state", "position", "duration", "cover" }) node.Bind(part, $"{stateKey}.{part}");
        return node;
    }

    // #<UNRV>
    /// <summary>Облачко с текстом над именем игрока, как в VRChat.</summary>
    /// <param name="stateKey">Ключ текста.</param>
    /// <param name="name">Имя под облачком.</param>
    /// <param name="empty">Что показать, пока текста нет.</param>
    public static UiNode Bubble(string stateKey, string name, string empty) =>
        Node("bubble").Prop("name", name).Prop("empty", empty).Bind("text", stateKey);

    // #<UNRV>
    /// <summary>Выбор одного варианта кнопками в ряд. Выбор приходит событием "changed".</summary>
    /// <param name="id">Id узла.</param>
    /// <param name="options">Значения и подписи.</param>
    public static UiNode Segments(string id, params (string Value, string Label)[] options) =>
        Node("choice", id).Prop("style", "segments")
            .Prop("options", string.Join('\n', options.Select(option => option.Value)))
            .Prop("labels", string.Join('\n', options.Select(option => option.Label)));

    /// <summary>Информационная полоса.</summary>
    /// <param name="title">Заголовок.</param>
    /// <param name="message">Текст.</param>
    /// <param name="severity">"informational", "success", "warning" или "error".</param>
    public static UiNode Info(string title, string message, string severity = "informational") =>
        Node("infobar").Prop("title", title).Prop("message", message).Prop("severity", severity);

    /// <summary>
    /// Невидимый узел «страница сейчас открыта». Пока её видно, плагину приходят события: "opened" при открытии,
    /// "tick" через каждый интервал и "closed" при уходе. Так данные обновляются сами и только когда их смотрят.
    /// </summary>
    /// <param name="id">Id узла.</param>
    /// <param name="intervalMs">Интервал в миллисекундах.</param>
    public static UiNode Live(string id, int intervalMs = 2000) =>
        Node("live", id).Prop("interval", intervalMs.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Узел произвольного типа.</summary>
    /// <param name="type">Тип узла.</param>
    /// <param name="id">Id узла.</param>
    public static UiNode Node(string type, string id = "") => new() { Type = type, Id = id };

    /// <summary>Задаёт свойство. Возвращает тот же узел, чтобы вызовы шли цепочкой.</summary>
    /// <param name="node">Узел.</param>
    /// <param name="name">Имя свойства.</param>
    /// <param name="value">Значение.</param>
    public static UiNode Prop(this UiNode node, string name, string value)
    {
        node.Props[name] = value;
        return node;
    }

    /// <summary>Привязывает свойство к ключу состояния. Ключ "config:имя" привязывает прямо к настройке плагина.</summary>
    /// <param name="node">Узел.</param>
    /// <param name="prop">Имя свойства.</param>
    /// <param name="stateKey">Ключ состояния.</param>
    public static UiNode Bind(this UiNode node, string prop, string stateKey)
    {
        node.Bindings[prop] = stateKey;
        return node;
    }

    /// <summary>Добавляет дочерние узлы.</summary>
    /// <param name="node">Узел.</param>
    /// <param name="children">Дочерние узлы.</param>
    public static UiNode With(this UiNode node, params UiNode[] children)
    {
        node.Children.Add(children);
        return node;
    }
}
