using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Folio.App.Search;

namespace Folio.App.Library;

/// <summary>What one research or article session worked with, so its notes can find it again.</summary>
public sealed class ResearchOrigin
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>The id in the notes, or the id of the library item that the session was saved as.</summary>
    public string Id { get; set; } = string.Empty;

    public DateTimeOffset SavedUtc { get; set; } = DateTimeOffset.UtcNow;

    public ResearchOriginSource? Document { get; set; }

    public List<ResearchOriginSource> Sources { get; set; } = new();

    public List<ResearchDossierLink> Links { get; set; } = new();
}

/// <summary>
/// One source. A library item is kept as a reference, so its text stays in its own project. Other text,
/// such as an unsaved tab or a pasted note, is kept here because nothing else holds it.
/// </summary>
public sealed class ResearchOriginSource
{
    public string? Title { get; set; }
    public SessionSourceKind Kind { get; set; } = SessionSourceKind.Text;
    public string? Url { get; set; }
    public string? Hint { get; set; }
    public string? ProjectId { get; set; }
    public string? ItemId { get; set; }
    public string? Text { get; set; }

    /// <summary>The library text at the time, to notice a later change.</summary>
    public string? ContentHash { get; set; }
}

/// <summary>Files under LibraryRoot/research-origins, one for each session.</summary>
public sealed class ResearchOriginStore(LibraryStore store)
{
    public const string FolderName = "research-origins";

    private static readonly Regex IdPattern = new("^[0-9a-f]{16,32}$", RegexOptions.CultureInvariant);

    private static readonly Regex NotesLine = new(
        @"^- Folio session: `([0-9a-f]{16})`\s*$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string NewId() => Guid.NewGuid().ToString("N")[..16];

    public static string FormatLine(string id) => $"- Folio session: `{id}`";

    /// <summary>The id at the top of the notes. An id further down belongs to earlier notes that were quoted.</summary>
    public static string? FindId(string? markdown)
    {
        Match match = NotesLine.Match(markdown ?? string.Empty);
        return match.Success ? match.Groups[1].Value : null;
    }

    private string PathFor(string id) => Path.Combine(store.Root, FolderName, id + ".json");

    public ResearchOrigin? TryLoad(string? id)
    {
        if (id is null || !IdPattern.IsMatch(id) || !File.Exists(PathFor(id)))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ResearchOrigin>(File.ReadAllText(PathFor(id)), JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            CrashLog.Write("ResearchOriginStore.TryLoad", ex);
            return null;
        }
    }

    public ResearchOrigin Keep(
        string id,
        SessionSource? document,
        IEnumerable<SessionSource> sources,
        IEnumerable<WebSearchHit> links)
    {
        var origin = new ResearchOrigin
        {
            Id = id,
            Document = document is null ? null : Describe(document),
            Sources = sources.Select(Describe).ToList(),
            Links = links.Select(ResearchDossierLink.FromHit).ToList(),
        };
        Write(origin);
        return origin;
    }

    /// <summary>Lets the saved library item find the same session, also when the id line is edited out of the text.</summary>
    public void KeepForItem(string? id, string itemId)
    {
        if (TryLoad(id) is { } origin)
        {
            origin.Id = itemId;
            Write(origin);
        }
    }

    public void Forget(string id)
    {
        try
        {
            if (IdPattern.IsMatch(id))
            {
                File.Delete(PathFor(id));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The folder does not exist, or another program holds the file.
        }
    }

    private void Write(ResearchOrigin origin)
    {
        if (!IdPattern.IsMatch(origin.Id))
        {
            throw new ArgumentException("Not a session id: " + origin.Id);
        }

        AtomicFile.WriteAllText(PathFor(origin.Id), JsonSerializer.Serialize(origin, JsonOptions));
    }

    private ResearchOriginSource Describe(SessionSource source)
    {
        var described = new ResearchOriginSource { Kind = source.Kind, Url = source.Url, Hint = source.Hint };
        LibraryItemRef? item = source is { LibraryProjectId: { } projectId, LibraryItemId: { } itemId }
            ? LibraryItemSaver.Resolve(store, new LibraryItemRef(projectId, itemId))
            : null;
        LibraryProject? project = item is null ? null : store.GetProject(item.ProjectId);
        if (item is null || project is null)
        {
            // Local-only text has no place outside its project, also not when that project is gone.
            described.Title = source.LocalOnly ? null : source.Title;
            described.Text = source.LocalOnly ? null : source.Markdown;
            return described;
        }

        described.ProjectId = item.ProjectId;
        described.ItemId = item.ItemId;
        if (project.Sharing != ProjectSharing.Shared)
        {
            described.Url = null;
            described.Hint = null;
            return described;
        }

        described.Title = source.Title;
        string current = store.ReadItemMarkdown(item.ProjectId, item.ItemId);
        described.ContentHash = LibraryContentIdentity.Hash(current);
        if (!LibraryContentIdentity.SameContent(current, source.Markdown))
        {
            // The tab held unsaved changes. The session read those, not the library text.
            described.Text = source.Markdown;
        }

        return described;
    }
}

/// <summary>The sources behind a text, with a plain sentence about what was found and what was not.</summary>
public sealed record RecoveredSources(
    IReadOnlyList<SessionSource> Sources,
    IReadOnlyList<WebSearchHit> Links,
    string Message)
{
    public static readonly RecoveredSources None = new([], [], string.Empty);
}

/// <summary>
/// Finds the sources of research notes, or of an article, from what Folio recorded. It uses only recorded
/// links, never a likeness in title or subject. When there is no record it says so.
/// </summary>
public static class ResearchSourceFinder
{
    private static readonly Regex NotesHeading = new(
        @"\A\s*#\s+(Research|Gap map|Prior art|Contradiction hunt|Cross-project transfer|Transfer|Hypothesis sheet|Synthesis draft|Synthesis) notes:",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex OldSourceIds = new(
        @"^- Source item ids: (.+)$", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly Regex MarkdownLink = new(
        @"^- \[(.+?)\]\((https?://\S+)\)", RegexOptions.CultureInvariant);

    public static bool IsResearchNotes(string? markdown) => NotesHeading.IsMatch(markdown ?? string.Empty);

    public static RecoveredSources Find(
        LibraryStore store,
        string? markdown,
        LibraryItemRef? item = null,
        string? filePath = null,
        string? sessionId = null)
    {
        item = item is null ? FindByFile(store, filePath) : LibraryItemSaver.Resolve(store, item);
        bool notes = IsResearchNotes(markdown);
        var origins = new ResearchOriginStore(store);
        // The text decides first: a copy of the notes can be saved over another item.
        ResearchOrigin? origin = (notes ? origins.TryLoad(ResearchOriginStore.FindId(markdown)) : null)
                                 ?? origins.TryLoad(sessionId)
                                 ?? origins.TryLoad(item?.ItemId);
        return origin is not null ? FromOrigin(store, origin, item, notes) : FromLibrary(store, markdown, item, notes);
    }

    private static RecoveredSources FromOrigin(LibraryStore store, ResearchOrigin origin, LibraryItemRef? self, bool notes)
    {
        var sources = new List<SessionSource>();
        int missing = 0;
        int changed = 0;
        var recorded = (origin.Document is null ? [] : new[] { origin.Document }).Concat(origin.Sources);
        foreach (ResearchOriginSource source in recorded)
        {
            if (source.ItemId is not null && self is not null &&
                string.Equals(source.ItemId, self.ItemId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (source.Text is not null)
            {
                sources.Add(new SessionSource(
                    source.Title ?? "Untitled source",
                    source.Kind,
                    source.Text,
                    source.Url,
                    source.Hint,
                    localOnly: source.ProjectId is not null &&
                               store.GetProject(source.ProjectId)?.Sharing == ProjectSharing.LocalModelsOnly));
                continue;
            }

            SessionSource? found = source.ItemId is null ? null : Read(store, source.ProjectId, source.ItemId);
            if (found is null)
            {
                missing++;
                continue;
            }

            if (source.ContentHash is not null && source.ContentHash != LibraryContentIdentity.Hash(found.Markdown))
            {
                changed++;
            }

            sources.Add(found);
        }

        var links = origin.Links.Where(l => l.Url.Length > 0).Select(l => l.ToHit()).ToList();
        string what = notes ? "this research" : "this article";
        string message = sources.Count == 0 && links.Count == 0
            ? $"Folio has a record of {what}, but no sources or links were attached to it."
            : $"Attached from {what}: {Count(sources.Count, "source")} and {Count(links.Count, "link")}.";
        return new RecoveredSources(sources, links, message + Remarks(missing, changed));
    }

    /// <summary>For text from before Folio kept sessions: the saved research, or the sources recorded with the item.</summary>
    private static RecoveredSources FromLibrary(LibraryStore store, string? markdown, LibraryItemRef? item, bool notes)
    {
        LibraryItem? own = item is null
            ? null
            : store.GetProject(item.ProjectId)?.Items.FirstOrDefault(i => Same(i.Id, item.ItemId));
        ResearchDossier? dossier = item is null ? null : ResearchDossierStore.TryLoad(store, item.ProjectId);
        if (dossier is not null && !Same(dossier.NotesItemId, item!.ItemId))
        {
            // The project was used for other research since then.
            dossier = null;
        }

        var ids = new List<(string? Project, string Id)>();
        if (dossier is not null)
        {
            ids.AddRange(new[] { dossier.OriginalItemId }.Concat(dossier.SourceItemIds)
                .OfType<string>().Select(id => ((string?)item!.ProjectId, id)));
        }

        ids.AddRange((own?.DerivedFromItemIds ?? []).Select(id => ((string?)item!.ProjectId, id)));
        if (notes && OldSourceIds.Match(markdown ?? string.Empty) is { Success: true } line)
        {
            ids.AddRange(Regex.Matches(line.Groups[1].Value, "`([0-9a-fA-F]{8,})`").Select(m => (item?.ProjectId, m.Groups[1].Value)));
        }

        var sources = new List<SessionSource>();
        int missing = 0;
        foreach (var (project, id) in ids.Where(i => !Same(i.Id, item?.ItemId)).DistinctBy(i => i.Id.ToLowerInvariant()))
        {
            if (Read(store, project, id) is { } found)
            {
                sources.Add(found);
            }
            else
            {
                missing++;
            }
        }

        var links = dossier?.FurtherReading.Where(l => l.Url.Length > 0).Select(l => l.ToHit()).ToList() ?? [];
        if (!notes)
        {
            return sources.Count == 0 && missing == 0
                ? RecoveredSources.None
                : new RecoveredSources(
                    sources, links, $"Attached from the library record of this text: {Count(sources.Count, "source")}." + Remarks(missing, 0));
        }

        int recordedLinks = links.Count;
        foreach (WebSearchHit hit in LinksIn(markdown!).Where(h => links.All(l => !Same(l.Url, h.Url))).ToList())
        {
            links.Add(hit);
        }

        string fromText = links.Count > recordedLinks
            ? $" {Count(links.Count - recordedLinks, "link")} {(links.Count - recordedLinks == 1 ? "comes" : "come")} from the text of the notes."
            : string.Empty;
        if (sources.Count > 0)
        {
            return new RecoveredSources(
                sources, links, $"Attached from the saved research: {Count(sources.Count, "source")}." + fromText + Remarks(missing, 0));
        }

        return new RecoveredSources(
            [],
            links,
            "Folio did not record which sources these notes used, so it cannot attach them. " +
            "Use Add to attach them yourself." + fromText + Remarks(missing, 0));
    }

    /// <summary>Addresses in the notes, without those that Folio already marked as written by a model.</summary>
    private static IEnumerable<WebSearchHit> LinksIn(string markdown)
    {
        string text = markdown.Replace("\r\n", "\n");
        var unsure = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string heading in new[] { "\n## Links to check\n", "\n## Provenance check\n" })
        {
            int start = text.IndexOf(heading, StringComparison.Ordinal);
            if (start >= 0)
            {
                int end = text.IndexOf("\n## ", start + heading.Length, StringComparison.Ordinal);
                unsure.UnionWith(Ai.ResearchProvenance.ExtractUrls(end < 0 ? text[start..] : text[start..end]));
            }
        }

        var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in text.Split('\n'))
        {
            if (MarkdownLink.Match(line) is { Success: true } link)
            {
                titles.TryAdd(link.Groups[2].Value, link.Groups[1].Value);
            }
        }

        return Ai.ResearchProvenance.ExtractUrls(text)
            .Where(url => !unsure.Contains(url))
            .Select(url => new WebSearchHit(
                titles.GetValueOrDefault(url, url), url, "Named in the research notes.", "notes"));
    }

    private static SessionSource? Read(LibraryStore store, string? projectId, string itemId)
    {
        LibraryItemRef? found = LibraryItemSaver.Resolve(store, new LibraryItemRef(projectId ?? string.Empty, itemId));
        LibraryProject? project = found is null ? null : store.GetProject(found.ProjectId);
        LibraryItem? item = project?.Items.FirstOrDefault(i => Same(i.Id, itemId));
        if (project is null || item is null)
        {
            return null;
        }

        try
        {
            return LibraryMentionFinder.ToSource(
                project.Id,
                item,
                store.ReadItemMarkdown(project.Id, item.Id),
                project.Sharing == ProjectSharing.LocalModelsOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            CrashLog.Write("ResearchSourceFinder.Read", ex);
            return null;
        }
    }

    private static LibraryItemRef? FindByFile(LibraryStore store, string? filePath) =>
        filePath is null
            ? null
            : store.ListProjects()
                .SelectMany(p => p.Items
                    .Where(i => LibraryContentIdentity.HintsMatch(i.SourceHint, filePath))
                    .Select(i => new LibraryItemRef(p.Id, i.Id)))
                .FirstOrDefault();

    private static string Remarks(int missing, int changed) =>
        (missing > 0 ? $" {Count(missing, "source")} can no longer be found in the library." : string.Empty) +
        (changed > 0 ? $" {Count(changed, "source")} changed in the library since then; you see the current text." : string.Empty);

    private static string Count(int number, string word) => number == 1 ? $"1 {word}" : $"{number} {word}s";

    private static bool Same(string? left, string? right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
