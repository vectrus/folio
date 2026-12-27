using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Folio.App.Library;

namespace Folio.App;

/// <summary>Runs a dream when asked and shows what it suggests. Each line waits for its own decision.</summary>
public partial class MemoryDreamPanel : UserControl
{
    private LibraryStore? _store;
    private GeometricMemoryStore? _memory;
    private Action<IReadOnlyList<string>>? _selectNodes;
    private CancellationTokenSource? _dream;

    public MemoryDreamPanel()
    {
        InitializeComponent();
    }

    internal event EventHandler? CloseRequested;
    internal event EventHandler? LibraryChanged;

    internal MemoryDreamReport Report { get; private set; } = new();
    internal IReadOnlyList<MemoryDreamLine> Lines { get; private set; } = [];

    internal void Attach(LibraryStore store, GeometricMemoryStore memory, Action<IReadOnlyList<string>> selectNodes)
    {
        _store = store;
        _memory = memory;
        _selectNodes = selectNodes;
    }

    /// <summary>Stops a running dream. Nothing was changed, so there is nothing to clean up.</summary>
    internal void Stop() => _dream?.Cancel();

    internal async Task DreamAsync()
    {
        if (_store is not { } store || _memory is not { } memory)
        {
            return;
        }

        Stop();
        using var source = new CancellationTokenSource();
        _dream = source;
        DreamProgress.Visibility = Visibility.Visible;
        SummaryText.Text = "Dreaming… Folio is reading your memory and testing its own ideas.";
        StatusText.Text = "Nothing is changed while it dreams.";
        LineList.ItemsSource = null;
        Lines = [];
        try
        {
            var report = await Task.Run(() => MemoryDreamer.Dream(store, memory, source.Token), source.Token);
            if (_dream != source)
            {
                return;
            }

            Show(report);
        }
        catch (OperationCanceledException)
        {
            if (_dream == source)
            {
                SummaryText.Text = "The dream was stopped. Nothing was changed.";
                StatusText.Text = string.Empty;
            }
        }
        catch (Exception ex)
        {
            if (_dream == source)
            {
                SummaryText.Text = "The dream could not finish. Nothing was changed.";
                StatusText.Text = ex.Message;
            }
        }
        finally
        {
            if (_dream == source)
            {
                _dream = null;
                DreamProgress.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void Show(MemoryDreamReport report)
    {
        Report = report;
        Lines = report.Suggestions.Select(s => new MemoryDreamLine(s))
            .Concat(report.Notes.Select(n => new MemoryDreamLine(n)))
            .ToList();
        var view = new ListCollectionView(Lines.ToList());
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(MemoryDreamLine.Section)));
        LineList.ItemsSource = view;
        SummaryText.Text = Summarize(report);
        ShowStatus();
    }

    private void ShowStatus()
    {
        int hidden = Lines.Count(l => l.IsHidden);
        StatusText.Text = Report.Suggestions.Count == 0
            ? "Folio compares words, locally. It does not understand them."
            : hidden == 0
                ? "Nothing is hidden. Hiding keeps the item in your library, and you can undo it."
                : hidden == 1
                    ? "1 item is hidden from memory. To bring it back later: More, Show hidden."
                    : $"{hidden} items are hidden from memory. To bring them back later: More, Show hidden.";
    }

    internal static string Summarize(MemoryDreamReport report)
    {
        string items = report.ItemCount == 1 ? "1 item" : $"{report.ItemCount} items";
        string text = report.Suggestions.Count switch
        {
            0 => $"Folio looked at {items} and found nothing to clean up.",
            1 => $"Folio looked at {items} and has 1 suggestion.",
            _ => $"Folio looked at {items} and has {report.Suggestions.Count} suggestions.",
        };
        if (report.Suggestions.Count > 0 && report.TestQuestions > 0)
        {
            text += $" It asked itself {report.TestQuestions} questions from your own texts; with all suggestions accepted, each still finds its answer.";
        }

        if (report.DroppedBySelfTest > 0)
        {
            text += report.DroppedBySelfTest == 1
                ? " 1 idea was dropped because an answer became harder to find."
                : $" {report.DroppedBySelfTest} ideas were dropped because answers became harder to find.";
        }

        return text;
    }

    private void LineList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LineList.SelectedItem is MemoryDreamLine { NodeIds.Count: > 0 } line)
        {
            _selectNodes?.Invoke(line.NodeIds);
        }
    }

    private async void Accept_Click(object sender, RoutedEventArgs e) => await DecideAsync(sender, AcceptAsync);

    private async void Undo_Click(object sender, RoutedEventArgs e) => await DecideAsync(sender, UndoAsync);

    private async void Never_Click(object sender, RoutedEventArgs e) => await DecideAsync(sender, NeverAsync);

    private void Keep_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is MemoryDreamLine line)
        {
            line.Decide("Kept.", canUndo: true);
        }
    }

    private async Task DecideAsync(object sender, Func<MemoryDreamLine, Task> decide)
    {
        if (sender is not Button { DataContext: MemoryDreamLine { Suggestion: not null } line } button)
        {
            return;
        }

        button.IsEnabled = false;
        try
        {
            await decide(line);
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    internal async Task AcceptAsync(MemoryDreamLine line)
    {
        var store = _store!;
        string? refused = await Task.Run(() => MemoryDreamer.Accept(store, line.Suggestion!));
        if (refused is not null)
        {
            line.Decide(refused, canUndo: false);
            return;
        }

        line.Decide("Hidden from memory. It is still in your library.", canUndo: true, hidden: true);
        ShowStatus();
        LibraryChanged?.Invoke(this, EventArgs.Empty);
    }

    internal async Task NeverAsync(MemoryDreamLine line)
    {
        var memory = _memory!;
        await Task.Run(() => MemoryDreamDecisions.NeverAgain(memory, line.Suggestion!));
        line.Decide("Kept. Folio will not suggest this again.", canUndo: true, never: true);
    }

    internal async Task UndoAsync(MemoryDreamLine line)
    {
        var store = _store!;
        var memory = _memory!;
        bool wasHidden = line.IsHidden;
        await Task.Run(() =>
        {
            if (wasHidden)
            {
                MemoryDreamer.Undo(store, line.Suggestion!);
            }

            if (line.IsNever)
            {
                MemoryDreamDecisions.AllowAgain(memory, line.Suggestion!);
            }
        });
        line.Reopen();
        ShowStatus();
        if (wasHidden)
        {
            LibraryChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
}

internal sealed class MemoryDreamLine : INotifyPropertyChanged
{
    public MemoryDreamLine(MemoryDreamSuggestion suggestion)
    {
        Suggestion = suggestion;
        Section = suggestion.Kind switch
        {
            MemoryDreamKind.NearDuplicate => "Near-duplicates",
            MemoryDreamKind.Empty => "Empty",
            MemoryDreamKind.Replaced => "Marked as replaced",
            _ => "Web-shop and menu text",
        };
        Title = suggestion.Title;
        Text = suggestion.Reason;
        NodeIds = suggestion.KeptNodeId is null ? [suggestion.NodeId] : [suggestion.NodeId, suggestion.KeptNodeId];
    }

    public MemoryDreamLine(MemoryDreamNote note)
    {
        Section = note.Section;
        Text = note.Text;
        NodeIds = note.NodeIds;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public MemoryDreamSuggestion? Suggestion { get; }
    public string Section { get; }
    public string Title { get; } = string.Empty;
    public string Text { get; }
    public IReadOnlyList<string> NodeIds { get; }
    public string? Decision { get; private set; }
    public bool IsHidden { get; private set; }
    public bool IsNever { get; private set; }
    private bool CanUndo { get; set; }

    public Visibility TitleVisibility => Shown(Title.Length > 0);
    public Visibility ActionsVisibility => Shown(Suggestion is not null && Decision is null);
    public Visibility DecidedVisibility => Shown(Decision is not null);
    public Visibility UndoVisibility => Shown(CanUndo);

    public void Decide(string decision, bool canUndo, bool hidden = false, bool never = false)
    {
        Decision = decision;
        CanUndo = canUndo;
        IsHidden = hidden;
        IsNever = never;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public void Reopen()
    {
        Decision = null;
        CanUndo = IsHidden = IsNever = false;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    private static Visibility Shown(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
}
