// #<UNRV>
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace QuantumHub.Gui.Pages;

/// <summary>Сворачиваемый раздел настроек.</summary>
internal sealed class SettingsSection
{
    private readonly string _title;
    private readonly StackPanel _content = new() { Spacing = 4 };
    private readonly List<(Border Card, string Text)> _cards = [];
    /// <summary>Каким раздел был до поиска. Null, пока ничего не ищут.</summary>
    private bool? _openBefore;

    /// <summary>Создаёт раздел.</summary>
    /// <param name="title">Название.</param>
    /// <param name="open">Раскрыт ли сразу.</param>
    public SettingsSection(string title, bool open)
    {
        _title = title;
        View = new Expander
        {
            Header = Fluent.Text(title, "BodyStrongTextBlockStyle"),
            Content = _content,
            IsExpanded = open,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(View, title);
    }

    /// <summary>Элемент страницы.</summary>
    public Expander View { get; }

    /// <summary>Добавляет карточку.</summary>
    /// <param name="card">Карточка.</param>
    /// <param name="text">По каким словам её находить, кроме названия раздела.</param>
    public void Add(Border card, string text)
    {
        _content.Children.Add(card);
        _cards.Add((card, $"{_title} {text}"));
    }

    /// <summary>Оставляет подходящие карточки. Раздел с находкой раскрывается, а после поиска возвращается к прежнему виду.</summary>
    /// <param name="words">Что ищут. Пустая строка показывает всё.</param>
    public void Filter(string words)
    {
        var any = false;
        foreach (var (card, text) in _cards)
        {
            var match = words.Length == 0 || text.Contains(words, StringComparison.CurrentCultureIgnoreCase);
            card.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
            any |= match;
        }

        View.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        if (words.Length > 0)
        {
            _openBefore ??= View.IsExpanded;
            View.IsExpanded = any;
        }
        else if (_openBefore is { } open)
        {
            View.IsExpanded = open;
            _openBefore = null;
        }
    }
}
