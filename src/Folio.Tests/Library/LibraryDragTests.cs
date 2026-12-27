using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Folio.App;
using Folio.App.Library;
using Folio.Tests.Ui;

namespace Folio.Tests.Library;

/// <summary>Dragging a document from the list to a folder in the tree of the library window.</summary>
public sealed class LibraryDragTests : IDisposable
{
    private readonly string _root = WpfTestHost.TempFolder("Folio-drag-");
    private readonly LibraryStore _store;
    private readonly LibraryProject _one;
    private readonly LibraryProject _two;
    private readonly LibraryItem _note;

    public LibraryDragTests()
    {
        _store = new LibraryStore(_root);
        _one = _store.CreateProject("One");
        _two = _store.CreateProject("Two");
        _note = _store.AddMarkdownItem(_one.Id, "Note", "Lock keeper notes.", LibraryItemKind.Note);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Drop_MovesTheDocument_AndKeepsItsId()
    {
        Drag(_one, "Note.md", "Two", (effect, highlighted) =>
        {
            Assert.Equal(DragDropEffects.Move, effect);
            Assert.True(highlighted);
        });

        Assert.False(File.Exists(Path.Combine(_root, "One", "Note.md")));
        Assert.Equal("Lock keeper notes.", File.ReadAllText(Path.Combine(_root, "Two", "Note.md")));
        Assert.Equal(_note.Id, Assert.Single(_store.GetProject(_two.Id)!.Items).Id);
    }

    [Fact]
    public void Drop_OnTheLibraryFolderItself_Works()
    {
        Drag(_one, "Note.md", Path.GetFileName(_root));

        Assert.True(File.Exists(Path.Combine(_root, "Note.md")));
        _store.SyncFolders();
        var top = Assert.Single(_store.ListProjects(), p => p.Location == "");
        Assert.Equal(_note.Id, Assert.Single(top.Items).Id);
    }

    [Fact]
    public void Drop_MovesAFileThatIsNotReadYet()
    {
        File.WriteAllText(Path.Combine(_root, "One", "Paper.pdf"), "%PDF");
        Drag(_one, "Paper.pdf", "Two");

        Assert.False(File.Exists(Path.Combine(_root, "One", "Paper.pdf")));
        Assert.True(File.Exists(Path.Combine(_root, "Two", "Paper.pdf")));
    }

    [Fact]
    public void Drop_OnItsOwnFolder_IsRefused()
    {
        Drag(_one, "Note.md", "One", (effect, highlighted) =>
        {
            Assert.Equal(DragDropEffects.None, effect);
            Assert.False(highlighted);
        });

        Assert.True(File.Exists(Path.Combine(_root, "One", "Note.md")));
    }

    [Theory]
    [InlineData(ProjectSharing.LocalModelsOnly, ProjectSharing.Shared, true)]
    [InlineData(ProjectSharing.LocalModelsOnly, ProjectSharing.ThisProjectOnly, true)]
    [InlineData(ProjectSharing.ThisProjectOnly, ProjectSharing.Shared, true)]
    [InlineData(ProjectSharing.Shared, ProjectSharing.LocalModelsOnly, false)]
    [InlineData(ProjectSharing.LocalModelsOnly, ProjectSharing.LocalModelsOnly, false)]
    public void Drop_AsksBeforeADocumentBecomesLessPrivate(ProjectSharing from, ProjectSharing to, bool asks)
    {
        _store.SetProjectSharing(_one.Id, from);
        _store.SetProjectSharing(_two.Id, to);
        var questions = new List<string>();
        Drag(_one, "Note.md", "Two", confirm: q =>
        {
            questions.Add(q);
            return false;
        });

        Assert.Equal(asks ? 1 : 0, questions.Count);
        Assert.Equal(asks, File.Exists(Path.Combine(_root, "One", "Note.md")));
        Assert.Equal(!asks, File.Exists(Path.Combine(_root, "Two", "Note.md")));
        if (asks)
        {
            Drag(_one, "Note.md", "Two", confirm: _ => true);
            Assert.True(File.Exists(Path.Combine(_root, "Two", "Note.md")));
        }
    }

    [Fact]
    public void FilesFromAnotherProgram_AreNotAcceptedByTheTree()
    {
        WpfTestHost.RunSta(() => WithWindow(window =>
        {
            var e = Raise(window, DragDrop.DragOverEvent, "Two", new DataObject(DataFormats.FileDrop, new[] { @"C:\x.md" }));
            Assert.Equal(DragDropEffects.None, e.Effects);
        }));
    }

    private void Drag(
        LibraryProject from,
        string file,
        string folder,
        Action<DragDropEffects, bool>? over = null,
        Func<string, bool>? confirm = null) =>
        WpfTestHost.RunSta(() => WithWindow(window =>
        {
            window.ConfirmMove = confirm ?? (_ => throw new InvalidOperationException("No question expected."));
            var item = window.ItemList.Items.OfType<LibraryItem>().Single(i => i.FileLabel == file);
            var data = new DataObject("Folio.LibraryItem", item.Id);
            window.BeginDrag(_store.GetProject(from.Id)!, item);
            var e = Raise(window, DragDrop.DragOverEvent, folder, data);
            over?.Invoke(e.Effects, Row(window, folder).ReadLocalValue(Control.BackgroundProperty) != DependencyProperty.UnsetValue);
            Raise(window, DragDrop.DropEvent, folder, data);
            window.EndDrag();
        }));

    private void WithWindow(Action<LibraryWindow> action) =>
        WindowScreenshot.Capture(
            new LibraryWindow((_, _) => { }, store: _store) { Width = 1100, Height = 640 },
            Path.Combine(_root, ".folio", "shot.png"),
            1.0,
            w => action((LibraryWindow)w));

    /// <summary>WPF has no public way to make drag events, so this uses its internal constructor.</summary>
    private static DragEventArgs Raise(LibraryWindow window, RoutedEvent routed, string folder, IDataObject data)
    {
        var row = Row(window, folder);
        var e = (DragEventArgs)typeof(DragEventArgs)
            .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
            .Invoke([data, DragDropKeyStates.LeftMouseButton, DragDropEffects.Move, row, new Point(5, 5)]);
        e.RoutedEvent = routed;
        row.RaiseEvent(e);
        Assert.True(e.Handled);
        return e;
    }

    private static TreeViewItem Row(LibraryWindow window, string folder)
    {
        var top = (LibraryFolderNode)window.ProjectTree.Items[0];
        var topRow = (TreeViewItem)window.ProjectTree.ItemContainerGenerator.ContainerFromItem(top);
        return top.Name == folder
            ? topRow
            : (TreeViewItem)topRow.ItemContainerGenerator.ContainerFromItem(top.Children.Single(c => c.Name == folder));
    }
}
