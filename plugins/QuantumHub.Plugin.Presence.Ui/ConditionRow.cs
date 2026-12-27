// #<UNRV>
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Presence.Ui;

/// <summary>Одно условие в виде фразы: «Громкость — не ниже — 30%, дольше 3 секунд».</summary>
internal sealed class ConditionRow
{
    private readonly ConditionDraft _condition;
    private readonly Action _changed;
    private readonly StackPanel _content = new() { Spacing = 8 };
    private readonly Ellipse _lamp = new() { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center };
    private TextBlock? _error;

    /// <summary>Создаёт строку.</summary>
    /// <param name="condition">Что редактировать.</param>
    /// <param name="changed">Условие поменяли.</param>
    /// <param name="remove">Условие попросили удалить.</param>
    public ConditionRow(ConditionDraft condition, Action changed, Action remove)
    {
        _condition = condition;
        _changed = changed;

        var delete = new Button { Content = new FontIcon { Glyph = "\uE74D", FontSize = 14 }, VerticalAlignment = VerticalAlignment.Top };
        PresenceUi.Name(delete, Loc.T("Удалить условие", "Remove the condition"));
        delete.Click += (_, _) => remove();

        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_content, 1);
        Grid.SetColumn(delete, 2);
        grid.Children.Add(_lamp);
        grid.Children.Add(_content);
        grid.Children.Add(delete);

        View = PresenceUi.Card(grid, 12);
        ShowState(null);
        Build();
    }

    /// <summary>Элемент для страницы.</summary>
    public FrameworkElement View { get; }

    /// <summary>Показывает, выполняется ли условие сейчас.</summary>
    /// <param name="holds">Выполняется ли. <see langword="null"/>, если неизвестно.</param>
    public void ShowState(bool? holds)
    {
        _lamp.Fill = PresenceUi.Resource(holds == true ? "SystemFillColorSuccessBrush" : "ControlStrongFillColorDefaultBrush");
        PresenceUi.Name(_lamp, holds switch
        {
            true => Loc.T("Сейчас выполняется", "Holds now"),
            false => Loc.T("Сейчас не выполняется", "Does not hold now"),
            null => Loc.T("Пока неизвестно", "Not known yet"),
        });
    }

    private void Build()
    {
        _content.Children.Clear();
        _error = null;
        var phrase = new WrapPanel();
        _content.Children.Add(phrase);

        phrase.Children.Add(PresenceUi.Choice(StatusText.Kinds, StatusText.Kind, _condition.Kind, 120,
            Loc.T("Вид условия", "Condition kind"), kind =>
            {
                _condition.Kind = kind;
                _condition.Negate = false;
                Build();
                Changed();
            }));
        phrase.Children.Add(PresenceUi.Choice([false, true], negate => StatusText.Relation(_condition.Kind, negate), _condition.Negate, 140,
            Loc.T("Прямое или обратное условие", "Direct or inverted condition"), negate =>
            {
                _condition.Negate = negate;
                Changed();
            }));

        switch (_condition.Kind)
        {
            case "volume":
                phrase.Children.Add(PresenceUi.Number(_condition.Number, 100, Loc.T("Громкость в процентах", "Volume in percent"), "%", value =>
                {
                    _condition.Number = value;
                    Changed();
                }));
                break;
            case "idle":
                phrase.Children.Add(PresenceUi.Number(_condition.Seconds, 86_400, Loc.T("Простой в секундах", "Idle time in seconds"), Loc.T("с", "sec"), value =>
                {
                    _condition.Seconds = (int)value;
                    Changed();
                }));
                break;
            case "process":
                AddProcesses();
                break;
        }

        var lasting = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        lasting.Children.Add(PresenceUi.Caption(Loc.T("дольше", "for")));
        lasting.Children.Add(PresenceUi.Number(_condition.ForSeconds, 86_400,
            Loc.T("Сколько секунд должно держаться", "How many seconds it has to last"), Loc.T("с", "sec"), value =>
            {
                _condition.ForSeconds = (int)value;
                Changed();
            }));
        phrase.Children.Add(lasting);
        ShowErrors();
    }

    private void AddProcesses()
    {
        var names = new TextBox { Text = string.Join(", ", _condition.Processes), PlaceholderText = "rider64, code, devenv" };
        PresenceUi.Name(names, Loc.T("Процессы через запятую", "Processes separated by commas"));
        names.TextChanged += (_, _) =>
        {
            _condition.Processes = [.. names.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
            Changed();
        };

        var menu = new MenuFlyout();
        menu.Opening += async (_, _) =>
        {
            menu.Items.Clear();
            var running = await Task.Run(RunningPrograms);
            foreach (var name in running.Where(name => !_condition.Processes.Contains(name, StringComparer.OrdinalIgnoreCase)))
            {
                var item = new MenuFlyoutItem { Text = name };
                item.Click += (_, _) => names.Text = string.Join(", ", _condition.Processes.Append(name));
                menu.Items.Add(item);
            }

            if (menu.Items.Count == 0)
                menu.Items.Add(new MenuFlyoutItem { Text = Loc.T("Больше ничего не запущено", "Nothing else is running"), IsEnabled = false });
        };
        // Пустое меню не открывается, а список готов чуть позже.
        menu.Items.Add(new MenuFlyoutItem { Text = "…", IsEnabled = false });
        var pick = new DropDownButton { Content = Loc.T("Из запущенных", "Pick a running one"), Flyout = menu };

        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(pick, 1);
        row.Children.Add(names);
        row.Children.Add(pick);
        _error = PresenceUi.Error(Loc.T("Нужен хотя бы один процесс.", "At least one process is needed."));
        _content.Children.Add(row);
        _content.Children.Add(_error);
    }

    /// <summary>Имена программ, у которых есть окно.</summary>
    private static List<string> RunningPrograms()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.MainWindowHandle != 0) names.Add(process.ProcessName);
                }
                catch (InvalidOperationException)
                {
                    // Процесс успел закрыться.
                }
            }
        }

        return [.. names];
    }

    private void Changed()
    {
        ShowErrors();
        _changed();
    }

    private void ShowErrors()
    {
        if (_error is not null)
            _error.Visibility = StatusDraft.ProcessMissing(_condition) ? Visibility.Visible : Visibility.Collapsed;
    }
}
