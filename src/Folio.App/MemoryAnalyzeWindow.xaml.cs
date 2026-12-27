using System.IO;
using System.Windows;
using System.Windows.Controls;
using Folio.App.Ai;
using Folio.App.Library;
using Microsoft.Win32;

namespace Folio.App;

public partial class MemoryAnalyzeWindow : Window
{
    private readonly LibraryStore _store;
    private readonly GeometricMemoryStore _memory;
    private readonly Action<IReadOnlyList<string>> _selectNodes;
    private readonly Action<string, string?> _openMarkdown;
    private readonly Action<IReadOnlyList<SessionSource>>? _addToSession;
    private GeometricMemoryAnalysisReport _report = new();
    private GeometricMemoryIndex _index = new();

    internal MemoryAnalyzeWindow(
        LibraryStore store,
        GeometricMemoryStore memory,
        Action<IReadOnlyList<string>> selectNodes,
        Action<string, string?> openMarkdown,
        Action<IReadOnlyList<SessionSource>>? addToSession)
    {
        InitializeComponent();
        _store = store;
        _memory = memory;
        _selectNodes = selectNodes;
        _openMarkdown = openMarkdown;
        _addToSession = addToSession;
        Loaded += (_, _) => Reload();
    }

    internal GeometricMemoryAnalysisReport Report => _report;

    private void Reload()
    {
        _report = GeometricMemoryAnalyzer.Analyze(_store, _memory);
        _index = _memory.Load();
        MethodText.Text = _report.Method;
        LineList.ItemsSource = _report.Lines
            .Select(line => new AnalysisLineChoice(line))
            .ToList();
        StatusText.Text = $"{_report.Lines.Count} line(s). Selecting a line highlights its nodes on the map." +
            (_addToSession is null
                ? " Add to session is available when the map was opened from Research or Blog."
                : string.Empty);
    }

    private void LineList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LineList.SelectedItem is AnalysisLineChoice choice)
        {
            _selectNodes(choice.Line.NodeIds);
        }
    }

    private void Hide_Click(object sender, RoutedEventArgs e)
    {
        if (LineList.SelectedItem is not AnalysisLineChoice choice ||
            !string.Equals(choice.Line.Section, "Near-duplicates", StringComparison.Ordinal) ||
            choice.Line.NodeIds.Count < 2)
        {
            MessageBox.Show(this, "Select a near-duplicate line first.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var node = _index.Nodes.FirstOrDefault(n =>
            string.Equals(n.Id, choice.Line.NodeIds[1], StringComparison.OrdinalIgnoreCase));
        if (node is null)
        {
            return;
        }

        if (MessageBox.Show(
                this,
                $"Hide \"{node.Title}\" from memory? The library item stays.",
                "Folio",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        _store.HideFromMemory(node.ProjectId, node.ItemId);
        Reload();
        StatusText.Text = $"Hidden \"{node.Title}\" from memory. The library item is unchanged.";
    }

    private void Discuss_Click(object sender, RoutedEventArgs e)
    {
        var ids = SelectedNodeIds();
        if (ids.Count == 0)
        {
            MessageBox.Show(this, "Select a line first.", "Folio",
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
            notes => _openMarkdown(notes, "Discussion notes"),
            (body, title) => _openMarkdown(body, title),
            _ => { })
        {
            Owner = this,
        };
        window.Show();
        StatusText.Text = "Discuss is open. The model waits for Start.";
    }

    private void AddToSession_Click(object sender, RoutedEventArgs e)
    {
        if (_addToSession is null)
        {
            MessageBox.Show(
                this,
                "Open the memory map from Research or Blog to add selected nodes to that session.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var sources = GeometricMemoryAnalyzer.ToSessionSources(_store, _index, SelectedNodeIds());
        if (sources.Count == 0)
        {
            MessageBox.Show(this, "Select a line with nodes first.", "Folio",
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
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        File.WriteAllText(dialog.FileName, _report.ToMarkdown());
        StatusText.Text = "Report exported. The library was not changed.";
    }

    private void SaveLibrary_Click(object sender, RoutedEventArgs e)
    {
        var item = GeometricMemoryAnalyzer.SaveReportHidden(_store, _report.ToMarkdown());
        StatusText.Text = $"Saved \"{item.Title}\" and hid it from memory.";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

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
        public AnalysisLineChoice(GeometricMemoryAnalysisLine line) => Line = line;
        public GeometricMemoryAnalysisLine Line { get; }
        public override string ToString() => Line.Section + ": " + Line.Text;
    }
}
