// #<UNRV>
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using QuantumHub.MarkdownViewer.Documents;

namespace QuantumHub.MarkdownViewer;

/// <summary>Оглавление сбоку: дерево заголовков, в котором отмечен тот, что сейчас на экране.</summary>
internal sealed partial class OutlinePane : Grid
{
    private readonly TreeView _tree = new()
    {
        SelectionMode = TreeViewSelectionMode.Single, CanDragItems = false, CanReorderItems = false, AllowDrop = false,
        Margin = new Thickness(4, 0, 4, 8),
    };
    private readonly Dictionary<string, TreeViewNode> _nodes = [];
    private readonly Dictionary<TreeViewNode, string> _ids = [];

    /// <summary>Создаёт пустое оглавление.</summary>
    public OutlinePane()
    {
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        Children.Add(new TextBlock
        {
            Text = Text.T("Оглавление", "Contents"), Margin = new Thickness(16, 14, 16, 8),
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
        });
        SetRow(_tree, 1);
        Children.Add(_tree);
        _tree.ItemInvoked += (_, e) =>
        {
            if (e.InvokedItem is TreeViewNode node && _ids.TryGetValue(node, out var id)) Chosen?.Invoke(id);
        };
    }

    /// <summary>Выбрали заголовок, приходит его имя.</summary>
    public event Action<string>? Chosen;

    /// <summary>Показывает заголовки документа.</summary>
    /// <param name="items">Заголовки по порядку.</param>
    public void Show(IReadOnlyList<OutlineItem> items)
    {
        // Файл сохранили, а заголовки те же: не трогаем, чтобы не потерять свёрнутое.
        if (items.Select(item => item.Id).SequenceEqual(_nodes.Keys) && items.All(item => _nodes[item.Id].Content as string == item.Title)) return;

        _tree.RootNodes.Clear();
        _nodes.Clear();
        _ids.Clear();
        var parents = new Stack<(int Level, TreeViewNode Node)>();
        foreach (var item in items)
        {
            while (parents.Count > 0 && parents.Peek().Level >= item.Level) parents.Pop();
            var node = new TreeViewNode { Content = item.Title, IsExpanded = true };
            (parents.Count > 0 ? parents.Peek().Node.Children : _tree.RootNodes).Add(node);
            parents.Push((item.Level, node));
            _nodes[item.Id] = node;
            _ids[node] = item.Id;
        }
    }

    /// <summary>Отмечает заголовок, который сейчас на экране.</summary>
    /// <param name="id">Имя заголовка.</param>
    public void Mark(string id)
    {
        if (!_nodes.TryGetValue(id, out var node)) return;
        _tree.SelectedNode = node;
        (_tree.ContainerFromNode(node) as UIElement)?.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
    }
}
