using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Folio.App.Library;
using Folio.App.Search;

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

    /// <summary>The open point that this change solves.</summary>
    public OpenPoint? Point { get; set; }

    /// <summary>
    /// The place in the article when it is known: the person selected the passage there, or put a version
    /// there. Null for a passage that a model quoted and that is not in the article yet.
    /// </summary>
    public int? Near { get; set; }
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
        IReadOnlyList<(int Start, int Length)> all = All(text, passage);
        (start, length) = all.Count > 0 ? all[0] : (0, 0);
        return all.Count switch { 0 => PassageMatch.Missing, 1 => PassageMatch.Once, _ => PassageMatch.Several };
    }

    /// <summary>Every place where the passage stands. A piece of a longer word counts only when there is nothing else.</summary>
    public static IReadOnlyList<(int Start, int Length)> All(string text, string? passage)
    {
        if (string.IsNullOrWhiteSpace(passage))
        {
            return [];
        }

        string[] words = Plain(passage).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var pattern = new Regex(string.Join(@"\s+", words.Select(Regex.Escape)), RegexOptions.CultureInvariant);
        List<(int Start, int Length)> all = pattern.Matches(Plain(text)).Select(m => (m.Index, m.Length)).ToList();
        bool Inside(int place) =>
            place > 0 && place < text.Length && char.IsLetterOrDigit(text[place - 1]) && char.IsLetterOrDigit(text[place]);
        List<(int Start, int Length)> whole = all.Where(p => !Inside(p.Start) && !Inside(p.Start + p.Length)).ToList();
        return whole.Count > 0 ? whole : all;
    }

    /// <summary>
    /// The piece of the text that has the most words in common with a passage that is no longer there, such as
    /// the same sentence after an edit. False when nothing has at least half of the words.
    /// </summary>
    public static bool Closest(string text, string? passage, out int start, out int length)
    {
        start = length = 0;
        List<Match> words = Word.Matches(text).ToList();
        List<string> wanted = Word.Matches(passage ?? string.Empty).Select(m => m.Value.ToLowerInvariant()).ToList();
        Dictionary<string, int> counts = wanted.GroupBy(w => w).ToDictionary(g => g.Key, g => g.Count());
        double best = 0.5;
        int first = -1;
        int last = -1;
        for (int i = 0; i < words.Count; i++)
        {
            if (!counts.ContainsKey(words[i].Value.ToLowerInvariant()))
            {
                continue;
            }

            var left = new Dictionary<string, int>(counts);
            int common = 0;
            for (int j = i; j < words.Count && j <= i + wanted.Count * 3 / 2; j++)
            {
                string word = words[j].Value.ToLowerInvariant();
                if (left.GetValueOrDefault(word) == 0)
                {
                    continue;
                }

                left[word]--;
                common++;
                double score = 2.0 * common / (wanted.Count + j - i + 1);
                if (score > best)
                {
                    (best, first, last) = (score, i, j);
                }
            }
        }

        if (first < 0)
        {
            return false;
        }

        start = words[first].Index;
        int end = words[last].Index + words[last].Length;
        string quoted = passage!.Trim();
        if (WholeSentence.IsMatch(quoted))
        {
            // An edited first or last word has nothing in common, but it belongs to the sentence.
            const int reach = 4;
            Match before = SentenceStart.Matches(text[..start]).LastOrDefault() ?? Match.Empty;
            int begin = before.Index + before.Length;
            if (!Marker.IsMatch(quoted))
            {
                begin += Marker.Match(text[begin..]).Length;
            }

            if (begin <= start && WordsIn(text[begin..start]) <= reach)
            {
                start = begin;
            }

            Match after = SentenceEnd.Match(text, end);
            if (after.Success && WordsIn(text[end..after.Index]) <= reach)
            {
                end = after.Index + after.Length;
            }
        }

        length = end - start;
        return true;
    }

    /// <summary>Without addresses: they look like many words.</summary>
    private static int WordsIn(string text) => Word.Count(Regex.Replace(text, @"https?://[^\s)]*", string.Empty));

    private static readonly Regex Word = new(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant);
    private static readonly Regex WholeSentence = new(@"\A[^\p{Ll}].*[.!?\u2026][""'\u2019\u201D)*_]*\z", RegexOptions.Singleline);
    private static readonly Regex SentenceStart = new(@"\n\s*|[.!?\u2026][""'\u2019\u201D)*_]*\s+");
    private static readonly Regex SentenceEnd = new(@"[.!?\u2026][""'\u2019\u201D)*_]*(?=\s|\z)|(?=\r?\n)|\z");
    private static readonly Regex Marker = new(@"\A(?:[#>*+-]+[ \t]+|\d+[.)][ \t]+)");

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
    public static IReadOnlyList<(string New, string Why, BlogSupport? Support, string Quote, string Warning, string Old)> Solutions(
        string reply, IReadOnlyList<BlogSupport> supports)
    {
        var solutions = new List<(string, string, BlogSupport?, string, string, string)>();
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
            solutions.Add((text, Field(block, "why") ?? string.Empty, support, quote, warning, Field(block, "old") ?? string.Empty));
        }

        return solutions;
    }

    public static IReadOnlyList<string> Queries(string reply) =>
        QueryBlock.Matches(reply).Select(m => m.Groups[1].Value.Trim()).Where(q => q.Length > 0).Take(3).ToList();

    /// <summary>Books that the model thinks of: author, title, and words that the passage may have.</summary>
    public static IReadOnlyList<BookWish> Books(string reply) =>
        Regex.Matches(reply, "<book>(.*?)</book>", Options)
            .Select(m => m.Groups[1].Value.Split('|', StringSplitOptions.TrimEntries))
            .Where(p => p.Length >= 2 && p[1].Length > 0)
            .Select(p => new BookWish(p[0], p[1], p.Length > 2 ? p[2] : string.Empty))
            .Take(3).ToList();

    /// <summary>The numbers of the points that a new version solves.</summary>
    public static IReadOnlyList<int> SolvedPoints(string reply) =>
        Regex.Matches(Field(reply, "solved") ?? string.Empty, @"\bP(\d{1,4})\b", RegexOptions.IgnoreCase)
            .Select(m => int.Parse(m.Groups[1].Value)).ToList();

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

    /// <summary>
    /// A complete article and what the writer says about it. The article is null when its end is missing: half
    /// an article must not look like a whole one.
    /// </summary>
    public static (string? Article, string Report) NewVersion(string reply)
    {
        string report = Field(reply, "report") ?? string.Empty;
        if (Field(reply, "article") is { } article)
        {
            return (WithoutFence(article), report);
        }

        return reply.Contains("<article>", StringComparison.OrdinalIgnoreCase)
            ? (null, report)
            : (WithoutFence(Regex.Replace(reply, "<report>.*?(</report>|\\z)|<solved>.*?(</solved>|\\z)", string.Empty, Options)), report);
    }

    private static readonly Regex QuestionsHeading = new(
        @"^[ \t]*(?:#{1,6}[ \t]+|\*\*)?(?:(?:open )?vragen (?:aan|voor)|questions for)\b[^\n]*$",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);

    /// <summary>The questions in the section that a draft keeps for its author.</summary>
    public static IReadOnlyList<string> Questions(string article)
    {
        string text = article.Replace("\r\n", "\n");
        Match heading = QuestionsHeading.Match(text);
        if (!heading.Success)
        {
            return [];
        }

        return text[(heading.Index + heading.Length)..]
            .Split('\n')
            .TakeWhile(line => !Regex.IsMatch(line, @"^\s*#{1,6}\s"))
            .Select(line => Regex.Replace(line.Trim(), @"\A(?:[-*+]|\d+[.)])\s+", string.Empty))
            .Where(line => line.Contains('?'))
            .ToList();
    }

    /// <summary>
    /// What to take out of the article for a question that is answered: its line, or the whole section when it
    /// is the last thing in there.
    /// </summary>
    public static (int Start, int Length)? QuestionPlace(string article, string question)
    {
        Match heading = QuestionsHeading.Match(article);
        if (!heading.Success)
        {
            return null;
        }

        int begin = heading.Index + heading.Length;
        Match next = new Regex(@"^[ \t]*#{1,6}[ \t]", RegexOptions.Multiline).Match(article, begin);
        int end = next.Success ? next.Index : article.Length;
        List<Match> lines = Regex.Matches(article[begin..end], @"[^\r\n]+(?:\r?\n)?").Where(m => !string.IsNullOrWhiteSpace(m.Value)).ToList();
        Match? line = lines.FirstOrDefault(m => m.Value.Contains(question, StringComparison.Ordinal));
        return line is null ? null
            : lines.Count == 1 ? (heading.Index, end - heading.Index)
            : (begin + line.Index, line.Length);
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
