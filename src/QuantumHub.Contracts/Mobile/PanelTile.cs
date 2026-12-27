// #<UNRV>
namespace QuantumHub.Contracts.Mobile;

/// <summary>Плитка пульта на телефоне. Как она выглядит, решает приложение, что на ней — плагин.</summary>
/// <param name="Id">Что придёт при нажатии. Пусто — плитка только показывает.</param>
/// <param name="Caption">Мелкая подпись сверху.</param>
/// <param name="Value">Крупное значение, у поля ввода — уже введённый текст.</param>
/// <param name="Detail">Ещё строки мелко, через перевод строки.</param>
/// <param name="Tone">normal, accent (включено) или danger (выключено то, что обычно включено).</param>
/// <param name="Enabled">Можно ли нажать.</param>
/// <param name="Size">half — половина ширины, full — вся.</param>
public sealed record PanelTile(string Id, string Caption, string Value = "", string? Detail = null, string Tone = "normal", bool Enabled = true, string Size = "half")
{
    /// <summary>Вид из <see cref="PanelKind"/>.</summary>
    public string Kind { get; init; } = PanelKind.Button;
    /// <summary>Картинка: "icons:…" из хранилища иконок или своё имя, байты которого отдаст <see cref="PhonePanelPlugin.ImageAsync"/>. Новой картинке нужно новое имя.</summary>
    public string? Image { get; init; }
    /// <summary>Включён ли переключатель.</summary>
    public bool Checked { get; init; }
    /// <summary>Число ползунка или полосы.</summary>
    public double Number { get; init; }
    /// <summary>Начало шкалы.</summary>
    public double Min { get; init; }
    /// <summary>Конец шкалы.</summary>
    public double Max { get; init; } = 100;
    /// <summary>Что дописать к числу, пока ползунок двигают: "%".</summary>
    public string? Unit { get; init; }
    /// <summary>Варианты или кнопки.</summary>
    public IReadOnlyList<PanelOption>? Options { get; init; }
    /// <summary>Подсказка в пустом поле ввода.</summary>
    public string? Hint { get; init; }
    /// <summary>Где сейчас трек, секунды.</summary>
    public double PositionSec { get; init; }
    /// <summary>Длина трека, секунды.</summary>
    public double DurationSec { get; init; }
    /// <summary>Играет ли трек: время на полосе идёт само.</summary>
    public bool Playing { get; init; }
    /// <summary>
    /// Показывать ли плитку в виджете на рабочем столе. <see langword="true"/> — да, и тогда остальные без этой пометки туда не попадут,
    /// <see langword="false"/> — никогда. Не задано — телефон сам берёт простые плитки по порядку. Списки и поля ввода из виджета открывают пульт.
    /// </summary>
    public bool? Widget { get; init; }
}
