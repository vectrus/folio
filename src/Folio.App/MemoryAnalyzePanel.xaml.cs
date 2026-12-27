using System.IO;
using System.Windows;
using System.Windows.Controls;
using Folio.App.Ai;
using Folio.App.Library;
using Microsoft.Win32;

namespace Folio.App;

public partial class MemoryAnalyzePanel : UserControl
{
    private LibraryStore? _store;
    private GeometricMemoryStore? _memory;
    private Action<IReadOnlyList<string>>? _selectNodes;
    private Action<string, string?>? _openMarkdown;
    private Action<IReadOnlyList<SessionSource>>? _addToSession;
    private Window? _owner;
    private GeometricMemoryAnalysisReport _report = new();
    private GeometricMemoryIndex _index = new();
    private bool _showAllBridges;
    private int _loadGeneration;

    public MemoryAnalyzePanel()
    {
        InitializeComponent();
    }

    internal event EventHandler? CloseRequested;
    internal event EventHandler? LibraryChanged;

    internal GeometricMemoryAnalysisReport Report => _report;

    internal bool AddToSessionVisible => AddToSessionButton.Visibility == Visibility.Visible;

    internal void Attach(
        LibraryStore store,
        GeometricMemoryStore memory,
        Action<IReadOnlyList<string>> selectNodes,
        Action<string, string?> openMarkdown,
        Action<IReadOnlyList<SessionSource>>? addToSession,
        Window owner)
    {
        _store = store;
        _memory = memory;
        _selectNodes = selectNodes;
        _openMarkdown = openMarkdown;
        _addToSession = addToSession;
        _owner = owner;
        AddToSessionButton.Visibility = addToSession is null ? Visibility.Collapsed : Visibility.Visible;
    }

    internal async Task ReloadAsync()
    {
        if (_store is null || _memory is null)
        {
            return;
        }

        int generation = ++_loadGeneration;
        AnalyzeProgress.Visibility = Visibility.Visible;
        StatusText.Text = "Reading memory…";
        var store = _store;
        var memory = _memory;
        try
        {
            var report = await Task.Run(() => GeometricMemoryAnalyzer.Analyze(store, memory));
            var index = await Task.Run(() => memory.Load());
            if (generation != _loadGeneration)
            {
                return;
            }

            if (_owner is Window owner && !owner.IsLoaded)
            {
                return;
            }

            _report = report;
            _index = index;
            MethodText.Text = "Compares words, locally. It does not understand them.";
            MethodText.ToolTip = report.Method;
            BindLines();
            StatusText.Text = $"{_report.Lines.Count} line(s). Selecting a line highlights its items on the map." +
                (_addToSession is null
                    ? " Add to session is available when the map was opened from Research or Blog."
                    : string.Empty);
        }
        catch (Exception ex)
        {
            if (generation == _loadGeneration)
            {
                StatusText.Text = ex.Message;
            }
        }
        finally
        {
            if (generation == _loadGeneration)
            {
                AnalyzeProgress.Visibility = Visibility.Collapsed;
            }
        }
    }

    internal void Reload() => _ = ReloadAsync();

    private void BindLines()
    {
        var themes = _report.Lines.Where(l => l.Section == "Themes")
            .OrderByDescending(l => l.NodeIds.Count)
            .ToList();
        var bridges = _report.Lines.Where(l => l.Section == "Bridges")
            .OrderByDescending(BridgeProjectCount)
            .ThenBy(l => l.Text, StringComparer.OrdinalIgnoreCase)
            .ToList();
        int hiddenBridges = Math.Max(0, bridges.Count - 5);
        if (!_showAllBridges && hiddenBridges > 0)
        {
            bridges = bridges.Take(5).ToList();
        }

        ShowAllBridgesButton.Visibility = !_showAllBridges && hiddenBridges > 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        var rest = _report.Lines.Where(l => l.Section is not "Themes" and not "Bridges").ToList();
        var ordered = themes.Concat(bridges).Concat(rest).ToList();
        var view = new System.Windows.Data.ListCollectionView(
            ordered.Select(line => new AnalysisLineChoice(line, DisplayText(line))).ToList());
        view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(AnalysisLineChoice.Section)));
        LineList.ItemsSource = view;
    }

    private int BridgeProjectCount(GeometricMemoryAnalysisLine line)
    {
        return line.NodeIds
            .Select(id => _index.Nodes.FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase)))
            .Where(n => n is not null)
            .Select(n => n!.ProjectId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
    }

    private string DisplayText(GeometricMemoryAnalysisLine line)
    {
        var titles = line.NodeIds
            .Select(id => _index.Nodes.FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase)))
            .Where(n => n is not null)
            .Select(n => n!.Title)
            .Take(6)
            .ToList();
        string names = titles.Count == 0 ? string.Empty : " · " + string.Join(", ", titles);
        return line.Section + ": " + line.Text + names;
    }

    private void LineList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LineList.SelectedItem is AnalysisLineChoice choice)
        {
            _selectNodes?.Invoke(choice.Line.NodeIds);
            ShowDuplicateHideButtons(choice.Line);
            return;
        }

        ShowDuplicateHideButtons(null);
    }

    private void ShowDuplicateHideButtons(GeometricMemoryAnalysisLine? line)
    {
        bool pair = line is not null
            && string.Equals(line.Section, "Near-duplicates", StringComparison.Ordinal)
            && line.NodeIds.Count >= 2;
        HideThisOneA.Visibility = pair ? Visibility.Visible : Visibility.Collapsed;
        HideThisOneB.Visibility = pair ? Visibility.Visible : Visibility.Collapsed;
        if (!pair || line is null)
        {
            HideThisOneA.Content = "Hide this one";
            HideThisOneB.Content = "Hide this one";
            return;
        }

        HideThisOneA.Content = "Hide this one: " + TitleOf(line.NodeIds[0]);
        HideThisOneB.Content = "Hide this one: " + TitleOf(line.NodeIds[1]);
    }

    private string TitleOf(string nodeId)
    {
        var node = _index.Nodes.FirstOrDefault(n => string.Equals(n.Id, nodeId, StringComparison.OrdinalIgnoreCase));
        return string.IsNullOrWhiteSpace(node?.Title) ? "this item" : node.Title;
    }

    private void HideThisOneA_Click(object sender, RoutedEventArgs e) => HideDuplicateAt(0);
    private void HideThisOneB_Click(object sender, RoutedEventArgs e) => HideDuplicateAt(1);

    private void Hide_Click(object sender, RoutedEventArgs e) => HideDuplicateAt(1);

    private async void HideDuplicateAt(int which)
    {
        if (LineList.SelectedItem is not AnalysisLineChoice choice ||
            !string.Equals(choice.Line.Section, "Near-duplicates", StringComparison.Ordinal) ||
            choice.Line.NodeIds.Count <= which)
        {
            MessageBox.Show(_owner, "Select a near-duplicate line first.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var node = _index.Nodes.FirstOrDefault(n =>
            string.Equals(n.Id, choice.Line.NodeIds[which], StringComparison.OrdinalIgnoreCase));
        if (node is null || _store is null)
        {
            return;
        }

        if (MessageBox.Show(
                _owner,
                $"Hide \"{node.Title}\" from memory? The library item stays.",
                "Folio",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        _store.HideFromMemory(node.ProjectId, node.ItemId);
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        await ReloadAsync();
        StatusText.Text = $"Hidden \"{node.Title}\" from memory. The library item is unchanged.";
    }

    private void Discuss_Click(object sender, RoutedEventArgs e)
    {
        var ids = SelectedNodeIds();
        if (ids.Count == 0)
        {
            MessageBox.Show(_owner, "Select a line first.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var titles = ids
            .Select(id => _index.Nodes.FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase)))
            .Where(n => n is not null)
            .Select(n => n!.Title)
            .ToList();
        string markdown = "# Theme\n\n" + string.Join("\n", titles.Select(t => "- " + t));
        var tab = new DiscussTabSnapshot("memory-theme", "Memory theme", markdown, markdown);
        var window = new DiscussWindow(
            () => new DiscussHostState(tab, [tab]),
            notes => _openMarkdown?.Invoke(notes, "Discussion notes"),
            (body, title) => _openMarkdown?.Invoke(body, title),
            _ => { })
        {
            Owner = _owner,
        };
        window.Show();
        StatusText.Text = "Discuss is open. The model waits for Start.";
    }

    private void AddToSession_Click(object sender, RoutedEventArgs e)
    {
        if (_addToSession is null || _store is null)
        {
            MessageBox.Show(
                _owner,
                "Open the memory map from Research or Blog to add selected nodes to that session.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var sources = GeometricMemoryAnalyzer.ToSessionSources(_store, _index, SelectedNodeIds());
        if (sources.Count == 0)
        {
            MessageBox.Show(_owner, "Select a line with nodes first.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _addToSession(sources);
        StatusText.Text = $"Added {sources.Count} memory item(s) to the session.";
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "Markdown (*.md)|*.md",
            FileName = "folio-memory-analysis.md",
        };
        if (dialog.ShowDialog(_owner) != true)
        {
            return;
        }

        File.WriteAllText(dialog.FileName, _report.ToMarkdown());
        StatusText.Text = "Report exported. The library was not changed.";
    }

    private void SaveLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }

        var item = GeometricMemoryAnalyzer.SaveReportHidden(_store, _report.ToMarkdown());
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        StatusText.Text = $"Saved \"{item.Title}\" and hid it from memory.";
    }

    private void ShowAllBridges_Click(object sender, RoutedEventArgs e)
    {
        _showAllBridges = true;
        BindLines();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

    private List<string> SelectedNodeIds()
    {
        if (LineList.SelectedItem is AnalysisLineChoice choice)
        {
            return choice.Line.NodeIds.ToList();
        }

        return new List<string>();
    }

    private sealed class AnalysisLineChoice
    {
        public AnalysisLineChoice(GeometricMemoryAnalysisLine line, string display)
        {
            Line = line;
            Display = display;
        }

        public GeometricMemoryAnalysisLine Line { get; }
        public string Display { get; }
        public string Section => Line.Section;
        public string Text => Line.Text;
        public override string ToString() => Display;
    }
}
