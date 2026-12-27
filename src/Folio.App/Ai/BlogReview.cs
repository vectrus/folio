using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Folio.App.Library;

namespace Folio.App.Ai;

public enum BlogCheckKind
{
    Facts,
    Style,
    Moral,
    Thinking,
}

public enum BlogCheckStatus
{
    Findings,
    NoFindings,

    /// <summary>There was no material for this check, so no model was asked.</summary>
    NothingToCompare,

    /// <summary>The model answered in another form. That is not the same as finding nothing.</summary>
    Unreadable,
}

/// <summary>One text that a check compares the draft with. The id is how a finding refers to it.</summary>
/// <param name="IsOwnPost">Published by the author. It shows what the author wrote, and is no independent proof.</param>
public sealed record BlogBasisText(string Id, string Title, string Text, bool LocalOnly = false, bool IsOwnPost = false);

/// <summary>What a check compares with. <paramref name="Missing"/> says why there is nothing.</summary>
public sealed record BlogCheckBasis(IReadOnlyList<BlogBasisText> Texts, string Missing = "")
{
    public bool IsEmpty => Texts.Count == 0;
}

/// <summary>One remark. Folio looks both quotes up itself, because a model can quote what is not there.</summary>
public sealed record BlogFinding(
    string Passage,
    string Problem,
    string BasisTitle,
    string BasisQuote,
    string? Suggestion,
    bool PassageFound,
    string BasisWarning);

public sealed record BlogCheckReport(
    BlogCheckKind Kind,
    BlogCheckStatus Status,
    IReadOnlyList<BlogFinding> Findings,
    string Message,
    IReadOnlyList<string> ComparedWith,
    string CheckedText,
    string ModelLabel,
    DateTimeOffset At);

public enum BlogChangeState
{
    Open,
    Accepted,
    Rejected,
}

/// <summary>A change that a model proposes. It reaches the text only when the person accepts it.</summary>
public sealed class BlogChange(string old, string @new, string why, string from)
{
    public string Old { get; } = old;

    /// <summary>The proposed text, or another version of it that the person chose.</summary>
    public string New { get; set; } = @new;

    public string Why { get; } = why;
    public string From { get; } = from;
    public BlogChangeState State { get; set; }

    /// <summary>Where the person selected the passage. Null for a passage that a model quoted.</summary>
    public int? Near { get; init; }
}

public sealed record BlogReply(RedTeamTurn Turn, IReadOnlyList<BlogChange> Changes);

public enum PassageMatch
{
    Missing,
    Once,
    Several,
}

/// <summary>Finds a quoted passage, also when line breaks, spaces, or the shape of quotation marks differ.</summary>
public static class PassageFinder
{
    public static PassageMatch Find(string text, string? passage, out int start, out int length)
    {
        start = 0;
        length = 0;
        if (string.IsNullOrWhiteSpace(passage))
        {
            return PassageMatch.Missing;
        }

        string[] words = Plain(passage).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var pattern = new Regex(string.Join(@"\s+", words.Select(Regex.Escape)), RegexOptions.CultureInvariant);
        Match first = pattern.Match(Plain(text));
        if (!first.Success)
        {
            return PassageMatch.Missing;
        }

        start = first.Index;
        length = first.Length;
        return pattern.Match(Plain(text), first.Index + 1).Success ? PassageMatch.Several : PassageMatch.Once;
    }

    public static bool Contains(string text, string? passage) =>
        Find(text, passage, out _, out _) != PassageMatch.Missing;

    /// <summary>Every character keeps its place, so a position here is a position in the real text.</summary>
    private static string Plain(string text) => text
        .Replace('\u2018', '\'').Replace('\u2019', '\'')
        .Replace('\u201C', '"').Replace('\u201D', '"').Replace('\u201E', '"')
        .Replace('\u00A0', ' ');
}

/// <summary>Collects the material for each check.</summary>
public static class BlogCheckBases
{
    public static BlogCheckBasis Facts(
        string documentTitle,
        string documentMarkdown,
        IEnumerable<SessionSource> sources)
    {
        var texts = new List<BlogBasisText>();
        void Add(string title, string text, bool localOnly, ArticlePublication? publication = null)
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                string name = publication is not null ? PostName(title, publication)
                    : ResearchSourceFinder.IsResearchNotes(text) ? title + " (research notes, written by a model)" : title;
                texts.Add(new BlogBasisText($"S{texts.Count + 1}", name, text.Trim(), localOnly, publication is not null));
            }
        }

        bool local = documentMarkdown.StartsWith(LocalOnlyText.Marker, StringComparison.Ordinal);
        Add(documentTitle, local ? documentMarkdown[LocalOnlyText.Marker.Length..] : documentMarkdown, local);
        foreach (SessionSource source in sources)
        {
            Add(source.Title, source.Markdown, source.LocalOnly, source.Publication);
        }

        return new BlogCheckBasis(
            texts,
            "There is no source with text to compare with. Add a source, or select a link under Further reading and choose Add as source.");
    }

    private static string PostName(string title, ArticlePublication publication) =>
        $"{title} (your published post, {GeometricMemoryTime.Day(publication.Date)})";

    /// <summary>Adds the author's published posts about the subject, with an id that starts with P.</summary>
    public static BlogCheckBasis WithPosts(BlogCheckBasis basis, IReadOnlyList<SessionSource> posts, string subject) =>
        basis with
        {
            Texts =
            [
                .. basis.Texts,
                .. posts.Select((post, i) => new BlogBasisText(
                    $"P{i + 1}", PostName(post.Title, post.Publication!), BlogSupportFinder.Relevant(post.Markdown, subject), IsOwnPost: true)),
            ],
        };

    public static BlogCheckBasis Style(string? voiceProfile, IEnumerable<(string Title, string Text)> ownTexts)
    {
        var texts = new List<BlogBasisText>();
        if (!string.IsNullOrWhiteSpace(voiceProfile))
        {
            texts.Add(new BlogBasisText("V1", "Voice profile", voiceProfile.Trim()));
        }

        foreach (var (title, text) in ownTexts)
        {
            texts.Add(new BlogBasisText($"V{texts.Count + 1}", "Your text: " + title, text));
        }

        return new BlogCheckBasis(texts, "There is no voice profile and no text of your own. Add them with Writing style.");
    }

    public static BlogCheckBasis Moral(string? moral) =>
        new(string.IsNullOrWhiteSpace(moral) ? [] : [new BlogBasisText("M1", "MORAL.md", moral.Trim())],
            "MORAL.md is empty. Write it under Library, Guidance, rules, and moral.");

    public const int PostsPerCheck = 3;

    /// <summary>
    /// The author's published posts, and passages from memory, about the subject of the draft. Output that only
    /// a model wrote, this article, and its own sources stay out: they do not show how the author thinks. An
    /// attached post of the author does.
    /// </summary>
    public static BlogCheckBasis Thinking(LibraryStore store, string draft, int maxCharacters, IEnumerable<string> ownItemIds, IEnumerable<string>? attachedItemIds = null)
    {
        var skip = new HashSet<string>(ownItemIds, StringComparer.OrdinalIgnoreCase);
        var excluded = new List<string>();
        BlogCheckBasis posts = WithPosts(new BlogCheckBasis([]), PublishedPosts.Find(store, draft, PostsPerCheck, skip), draft);
        skip.UnionWith(attachedItemIds ?? []);
        foreach (LibraryProject project in store.ListProjects())
        {
            foreach (LibraryItem item in project.Items)
            {
                bool modelOnly = item.CreatedBy is LibraryCreatedBy.Research or LibraryCreatedBy.RedTeam or LibraryCreatedBy.Summarize ||
                                 item.Kind is LibraryItemKind.Research or LibraryItemKind.RedTeam or LibraryItemKind.Summarize;
                if (modelOnly || item.Publication is not null || skip.Contains(item.Id) || (item.LinkedItemId is not null && skip.Contains(item.LinkedItemId)))
                {
                    excluded.Add(GeometricMemoryMath.NodeId(project.Id, item.Id));
                }
            }
        }

        GeometricMemoryQueryResult found = GeometricMemoryStore.ForLibrary(store).Query(
            store,
            draft,
            maxCharacters,
            topK: 8,
            excludeNodeIds: excluded,
            excludeProjectIds: store.ListPrivateProjectIds(),
            excerptChars: 1_200);
        var texts = found.Hits
            .Where(h => !string.IsNullOrWhiteSpace(h.Excerpt))
            .Select((h, i) => new BlogBasisText($"K{i + 1}", $"{h.Node.Title} ({KindName(h.Node.Kind)}, {h.Node.ProjectName})", h.Excerpt.Trim()))
            .ToList();
        return new BlogCheckBasis(
            [.. posts.Texts, .. texts],
            "Memory and the library hold nothing of yours about this subject. Notes, articles, and discussions that you save are used here. " +
            "Private projects are left out.");
    }

    private static string KindName(LibraryItemKind kind) => kind switch
    {
        LibraryItemKind.Note => "your note",
        LibraryItemKind.Blog => "article",
        LibraryItemKind.Discuss => "discussion",
        _ => "saved document",
    };
}

/// <summary>Reads the changes and findings out of an answer.</summary>
public static class BlogReplyParser
{
    private const RegexOptions Options = RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex ChangeBlock = new("<change>(.*?)</change>", Options);
    private static readonly Regex SolutionBlock = new("<solution>(.*?)</solution>", Options);
    private static readonly Regex QueryBlock = new("<query>(.*?)</query>", Options);
    private static readonly Regex VersionBlock = new("<version>(.*?)</version>", Options);
    private static readonly Regex FindingBlock = new("<finding>(.*?)</finding>", Options);

    /// <summary>The answer without the change blocks, and the changes.</summary>
    public static (string Text, IReadOnlyList<(string Old, string New, string Why)> Changes) Changes(string reply)
    {
        var changes = new List<(string, string, string)>();
        string text = ChangeBlock.Replace(reply, match =>
        {
            string block = match.Groups[1].Value;
            if (Field(block, "old") is not { Length: > 0 } old || Field(block, "new") is not { } @new || old == @new)
            {
                return match.Value;
            }

            changes.Add((old, @new, Field(block, "why") ?? string.Empty));
            return $"[Change {changes.Count}]";
        });
        return (text.Trim(), changes);
    }

    /// <summary>The versions in an answer, without repeats and without texts that are there already.</summary>
    public static IReadOnlyList<string> Versions(string reply, IEnumerable<string> known)
    {
        var seen = new HashSet<string>(known.Select(k => k.Trim()), StringComparer.Ordinal);
        return VersionBlock.Matches(reply)
            .Select(m => m.Groups[1].Value.Trim())
            .Where(v => v.Length > 0 && seen.Add(v))
            .ToList();
    }

    /// <summary>The solutions in an answer. Folio looks each quote up in the text that the model names.</summary>
    public static IReadOnlyList<(string New, string Why, BlogSupport? Support, string Quote, string Warning)> Solutions(
        string reply, IReadOnlyList<BlogSupport> supports)
    {
        var solutions = new List<(string, string, BlogSupport?, string, string)>();
        foreach (Match match in SolutionBlock.Matches(reply))
        {
            string block = match.Groups[1].Value;
            if (Field(block, "new") is not { } text)
            {
                continue;
            }

            string id = (Field(block, "source") ?? string.Empty).Trim('[', ']', ' ');
            string quote = Field(block, "source_quote") ?? string.Empty;
            BlogSupport? support = supports.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
            string warning = support is null
                ? id.Length == 0 || id.Equals("none", StringComparison.OrdinalIgnoreCase) ? string.Empty
                    : "The model named a source that Folio did not give it. Judge this one yourself."
                : quote.Length == 0 ? "The model gave no quote from this source. Read it before you rely on it."
                : !PassageFinder.Contains(support.Text, InText(support.Text, quote)) ? "Folio cannot find this quote in the source. Do not rely on it."
                : support.Source?.Publication is not null ? "This is your own post. It shows what you wrote earlier; it does not prove that the claim is right."
                : string.Empty;
            solutions.Add((text, Field(block, "why") ?? string.Empty, support, quote, warning));
        }

        return solutions;
    }

    public static IReadOnlyList<string> Queries(string reply) =>
        QueryBlock.Matches(reply).Select(m => m.Groups[1].Value.Trim()).Where(q => q.Length > 0).Take(3).ToList();

    public static string Answer(string reply) => Field(reply, "answer") ?? string.Empty;

    /// <summary>Null when the answer holds neither findings nor the agreed sign that there are none.</summary>
    public static IReadOnlyList<BlogFinding>? Findings(string reply, string draft, BlogCheckBasis basis)
    {
        MatchCollection blocks = FindingBlock.Matches(reply);
        if (blocks.Count == 0)
        {
            return Regex.IsMatch(reply, @"<no_findings\s*/?>", Options) ? [] : null;
        }

        var findings = new List<BlogFinding>();
        foreach (Match match in blocks)
        {
            string block = match.Groups[1].Value;
            string passage = InText(draft, Field(block, "passage") ?? string.Empty);
            string problem = Field(block, "problem") ?? string.Empty;
            if (passage.Length == 0 && problem.Length == 0)
            {
                continue;
            }

            string id = (Field(block, "basis") ?? string.Empty).Trim('[', ']', ' ');
            string quote = Field(block, "basis_quote") ?? string.Empty;
            BlogBasisText? source = basis.Texts.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
            bool none = id.Equals("none", StringComparison.OrdinalIgnoreCase);
            string title = source?.Title ?? (none ? "Nothing in the compared texts supports this" : "Not named");
            string warning = none ? string.Empty
                : source is null ? "The model did not name a text that Folio gave it. Judge this one yourself."
                : quote.Length == 0 ? "The model gave no quote from this text."
                : !PassageFinder.Contains(source.Text, InText(source.Text, quote)) ? "Folio cannot find this quote in the text. Judge this one yourself."
                : string.Empty;
            string? suggestion = Field(block, "suggestion");
            findings.Add(new BlogFinding(
                passage,
                problem,
                title,
                quote,
                string.IsNullOrWhiteSpace(suggestion) || suggestion == passage ? null : suggestion,
                PassageFinder.Contains(draft, passage),
                warning));
        }

        return findings.Count == 0 ? null : findings;
    }

    /// <summary>Some models write &amp;amp; inside tags. Use the decoded form only when that is what the text has.</summary>
    internal static string InText(string text, string passage)
    {
        string decoded = WebUtility.HtmlDecode(passage);
        return decoded != passage && !PassageFinder.Contains(text, passage) && PassageFinder.Contains(text, decoded)
            ? decoded
            : passage;
    }

    /// <summary>An article without the code fence that some models put around it.</summary>
    public static string WithoutFence(string reply)
    {
        Match fence = Regex.Match(reply.Trim(), @"\A```(?:markdown|md)?[ \t]*\r?\n(.*)\r?\n```\z", Options);
        return (fence.Success ? fence.Groups[1].Value : reply).Trim();
    }

    private static string? Field(string block, string name)
    {
        Match match = Regex.Match(block, $"<{name}>(.*?)</{name}>", Options);
        return match.Success ? match.Groups[1].Value.Trim() : null;
    }
}
