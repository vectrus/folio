using Folio.App.Library;

namespace Folio.App.Ai;

/// <summary>
/// Snapshot of an open editor tab for a discussion session.
/// </summary>
public sealed record DiscussTabSnapshot(
    string Key,
    string Title,
    string Markdown,
    string SelectedText,
    LibraryItemRef? Library = null);

/// <summary>
/// Live editor state the discussion window reads so the human can keep editing.
/// </summary>
public sealed record DiscussHostState(
    DiscussTabSnapshot? CurrentTab,
    IReadOnlyList<DiscussTabSnapshot> OpenTabs);

/// <summary>
/// Optional library item pinned as the discussion document.
/// </summary>
public sealed record DiscussLibraryPin(
    string ProjectId,
    string ItemId,
    string Title,
    string Markdown);
