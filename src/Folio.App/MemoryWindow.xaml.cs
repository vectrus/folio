using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Folio.App.Library;
using Folio.App.Theme;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Folio.App;

public partial class MemoryWindow : Window
{
    private readonly LibraryStore _store;
    private readonly GeometricMemoryStore _memory;
    private readonly Action<string, string?> _openMarkdown;

    /// <summary>Opens an item in a tab that knows where it came from, so Save overwrites it.</summary>
    public Action<string, string, LibraryItemRef>? OpenLibraryItem { get; init; }

    private readonly Action<IReadOnlyList<SessionSource>>? _addToSession;
    private GeometricMemoryIndex _index = new();
    private WebView2? _mapView;
    private bool _mapReady;
    private bool _syncingSelection;
    private bool _useFallbackMap;
    private IReadOnlyCollection<string> _highlightIds = Array.Empty<string>();
    private string? _selectedEdgeKey;
    private bool _listHiddenByUser;
    private bool _analysisOpen;
    private bool _dreamOpen;
    private bool _closestSync;
    private MemoryPalette _projectColors = MemoryPalette.ByProject([]);
    private MemoryPalette _themeColors = MemoryPalette.ByTheme([]);
    internal double LastMeasuredFps { get; private set; }

    public MemoryWindow(
        Action<string, string?> openMarkdown,
        LibraryStore? store = null,
        Action<IReadOnlyList<SessionSource>>? addToSession = null)
    {
        InitializeComponent();
        if (Application.Current is not null)
        {
            FolioTheme.Apply(this);
        }
        _openMarkdown = openMarkdown ?? throw new ArgumentNullException(nameof(openMarkdown));
        _store = store ?? LibraryStore.FromSettings();
        _memory = GeometricMemoryStore.ForLibrary(_store);
        _addToSession = addToSession;
        AnalyzeHost.Attach(_store, _memory, SelectNodes, _openMarkdown, _addToSession, this);
        AnalyzeHost.CloseRequested += (_, _) => CloseAnalysis_Click(this, new RoutedEventArgs());
        AnalyzeHost.LibraryChanged += async (_, _) => await ReloadAsync(rebuildIfStale: true);
        DreamHost.Attach(_store, _memory, SelectNodes);
        DreamHost.CloseRequested += (_, _) => CloseDream();
        DreamHost.LibraryChanged += async (_, _) => await ReloadAsync(rebuildIfStale: true);
        Loaded += async (_, _) =>
        {
            if (ActualWidth < 1100)
            {
                HideList();
            }

            await InitializeMapAsync();
            await ReloadAsync(rebuildIfStale: true);
        };
        Closed += (_, _) =>
        {
            DreamHost.Stop();
            DisposeMap();
        };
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
            _projectColors = MemoryPalette.ByProject(_index.Nodes);
            _themeColors = MemoryPalette.ByTheme(_index.Nodes);
            ApplyNodeList(_index.Nodes);
            string skipped = _index.Skipped.Count == 0
                ? string.Empty
                : $" {_index.Skipped.Count} unreadable item(s) skipped.";
            string warning = string.IsNullOrWhiteSpace(_index.LoadWarning)
                ? string.Empty
                : " " + _index.LoadWarning;
            int projects = _index.Nodes.Select(n => n.ProjectId).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            CountText.Text =
                $"{_index.NodeCount} {(_index.NodeCount == 1 ? "item" : "items")} in " +
                $"{projects} {(projects == 1 ? "project" : "projects")}";
            StatusText.Text =
                "Research and Blog can use these items. Closeness means shared words, not proof." +
                skipped + warning;
            StatusText.ToolTip = _memory.MemoryDirectory;
            DrawMap();
            PushMapGraph();
            ShowDetails(NodeList.SelectedItem as GeometricMemoryNode);
            UpdateChrome();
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
        double pad = Math.Min(48, Math.Min(width, height) / 6);
        double MapX(double value) => ((value - minX) / spanX * (width - (2 * pad))) + pad;
        double MapY(double value) => ((1.0 - ((value - minY) / spanY)) * (height - (2 * pad))) + pad;
        foreach (var node in _index.Nodes)
        {
            double x = MapX(node.X);
            double y = MapY(node.Y);
            bool isSelected = selected is not null &&
                              string.Equals(selected.Id, node.Id, StringComparison.OrdinalIgnoreCase);
            var ellipse = new Ellipse
            {
                Width = isSelected ? 18 : 12,
                Height = isSelected ? 18 : 12,
                Fill = _analysisOpen ? _themeColors.For(MemoryPalette.ThemeKey(node)) : _projectColors.For(node.ProjectId),
                Stroke = isSelected ? Brushes.Black : Brushes.White,
                StrokeThickness = isSelected ? 2 : 1.5,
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
                X1 = MapX(from.X),
                Y1 = MapY(from.Y),
                X2 = MapX(to.X),
                Y2 = MapY(to.Y),
                Stroke = new SolidColorBrush(Color.FromRgb(0x8B, 0x95, 0xA3)),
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
            _mapView = new WebView2
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                MinWidth = 0,
                MinHeight = 0,
                Width = double.NaN,
                Height = double.NaN,
            };
            MapHost.Children.Add(_mapView);
            MapSurface.HorizontalAlignment = HorizontalAlignment.Stretch;
            MapSurface.VerticalAlignment = VerticalAlignment.Stretch;
            MapHost.HorizontalAlignment = HorizontalAlignment.Stretch;
            MapHost.VerticalAlignment = VerticalAlignment.Stretch;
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

        if (string.Equals(message.Type, "clearHighlight", StringComparison.OrdinalIgnoreCase))
        {
            ClearHighlight_Click(this, new RoutedEventArgs());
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
                SetDetailText(
                    $"{edge.Kind} · strength {edge.Score:0.000}",
                    $"{from?.Title} and {to?.Title}",
                    edge.SharedTerms.Count == 0
                        ? "Closeness means shared words, not proof."
                        : "These items share the words below. Closeness means shared words, not proof.",
                    edge.SharedTerms);
                SetClosest(string.Empty, []);
                ShowRightPanel(true);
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
        var selected = NodeList.SelectedItems.OfType<GeometricMemoryNode>().ToList();
        if (selected.Count > 1)
        {
            SetDetailText(
                "Selection",
                $"{selected.Count} items selected",
                "Hide from memory keeps every library item. Delete asks first.",
                []);
            SetClosest("Selected items", selected
                .Select(n => new ClosestChoice(null, n.Title, n.ProjectName, _projectColors.For(n.ProjectId), null))
                .ToList());
            ShowRightPanel(true);
            return;
        }

        if (node is null)
        {
            SetDetailText(
                string.Empty,
                string.Empty,
                _index.NodeCount == 0
                    ? "No memories yet. Add a note, a file, or a link."
                    : "Select an item to see its closest items and concepts.",
                []);
            SetClosest(string.Empty, []);
            ShowRightPanel(false);
            return;
        }

        var byId = _index.Nodes.ToDictionary(n => n.Id, StringComparer.OrdinalIgnoreCase);
        SetDetailText(
            $"{LibraryKindLabelConverter.Label(node.Kind)} · {node.ProjectName}",
            node.Title,
            node.Blurb,
            node.Concepts);
        DetailDateText.Text = DescribeTime(node);
        DetailDateText.Visibility = DetailDateText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        var closest = new List<ClosestChoice>();
        foreach (var neighbor in node.Neighbors)
        {
            if (!byId.TryGetValue(neighbor.NodeId, out var other))
            {
                continue;
            }

            var edge = FindEdge(node.Id, other.Id);
            string shared = edge is { SharedTerms.Count: > 0 }
                ? "Shared words: " + string.Join(", ", edge.SharedTerms)
                : "Strength " + neighbor.Similarity.ToString("0.000");
            closest.Add(new ClosestChoice(
                other, other.Title, shared, _projectColors.For(other.ProjectId), neighbor.Similarity));
        }

        SetClosest(closest.Count == 0 ? "No close items yet" : "Closest items", closest);
        ShowRightPanel(true);
    }

    private void SetDetailText(string meta, string title, string? body, IReadOnlyCollection<string> tags)
    {
        DetailMetaText.Text = meta;
        DetailMetaText.ToolTip = meta.Length == 0 ? null : meta;
        DetailTitleText.Text = title;
        DetailTitleText.ToolTip = title.Length == 0 ? null : title;
        DetailBox.Text = body ?? string.Empty;
        DetailBox.Visibility = string.IsNullOrWhiteSpace(body) ? Visibility.Collapsed : Visibility.Visible;
        DetailDateText.Visibility = Visibility.Collapsed;
        ConceptTags.ItemsSource = tags;
        ConceptTags.Visibility = tags.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SetClosest(string heading, IReadOnlyList<ClosestChoice> choices)
    {
        ClosestHeading.Text = heading;
        ClosestHeading.Visibility = heading.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _closestSync = true;
        ClosestList.ItemsSource = choices;
        ClosestList.SelectedItem = null;
        _closestSync = false;
    }

    private GeometricMemoryEdge? FindEdge(string fromId, string toId) =>
        _index.Edges.FirstOrDefault(edge =>
            (string.Equals(edge.FromId, fromId, StringComparison.OrdinalIgnoreCase) &&
             string.Equals(edge.ToId, toId, StringComparison.OrdinalIgnoreCase)) ||
            (string.Equals(edge.FromId, toId, StringComparison.OrdinalIgnoreCase) &&
             string.Equals(edge.ToId, fromId, StringComparison.OrdinalIgnoreCase)));

    private void ShowRightPanel(bool show)
    {
        if (_analysisOpen || _dreamOpen)
        {
            return;
        }

        DetailPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        RightColumn.Width = show ? new GridLength(336) : new GridLength(0);
    }

    private void ClosestList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_closestSync || ClosestList.SelectedItem is not ClosestChoice { Node: not null } choice)
        {
            return;
        }

        SelectNodeFromMap(choice.Node.Id);
    }

    private void ClosestList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ClosestList.SelectedItem is ClosestChoice { Node: not null } choice)
        {
            SelectNodeFromMap(choice.Node.Id);
            OpenSelectedItem();
        }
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
        var dialog = new MemorySearchDialog(SearchBox.Text, pickForSession: false, openAdd: true) { Owner = this };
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
                mentionText: query,
                includeWeak: true);
            ApplyNodeList(result.Hits.Select(h => h.Node));
            _highlightIds = result.Hits.Select(h => h.Node.Id).ToList();
            PushMapGraph();
            UpdateChrome();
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
        if (Resources["GroupBrush"] is MemoryGroupBrushConverter groupBrush)
        {
            groupBrush.Palette = _projectColors;
        }

        var view = new ListCollectionView(nodes
            .OrderBy(n => n.ProjectName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(n => n.Title, StringComparer.OrdinalIgnoreCase)
            .ToList());
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(GeometricMemoryNode.ProjectName)));
        NodeList.ItemsSource = view;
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

    private string DescribeTime(GeometricMemoryNode node)
    {
        if (_memory.FactsFor(node.ItemId) is not { } facts)
        {
            return string.Empty;
        }

        string dates = GeometricMemoryTime.Label(facts);
        string text = char.ToUpperInvariant(dates[0]) + dates[1..] + ".";
        if (_memory.CurrentVersionOf(node.ItemId) is { } current)
        {
            text += $" Replaced by \"{current.Title}\".";
        }

        return _memory.SourcesOf(_store, node)?.Detail is { } sources ? $"{text}\n{sources}" : text;
    }

    private async void Replaced_Click(object sender, RoutedEventArgs e)
    {
        if (NodeList.SelectedItems.Count != 1 || NodeList.SelectedItem is not GeometricMemoryNode node)
        {
            StatusText.Text = "Select one item, the older one.";
            return;
        }

        var choices = ReplacementChoices(node);
        if (choices.Count == 0)
        {
            StatusText.Text = "There is no other item in memory to replace this one.";
            return;
        }

        bool marked = _memory.FactsFor(node.ItemId)?.ReplacedByItemId is not null;
        var dialog = new MemoryListDialog(
            "Replaced by a newer item",
            $"Which item replaces \"{node.Title}\"? Research and Blog then get the newer one first. Nothing is hidden or deleted.",
            choices,
            "Mark as replaced",
            marked ? "No longer replaced" : null)
        {
            Owner = this,
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            await SetReplacedByAsync(
                node,
                dialog.ExtraChosen ? null : dialog.SelectedChoice?.Payload as GeometricMemoryNode);
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    /// <summary>The closest items come first, because the newer version is usually one of them.</summary>
    private List<MemoryListChoice> ReplacementChoices(GeometricMemoryNode node)
    {
        var closeness = node.Neighbors.ToDictionary(n => n.NodeId, n => n.Similarity, StringComparer.OrdinalIgnoreCase);
        return _index.Nodes
            .Where(n => !string.Equals(n.Id, node.Id, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(n => closeness.GetValueOrDefault(n.Id))
            .ThenBy(n => n.Title, StringComparer.OrdinalIgnoreCase)
            .Select(n => new MemoryListChoice(
                _memory.FactsFor(n.ItemId) is { } facts
                    ? $"{n.Title}  ·  {n.ProjectName}  ·  {GeometricMemoryTime.Label(facts)}"
                    : $"{n.Title}  ·  {n.ProjectName}",
                n))
            .ToList();
    }

    private async Task SetReplacedByAsync(GeometricMemoryNode node, GeometricMemoryNode? newer)
    {
        await Task.Run(() => _store.SetReplacedBy(node.ProjectId, node.ItemId, newer?.ItemId));
        await ReloadAsync(rebuildIfStale: true);
        SelectNodeFromMap(node.Id);
        StatusText.Text = newer is null
            ? $"\"{node.Title}\" is no longer marked as replaced."
            : $"\"{node.Title}\" is marked as replaced by \"{newer.Title}\".";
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
            "Restore puts an item or project back where it was. An earlier version comes back as its own item beside the current one. Empty trash is a separate permanent action.",
            trash.Select(t => new MemoryListChoice(t.DisplayLabel, t)),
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
            try
            {
                _store.RestoreTrash(record.TrashDirectory!);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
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
        else if (e.Key == Key.Enter)
        {
            OpenSelectedItem();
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
            if (OpenLibraryItem is not null)
            {
                OpenLibraryItem(markdown, node.Title, new LibraryItemRef(node.ProjectId, node.ItemId));
            }
            else
            {
                _openMarkdown(markdown, node.Title);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void Dream_Click(object sender, RoutedEventArgs e)
    {
        if (_analysisOpen)
        {
            CloseAnalysis_Click(sender, e);
        }

        _dreamOpen = true;
        DreamHost.Visibility = Visibility.Visible;
        DetailPanel.Visibility = Visibility.Collapsed;
        HideList();
        RightColumn.Width = new GridLength(428);
        await DreamHost.DreamAsync();
    }

    private void CloseDream()
    {
        DreamHost.Stop();
        _dreamOpen = false;
        DreamHost.Visibility = Visibility.Collapsed;
        RestoreAfterReport();
    }

    private async void Analyze_Click(object sender, RoutedEventArgs e)
    {
        if (_dreamOpen)
        {
            CloseDream();
        }

        _analysisOpen = true;
        AnalyzeHost.Visibility = Visibility.Visible;
        DetailPanel.Visibility = Visibility.Collapsed;
        HideList();
        RightColumn.Width = new GridLength(428);
        ApplyMapColor("cluster");
        await AnalyzeHost.ReloadAsync();
        if (!IsLoaded)
        {
            return;
        }
    }

    private void CloseAnalysis_Click(object sender, RoutedEventArgs e)
    {
        _analysisOpen = false;
        AnalyzeHost.Visibility = Visibility.Collapsed;
        ApplyMapColor("project");
        RestoreAfterReport();
    }

    private void RestoreAfterReport()
    {
        if (!_listHiddenByUser && ActualWidth >= 1100)
        {
            ShowList();
        }

        _highlightIds = Array.Empty<string>();
        ShowDetails(NodeList.SelectedItem as GeometricMemoryNode);
        PushMapGraph();
        UpdateChrome();
    }

    private void ClearHighlight_Click(object sender, RoutedEventArgs e)
    {
        _highlightIds = Array.Empty<string>();
        SearchBox.Text = string.Empty;
        ApplyNodeList(_index.Nodes);
        ClearHighlightButton.Visibility = Visibility.Collapsed;
        PushMapGraph();
        DrawMap();
        UpdateChrome();
    }

    private void ListToggle_Click(object sender, RoutedEventArgs e)
    {
        if (ListPanel.Visibility == Visibility.Visible)
        {
            _listHiddenByUser = true;
            HideList();
        }
        else
        {
            _listHiddenByUser = false;
            ShowList();
        }
    }

    private void HideList()
    {
        ListPanel.Visibility = Visibility.Collapsed;
        ListColumn.Width = new GridLength(0);
    }

    private void ShowList()
    {
        ListPanel.Visibility = Visibility.Visible;
        ListColumn.Width = new GridLength(260);
    }

    private void UpdateChrome()
    {
        bool empty = _index.NodeCount == 0;
        EmptyMemoryPanel.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        MapSurface.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;

        int shown = _highlightIds.Count == 0 ? _index.NodeCount : _highlightIds.Count;
        bool filtered = _highlightIds.Count > 0 && _highlightIds.Count < _index.NodeCount;
        ClearHighlightButton.Content = $"Showing {shown} of {_index.NodeCount}";
        ClearHighlightButton.Visibility = filtered && (_useFallbackMap || !_mapReady)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void ApplyMapColor(string mode)
    {
        if (_mapView?.CoreWebView2 is null || !_mapReady)
        {
            return;
        }

        string script = "window.folioMemoryMap && window.folioMemoryMap.setColor && window.folioMemoryMap.setColor('" +
                        (mode == "cluster" ? "cluster" : "project") + "');";
        _ = _mapView.CoreWebView2.ExecuteScriptAsync(script);
    }

    private void AddMenu_Click(object sender, RoutedEventArgs e)
    {
        if (AddMenuButton.ContextMenu is { } menu)
        {
            menu.PlacementTarget = AddMenuButton;
            menu.IsOpen = true;
        }
    }

    private void MoreMenu_Click(object sender, RoutedEventArgs e)
    {
        if (MoreMenuButton.ContextMenu is { } menu)
        {
            menu.PlacementTarget = MoreMenuButton;
            menu.IsOpen = true;
        }
    }

    private void DetailMore_Click(object sender, RoutedEventArgs e)
    {
        if (DetailMoreButton.ContextMenu is { } menu)
        {
            menu.PlacementTarget = DetailMoreButton;
            menu.IsOpen = true;
        }
    }

    private async void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            await ApplySearchFilterAsync();
        }
        else if (e.Key == Key.Escape)
        {
            ClearHighlight_Click(sender, e);
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_analysisOpen)
            {
                CloseAnalysis_Click(sender, e);
                e.Handled = true;
                return;
            }

            if (_dreamOpen)
            {
                CloseDream();
                e.Handled = true;
                return;
            }

            Close();
        }
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width < 1100 && !_analysisOpen && !_dreamOpen && !_listHiddenByUser)
        {
            HideList();
        }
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
        UpdateChrome();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    internal string DetailDateForTests => DetailDateText.Visibility == Visibility.Visible ? DetailDateText.Text : string.Empty;
    internal Task SetReplacedByForTests(GeometricMemoryNode node, GeometricMemoryNode? newer) => SetReplacedByAsync(node, newer);
    internal IReadOnlyList<MemoryListChoice> ReplacementChoicesForTests(GeometricMemoryNode node) => ReplacementChoices(node);
    internal bool AnalysisOpenForTests => _analysisOpen;
    internal bool AddToSessionVisibleForTests => AnalyzeHost.AddToSessionVisible;
    internal MemoryAnalyzePanel AnalyzePanelForTests => AnalyzeHost;
    internal MemoryDreamPanel DreamPanelForTests => DreamHost;
    internal void StartDreamForTests() => Dream_Click(this, new RoutedEventArgs());
    internal void CloseDreamForTests() => CloseDream();
    internal bool DreamOpenForTests => _dreamOpen;
    internal FrameworkElement MapSurfaceForTests => MapSurface;
    internal ColumnDefinition RightColumnForTests => RightColumn;
    internal ColumnDefinition ListColumnForTests => ListColumn;

    internal int NodeCountForTests => _index.NodeCount;

    internal string MapCoverageDebugForTests()
    {
        UpdateLayout();
        var parent = MapSurface.Parent as FrameworkElement;
        var hostParent = parent?.Parent as FrameworkElement;
        double viewW = _mapView?.ActualWidth ?? -1;
        double viewH = _mapView?.ActualHeight ?? -1;
        return $"window {ActualWidth:0}x{ActualHeight:0}; grid {BodyGrid.ActualWidth:0}x{BodyGrid.ActualHeight:0}; mapcol {MapColumn.ActualWidth:0}; map {MapSurface.ActualWidth:0}x{MapSurface.ActualHeight:0} vis={MapSurface.Visibility} align={MapSurface.HorizontalAlignment}; parent {parent?.ActualWidth:0}x{parent?.ActualHeight:0}; dock {hostParent?.ActualWidth:0}x{hostParent?.ActualHeight:0}; host {MapHost.ActualWidth:0}x{MapHost.ActualHeight:0}; view {viewW:0}x{viewH:0}; fallback {MapFallbackReason.Visibility} '{MapFallbackReason.Text}'; empty {EmptyMemoryPanel.Visibility}; list {ListColumn.ActualWidth:0}; right {RightColumn.ActualWidth:0}; nodes {NodeCountForTests}; ready {_mapReady}; usefallback {_useFallbackMap}";
    }

    internal double MapCoverageForTests()
    {
        UpdateLayout();
        double windowWidth = ActualWidth > 1 ? ActualWidth : Width;
        double windowHeight = ActualHeight > 1 ? ActualHeight : Height;
        double window = Math.Max(1, windowWidth * windowHeight);
        double mapWidth = Math.Max(MapSurface.ActualWidth, EmptyMemoryPanel.ActualWidth);
        double mapHeight = Math.Max(MapSurface.ActualHeight, EmptyMemoryPanel.ActualHeight);
        return (mapWidth * mapHeight) / window;
    }

    private sealed class ClosestChoice
    {
        public ClosestChoice(GeometricMemoryNode? node, string title, string detail, Brush dot, double? strength)
        {
            Node = node;
            Title = title;
            Detail = detail;
            Dot = dot;
            BarWidth = Math.Clamp(strength ?? 0, 0, 1) * 52;
            BarVisibility = strength is null ? Visibility.Collapsed : Visibility.Visible;
        }

        public GeometricMemoryNode? Node { get; }
        public string Title { get; }
        public string Detail { get; }
        public Brush Dot { get; }
        public double BarWidth { get; }
        public Visibility BarVisibility { get; }
        public string Label => $"{Title} · {Detail}";
        public override string ToString() => Label;
    }
}
