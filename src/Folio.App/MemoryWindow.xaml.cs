using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Folio.App.Library;

namespace Folio.App;

public partial class MemoryWindow : Window
{
    private readonly LibraryStore _store;
    private readonly GeometricMemoryStore _memory;
    private readonly Action<string, string?> _openMarkdown;
    private GeometricMemoryIndex _index = new();

    public MemoryWindow(Action<string, string?> openMarkdown)
    {
        InitializeComponent();
        _openMarkdown = openMarkdown ?? throw new ArgumentNullException(nameof(openMarkdown));
        _store = LibraryStore.FromSettings();
        _memory = GeometricMemoryStore.ForLibrary(_store);
        Reload(rebuildIfStale: true);
    }

    private void Reload(bool rebuildIfStale)
    {
        try
        {
            if (rebuildIfStale)
            {
                _memory.EnsureCurrent(_store);
            }

            _index = _memory.Load();
            ApplyNodeList(_index.Nodes);
            StatusText.Text =
                $"{_index.NodeCount} node(s) in {_memory.MemoryDirectory}. " +
                "Search memory, or add notes, books, and links. Research and Blog can use these items.";
            DrawMap();
            ShowDetails(NodeList.SelectedItem as GeometricMemoryNode);
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void NodeList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        DrawMap();
        ShowDetails(NodeList.SelectedItem as GeometricMemoryNode);
    }

    private void NodeList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenSelectedItem();

    private void MapCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => DrawMap();

    private void DrawMap()
    {
        MapCanvas.Children.Clear();
        double width = MapCanvas.ActualWidth;
        double height = MapCanvas.ActualHeight;
        if (width < 20 || height < 20 || _index.Nodes.Count == 0)
        {
            return;
        }

        var selected = NodeList.SelectedItem as GeometricMemoryNode;
        foreach (var node in _index.Nodes)
        {
            double x = ((node.X + 1.0) / 2.0) * (width - 16) + 8;
            double y = ((1.0 - node.Y) / 2.0) * (height - 16) + 8;
            bool isSelected = selected is not null &&
                              string.Equals(selected.Id, node.Id, StringComparison.OrdinalIgnoreCase);
            var ellipse = new Ellipse
            {
                Width = isSelected ? 12 : 8,
                Height = isSelected ? 12 : 8,
                Fill = BrushForProject(node.ProjectId),
                Stroke = isSelected ? Brushes.Black : Brushes.White,
                StrokeThickness = isSelected ? 1.5 : 0.8,
                ToolTip = $"{node.Title} · {node.ProjectName}",
                Cursor = Cursors.Hand,
                Tag = node,
            };
            ellipse.MouseLeftButtonDown += MapNode_Click;
            Canvas.SetLeft(ellipse, x - (ellipse.Width / 2));
            Canvas.SetTop(ellipse, y - (ellipse.Height / 2));
            MapCanvas.Children.Add(ellipse);
        }
    }

    private void MapNode_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: GeometricMemoryNode node })
        {
            NodeList.SelectedItem = NodeList.Items.Cast<GeometricMemoryNode>()
                .FirstOrDefault(n => string.Equals(n.Id, node.Id, StringComparison.OrdinalIgnoreCase));
        }
    }

    private void ShowDetails(GeometricMemoryNode? node)
    {
        if (node is null)
        {
            DetailBox.Text = _index.NodeCount == 0
                ? "No memories yet. Add items to library projects and they will appear here."
                : "Select a node to see neighbors and concepts.";
            return;
        }

        var byId = _index.Nodes.ToDictionary(n => n.Id, StringComparer.OrdinalIgnoreCase);
        var lines = new List<string>
        {
            $"{node.Title} ({node.Kind})",
            $"Project: {node.ProjectName}",
            $"Id: {node.Id}",
            $"Map: ({node.X:0.000}, {node.Y:0.000})",
            $"Concepts: {(node.Concepts.Count == 0 ? "(none)" : string.Join(", ", node.Concepts))}",
            string.IsNullOrWhiteSpace(node.Blurb) ? string.Empty : $"Blurb: {node.Blurb}",
            string.Empty,
            "Nearest neighbors:",
        };

        if (node.Neighbors.Count == 0)
        {
            lines.Add("(none yet)");
        }
        else
        {
            foreach (var neighbor in node.Neighbors)
            {
                if (!byId.TryGetValue(neighbor.NodeId, out var other))
                {
                    continue;
                }

                lines.Add(
                    $"- {neighbor.Similarity:0.000}  {other.Title} · {other.ProjectName} ({other.Kind})");
            }
        }

        DetailBox.Text = string.Join(Environment.NewLine, lines.Where(l => l is not null));
    }

    private void Filter_Click(object sender, RoutedEventArgs e) => ApplySearchFilter();

    private void Search_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new MemorySearchDialog(SearchBox.Text, pickForSession: false) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.OpenedNode is not null)
        {
            Reload(rebuildIfStale: true);
            NodeList.SelectedItem = NodeList.Items.Cast<GeometricMemoryNode>()
                .FirstOrDefault(n => string.Equals(n.Id, dialog.OpenedNode.Id, StringComparison.OrdinalIgnoreCase));
            OpenSelectedItem();
            return;
        }

        Reload(rebuildIfStale: true);
        ApplySearchFilter();
    }

    private void AddNote_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new MemorySearchDialog(SearchBox.Text, pickForSession: false) { Owner = this };
        dialog.ShowDialog();
        Reload(rebuildIfStale: true);
        ApplySearchFilter();
    }

    private async void AddFile_Click(object sender, RoutedEventArgs e)
    {
        var added = await SessionSourceIngest.PickFilesAsync(this, saveToMemory: true);
        if (added.Count == 0)
        {
            return;
        }

        Reload(rebuildIfStale: true);
        SearchBox.Text = added[0].Title;
        ApplySearchFilter();
        StatusText.Text = added.Count == 1
            ? $"\"{added[0].Title}\" is in memory. Existing copies are reused."
            : $"{added.Count} file(s) are in memory. Existing copies are reused.";
    }

    private async void AddUrl_Click(object sender, RoutedEventArgs e)
    {
        var added = await SessionSourceIngest.PickUrlAsync(this, saveToMemory: true);
        if (added is null)
        {
            return;
        }

        Reload(rebuildIfStale: true);
        SearchBox.Text = added.Title;
        ApplySearchFilter();
        StatusText.Text = $"\"{added.Title}\" is in memory. Existing copies are reused.";
    }

    private void ApplySearchFilter()
    {
        string query = (SearchBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            ApplyNodeList(_index.Nodes);
            StatusText.Text =
                $"{_index.NodeCount} node(s) in {_memory.MemoryDirectory}. " +
                "Search memory, or add notes, books, and links. Research and Blog can use these items.";
            return;
        }

        try
        {
            var result = _memory.Query(_store, query, maxCharacters: 20_000, topK: 24, mentionText: query);
            ApplyNodeList(result.Hits.Select(h => h.Node));
            StatusText.Text = result.Hits.Count == 0
                ? "No memory hits. Add a note, book, or URL, then search again."
                : $"{result.Hits.Count} hit(s) for \"{query}\".";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void ApplyNodeList(IEnumerable<GeometricMemoryNode> nodes)
    {
        NodeList.ItemsSource = nodes
            .OrderBy(n => n.ProjectName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(n => n.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void Rebuild_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _memory.Rebuild(_store);
            Reload(rebuildIfStale: false);
            StatusText.Text = $"Rebuilt {_index.NodeCount} node(s).";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenItem_Click(object sender, RoutedEventArgs e) => OpenSelectedItem();

    private void OpenSelectedItem()
    {
        if (NodeList.SelectedItem is not GeometricMemoryNode node)
        {
            return;
        }

        try
        {
            string markdown = _store.ReadItemMarkdown(node.ProjectId, node.ItemId);
            _openMarkdown(markdown, node.Title);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private static Brush BrushForProject(string projectId)
    {
        int hash = 0;
        foreach (char c in projectId ?? string.Empty)
        {
            hash = (hash * 33) + c;
        }

        byte r = (byte)(60 + (Math.Abs(hash) % 140));
        byte g = (byte)(80 + (Math.Abs(hash / 7) % 120));
        byte b = (byte)(90 + (Math.Abs(hash / 13) % 110));
        return new SolidColorBrush(Color.FromRgb(r, g, b));
    }
}
