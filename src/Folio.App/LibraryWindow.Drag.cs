using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Folio.App.Library;

namespace Folio.App;

/// <summary>Moving a document to another folder: by dragging it to the tree, or with "Move to" in its menu.</summary>
public partial class LibraryWindow
{
    private const string DragFormat = "Folio.LibraryItem";
    private const int ExpandAfterMilliseconds = 700;
    private const double ScrollEdge = 24;
    private static readonly Brush DropBrush = new SolidColorBrush(Color.FromRgb(0xDD, 0xEE, 0xEB));

    private Point _pressedAt;
    private LibraryItem? _pressed;
    private (LibraryProject Project, LibraryItem Item)? _dragged;
    private LibraryFolderNode? _droppedOn;
    private TreeViewItem? _dropRow;
    private long _dropRowSince;

    /// <summary>Asks before a document leaves a private folder. Tests replace it.</summary>
    internal Func<string, bool>? ConfirmMove { get; set; }

    private void ItemList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pressedAt = e.GetPosition(this);
        _pressed = Above<ButtonBase>(e.OriginalSource) is null
            ? Above<ListBoxItem>(e.OriginalSource)?.DataContext as LibraryItem
            : null;
    }

    private void ItemList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _pressed = null;
        }

        if (_pressed is not { } item || SelectedProject is not { } project)
        {
            return;
        }

        var moved = e.GetPosition(this) - _pressedAt;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _pressed = null;
        ItemList.SelectedItem = item;
        BeginDrag(project, item);
        try
        {
            DragDrop.DoDragDrop(ItemList, new DataObject(DragFormat, item.Id), DragDropEffects.Move);
        }
        finally
        {
            EndDrag();
        }
    }

    internal void BeginDrag(LibraryProject project, LibraryItem item)
    {
        _dragged = (project, item);
        _droppedOn = null;
    }

    /// <summary>The move waits until the drag is over, because it can ask a question.</summary>
    internal void EndDrag()
    {
        var dragged = _dragged;
        var target = _droppedOn;
        _dragged = null;
        _droppedOn = null;
        MarkDropRow(null);
        if (dragged is var (project, item) && target is not null)
        {
            RunOnItem(() => MoveTo(project, item, target));
        }
    }

    private void ProjectTree_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var row = Above<TreeViewItem>(e.OriginalSource);
        bool allowed = DropFolder(e, row) is not null;
        e.Effects = allowed ? DragDropEffects.Move : DragDropEffects.None;
        if (_dragged is null)
        {
            return;
        }

        if (!ReferenceEquals(row, _dropRow))
        {
            MarkDropRow(row);
            if (allowed)
            {
                row!.Background = DropBrush;
            }
        }
        else if (row is { IsExpanded: false } && Environment.TickCount64 - _dropRowSince > ExpandAfterMilliseconds)
        {
            row.IsExpanded = true;
        }

        if (Below<ScrollViewer>(ProjectTree) is { } scroll)
        {
            double y = e.GetPosition(ProjectTree).Y;
            if (y < ScrollEdge)
            {
                scroll.LineUp();
            }
            else if (y > ProjectTree.ActualHeight - ScrollEdge)
            {
                scroll.LineDown();
            }
        }
    }

    private void ProjectTree_DragLeave(object sender, DragEventArgs e) => MarkDropRow(null);

    private void ProjectTree_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        _droppedOn = DropFolder(e, Above<TreeViewItem>(e.OriginalSource));
        e.Effects = _droppedOn is null ? DragDropEffects.None : DragDropEffects.Move;
    }

    private LibraryFolderNode? DropFolder(DragEventArgs e, TreeViewItem? row) =>
        _dragged is var (project, item) &&
        e.Data.GetDataPresent(DragFormat) &&
        row?.DataContext is LibraryFolderNode node &&
        CanMove(project, item, node)
            ? node
            : null;

    private void MarkDropRow(TreeViewItem? row)
    {
        _dropRow?.ClearValue(BackgroundProperty);
        _dropRow = row;
        _dropRowSince = Environment.TickCount64;
    }

    /// <summary>Moving a linked document would move the text it is linked to, so that is not offered.</summary>
    private static bool CanMove(LibraryProject project, LibraryItem item, LibraryFolderNode target) =>
        !item.IsLink && target.Project?.Id != project.Id;

    private void MoveTo(LibraryProject project, LibraryItem item, LibraryFolderNode folder) =>
        // The library folder itself is not a project until it holds a document.
        MoveTo(project, item, folder.Project ?? _store.CreateProject(folder.Name, workspaceRootPath: folder.Folder));

    private void MoveTo(LibraryProject project, LibraryItem item, LibraryProject target)
    {
        // Read again: who may read a folder can have changed since the window was drawn.
        var from = _store.GetProject(project.Id)?.Sharing ?? project.Sharing;
        var to = _store.GetProject(target.Id)?.Sharing ?? target.Sharing;
        if (to < from && !AskMove(
                $"\"{item.FileLabel}\" is in a private folder. In \"{target.Name}\", " +
                (to == ProjectSharing.Shared
                    ? "every session can read it through memory, also with online models."
                    : "sessions that attach the folder can also send it to online models.") +
                "\n\nMove it?"))
        {
            return;
        }

        if (item.IsUnread)
        {
            _store.MoveUnreadFile(item.SourceHint!, target.Id);
        }
        else
        {
            _store.MoveItem(project.Id, item.Id, target.Id);
        }

        ReloadProjects(project.Id);
    }

    private bool AskMove(string question) =>
        ConfirmMove?.Invoke(question) ??
        MessageBox.Show(this, question, "Folio", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    private static T? Above<T>(object? source) where T : DependencyObject
    {
        var part = source as DependencyObject;
        while (part is not null and not T)
        {
            part = part is Visual ? VisualTreeHelper.GetParent(part) : LogicalTreeHelper.GetParent(part);
        }

        return part as T;
    }

    private static T? Below<T>(DependencyObject part) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(part); i++)
        {
            var child = VisualTreeHelper.GetChild(part, i);
            if ((child as T ?? Below<T>(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
