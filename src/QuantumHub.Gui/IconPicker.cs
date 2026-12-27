// #<UNRV>
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Ui;
using QuantumHub.Gui.Services;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace QuantumHub.Gui;

/// <summary>Диалог выбора иконки из хранилища. Там же добавляется своя картинка.</summary>
internal sealed class IconPicker
{
    private const int IconSize = 40;
    private const int CellWidth = 92;

    private readonly HubConnection _hub;
    private readonly ContentDialog _dialog;
    private readonly GridView _grid = new() { SelectionMode = ListViewSelectionMode.Single, Height = 340 };
    private readonly TextBox _search = new() { PlaceholderText = Loc.T("Поиск", "Search") };
    /// <summary>Имя выбранной: автору плагина оно нужно для манифеста.</summary>
    private readonly TextBlock _name = Fluent.Caption(string.Empty);
    private readonly TextBlock _error = Fluent.Caption(string.Empty);
    private readonly List<(IconEntry Entry, GridViewItem Item)> _icons = [];
    /// <summary>Картинка, которую только что добавили из файла: она и становится выбором.</summary>
    private string? _added;

    private IconPicker(FrameworkElement owner, HubConnection hub, string? resetText)
    {
        _hub = hub;
        _name.IsTextSelectionEnabled = true;
        _error.Foreground = Fluent.Resource("SystemFillColorCriticalBrush");

        var file = new Button { Content = Loc.T("Из файла…", "From a file…") };
        file.Click += async (_, _) => await AddFileAsync();
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(Fluent.Columns((_search, Fluent.Star), (file, Fluent.Auto)));
        body.Children.Add(_grid);
        body.Children.Add(_name);
        body.Children.Add(_error);

        _dialog = new ContentDialog
        {
            XamlRoot = owner.XamlRoot,
            Title = Loc.T("Иконка", "Icon"),
            Content = body,
            PrimaryButtonText = Loc.T("Выбрать", "Choose"),
            SecondaryButtonText = resetText ?? string.Empty,
            CloseButtonText = Loc.T("Отмена", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };
        _dialog.Resources["ContentDialogMaxWidth"] = 760d;
        _dialog.Opened += async (_, _) => await LoadAsync();
        _search.TextChanged += (_, _) => Filter();
        _grid.SelectionChanged += (_, _) =>
        {
            _dialog.IsPrimaryButtonEnabled = _grid.SelectedItem is not null;
            _name.Text = Selected ?? string.Empty;
        };
    }

    private string? Selected => _icons.FirstOrDefault(icon => ReferenceEquals(icon.Item, _grid.SelectedItem)).Entry?.Ref;

    /// <summary>Показывает хранилище.</summary>
    /// <param name="owner">Элемент окна, над которым показывать диалог.</param>
    /// <param name="hub">Связь с хабом.</param>
    /// <param name="resetText">Надпись кнопки «вернуть как было» или null, если возвращать нечего.</param>
    /// <returns>Имя иконки, пустая строка для «вернуть как было» или null, если передумали.</returns>
    public static async Task<string?> AskAsync(FrameworkElement owner, HubConnection hub, string? resetText)
    {
        var picker = new IconPicker(owner, hub, resetText);
        var result = await picker._dialog.ShowAsync();
        if (picker._added is { } added) return added;
        return result switch
        {
            ContentDialogResult.Primary => picker.Selected,
            ContentDialogResult.Secondary => string.Empty,
            _ => null,
        };
    }

    private async Task LoadAsync()
    {
        try
        {
            if (_hub.Client is not { IsConnected: true } client) return;
            foreach (var entry in (await client.CallAsync(PluginIcons.Library, "icons.list")).AsJson<List<IconEntry>>() ?? [])
                _icons.Add((entry, Cell(entry)));
        }
        catch (HubCallException)
        {
            _error.Text = Loc.T("Хранилище недоступно. Включи плагин Icons на странице «Плагины».", "The library is not available. Turn on the Icons plugin on the Plugins page.");
            return;
        }

        Filter();
        foreach (var (entry, item) in _icons)
        {
            if (((StackPanel)item.Content).Children[0] is Image cell && await PluginIcons.LoadAsync(_hub, entry.Ref, string.Empty, IconSize * 2) is { } image)
                cell.Source = image;
        }
    }

    private static GridViewItem Cell(IconEntry entry)
    {
        var title = Fluent.Caption(entry.Title);
        title.TextWrapping = TextWrapping.NoWrap;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var cell = new StackPanel { Spacing = 6, Width = CellWidth, Padding = new Thickness(4, 8, 4, 8) };
        cell.Children.Add(entry.Glyph is { } glyph ? new FontIcon { Glyph = glyph, FontSize = IconSize * 0.7, Width = IconSize, Height = IconSize } : new Image { Width = IconSize, Height = IconSize });
        cell.Children.Add(title);

        var item = new GridViewItem { Content = cell };
        AutomationProperties.SetName(item, entry.Title);
        ToolTipService.SetToolTip(item, $"{entry.Title}\n{entry.Group}");
        return item;
    }

    /// <summary>Оставляет подходящие под поиск по названию, источнику и имени.</summary>
    private void Filter()
    {
        var text = _search.Text.Trim();
        _grid.Items.Clear();
        foreach (var (entry, item) in _icons)
        {
            if (new[] { entry.Title, entry.Group, entry.Ref }.Any(part => part.Contains(text, StringComparison.CurrentCultureIgnoreCase))) _grid.Items.Add(item);
        }
    }

    private async Task AddFileAsync()
    {
        var files = new FileOpenPicker();
        InitializeWithWindow.Initialize(files, Microsoft.UI.Win32Interop.GetWindowFromWindowId(_dialog.XamlRoot.ContentIslandEnvironment.AppWindowId));
        foreach (var extension in new[] { ".png", ".svg", ".ico", ".jpg", ".jpeg", ".bmp", ".gif" }) files.FileTypeFilter.Add(extension);
        if (await files.PickSingleFileAsync() is not { } file || _hub.Client is not { IsConnected: true } client) return;

        try
        {
            var answer = await client.CallAsync(PluginIcons.Library, "icons.add", HubPayload.Json(new { path = file.Path }));
            _added = answer.AsJson<System.Text.Json.JsonElement>().GetProperty("icon").GetString();
            _dialog.Hide();
        }
        catch (HubCallException ex)
        {
            _error.Text = ex.Message;
        }
    }
}
