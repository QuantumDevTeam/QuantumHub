// #<UNRV>
namespace QuantumHub.Contracts.Mobile;

/// <summary>Виды плиток. Незнакомый вид приложение покажет обычной кнопкой, поэтому старое приложение от нового плагина не ломается.</summary>
public static class PanelKind
{
    /// <summary>Кнопка с подписью, значением и подробностями. Без Id только показывает.</summary>
    public const string Button = "button";
    /// <summary>Переключатель. Приходит "true" или "false".</summary>
    public const string Toggle = "toggle";
    /// <summary>Ползунок от Min до Max. Приходит число.</summary>
    public const string Slider = "slider";
    /// <summary>Полоса от Min до Max без управления.</summary>
    public const string Progress = "progress";
    /// <summary>Выбор из списка Options. Приходит Id варианта.</summary>
    public const string Choice = "choice";
    /// <summary>Ряд кнопок из Options. Приходит Id кнопки.</summary>
    public const string Actions = "actions";
    /// <summary>Поле ввода с кнопкой «Отправить». Приходит текст.</summary>
    public const string Input = "input";
    /// <summary>Большая картинка с подписью.</summary>
    public const string Image = "image";
    /// <summary>Трек: картинка, название, полоса времени, которая идёт сама, и кнопки из Options.</summary>
    public const string Media = "media";
    /// <summary>Заголовок раздела.</summary>
    public const string Header = "header";
}
