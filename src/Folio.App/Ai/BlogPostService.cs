using System.Text;
using Folio.App.Library;
using Folio.App.Search;

namespace Folio.App.Ai;

/// <summary>
/// A blog article that the person leads. One model writes a draft, or the person brings a text. After that
/// the person edits, discusses, and starts checks. The service proposes changes and never applies them.
/// A second model is optional. Nothing is published.
/// </summary>
public sealed partial class BlogPostService
{
    public delegate IAiClient AiClientFactory(AiProvider provider, string modelId);

    private readonly AppSettings _settings;
    private readonly string _documentTitle;
    private readonly string _documentMarkdown;
    private readonly string _brief;
    private readonly string _authorExamples;
    private readonly string _voiceProfile;
    private readonly string _writingSamples;
    private readonly string _language;
    private string _libraryContext;
    private string _webSearchContext;
    private string _memoryContext;
    private readonly string _guidanceContext;
    private string _sessionSourcesContext;
    private string _furtherReadingContext;
    private string _localCheckInstruction;
    private readonly AiClientFactory? _legacyFactory;
    private ModelPair _pair;
    private bool _localOnly;
    private readonly List<RedTeamTurn> _turns = new();
    private readonly List<BlogChange> _changes = new();
    private readonly Dictionary<BlogCheckKind, BlogCheckReport> _reports = new();
    private readonly List<string> _omittedUrls = new();

    /// <summary>Addresses that Folio itself found while it helped with a remark.</summary>
    private readonly HashSet<string> _foundUrls = new(StringComparer.OrdinalIgnoreCase);
    private bool _documentIsDraft;

    public BlogPostService(
        AppSettings settings,
        string documentTitle,
        string documentMarkdown,
        string? brief = null,
        string? authorExamples = null,
        string? voiceProfile = null,
        string? language = null,
        string? libraryContext = null,
        string? webSearchContext = null,
        string? memoryContext = null,
        string? guidanceContext = null,
        AiClientFactory? factory = null,
        ModelPair? pair = null,
        string? sessionSourcesContext = null,
        string? furtherReadingContext = null,
        string? localCheckInstruction = null,
        string? writingSamples = null)
    {
        _writingSamples = writingSamples?.Trim() ?? string.Empty;
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _pair = pair ?? ModelPair.Default;
        _documentTitle = string.IsNullOrWhiteSpace(documentTitle) ? "Untitled" : documentTitle.Trim();
        _documentMarkdown = documentMarkdown ?? string.Empty;
        _brief = brief?.Trim() ?? string.Empty;
        _authorExamples = authorExamples?.Trim() ?? string.Empty;
        _language = string.IsNullOrWhiteSpace(language) ? "nl" : language.Trim();
        _voiceProfile = string.IsNullOrWhiteSpace(voiceProfile)
            ? BlogVoice.DefaultProfile(_language)
            : voiceProfile.Trim();
        _libraryContext = libraryContext?.Trim() ?? string.Empty;
        _webSearchContext = webSearchContext?.Trim() ?? string.Empty;
        _memoryContext = memoryContext?.Trim() ?? string.Empty;
        _sessionSourcesContext = sessionSourcesContext?.Trim() ?? string.Empty;
        _furtherReadingContext = furtherReadingContext?.Trim() ?? string.Empty;
        _localCheckInstruction = localCheckInstruction?.Trim() ?? string.Empty;
        _guidanceContext = string.IsNullOrWhiteSpace(guidanceContext)
            ? GlobalGuidanceDefaults.Moral
            : guidanceContext.Trim();
        _legacyFactory = factory;

        NoteLocalOnly();
        string? refuse = RefuseIfCannotStart(_documentMarkdown, _brief);
        if (refuse is not null)
        {
            throw new InvalidOperationException(refuse);
        }

        int maxInput = _settings.InputLimitForPair(_pair);
        if (_documentMarkdown.Length > maxInput)
        {
            throw new InvalidOperationException(
                $"Document is too large for a blog draft ({_documentMarkdown.Length:N0} characters; " +
                $"limit is {maxInput:N0}). Raise Max input characters in Settings.");
        }
    }

    public IReadOnlyList<RedTeamTurn> Turns => _turns;

    public string Language => _language;

    public ModelPair Pair => _pair;

    /// <summary>The person can add, change, or leave out a model at any moment.</summary>
    public void UsePair(ModelPair pair) => _pair = pair;

    public string ModelALabel => _settings.RoleDisplay(_pair.Primary);

    public string ModelBLabel => _settings.RoleDisplay(_pair.Partner);

    /// <summary>False when one model does all the work.</summary>
    public bool HasSecondModel => _pair.IsDistinct;

    /// <summary>Checks go to the second model when there is one.</summary>
    public string CheckerLabel => HasSecondModel ? ModelBLabel : ModelALabel;

    /// <summary>The article as it stands in the editor. Null before there is one.</summary>
    public string? Draft { get; private set; }

    public bool HasDraft => !string.IsNullOrWhiteSpace(Draft);

    public IReadOnlyList<BlogChange> Changes => _changes;

    public IReadOnlyDictionary<BlogCheckKind, BlogCheckReport> Reports => _reports;

    /// <summary>Addresses that the model wrote and that stood in none of the sources. Folio left them out.</summary>
    public IReadOnlyList<string> OmittedUrls => _omittedUrls;

    /// <summary>The text from the editor, exactly as the person has it.</summary>
    public void SetDraft(string text) => Draft = text.Replace("\r\n", "\n");

    /// <summary>The person's own text is the article. The document is then not a source as well.</summary>
    public void StartFromDocument()
    {
        _documentIsDraft = true;
        SetDraft(_documentMarkdown.Replace(LocalOnlyText.Marker + "\n", string.Empty, StringComparison.Ordinal));
    }

    public bool HasAuthorExamples => !string.IsNullOrWhiteSpace(_authorExamples);

    public static string? RefuseIfCannotStart(string? documentMarkdown, string? brief)
    {
        if (string.IsNullOrWhiteSpace(documentMarkdown) && string.IsNullOrWhiteSpace(brief))
        {
            return BlogVoice.EmptyStartRefusal;
        }

        return null;
    }

    public void AddUserTurn(string text) =>
        _turns.Add(new RedTeamTurn(RedTeamSpeaker.User, "You", text.Trim(), DateTimeOffset.Now));

    public void UpdateAssistContext(
        string? libraryContext = null,
        string? webSearchContext = null,
        string? memoryContext = null,
        string? sessionSourcesContext = null,
        string? furtherReadingContext = null,
        string? localCheckInstruction = null)
    {
        if (localCheckInstruction is not null)
        {
            _localCheckInstruction = localCheckInstruction.Trim();
        }

        if (libraryContext is not null)
        {
            _libraryContext = libraryContext.Trim();
        }

        if (webSearchContext is not null)
        {
            _webSearchContext = webSearchContext.Trim();
        }

        if (memoryContext is not null)
        {
            _memoryContext = memoryContext.Trim();
        }

        if (sessionSourcesContext is not null)
        {
            _sessionSourcesContext = sessionSourcesContext.Trim();
        }

        if (furtherReadingContext is not null)
        {
            _furtherReadingContext = furtherReadingContext.Trim();
        }

        NoteLocalOnly();
    }

    /// <summary>
    /// An article made with local-only material is local-only itself, also after that source is removed
    /// and in a prompt that does not repeat the source.
    /// </summary>
    private void NoteLocalOnly() =>
        _localOnly |= new[] { _documentMarkdown, _libraryContext, _sessionSourcesContext }
            .Any(t => t.Contains(LocalOnlyText.Marker, StringComparison.Ordinal));

    private string DraftForPrompt(string draft) => _localOnly ? LocalOnlyText.Label(draft.Trim()) : draft.Trim();

    /// <summary>Writes a new draft and returns it. The caller decides when it goes into the editor.</summary>
    public async Task<string> RunPrimaryDraftAsync(CancellationToken cancellationToken = default)
    {
        string reply = await CompleteAsync(
            _pair.Primary,
            AiActivity.Write,
            BuildSystem("You write a personal blog draft in the author's voice. Plain speech, sources, humility."),
            BuildPrimaryUserPrompt(),
            cancellationToken);
        string draft = ResearchProvenance.RedactUnlistedUrls(BlogReplyParser.WithoutFence(reply), AllowedUrls(), out var unlisted);
        _omittedUrls.AddRange(unlisted);
        SetDraft(draft);
        return Draft!;
    }

    /// <summary>Answers a question about the current text. Changes come back as proposals.</summary>
    public async Task<BlogReply> DiscussAsync(
        RedTeamSpeaker speaker,
        string message,
        string? selection = null,
        CancellationToken cancellationToken = default)
    {
        if (speaker is not (RedTeamSpeaker.ModelA or RedTeamSpeaker.ModelB) ||
            (speaker == RedTeamSpeaker.ModelB && !HasSecondModel))
        {
            throw new ArgumentOutOfRangeException(nameof(speaker));
        }

        if (ResearchModeInfo.IsFollowUpEmpty(message))
        {
            throw new InvalidOperationException(ResearchModeInfo.EmptyFollowUpRefusal);
        }

        bool isA = speaker == RedTeamSpeaker.ModelA;
        string label = isA ? ModelALabel : ModelBLabel;
        string reply = await CompleteAsync(
            isA ? _pair.Primary : _pair.Partner,
            isA ? AiActivity.Write : AiActivity.CheckAndCritique,
            BuildSystem("You discuss a blog draft with its author. The author decides about every word."),
            BuildDiscussUserPrompt(message, selection),
            cancellationToken);
        var (text, parsed) = BlogReplyParser.Changes(reply);
        var changes = new List<BlogChange>();
        foreach (var (old, @new, why) in parsed)
        {
            changes.Add(Propose(old, @new, why, label));
        }

        var turn = new RedTeamTurn(speaker, label, text, DateTimeOffset.Now);
        _turns.Add(turn);
        return new BlogReply(turn, changes);
    }

    /// <summary>
    /// Other versions of one passage. They are returned, not applied, and they stay out of the discussion.
    /// </summary>
    public async Task<IReadOnlyList<string>> RewriteAsync(
        BlogChange change, int count, IReadOnlyList<string> earlier, CancellationToken cancellationToken = default)
    {
        string reply = await CompleteAsync(
            _pair.Primary,
            AiActivity.Write,
            BuildSystem("You rewrite one passage of a blog draft in the author's voice. The author chooses."),
            BuildRewriteUserPrompt(change, count, earlier),
            cancellationToken);
        var versions = new List<string>();
        foreach (string version in BlogReplyParser.Versions(reply, [change.Old, change.New, .. earlier]).Take(count))
        {
            versions.Add(ResearchProvenance.RedactUnlistedUrls(version, AllowedUrls(), out var unlisted));
            _omittedUrls.AddRange(unlisted);
        }

        return versions.Count > 0
            ? versions
            : throw new InvalidOperationException("The model gave no usable versions. Your text did not change. Try again, or ask under Discuss.");
    }

    /// <summary>An article with local-only material is not searched for on the web.</summary>
    public bool IsLocalOnly => _localOnly;

    /// <summary>Short search terms for a remark. The remark itself is a poor search.</summary>
    public async Task<(IReadOnlyList<string> Queries, IReadOnlyList<BookWish> Books)> SuggestQueriesAsync(
        BlogFinding finding, CancellationToken cancellationToken = default)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Give two or three short web searches that can find an original source for or against the claim below: a primary text, a");
        sb.AppendLine("reference work, a study, a publisher, or an official page. Use names and subject words, no sentences. Use the language in which");
        sb.AppendLine("good sources are likely; one search may be in English. The words go to search services: leave out names of private persons,");
        sb.AppendLine("addresses, and everything about the author's own life.");
        sb.AppendLine("When an older book may hold the original text, also name up to three books that are old enough to be free of copyright, for");
        sb.AppendLine("Project Gutenberg: the author, the title of an edition or translation, and words that the passage in that book probably has, in the language of that book.");
        sb.AppendLine("Return only the searches, each as <query>search words</query>, and the books, each as <book>author | title | words in the passage</book>.");
        sb.AppendLine();
        sb.AppendLine("## Claim");
        sb.AppendLine(finding.Passage.Length > 0 ? finding.Passage : "(not about one passage)");
        sb.AppendLine();
        sb.AppendLine("## Remark about it");
        sb.AppendLine(finding.Problem);
        string reply = await CompleteAsync(
            _pair.Primary, AiActivity.CheckAndCritique, BuildSystem("You help to find sources."), sb.ToString(), cancellationToken);
        List<string> queries = BlogReplyParser.Queries(reply).Select(WithoutPrivateDetails).Where(q => q.Length > 0).ToList();
        string passage = WithoutPrivateDetails(finding.Passage);
        if (queries.Count == 0 && passage.Length > 0)
        {
            queries.Add(passage.Length > 120 ? passage[..120] : passage);
        }

        return (queries, BlogReplyParser.Books(reply));
    }

    /// <summary>Works out ways to solve a remark with the material that Folio found. Nothing is applied.</summary>
    public async Task<BlogHelp> SolveAsync(
        BlogFinding finding,
        BlogCheckKind kind,
        IReadOnlyList<BlogSupport> supports,
        CancellationToken cancellationToken = default,
        OpenPoint? point = null,
        string said = "")
    {
        string reply = await CompleteAsync(
            _pair.Primary,
            AiActivity.Write,
            BuildSystem("You help the author solve one remark about a blog draft. The author chooses."),
            BuildSolveUserPrompt(finding, kind, supports, point, said),
            cancellationToken);
        _foundUrls.UnionWith(supports.Select(s => s.Url).OfType<string>());
        var solutions = BlogReplyParser.Solutions(reply, supports)
            .Select(s => finding.Passage.Length > 0 ? s with { Old = finding.Passage } : s)
            .Where(s => s.New != s.Old && s.Old.Length > 0)
            .Take(3)
            .Select(s => new BlogSolution(Propose(s.Old, s.New, s.Why, ModelALabel), s.Support, s.Quote, s.Warning))
            .ToList();
        point ??= PointOf(finding);
        solutions.ForEach(s => s.Change.Point = point);
        string answer = BlogReplyParser.Answer(reply);
        return solutions.Count > 0 || answer.Length > 0
            ? RememberHelp(point, new BlogHelp(answer, solutions))
            : throw new InvalidOperationException("The model gave no usable solution. Your text did not change. Try again, or use Discuss.");
    }

    private static BlogHelp RememberHelp(OpenPoint? point, BlogHelp help)
    {
        if (point is not null)
        {
            point.Help = help;
        }

        return help;
    }

    /// <param name="said">What the author answers or wants for this point.</param>
    internal string BuildSolveUserPrompt(
        BlogFinding finding, BlogCheckKind kind, IReadOnlyList<BlogSupport> supports, OpenPoint? point = null, string said = "")
    {
        bool research = kind == BlogCheckKind.Facts || supports.Count > 0 || point is { Kind: not OpenPointKind.Remark };
        bool noPassage = finding.Passage.Length == 0;
        var sb = new StringBuilder();
        sb.AppendLine("There is one open point about the draft. Help the author solve it. Give one to three solutions that really differ,");
        sb.AppendLine($"the best one first. {(noPassage ? "Change only what this point needs." : "Replace only that passage.")} Follow the voice profile and MORAL.md, and write in the language of the draft.");
        if (research)
        {
            sb.AppendLine("When a text below truly supports the claim, or a corrected claim, use it: say no more than that text says, and link its URL in");
            sb.AppendLine("Markdown when it has one. Prefer an original source or a reference work over a blog, and a page that was read over a search result.");
            sb.AppendLine("A text marked as your own published post is by the author: link it as an earlier post, for what the author thinks or wrote,");
            sb.AppendLine("and never as proof of a fact.");
            sb.AppendLine("Also give a solution without a source, such as a more careful claim. When no text supports the claim, say so. Never use your own");
            sb.AppendLine("knowledge as a source, and do not invent a URL or a quote.");
        }

        if (said.Length > 0)
        {
            sb.AppendLine("The author said something about this point, see below. Use it, and add nothing to it that the author did not say.");
        }

        sb.AppendLine("Do not invent experiences or views of the author. When only the author can solve it, ask for exactly what is needed in the answer.");
        sb.AppendLine("Return this form, and nothing else:");
        sb.AppendLine("<answer>one or two plain sentences for the author: what you found and what you advise, in the language of the draft</answer>");
        sb.AppendLine("<solution>");
        sb.AppendLine("<why>what this solves, in a few words</why>");
        sb.AppendLine($"<source>the id of the text that supports it{(supports.Count > 0 ? ", such as " + supports[0].Id : string.Empty)}, or none</source>");
        sb.AppendLine("<source_quote>the exact words in that text</source_quote>");
        if (noPassage)
        {
            sb.AppendLine("<old>the exact text of the draft that changes, long enough to occur only once; to add text, repeat the sentence next to it here and in new</old>");
        }

        sb.AppendLine($"<new>the text that replaces {(noPassage ? "old" : "the passage")}; empty to remove it</new>");
        sb.AppendLine("</solution>");
        sb.AppendLine();
        AppendCoreSections(sb, includeDocument: false);
        AppendDraft(sb);
        if (!noPassage)
        {
            sb.AppendLine("## The passage");
            sb.AppendLine(finding.Passage);
            sb.AppendLine();
        }

        sb.AppendLine($"## The open point ({point?.Label ?? CheckName(kind)})");
        sb.AppendLine(finding.Problem);
        sb.AppendLine("Based on: " + finding.BasisTitle + (finding.BasisQuote.Length > 0 ? $": \"{OneLine(finding.BasisQuote)}\"" : string.Empty));
        sb.AppendLine();
        if (said.Length > 0)
        {
            sb.AppendLine("## What the author says about it");
            sb.AppendLine(said);
            sb.AppendLine();
        }

        if (research)
        {
            sb.AppendLine("## Texts that Folio found");
            sb.AppendLine(PromptContextPacker.SourceNotice);
            sb.AppendLine();
            if (supports.Count == 0)
            {
                sb.AppendLine("(nothing found)");
            }

            int room = Math.Max(4_000, _settings.InputLimitForPair(_pair) / 3);
            foreach (BlogSupport support in supports)
            {
                string text = $"### {support.Id}: {support.Title} ({support.Where})\n{(support.Url is null ? string.Empty : "URL: " + support.Url + "\n")}\n{support.Text}\n\n";
                if (text.Length > room)
                {
                    break;
                }

                sb.Append(text);
                room -= text.Length;
            }
        }

        return PromptContextPacker.AppendOptionalSections(sb.ToString(), string.Empty, string.Empty, null, GuidanceForFollowUp());
    }

    /// <summary>Remembers a change that the person made with a version, for the notes and the next answers.</summary>
    public void Keep(BlogChange change)
    {
        if (!_changes.Contains(change))
        {
            _changes.Add(change);
        }
    }

    /// <summary>Adds a proposal. An address that no source holds is left out, as in the draft.</summary>
    public BlogChange Propose(string old, string @new, string why, string from)
    {
        string draft = Draft ?? string.Empty;
        string text = ResearchProvenance.RedactUnlistedUrls(@new, AllowedUrls(), out var unlisted);
        _omittedUrls.AddRange(unlisted);
        var change = new BlogChange(BlogReplyParser.InText(draft, old), text, why, from);
        _changes.Add(change);
        return change;
    }

    /// <summary>
    /// Compares the text of this moment with one kind of material. Without material it says so and asks no model.
    /// </summary>
    public async Task<BlogCheckReport> RunCheckAsync(
        BlogCheckKind kind,
        BlogCheckBasis basis,
        CancellationToken cancellationToken = default)
    {
        string draft = Draft ?? string.Empty;
        if (string.IsNullOrWhiteSpace(draft))
        {
            throw new InvalidOperationException("There is no text to check yet.");
        }

        BlogCheckReport report;
        if (basis.IsEmpty)
        {
            report = new BlogCheckReport(
                kind, BlogCheckStatus.NothingToCompare, [], basis.Missing, [], draft, string.Empty, DateTimeOffset.Now);
        }
        else
        {
            string prompt = BuildCheckUserPrompt(kind, draft, basis, out int shortened);
            string reply = await CompleteAsync(
                HasSecondModel ? _pair.Partner : _pair.Primary,
                AiActivity.CheckAndCritique,
                BuildSystem("You check a blog draft. You report; you do not rewrite the article."),
                prompt,
                cancellationToken);
            var findings = BlogReplyParser.Findings(reply, draft, basis);
            if (findings is not null && kind == BlogCheckKind.Facts)
            {
                findings = [.. findings, .. UnknownAddresses(draft)];
            }

            string partly = shortened == 0
                ? string.Empty
                : $" {shortened} of {basis.Texts.Count} texts were too long to read in full, so a remark can be wrong because of that.";
            if (kind == BlogCheckKind.Facts && basis.Texts.All(t => t.IsOwnPost))
            {
                partly += " This check had only your own published posts to compare with, and those do not prove a fact. " +
                          "Add a source, or choose Find a source or solution under a remark.";
            }

            report = new BlogCheckReport(
                kind,
                findings is null ? BlogCheckStatus.Unreadable : findings.Count == 0 ? BlogCheckStatus.NoFindings : BlogCheckStatus.Findings,
                findings ?? [],
                findings is null
                    ? "The answer was not in the agreed form, so this check has no result. Press Check to try again, or choose another model under Models. This is what the model said:\n\n" + reply.Trim()
                    : findings.Count == 0
                        ? "The model found nothing to report. It can miss things." + partly
                        : partly.Trim(),
                basis.Texts.Select(t => t.Title).ToList(),
                draft,
                CheckerLabel,
                DateTimeOffset.Now);
        }

        _reports[kind] = report;
        TakeOver(report);
        return report;
    }

    private IEnumerable<BlogFinding> UnknownAddresses(string draft) =>
        ResearchProvenance.FindUnlistedUrls(draft, AllowedUrls(includeDraft: false))
            .Select(url => new BlogFinding(
                url,
                "This address is in none of the attached sources. Open it yourself to see whether it exists and says this.",
                "Folio compared the addresses itself",
                string.Empty,
                null,
                PassageFound: true,
                BasisWarning: string.Empty));

    internal string BuildRewriteUserPrompt(BlogChange change, int count, IReadOnlyList<string> earlier)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Rewrite one passage of the current draft in {count} different ways. Rewrite nothing else.");
        sb.AppendLine("Follow the voice profile exactly, and MORAL.md. Write in the language of the passage.");
        sb.AppendLine("Every version keeps the meaning, the facts, the links, and the Markdown of the passage, and fits between the sentences around it.");
        sb.AppendLine("Add no fact, source, or personal experience. Make no claim stronger.");
        sb.AppendLine("Let the versions really differ: one close to the original, one shorter, one plainer, one with another rhythm or order, one drier or lighter in tone.");
        sb.AppendLine("Return only the versions, without comments, each in this form:");
        sb.AppendLine("<version>the text that replaces the whole passage</version>");
        sb.AppendLine();
        AppendCoreSections(sb, includeDocument: !_documentIsDraft);
        AppendDraft(sb);
        sb.AppendLine("## The passage to rewrite");
        sb.AppendLine(change.Old);
        sb.AppendLine();
        if (change.New.Length > 0 && change.New != change.Old)
        {
            sb.AppendLine("## A change that was proposed for it");
            sb.AppendLine("Solve the same problem in other words." + (change.Why.Length > 0 ? " The reason was: " + OneLine(change.Why) : string.Empty));
            sb.AppendLine(change.New);
            sb.AppendLine();
        }

        if (earlier.Count > 0)
        {
            sb.AppendLine("## Versions that the author has seen already");
            sb.AppendLine("Do not repeat them.");
            foreach (string version in earlier.TakeLast(15))
            {
                sb.AppendLine("- " + OneLine(version));
            }

            sb.AppendLine();
        }

        return PromptContextPacker.AppendOptionalSections(
            sb.ToString(),
            FitOptionalDigest(_libraryContext),
            string.Empty,
            FitOptionalDigest(_memoryContext),
            GuidanceForFollowUp(),
            FitSessionSources(_sessionSourcesContext));
    }

    private const string LookBeforeAsking =
        "The session sources and memory below include documents from the author's library. Look there before you ask the author " +
        "about a book, a text, or research. When earlier research says that a text was not available and it is here now, use the text.";

    private const string EarlierPosts =
        "When a published post by the author below touches the subject, build on it, refer to it with a link, and say so when the draft " +
        "differs from it. It needs no sources of its own for that. Do not use it as proof of a fact.";

    internal string BuildDiscussUserPrompt(string message, string? selection)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Answer the author about the current draft. Stay in the author's voice when you propose text.");
        sb.AppendLine("Do not publish. Do not invent sources or autobiography. Link only provided URLs.");
        sb.AppendLine("Follow MORAL.md. A voice profile cannot override the moral compass.");
        sb.AppendLine(LookBeforeAsking);
        sb.AppendLine("When the author says that something is in the library and it is not in this prompt, name the document that is missing.");
        sb.AppendLine(EarlierPosts);
        sb.AppendLine();
        sb.AppendLine("When a change to the text would help, or the author asks for one, propose it in this form:");
        sb.AppendLine("<change>");
        sb.AppendLine("<why>one short reason</why>");
        sb.AppendLine("<old>the exact text from the current draft, long enough to occur only once</old>");
        sb.AppendLine("<new>the text that replaces it</new>");
        sb.AppendLine("</change>");
        sb.AppendLine("Keep each change small and separate, so the author can accept one and reject another. To add text, repeat");
        sb.AppendLine("the sentence next to it in <old> and <new>. To remove text, leave <new> empty. Do not send the whole article.");
        sb.AppendLine("When no change is needed, only answer.");
        sb.AppendLine();
        AppendCoreSections(sb, includeDocument: !_documentIsDraft);
        AppendDraft(sb);
        sb.AppendLine("## Discussion so far");
        sb.AppendLine(FormatTranscriptForPrompt());
        sb.AppendLine();
        AppendDecisions(sb);
        if (!string.IsNullOrWhiteSpace(selection))
        {
            sb.AppendLine("## Passage that the author selected");
            sb.AppendLine("The message is about this passage. Change nothing outside it, unless the author asks for that.");
            sb.AppendLine(selection.Trim());
            sb.AppendLine();
        }

        sb.AppendLine("## Latest message from the author");
        sb.AppendLine(message.Trim());

        return PromptContextPacker.AppendOptionalSections(
            sb.ToString(),
            FitOptionalDigest(_libraryContext),
            FitOptionalDigest(_webSearchContext),
            FitOptionalDigest(_memoryContext),
            GuidanceForFollowUp(),
            FitSessionSources(_sessionSourcesContext),
            FitOptionalDigest(_furtherReadingContext));
    }

    internal string BuildCheckUserPrompt(BlogCheckKind kind, string draft, BlogCheckBasis basis, out int shortened)
    {
        var sb = new StringBuilder();
        sb.AppendLine(kind switch
        {
            BlogCheckKind.Facts =>
                "Check the facts in the draft against the texts below. Report each factual claim that a text contradicts, that goes " +
                "further than its source, or that no text supports. Use basis none when no text supports it. Do not use your own " +
                "knowledge as proof. A text marked as written by a model is weak support: say so when a claim stands only there. " +
                "A text marked as the author's published post shows what the author wrote earlier, with or without sources. Report a " +
                "contradiction with it, but it does not prove a fact: a claim that stands only there still needs another source. " +
                "Leave opinions and the author's own experiences alone.",
            BlogCheckKind.Style =>
                "Check whether the draft sounds like the author. Compare it with the voice profile and with texts by the author. Report " +
                "sentences that break a rule of the profile or that differ in rhythm, word choice, or tone. Say nothing about facts.",
            BlogCheckKind.Moral =>
                "Check whether the draft complies with MORAL.md. Report passages that conflict with a point in it, and quote that point. " +
                "Say nothing about style or about facts that MORAL.md does not touch. " +
                "Texts with an id that starts with P are earlier posts by the author. They show how the author applies these points; " +
                "MORAL.md is the only measure, so never use such a post as the basis of a remark.",
            _ =>
                "Check whether the draft fits how the author thinks. The texts below come from the author's memory and library. Published " +
                "posts are the clearest sign of a view, with or without sources. Notes, articles, and the author's own words in discussions show the author's views. A saved document may be by someone else: " +
                "it shows an interest, not a view. Report passages that conflict with an earlier view, or that put a view in the " +
                "author's mouth that the texts speak against. People change their mind, so ask rather than judge. When the texts say " +
                "nothing about a passage, do not report it.",
        });
        sb.AppendLine();
        sb.AppendLine("Report each remark in this form, and copy both quotes exactly:");
        sb.AppendLine("<finding>");
        sb.AppendLine("<passage>the exact words from the draft, one sentence at most</passage>");
        sb.AppendLine("<problem>what is wrong, in one or two plain sentences, in the language of the draft</problem>");
        sb.AppendLine($"<basis>the id of the text, such as {basis.Texts[0].Id}{(kind == BlogCheckKind.Facts ? ", or none" : string.Empty)}</basis>");
        sb.AppendLine("<basis_quote>the exact words in that text</basis_quote>");
        sb.AppendLine("<suggestion>text that replaces the passage and solves the problem; leave out only when the texts give no way to solve it</suggestion>");
        sb.AppendLine("</finding>");
        sb.AppendLine("When there is nothing to report, write only <no_findings/>. Do not invent remarks to fill the list.");
        sb.AppendLine();
        if (kind == BlogCheckKind.Facts && _localCheckInstruction.Length > 0)
        {
            sb.AppendLine(_localCheckInstruction);
            sb.AppendLine();
        }

        if (kind != BlogCheckKind.Moral)
        {
            sb.AppendLine("## How you work");
            sb.AppendLine("This compass applies to you. Do not check the draft against it here; that is a separate check.");
            sb.AppendLine();
            sb.AppendLine(GuidanceForFollowUp());
            sb.AppendLine();
        }

        sb.AppendLine("## Current draft");
        sb.AppendLine();
        sb.AppendLine(DraftForPrompt(draft));
        sb.AppendLine();
        sb.AppendLine("## Texts to compare with");
        sb.AppendLine(PromptContextPacker.SourceNotice);
        sb.AppendLine();

        int room = _settings.InputLimitForPair(_pair) - sb.Length - 1_000;
        if (room < 1_000 || (kind == BlogCheckKind.Moral && room < basis.Texts[0].Text.Length + 100))
        {
            throw new InvalidOperationException(
                "The draft leaves no room for the texts to compare with. Raise Max input characters or the local context size in Settings.");
        }

        List<string> sections = basis.Texts.Select(t =>
        {
            string section = $"### {t.Id}: {t.Title}\n\n{t.Text.Trim()}\n\n";
            return t.LocalOnly ? LocalOnlyText.Label(section) : section;
        }).ToList();
        int[] share = SessionSourceBag.Share(sections.Select(s => s.Length).ToList(), kind == BlogCheckKind.Moral ? 1 : 0, room);
        shortened = 0;
        const string cut = "\n(shortened)\n\n";
        for (int i = 0; i < sections.Count; i++)
        {
            if (share[i] >= sections[i].Length)
            {
                sb.Append(sections[i]);
                continue;
            }

            shortened++;
            if (share[i] > cut.Length + 200)
            {
                sb.Append(sections[i].AsSpan(0, share[i] - cut.Length)).Append(cut);
            }
        }

        return sb.ToString().TrimEnd();
    }

    internal string BuildPrimaryUserPrompt()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Write one unpublished blog draft from the material below. Return only the article, in Markdown.");
        sb.AppendLine("Follow the voice profile exactly.");
        sb.AppendLine("Introduce every named person in one short sentence.");
        sb.AppendLine("Link sources that were actually provided. Do not invent URLs.");
        sb.AppendLine("If session sources or memory contain a book or article, use that text.");
        sb.AppendLine(LookBeforeAsking);
        sb.AppendLine(EarlierPosts);
        sb.AppendLine("End with a Further reading section of provided Markdown links when URLs were supplied.");
        sb.AppendLine("Use everyday analogies. Make no bold claims.");
        if (!HasAuthorExamples)
        {
            sb.AppendLine("No personal examples were supplied. Do not invent them. End with questions for the author about own experiences and choices.");
        }

        sb.AppendLine();
        AppendCoreSections(sb, includeDocument: true);
        return PromptContextPacker.AppendOptionalSections(
            sb.ToString(),
            _libraryContext,
            _webSearchContext,
            _memoryContext,
            _guidanceContext,
            _sessionSourcesContext,
            _furtherReadingContext);
    }

    private HashSet<string> AllowedUrls(bool includeDraft = true)
    {
        var allowed = ResearchProvenance.CollectAllowedUrls(
            _documentIsDraft && !includeDraft ? null : _documentMarkdown,
            _brief,
            _authorExamples,
            _libraryContext,
            _webSearchContext,
            _memoryContext,
            _guidanceContext,
            _sessionSourcesContext,
            _furtherReadingContext,
            string.Join("\n", _turns.Where(t => t.Speaker == RedTeamSpeaker.User).Select(t => t.Text)));
        allowed.UnionWith(_foundUrls);
        allowed.UnionWith(_points.Select(p => p.SourceUrl).OfType<string>());
        if (includeDraft)
        {
            // An address that the person typed is theirs to use.
            allowed.UnionWith(ResearchProvenance.ExtractUrls(Draft));
        }

        return allowed;
    }

    /// <summary>Only the article, as the person has it now.</summary>
    public string? BuildArticleMarkdown() => HasDraft ? Draft!.Trim() + "\n" : null;

    public string BuildNotesMarkdown()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Blog draft: {_documentTitle}");
        sb.AppendLine();
        sb.AppendLine($"- Model A: {_settings.DisplayOf(_pair.Primary)} · {_settings.DescribeSentParameters(_pair.Primary, AiActivity.Write)}");
        if (HasSecondModel)
        {
            sb.AppendLine($"- Model B: {_settings.DisplayOf(_pair.Partner)} · {_settings.DescribeSentParameters(_pair.Partner, AiActivity.CheckAndCritique)}");
        }

        sb.AppendLine($"- Generated: {DateTimeOffset.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine("- Mode: Blog draft");
        sb.AppendLine($"- Language: {(BlogVoice.IsDutch(_language) ? "Dutch" : "English")}");
        sb.AppendLine("- Status: unpublished draft, not a published post");
        sb.AppendLine("- Global moral: included");
        if (_guidanceContext.Contains("## Global instruction", StringComparison.Ordinal))
        {
            sb.AppendLine("- Global instruction and rules: included");
        }

        if (!string.IsNullOrWhiteSpace(_libraryContext))
        {
            sb.AppendLine("- Local library context: included");
        }

        if (!string.IsNullOrWhiteSpace(_memoryContext))
        {
            sb.AppendLine("- Geometric memory: included");
        }

        if (!string.IsNullOrWhiteSpace(_webSearchContext))
        {
            sb.AppendLine("- Web search snippets: included");
        }

        if (!string.IsNullOrWhiteSpace(_sessionSourcesContext))
        {
            sb.AppendLine("- Session sources: included");
        }

        if (!string.IsNullOrWhiteSpace(_furtherReadingContext))
        {
            sb.AppendLine("- Further reading: included");
        }

        if (!HasAuthorExamples)
        {
            sb.AppendLine("- Author examples: not supplied; draft should ask Julius");
        }

        sb.AppendLine();

        if (HasDraft)
        {
            sb.AppendLine("## Article");
            sb.AppendLine();
            sb.AppendLine(Draft!.Trim());
            sb.AppendLine();
        }

        AppendUnusedVersion(sb);
        AppendPointNotes(sb);
        foreach (BlogCheckReport report in _reports.Values.OrderBy(r => r.Kind))
        {
            AppendReport(sb, report);
        }

        if (_turns.Count > 0)
        {
            sb.AppendLine("## Discussion");
            sb.AppendLine();
            foreach (var turn in _turns)
            {
                sb.AppendLine($"### {turn.Label}");
                sb.AppendLine();
                sb.AppendLine(turn.Text.Trim());
                sb.AppendLine();
            }
        }

        if (_changes.Count > 0)
        {
            sb.AppendLine("## Proposed changes");
            sb.AppendLine();
            foreach (BlogChange change in _changes)
            {
                sb.AppendLine($"- {change.State}: \"{OneLine(change.Old)}\" to \"{OneLine(change.New)}\". {OneLine(change.Why)}".TrimEnd());
            }

            sb.AppendLine();
        }

        if (_omittedUrls.Count > 0)
        {
            sb.AppendLine("## Provenance check");
            sb.AppendLine();
            sb.AppendLine("A model wrote these addresses. They were in none of the provided material, so Folio left them out:");
            foreach (string url in _omittedUrls.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                sb.AppendLine($"- `{url}`");
            }

            sb.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(_furtherReadingContext))
        {
            sb.AppendLine("## Further reading");
            sb.AppendLine();
            sb.AppendLine(_furtherReadingContext);
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private void AppendReport(StringBuilder sb, BlogCheckReport report)
    {
        sb.AppendLine($"## Check: {CheckName(report.Kind)}");
        sb.AppendLine();
        sb.AppendLine($"- Checked: {report.At:yyyy-MM-dd HH:mm}{(report.ModelLabel.Length > 0 ? " by " + report.ModelLabel : string.Empty)}");
        if (report.CheckedText != Draft)
        {
            sb.AppendLine("- The article changed after this check");
        }

        if (report.ComparedWith.Count > 0)
        {
            sb.AppendLine("- Compared with: " + string.Join("; ", report.ComparedWith));
        }

        sb.AppendLine();
        if (report.Message.Length > 0)
        {
            sb.AppendLine(report.Message);
            sb.AppendLine();
        }

        foreach (BlogFinding finding in report.Findings)
        {
            sb.AppendLine($"- \"{OneLine(finding.Passage)}\": {OneLine(finding.Problem)}");
            string quote = finding.BasisQuote.Length > 0 ? $": \"{OneLine(finding.BasisQuote)}\"" : string.Empty;
            sb.AppendLine($"  - Based on: {finding.BasisTitle}{quote}");
            if (finding.BasisWarning.Length > 0)
            {
                sb.AppendLine("  - " + finding.BasisWarning);
            }
        }

        sb.AppendLine();
    }

    public static string CheckName(BlogCheckKind kind) => kind switch
    {
        BlogCheckKind.Facts => "Facts",
        BlogCheckKind.Style => "Style",
        BlogCheckKind.Moral => "Moral",
        _ => "How I think",
    };

    private static string OneLine(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    internal static string BuildSystem(string focus) =>
        $"You help Julius Keijzer with a blog post. {focus} " +
        "Do not fabricate URLs, papers, quotes, or autobiography. " +
        "MORAL.md always applies. Give reasons. The human starts every round. Do not publish. " +
        PromptContextPacker.SourceNotice;

    private void AppendDraft(StringBuilder sb)
    {
        sb.AppendLine("## Current draft");
        sb.AppendLine();
        sb.AppendLine(HasDraft ? DraftForPrompt(Draft!) : "(empty)");
        sb.AppendLine();
    }

    private void AppendDecisions(StringBuilder sb)
    {
        var decided = _changes.Where(c => c.State != BlogChangeState.Open).TakeLast(12).ToList();
        if (decided.Count == 0)
        {
            return;
        }

        sb.AppendLine("## What the author did with earlier proposals");
        sb.AppendLine("Do not propose a rejected change again.");
        foreach (BlogChange change in decided)
        {
            sb.AppendLine($"- {change.State}: \"{OneLine(change.New)}\"");
        }

        sb.AppendLine();
    }

    private void AppendCoreSections(StringBuilder sb, bool includeDocument)
    {
        if (_localCheckInstruction.Length > 0)
        {
            sb.AppendLine(_localCheckInstruction);
            sb.AppendLine();
        }

        sb.AppendLine("## Voice profile");
        sb.AppendLine();
        sb.AppendLine(_voiceProfile);
        sb.AppendLine();
        if (_writingSamples.Length > 0)
        {
            sb.AppendLine("## Earlier texts by the author");
            sb.AppendLine();
            sb.AppendLine("Take over rhythm, word choice, and tone. Do not take over their facts, stories, or whole sentences.");
            sb.AppendLine();
            sb.AppendLine(_writingSamples);
            sb.AppendLine();
        }

        sb.AppendLine($"## Language");
        sb.AppendLine();
        sb.AppendLine(BlogVoice.IsDutch(_language) ? "Dutch" : "English");
        sb.AppendLine();

        if (!string.IsNullOrWhiteSpace(_brief))
        {
            sb.AppendLine("## Blog brief");
            sb.AppendLine();
            sb.AppendLine(_brief);
            sb.AppendLine();
        }

        if (HasAuthorExamples)
        {
            sb.AppendLine("## Author examples");
            sb.AppendLine();
            sb.AppendLine(_authorExamples);
            sb.AppendLine();
        }
        else
        {
            sb.AppendLine("## Author examples");
            sb.AppendLine();
            sb.AppendLine("(none supplied — ask Julius; do not invent)");
            sb.AppendLine();
        }

        if (!includeDocument)
        {
            return;
        }

        sb.AppendLine($"## Document: {_documentTitle}");
        sb.AppendLine();
        sb.AppendLine(string.IsNullOrWhiteSpace(_documentMarkdown) ? "(no document)" : _documentMarkdown);
        sb.AppendLine();
    }

    /// <summary>MORAL.md stays complete in every follow-up; only rules and instruction may drop out.</summary>
    private string GuidanceForFollowUp() =>
        GlobalGuidanceStore.TrimKeepingMoral(
            _guidanceContext,
            Math.Max(GlobalGuidanceStore.DefaultPromptBudget / 2, _settings.InputLimitForPair(_pair) / 5));

    private string FitOptionalDigest(string digest)
    {
        if (string.IsNullOrWhiteSpace(digest))
        {
            return string.Empty;
        }

        int maxInput = _settings.InputLimitForPair(_pair);
        int budget = Math.Min(12_000, Math.Max(0, maxInput / 5));
        if (digest.Length <= budget)
        {
            return digest;
        }

        return digest[..Math.Max(0, budget - 15)].TrimEnd() + "\n…(truncated)";
    }

    internal static int SourceBudgetForQuestion(AppSettings settings, ModelPair pair) =>
        Math.Min(40_000, Math.Max(8_000, settings.InputLimitForPair(pair) / 3));

    private string FitSessionSources(string digest)
    {
        if (string.IsNullOrWhiteSpace(digest))
        {
            return string.Empty;
        }

        int budget = SourceBudgetForQuestion(_settings, _pair);
        if (digest.Length <= budget)
        {
            return digest;
        }

        return digest[..Math.Max(0, budget - 15)].TrimEnd() + "\n…(truncated)";
    }

    private string FormatTranscriptForPrompt()
    {
        if (_turns.Count == 0)
        {
            return "(empty)";
        }

        var sb = new StringBuilder();
        foreach (var turn in _turns)
        {
            sb.AppendLine($"### {turn.Label}");
            sb.AppendLine(turn.Text.Trim());
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private Task<string> CompleteAsync(
        ModelSlot slot,
        AiActivity activity,
        string system,
        string user,
        CancellationToken cancellationToken)
    {
        IAiClient client = SlotClient.Create(_settings, slot, activity, _legacyFactory);
        return client.CompleteAsync(system, user, cancellationToken);
    }
}
