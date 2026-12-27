using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Folio.App.Ai;
using Folio.App.Search;

namespace Folio.App.Library;

/// <summary>
/// Keeps a research session's document, sources, notes, and links in one library project.
/// </summary>
public static class ResearchDossierStore
{
    public const string FileName = "research-session.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string PathFor(LibraryStore store, string projectId) =>
        Path.Combine(store.GetProjectDirectory(projectId), FileName);

    public static ResearchDossier? TryLoad(LibraryStore store, string projectId)
    {
        try
        {
            string path = PathFor(store, projectId);
            if (!File.Exists(path))
            {
                return null;
            }

            var dossier = JsonSerializer.Deserialize<ResearchDossier>(File.ReadAllText(path), JsonOptions);
            if (dossier is null)
            {
                return null;
            }

            dossier.ProjectId = projectId;
            return dossier;
        }
        catch
        {
            return null;
        }
    }

    public static IReadOnlyList<ResearchDossier> ListRecent(LibraryStore store)
    {
        var list = new List<ResearchDossier>();
        foreach (var project in store.ListProjects())
        {
            if (string.Equals(project.Role, MemoryLibraryStore.ProjectRole, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var dossier = TryLoad(store, project.Id);
            if (dossier is not null)
            {
                if (string.IsNullOrWhiteSpace(dossier.Title))
                {
                    dossier.Title = project.Name;
                }

                list.Add(dossier);
                continue;
            }

            var fallback = FallbackDossier(store, project);
            if (fallback is null)
            {
                continue;
            }

            list.Add(fallback);
        }

        return list
            .OrderByDescending(d => d.UpdatedUtc)
            .ToList();
    }

    /// <summary>
    /// Saves a session. <paramref name="notesItemId"/> names the notes to update, and
    /// <paramref name="continuedFromItemId"/> the document that a continued session started from.
    /// </summary>
    public static ResearchDossier Save(
        LibraryStore store,
        string projectId,
        string documentTitle,
        string documentMarkdown,
        string notesMarkdown,
        IReadOnlyList<SessionSource> sources,
        IReadOnlyList<WebSearchHit> furtherReading,
        string mode,
        string? notesItemId = null,
        string? continuedFromItemId = null)
    {
        var project = store.GetProject(projectId)
            ?? throw new InvalidOperationException("Project not found.");

        var previous = TryLoad(store, project.Id);
        string? ownOriginalId = previous?.OriginalFor(notesItemId);
        if (string.Equals(ownOriginalId, notesItemId, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(continuedFromItemId) &&
             !string.Equals(ownOriginalId, continuedFromItemId, StringComparison.OrdinalIgnoreCase)))
        {
            // The session continued these notes with another document, so their own document stays as it is.
            // Notes that were researched themselves are not a document to overwrite either.
            ownOriginalId = null;
        }

        string originalId = EnsureOriginalDocument(store, project, documentTitle, documentMarkdown, ownOriginalId);
        var sourceIds = new List<string> { originalId };

        var keptOut = sources.Where(s => StaysInOwnProject(store, s, project.Id)).ToList();
        foreach (var source in sources)
        {
            // Of a private source this project gets only the id. Continue reads it in its own project.
            string id = keptOut.Contains(source)
                ? source.LibraryItemId!
                : EnsureSourceItem(store, project.Id, source);
            if (!sourceIds.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                sourceIds.Add(id);
            }
        }

        string notesTitle = string.IsNullOrWhiteSpace(documentTitle)
            ? "Research notes"
            : "Research: " + documentTitle.Trim();
        string notesId = notesItemId ?? string.Empty;
        var existingNotes = string.IsNullOrWhiteSpace(notesId)
            ? null
            : project.Items.FirstOrDefault(i =>
                string.Equals(i.Id, notesId, StringComparison.OrdinalIgnoreCase));
        if (existingNotes is not null)
        {
            store.UpdateMarkdownItem(project.Id, existingNotes.Id, notesTitle, notesMarkdown ?? string.Empty);
            notesId = existingNotes.Id;
        }
        else
        {
            var notes = store.AddMarkdownItem(
                project.Id,
                notesTitle,
                notesMarkdown ?? string.Empty,
                LibraryItemKind.Research,
                derivedFromItemIds: sourceIds,
                createdBy: LibraryCreatedBy.Research);
            notesId = notes.Id;
        }

        var originals = new Dictionary<string, string>(previous?.OriginalByNotes ?? [], StringComparer.OrdinalIgnoreCase);
        if (previous is { NotesItemId: { Length: > 0 } lastNotes, OriginalItemId: { Length: > 0 } lastOriginal })
        {
            // A dossier from before the documents of earlier notes were kept.
            originals.TryAdd(lastNotes, lastOriginal);
        }

        originals[notesId] = originalId;

        // Continue finds these links again in the source itself.
        var privateLinks = keptOut
            .SelectMany(s => ResearchProvenance.ExtractUrls(s.Markdown).Append(s.Url))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var dossier = new ResearchDossier
        {
            ProjectId = project.Id,
            Title = string.IsNullOrWhiteSpace(documentTitle) ? project.Name : documentTitle.Trim(),
            Mode = string.IsNullOrWhiteSpace(mode) ? "Research" : mode.Trim(),
            OriginalItemId = originalId,
            NotesItemId = notesId,
            OriginalByNotes = originals,
            SourceItemIds = sourceIds,
            FurtherReading = furtherReading.Where(h => !privateLinks.Contains(h.Url)).Select(ResearchDossierLink.FromHit).ToList(),
            UpdatedUtc = DateTimeOffset.UtcNow,
        };

        Write(store, dossier);
        store.UpdateProjectMeta(
            project.Id,
            summary: "Research dossier with original document, used sources, and notes.",
            focusItemIds: sourceIds.Concat(new[] { notesId }).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        return dossier;
    }

    public static ResearchDossierLoad LoadForContinue(
        LibraryStore store,
        string projectId,
        string? preferredItemId = null)
    {
        var project = store.GetProject(projectId)
            ?? throw new InvalidOperationException("Project not found.");
        store.RemoveCompanionCopies();
        project = store.GetProject(projectId) ?? project;

        var dossier = TryLoad(store, projectId) ?? FallbackDossier(store, project)
            ?? throw new InvalidOperationException("This project has no research files to continue.");

        ApplyPreferredItem(store, project, dossier, preferredItemId);

        string documentTitle = dossier.Title;
        string documentMarkdown = string.Empty;
        if (!string.IsNullOrWhiteSpace(dossier.OriginalItemId))
        {
            var original = project.Items.FirstOrDefault(i =>
                string.Equals(i.Id, dossier.OriginalItemId, StringComparison.OrdinalIgnoreCase));
            if (original is not null)
            {
                documentTitle = original.Title;
                documentMarkdown = SafeRead(store, project.Id, original.Id);
            }
        }

        if (string.IsNullOrWhiteSpace(documentMarkdown) && !string.IsNullOrWhiteSpace(preferredItemId))
        {
            documentMarkdown = SafeRead(store, project.Id, preferredItemId);
            var preferred = project.Items.FirstOrDefault(i =>
                string.Equals(i.Id, preferredItemId, StringComparison.OrdinalIgnoreCase));
            if (preferred is not null)
            {
                documentTitle = preferred.Title;
            }
        }

        if (string.IsNullOrWhiteSpace(documentMarkdown))
        {
            documentMarkdown = "# " + project.Name + "\n\nContinue this research with the saved sources and prior notes.";
            documentTitle = string.IsNullOrWhiteSpace(documentTitle) ? project.Name : documentTitle;
        }

        string priorNotes = string.Empty;
        if (!string.IsNullOrWhiteSpace(dossier.NotesItemId))
        {
            priorNotes = SafeRead(store, project.Id, dossier.NotesItemId);
        }

        var sources = new List<SessionSource>();
        var included = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(dossier.OriginalItemId))
        {
            included.Add(dossier.OriginalItemId);
        }

        foreach (string id in dossier.SourceItemIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!included.Add(id))
            {
                continue;
            }

            var item = project.Items.FirstOrDefault(i =>
                string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase));
            if (item is null)
            {
                if (ReadElsewhere(store, project.Id, id) is { } elsewhere)
                {
                    sources.Add(elsewhere);
                }

                continue;
            }

            sources.Add(LibraryMentionFinder.ToSource(project.Id, item, SafeRead(store, project.Id, item.Id), project.Sharing == ProjectSharing.LocalModelsOnly));
        }

        foreach (var item in project.Items)
        {
            if (!included.Add(item.Id))
            {
                continue;
            }

            if (item.Kind is LibraryItemKind.Discuss || item.IsCompanionCopy)
            {
                continue;
            }

            sources.Add(LibraryMentionFinder.ToSource(project.Id, item, SafeRead(store, project.Id, item.Id), project.Sharing == ProjectSharing.LocalModelsOnly));
        }

        string corpus = documentMarkdown + "\n" + priorNotes + "\n" +
                        string.Join("\n", sources.Select(s => s.Title + "\n" + s.Markdown));
        foreach (var related in LibraryMentionFinder.FindRelatedSources(store, corpus, included, project.Id))
        {
            sources.Add(related);
            if (!string.IsNullOrWhiteSpace(related.LibraryItemId))
            {
                included.Add(related.LibraryItemId);
            }
        }

        var further = dossier.FurtherReading
            .Where(l => !string.IsNullOrWhiteSpace(l.Url))
            .Select(l => l.ToHit())
            .ToList();
        foreach (var hit in LibraryMentionFinder.ExtractFurtherReading(corpus))
        {
            if (further.All(existing => !string.Equals(existing.Url, hit.Url, StringComparison.OrdinalIgnoreCase)))
            {
                further.Add(hit);
            }
        }

        dossier.SourceItemIds = included.ToList();
        return new ResearchDossierLoad
        {
            Dossier = dossier,
            ProjectName = project.Name,
            DocumentTitle = documentTitle,
            DocumentMarkdown = documentMarkdown,
            PriorNotes = priorNotes,
            Sources = sources,
            FurtherReading = further,
        };
    }

    /// <summary>
    /// Finds saved research for the open tab. The text in the tab stays the subject: when the library
    /// holds another version under the same title, only its notes and sources come along.
    /// </summary>
    public static ResearchDossierLoad? TryLoadForOpenDocument(
        LibraryStore store,
        string documentTitle,
        string? openMarkdown = null)
    {
        var match = LibraryMentionFinder.FindProjectItemByTitle(store, documentTitle, openMarkdown);
        if (match is null)
        {
            return null;
        }

        var load = LoadForContinue(store, match.Value.Project.Id, match.Value.Item.Id);
        if (openMarkdown is null ||
            LibraryContentIdentity.SameContent(SafeRead(store, match.Value.Project.Id, match.Value.Item.Id), openMarkdown))
        {
            return load;
        }

        bool openedNotes = string.Equals(load.Dossier.NotesItemId, match.Value.Item.Id, StringComparison.OrdinalIgnoreCase);
        return load with
        {
            DocumentTitle = openedNotes ? load.DocumentTitle : documentTitle,
            DocumentMarkdown = openedNotes ? load.DocumentMarkdown : openMarkdown,
            PriorNotes = openedNotes ? openMarkdown : load.PriorNotes,
            DiffersFromLibrary = true,
        };
    }

    private static void ApplyPreferredItem(
        LibraryStore store,
        LibraryProject project,
        ResearchDossier dossier,
        string? preferredItemId)
    {
        if (string.IsNullOrWhiteSpace(preferredItemId))
        {
            return;
        }

        var preferred = project.Items.FirstOrDefault(i =>
            string.Equals(i.Id, preferredItemId, StringComparison.OrdinalIgnoreCase));
        if (preferred is null)
        {
            return;
        }

        string markdown = SafeRead(store, project.Id, preferred.Id);
        bool openedResearchNotes =
            preferred.Kind == LibraryItemKind.Research ||
            preferred.Title.Contains("research", StringComparison.OrdinalIgnoreCase) ||
            markdown.StartsWith("# Research notes", StringComparison.OrdinalIgnoreCase);
        if (openedResearchNotes)
        {
            string? recorded = dossier.OriginalFor(preferred.Id);
            dossier.NotesItemId = preferred.Id;
            var original = FindItem(project, recorded) ?? PickOriginalItem(store, project, preferred.Id);
            if (original is not null)
            {
                dossier.OriginalItemId = original.Id;
                dossier.Title = original.Title;
            }

            return;
        }

        // The notes made with this document go first; the newest notes in the project may be about another one.
        var notes = project.Items
            .Where(i => string.Equals(dossier.OriginalFor(i.Id), preferred.Id, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(i => i.CreatedUtc)
            .FirstOrDefault() ?? PickNotesItem(store, project, preferred.Id);
        dossier.OriginalItemId = preferred.Id;
        dossier.Title = preferred.Title;
        if (notes is not null)
        {
            dossier.NotesItemId = notes.Id;
        }
    }

    private static ResearchDossier? FallbackDossier(LibraryStore store, LibraryProject project)
    {
        var candidates = project.Items
            .Where(i => string.IsNullOrWhiteSpace(i.Audience))
            .ToList();
        if (candidates.Count == 0)
        {
            return null;
        }

        var notes = PickNotesItem(store, project, excludeItemId: null);
        var original = PickOriginalItem(store, project, notes?.Id);
        if (notes is null && original is null)
        {
            return null;
        }

        return new ResearchDossier
        {
            ProjectId = project.Id,
            Title = original?.Title ?? notes?.Title ?? project.Name,
            OriginalItemId = original?.Id,
            NotesItemId = notes?.Id,
            SourceItemIds = candidates.Select(i => i.Id).ToList(),
            UpdatedUtc = notes?.CreatedUtc ?? original?.CreatedUtc ?? project.UpdatedUtc,
        };
    }

    private static LibraryItem? PickNotesItem(LibraryStore store, LibraryProject project, string? excludeItemId)
    {
        return project.Items
            .Where(i => string.IsNullOrWhiteSpace(i.Audience) &&
                        !string.Equals(i.Id, excludeItemId, StringComparison.OrdinalIgnoreCase) &&
                        (i.Kind == LibraryItemKind.Research ||
                         LibraryCompanion.LooksLikeAiNotes(i.Title, SafeRead(store, project.Id, i.Id))))
            .OrderByDescending(i => i.CreatedUtc)
            .FirstOrDefault();
    }

    private static LibraryItem? PickOriginalItem(LibraryStore store, LibraryProject project, string? notesItemId)
    {
        var sources = project.Items
            .Where(i => string.IsNullOrWhiteSpace(i.Audience) &&
                        i.Kind is LibraryItemKind.Source or LibraryItemKind.Note or LibraryItemKind.Blog &&
                        !string.Equals(i.Id, notesItemId, StringComparison.OrdinalIgnoreCase) &&
                        !LibraryCompanion.LooksLikeAiNotes(i.Title, SafeRead(store, project.Id, i.Id)))
            .OrderBy(i => i.CreatedUtc)
            .ToList();

        return sources.FirstOrDefault(i =>
                   i.Title.Contains("idee", StringComparison.OrdinalIgnoreCase) ||
                   i.Title.Contains("idea", StringComparison.OrdinalIgnoreCase) ||
                   i.Title.Contains("draft", StringComparison.OrdinalIgnoreCase))
               ?? sources.FirstOrDefault();
    }

    private static LibraryItem? FindItem(LibraryProject? project, string? itemId) =>
        string.IsNullOrWhiteSpace(itemId)
            ? null
            : project?.Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The library item for the researched document. Only the document recorded with these notes gets new
    /// text. A title says nothing about which document it is: many are called "Untitled".
    /// </summary>
    private static string EnsureOriginalDocument(
        LibraryStore store,
        LibraryProject project,
        string title,
        string markdown,
        string? ownOriginalId)
    {
        var own = FindItem(project, ownOriginalId);
        var sameText = project.Items
            .Where(i => string.IsNullOrWhiteSpace(i.Audience))
            .OrderByDescending(i => ReferenceEquals(i, own))
            .FirstOrDefault(i => LibraryContentIdentity.SameContent(SafeRead(store, project.Id, i.Id), markdown));
        if (sameText is not null)
        {
            return sameText.Id;
        }

        if (own is not null)
        {
            store.UpdateMarkdownItem(project.Id, own.Id, title, markdown ?? string.Empty);
            return own.Id;
        }

        return store.AddMarkdownItem(
            project.Id,
            string.IsNullOrWhiteSpace(title) ? "Original document" : title.Trim(),
            markdown ?? string.Empty,
            LibraryItemKind.Source,
            sourceHint: "research-original",
            createdBy: LibraryCreatedBy.Research).Id;
    }

    /// <summary>
    /// True for a library source that must not get a copy or a link in the target project, because its own
    /// project is private. The setting may have changed since the source was attached. A project that cannot
    /// be read counts as private.
    /// </summary>
    public static bool StaysInOwnProject(LibraryStore store, SessionSource source, string targetProjectId)
    {
        if (string.IsNullOrWhiteSpace(source.LibraryItemId))
        {
            return false;
        }

        var place = LibraryItemSaver.Resolve(store, new LibraryItemRef(source.LibraryProjectId ?? targetProjectId, source.LibraryItemId));
        string? projectId = place?.ProjectId ?? source.LibraryProjectId;
        return !string.Equals(projectId, targetProjectId, StringComparison.OrdinalIgnoreCase) &&
               (source.LocalOnly || projectId is null || !store.IsShared(projectId));
    }

    /// <summary>A source that the research names by id, read in the project where it is kept.</summary>
    private static SessionSource? ReadElsewhere(LibraryStore store, string projectId, string itemId)
    {
        var place = LibraryItemSaver.Resolve(store, new LibraryItemRef(projectId, itemId));
        var project = place is null ? null : store.GetProject(place.ProjectId);
        return FindItem(project, itemId) is { } item
            ? LibraryMentionFinder.ToSource(
                project!.Id, item, SafeRead(store, project.Id, item.Id), project.Sharing == ProjectSharing.LocalModelsOnly)
            : null;
    }

    private static string EnsureSourceItem(LibraryStore store, string projectId, SessionSource source)
    {
        var project = store.GetProject(projectId)
            ?? throw new InvalidOperationException("Project not found.");

        if (!string.IsNullOrWhiteSpace(source.LibraryItemId) &&
            string.Equals(source.LibraryProjectId, projectId, StringComparison.OrdinalIgnoreCase) &&
            project.Items.Any(i => string.Equals(i.Id, source.LibraryItemId, StringComparison.OrdinalIgnoreCase)))
        {
            return source.LibraryItemId!;
        }

        var existing = project.Items.FirstOrDefault(i =>
            (!string.IsNullOrWhiteSpace(source.Hint) &&
             string.Equals(i.SourceHint, source.Hint, StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrWhiteSpace(source.Url) &&
             string.Equals(i.SourceHint, source.Url, StringComparison.OrdinalIgnoreCase)) ||
            LibraryContentIdentity.SameContent(SafeRead(store, projectId, i.Id), source.Markdown));
        if (existing is not null)
        {
            return existing.Id;
        }

        string hint = source.Hint ?? source.Url ?? source.Title;
        return store.AddMarkdownItem(
            projectId,
            source.Title,
            source.Markdown,
            LibraryItemKind.Source,
            sourceHint: hint,
            createdBy: LibraryCreatedBy.Research).Id;
    }

    private static void Write(LibraryStore store, ResearchDossier dossier)
    {
        string path = PathFor(store, dossier.ProjectId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(dossier, JsonOptions));
    }

    private static string SafeRead(LibraryStore store, string projectId, string itemId)
    {
        try
        {
            return store.ReadItemMarkdown(projectId, itemId);
        }
        catch
        {
            return string.Empty;
        }
    }
}
