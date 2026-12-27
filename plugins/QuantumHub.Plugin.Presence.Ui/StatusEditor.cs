// #<UNRV>
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Presence.Ui;

/// <summary>Правая часть страницы: всё об одном статусе.</summary>
internal sealed class StatusEditor
{
    private readonly StatusDraft _status;
    private readonly Action _changed;
    private readonly StackPanel _root = new() { Spacing = 16 };
    private readonly StackPanel _automatic = new() { Spacing = 8 };
    private readonly TextBlock _labelError = PresenceUi.Error(Loc.T("Нужен текст: без него статус не показать.", "A label is needed: the status cannot be shown without it."));
    private readonly List<ConditionRow> _rows = [];

    /// <summary>Создаёт редактор.</summary>
    /// <param name="status">Что редактировать.</param>
    /// <param name="changed">Статус поменяли.</param>
    /// <param name="delete">Статус попросили удалить.</param>
    public StatusEditor(StatusDraft status, Action changed, Action delete)
    {
        _status = status;
        _changed = changed;

        AddLook();
        AddMode();
        _root.Children.Add(_automatic);
        BuildAutomatic();

        var remove = new Button { Content = Loc.T("Удалить статус", "Delete status") };
        remove.Click += (_, _) => delete();
        _root.Children.Add(remove);
        ShowErrors();
    }

    /// <summary>Элемент для страницы.</summary>
    public FrameworkElement View => _root;

    /// <summary>Условия, о состоянии которых надо спросить плагин.</summary>
    public List<StatusCondition> Conditions =>
        _status.Manual ? [] : _status.Conditions.Select(condition => condition.ToCondition()).ToList();

    /// <summary>Показывает, какие условия выполняются сейчас.</summary>
    /// <param name="holds">Ответы в порядке условий.</param>
    public void ShowStates(IReadOnlyList<bool> holds)
    {
        if (holds.Count != _rows.Count) return;
        for (var i = 0; i < holds.Count; i++) _rows[i].ShowState(holds[i]);
    }

    private void AddLook()
    {
        var label = new TextBox { Header = Loc.T("Текст", "Label"), Text = _status.Label };
        label.TextChanged += (_, _) =>
        {
            _status.Label = label.Text;
            Changed();
        };
        var labelBlock = new StackPanel { Spacing = 4 };
        labelBlock.Children.Add(label);
        labelBlock.Children.Add(_labelError);
        _root.Children.Add(labelBlock);

        var look = new WrapPanel();
        look.Children.Add(PresenceUi.ColorChoice(_status.Color, color =>
        {
            _status.Color = color;
            Changed();
        }));
        look.Children.Add(Switch(Loc.T("Включён", "Enabled"), _status.Enabled, on => _status.Enabled = on));
        look.Children.Add(Switch(Loc.T("Бейдж рядом с главным", "Badge next to the primary"), _status.Badge, on => _status.Badge = on));
        _root.Children.Add(look);
    }

    private void AddMode()
    {
        var mode = PresenceUi.Choice([false, true],
            manual => manual ? Loc.T("Когда включу сам", "When I turn it on") : Loc.T("По условиям", "By conditions"),
            _status.Manual, 220, Loc.T("Когда показывать", "When to show"), manual =>
            {
                _status.Manual = manual;
                BuildAutomatic();
                Changed();
            });
        mode.Header = Loc.T("Когда показывать", "When to show");
        _root.Children.Add(mode);
    }

    private void BuildAutomatic()
    {
        _automatic.Children.Clear();
        _rows.Clear();
        if (_status.Manual)
        {
            _automatic.Children.Add(PresenceUi.Caption(Loc.T("Включить и выключить его можно на вкладке «Состояние».",
                "Turn it on and off on the Status tab.")));
            return;
        }

        var heading = new WrapPanel();
        heading.Children.Add(new TextBlock
        {
            Text = Loc.T("Условия", "Conditions"),
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 6, 8, 0),
        });
        if (_status.Conditions.Count > 1)
        {
            heading.Children.Add(PresenceUi.Choice(["all", "any"],
                match => match == "any" ? Loc.T("нужно хотя бы одно", "any one is enough") : Loc.T("нужны все сразу", "all are needed"),
                _status.Match, 210, Loc.T("Сколько условий нужно", "How many conditions are needed"), match =>
                {
                    _status.Match = match;
                    Changed();
                }));
        }

        _automatic.Children.Add(heading);
        foreach (var condition in _status.Conditions)
        {
            var row = new ConditionRow(condition, Changed, () =>
            {
                _status.Conditions.Remove(condition);
                BuildAutomatic();
                Changed();
            });
            _rows.Add(row);
            _automatic.Children.Add(row.View);
        }

        if (_status.Conditions.Count == 0)
            _automatic.Children.Add(PresenceUi.Caption(Loc.T("Без условий статус не появится.", "The status never shows without conditions.")));

        var add = new Button { Content = Loc.T("Добавить условие", "Add condition") };
        add.Click += (_, _) =>
        {
            _status.Conditions.Add(new ConditionDraft());
            BuildAutomatic();
            Changed();
        };
        _automatic.Children.Add(add);

        var hold = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        hold.Children.Add(PresenceUi.Caption(Loc.T("Когда условия пропали, показывать ещё", "After the conditions are gone, keep it for")));
        hold.Children.Add(PresenceUi.Number(_status.HoldSeconds, 86_400,
            Loc.T("Сколько секунд показывать ещё", "How many more seconds to show it"), Loc.T("с", "sec"), value =>
            {
                _status.HoldSeconds = (int)value;
                Changed();
            }));
        _automatic.Children.Add(hold);
    }

    private ToggleSwitch Switch(string header, bool on, Action<bool> set)
    {
        var toggle = new ToggleSwitch { Header = header, IsOn = on, OnContent = string.Empty, OffContent = string.Empty, MinWidth = 0, Margin = new Thickness(8, 0, 8, 0) };
        toggle.Toggled += (_, _) =>
        {
            set(toggle.IsOn);
            Changed();
        };
        return toggle;
    }

    private void Changed()
    {
        ShowErrors();
        _changed();
    }

    private void ShowErrors() => _labelError.Visibility = _status.LabelMissing ? Visibility.Visible : Visibility.Collapsed;
}
