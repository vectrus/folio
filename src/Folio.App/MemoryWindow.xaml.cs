using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Folio.App.Library;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Folio.App;

public partial class MemoryWindow : Window
{
    private readonly LibraryStore _store;
    private readonly GeometricMemoryStore _memory;
    private readonly Action<string, string?> _openMarkdown;
    private readonly Action<IReadOnlyList<SessionSource>>? _addToSession;
    private GeometricMemoryIndex _index = new();
    private WebView2? _mapView;
    private bool _mapReady;
    private bool _syncingSelection;
    private bool _useFallbackMap;
    private IReadOnlyCollection<string> _highlightIds = Array.Empty<string>();
    private string? _selectedEdgeKey;
    internal double LastMeasuredFps { get; private set; }

    public MemoryWindow(
        Action<string, string?> openMarkdown,
        LibraryStore? store = null,
        Action<IReadOnlyList<SessionSource>>? addToSession = null)
    {
        InitializeComponent();
        _openMarkdown = openMarkdown ?? throw new ArgumentNullException(nameof(openMarkdown));
        _store = store ?? LibraryStore.FromSettings();
        _memory = GeometricMemoryStore.ForLibrary(_store);
        _addToSession = addToSession;
        Loaded += async (_, _) =>
        {
            await InitializeMapAsync();
            await ReloadAsync(rebuildIfStale: true);
        };
        Closed += (_, _) => DisposeMap();
    }

    private void Reload(bool rebuildIfStale) =>
        _ = ReloadAsync(rebuildIfStale);

    private async Task ReloadAsync(bool rebuildIfStale)
    {
        try
        {
            StatusText.Text = "Loading memory…";
            var index = await Task.Run(() =>
            {
                if (rebuildIfStale)
                {
                    _memory.EnsureCurrent(_store);
                }

                _memory.ComputeLayout(_store);
                return _memory.Load();
            });
            _index = index;
            ApplyNodeList(_index.Nodes);
            string skipped = _index.Skipped.Count == 0
                ? string.Empty
                : $" {_index.Skipped.Count} unreadable item(s) skipped.";
            string warning = string.IsNullOrWhiteSpace(_index.LoadWarning)
                ? string.Empty
                : " " + _index.LoadWarning;
            StatusText.Text =
                $"{_index.NodeCount} node(s) in {_memory.MemoryDirectory}. " +
                "Search memory, or add notes, books, and links. Research and Blog can use these items." +
                skipped + warning;
            DrawMap();
            PushMapGraph();
            ShowDetails(NodeList.SelectedItem as GeometricMemoryNode);
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void NodeList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection)
        {
            return;
        }

        DrawMap();
        PushMapGraph();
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

        if (!_useFallbackMap && _mapReady)
        {
            return;
        }

        var selected = NodeList.SelectedItem as GeometricMemoryNode;
        double minX = _index.Nodes.Min(n => n.X);
        double maxX = _index.Nodes.Max(n => n.X);
        double minY = _index.Nodes.Min(n => n.Y);
        double maxY = _index.Nodes.Max(n => n.Y);
        double spanX = Math.Max(1e-6, maxX - minX);
        double spanY = Math.Max(1e-6, maxY - minY);
        foreach (var node in _index.Nodes)
        {
            double x = ((node.X - minX) / spanX) * (width - 16) + 8;
            double y = (1.0 - ((node.Y - minY) / spanY)) * (height - 16) + 8;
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

        var byId = _index.Nodes.ToDictionary(n => n.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var edge in _index.Edges)
        {
            if (!byId.TryGetValue(edge.FromId, out var from) || !byId.TryGetValue(edge.ToId, out var to))
            {
                continue;
            }

            var line = new Line
            {
                X1 = ((from.X - minX) / spanX) * (width - 16) + 8,
                Y1 = (1.0 - ((from.Y - minY) / spanY)) * (height - 16) + 8,
                X2 = ((to.X - minX) / spanX) * (width - 16) + 8,
                Y2 = (1.0 - ((to.Y - minY) / spanY)) * (height - 16) + 8,
                Stroke = Brushes.SteelBlue,
                StrokeThickness = edge.Kind == GeometricEdgeKind.Similar ? 1 : 1.6,
                Opacity = 0.7,
            };
            MapCanvas.Children.Insert(0, line);
        }
    }

    private async Task InitializeMapAsync()
    {
        try
        {
            _mapView = new WebView2();
            MapHost.Children.Add(_mapView);
            var environment = await WebViewEnvironment.GetAsync();
            await _mapView.EnsureCoreWebView2Async(environment);
            var core = _mapView.CoreWebView2;
            string mapDir = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "memory-map");
            if (!Directory.Exists(mapDir) ||
                !File.Exists(System.IO.Path.Combine(mapDir, "index.html")) ||
                !File.Exists(System.IO.Path.Combine(mapDir, "map.js")) ||
                !File.Exists(System.IO.Path.Combine(mapDir, "boot.js")) ||
                !File.Exists(System.IO.Path.Combine(mapDir, "three.module.min.js")))
            {
                UseFallback("The 3D map assets are missing from this build.");
                return;
            }

            core.SetVirtualHostNameToFolderMapping(
                MemoryMapPayload.VirtualHost,
                mapDir,
                CoreWebView2HostResourceAccessKind.Allow);
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.NavigationStarting += (_, e) =>
            {
                if (!MemoryMapPayload.IsAllowedNavigation(e.Uri))
                {
                    e.Cancel = true;
                }
            };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.WebMessageReceived += Map_WebMessageReceived;
            core.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess)
                {
                    UseFallback("The 3D map page failed to load.");
                    return;
                }

                PushMapGraph();
            };
            core.Navigate($"https://{MemoryMapPayload.VirtualHost}/index.html");
            _ = WaitForMapReadyAsync();
        }
        catch (Exception ex)
        {
            UseFallback("WebView2 is unavailable: " + ex.Message);
        }
    }

    private async Task WaitForMapReadyAsync()
    {
        await Task.Delay(5000);
        if (!_useFallbackMap && !_mapReady)
        {
            UseFallback("The 3D map did not start.");
        }
    }

    private void Map_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string json = e.WebMessageAsJson;
        if (json.Length >= 2 && json[0] == '"')
        {
            json = JsonSerializer.Deserialize<string>(json) ?? json;
        }

        if (!MemoryMapPayload.TryReadEvent(json, _index, out var message))
        {
            return;
        }

        if (string.Equals(message.Type, "ready", StringComparison.OrdinalIgnoreCase))
        {
            _mapReady = true;
            MapCanvas.Visibility = Visibility.Collapsed;
            PushMapGraph();
            return;
        }

        if (string.Equals(message.Type, "fallback", StringComparison.OrdinalIgnoreCase))
        {
            UseFallback(message.Reason ?? "WebGL is unavailable.");
            return;
        }

        if (string.Equals(message.Type, "error", StringComparison.OrdinalIgnoreCase))
        {
            StatusText.Text = message.Reason ?? "The 3D map reported an error.";
            return;
        }

        if (string.Equals(message.Type, "fps", StringComparison.OrdinalIgnoreCase) && message.Fps is double fps)
        {
            LastMeasuredFps = fps;
            return;
        }

        if (string.Equals(message.Type, "selectNode", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(message.NodeId))
        {
            SelectNodeFromMap(message.NodeId);
            return;
        }

        if (string.Equals(message.Type, "hideNode", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(message.NodeId))
        {
            SelectNodeFromMap(message.NodeId);
            Hide_Click(this, new RoutedEventArgs());
            return;
        }

        if (string.Equals(message.Type, "deleteNode", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(message.NodeId))
        {
            SelectNodeFromMap(message.NodeId);
            Delete_Click(this, new RoutedEventArgs());
            return;
        }

        if (string.Equals(message.Type, "openNode", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(message.NodeId))
        {
            SelectNodeFromMap(message.NodeId);
            OpenSelectedItem();
            return;
        }

        if (string.Equals(message.Type, "selectEdge", StringComparison.OrdinalIgnoreCase))
        {
            _selectedEdgeKey = message.EdgeKey;
            var edge = _index.Edges.FirstOrDefault(item =>
                string.Equals(MemoryMapPayload.EdgeKey(item), message.EdgeKey, StringComparison.OrdinalIgnoreCase));
            if (edge is not null)
            {
                var from = _index.Nodes.FirstOrDefault(n => string.Equals(n.Id, edge.FromId, StringComparison.OrdinalIgnoreCase));
                var to = _index.Nodes.FirstOrDefault(n => string.Equals(n.Id, edge.ToId, StringComparison.OrdinalIgnoreCase));
                DetailBox.Text =
                    $"{edge.Kind}  {edge.Score:0.000}\n" +
                    $"{from?.Title} — {to?.Title}\n" +
                    (edge.SharedTerms.Count == 0 ? "No shared terms." : "Shared terms: " + string.Join(", ", edge.SharedTerms));
            }

            PushMapGraph();
        }
    }

    private void SelectNodeFromMap(string nodeId)
    {
        var node = NodeList.Items.Cast<GeometricMemoryNode>()
            .FirstOrDefault(n => string.Equals(n.Id, nodeId, StringComparison.OrdinalIgnoreCase));
        if (node is null)
        {
            return;
        }

        _syncingSelection = true;
        NodeList.SelectedItem = node;
        _syncingSelection = false;
        ShowDetails(node);
        DrawMap();
        PushMapGraph();
    }

    private void PushMapGraph()
    {
        if (_mapView?.CoreWebView2 is null || !_mapReady || _useFallbackMap)
        {
            return;
        }

        string? selected = (NodeList.SelectedItem as GeometricMemoryNode)?.Id;
        string json = MemoryMapPayload.BuildGraphJson(_index, _highlightIds, selected, _selectedEdgeKey);
        _mapView.CoreWebView2.PostWebMessageAsJson(json);
    }

    private void UseFallback(string reason)
    {
        _useFallbackMap = true;
        _mapReady = false;
        MapFallbackReason.Text = reason + " Showing the 2D fallback map.";
        MapFallbackReason.Visibility = Visibility.Visible;
        MapCanvas.Visibility = Visibility.Visible;
        if (_mapView is not null)
        {
            _mapView.Visibility = Visibility.Collapsed;
        }

        DrawMap();
    }

    private void DisposeMap()
    {
        if (_mapView is null)
        {
            return;
        }

        MapHost.Children.Remove(_mapView);
        _mapView.Dispose();
        _mapView = null;
        _mapReady = false;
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
            string.IsNullOrWhiteSpace(node.ClusterLabel) ? string.Empty : $"Cluster: {node.ClusterLabel}",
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

    private async void Filter_Click(object sender, RoutedEventArgs e) => await ApplySearchFilterAsync();

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new MemorySearchDialog(SearchBox.Text, pickForSession: false) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.OpenedNode is not null)
        {
            await ReloadAsync(rebuildIfStale: true);
            NodeList.SelectedItem = NodeList.Items.Cast<GeometricMemoryNode>()
                .FirstOrDefault(n => string.Equals(n.Id, dialog.OpenedNode.Id, StringComparison.OrdinalIgnoreCase));
            OpenSelectedItem();
            return;
        }

        await ReloadAsync(rebuildIfStale: true);
        await ApplySearchFilterAsync();
    }

    private async void AddNote_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new MemorySearchDialog(SearchBox.Text, pickForSession: false) { Owner = this };
        dialog.ShowDialog();
        await ReloadAsync(rebuildIfStale: true);
        await ApplySearchFilterAsync();
    }

    private async void AddFile_Click(object sender, RoutedEventArgs e)
    {
        var added = await SessionSourceIngest.PickFilesAsync(this, saveToMemory: true, restoreHidden: true);
        if (added.Count == 0)
        {
            return;
        }

        await ReloadAsync(rebuildIfStale: true);
        SearchBox.Text = added[0].Title;
        await ApplySearchFilterAsync();
        StatusText.Text = added.Count == 1
            ? $"\"{added[0].Title}\" is in memory. Existing copies are reused, and a hidden copy is restored."
            : $"{added.Count} file(s) are in memory. Existing copies are reused, and hidden copies are restored.";
    }

    private async void AddUrl_Click(object sender, RoutedEventArgs e)
    {
        var added = await SessionSourceIngest.PickUrlAsync(this, saveToMemory: true, restoreHidden: true);
        if (added is null)
        {
            return;
        }

        await ReloadAsync(rebuildIfStale: true);
        SearchBox.Text = added.Title;
        await ApplySearchFilterAsync();
        StatusText.Text = $"\"{added.Title}\" is in memory. Existing copies are reused, and a hidden copy is restored.";
    }

    private async Task ApplySearchFilterAsync()
    {
        string query = (SearchBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            ApplyNodeList(_index.Nodes);
            _highlightIds = Array.Empty<string>();
            PushMapGraph();
            StatusText.Text =
                $"{_index.NodeCount} node(s) in {_memory.MemoryDirectory}. " +
                "Search memory, or add notes, books, and links. Research and Blog can use these items.";
            return;
        }

        try
        {
            var result = await _memory.QueryAsync(
                _store,
                query,
                maxCharacters: 20_000,
                topK: 24,
                mentionText: query);
            ApplyNodeList(result.Hits.Select(h => h.Node));
            _highlightIds = result.Hits.Select(h => h.Node.Id).ToList();
            PushMapGraph();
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

    private async void Rebuild_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _memory.RebuildAsync(_store);
            await ReloadAsync(rebuildIfStale: false);
            StatusText.Text = $"Rebuilt {_index.NodeCount} node(s).";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void Hide_Click(object sender, RoutedEventArgs e)
    {
        var nodes = NodeList.SelectedItems.OfType<GeometricMemoryNode>().ToList();
        if (nodes.Count == 0)
        {
            return;
        }

        await Task.Run(() =>
        {
            foreach (var node in nodes)
            {
                _store.HideFromMemory(node.ProjectId, node.ItemId);
            }
        });

        await ReloadAsync(rebuildIfStale: true);
        StatusText.Text = nodes.Count == 1
            ? $"Hidden \"{nodes[0].Title}\" from memory. The library item is unchanged."
            : $"Hidden {nodes.Count} items from memory.";
    }

    private async void ShowHidden_Click(object sender, RoutedEventArgs e)
    {
        var hidden = _store.ListHiddenFromMemory();
        if (hidden.Count == 0)
        {
            StatusText.Text = "No hidden memory items.";
            return;
        }

        var dialog = new MemoryListDialog(
            "Show hidden",
            "These items stay in their library projects. Restore to memory to use them in research and the map again.",
            hidden.Select(h => new MemoryListChoice($"{h.Item.Title}  ·  {h.Project.Name}", h)),
            "Restore to memory")
        {
            Owner = this,
        };
        if (dialog.ShowDialog() != true || dialog.SelectedChoice?.Payload is not ValueTuple<LibraryProject, LibraryItem> pick)
        {
            return;
        }

        _store.RestoreToMemory(pick.Item1.Id, pick.Item2.Id);
        await ReloadAsync(rebuildIfStale: true);
        StatusText.Text = $"Restored \"{pick.Item2.Title}\" to memory.";
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        var nodes = NodeList.SelectedItems.OfType<GeometricMemoryNode>().ToList();
        if (nodes.Count == 0)
        {
            return;
        }

        string titles = string.Join(", ", nodes.Select(n => n.Title).Take(4));
        if (MessageBox.Show(
                this,
                $"Delete {nodes.Count} item(s) from the library and move them to trash?\n{titles}",
                "Folio",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        foreach (var node in nodes)
        {
            var linking = _store.FindProjectsLinkingTo(node.ProjectId, node.ItemId);
            bool everywhere = true;
            if (linking.Count > 0)
            {
                string names = string.Join(", ", linking.Select(p => p.Name));
                var choice = MessageBox.Show(
                    this,
                    $"Other projects link to \"{node.Title}\": {names}.\nYes = remove everywhere. No = remove here only.",
                    "Folio",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question);
                if (choice == MessageBoxResult.Cancel)
                {
                    return;
                }

                everywhere = choice == MessageBoxResult.Yes;
            }

            await Task.Run(() => _store.RemoveItem(node.ProjectId, node.ItemId, everywhere));
        }

        await ReloadAsync(rebuildIfStale: true);
    }

    private async void Trash_Click(object sender, RoutedEventArgs e)
    {
        var trash = _store.ListTrash();
        if (trash.Count == 0)
        {
            if (MessageBox.Show(this, "Trash is empty.", "Folio", MessageBoxButton.OK, MessageBoxImage.Information) == MessageBoxResult.OK)
            {
                return;
            }
        }

        var dialog = new MemoryListDialog(
            "Trash",
            "Restore returns the item to its project with the same id, text, and images. Empty trash is a separate permanent action.",
            trash.Select(t => new MemoryListChoice($"{t.Item.Title}  ·  {t.ProjectName}", t)),
            "Restore",
            "Empty trash…")
        {
            Owner = this,
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (dialog.ExtraChosen)
        {
            if (MessageBox.Show(
                    this,
                    $"Empty trash permanently? {trash.Count} item(s) cannot be restored afterwards.",
                    "Folio",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning) == MessageBoxResult.Yes)
            {
                _store.EmptyTrash();
            }
        }
        else if (dialog.SelectedChoice?.Payload is TrashRecord record)
        {
            _store.RestoreTrash(record.TrashDirectory!);
        }

        await ReloadAsync(rebuildIfStale: true);
    }

    private void NodeList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete)
        {
            Hide_Click(sender, e);
            e.Handled = true;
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

    private void Analyze_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new MemoryAnalyzeWindow(
            _store,
            _memory,
            SelectNodes,
            _openMarkdown,
            _addToSession)
        {
            Owner = this,
        };
        dialog.ShowDialog();
        _ = ReloadAsync(rebuildIfStale: true);
    }

    internal void SelectNodes(IReadOnlyList<string> nodeIds)
    {
        ApplyNodeList(_index.Nodes);
        _highlightIds = nodeIds ?? Array.Empty<string>();
        _syncingSelection = true;
        try
        {
            NodeList.SelectedItems.Clear();
            foreach (var node in NodeList.Items.OfType<GeometricMemoryNode>())
            {
                if (_highlightIds.Contains(node.Id, StringComparer.OrdinalIgnoreCase))
                {
                    NodeList.SelectedItems.Add(node);
                }
            }
        }
        finally
        {
            _syncingSelection = false;
        }

        DrawMap();
        PushMapGraph();
        ShowDetails(NodeList.SelectedItem as GeometricMemoryNode);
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
