using System.Text;
using Folio.App.Ingest;

namespace Folio.App.Ai;

/// <summary>
/// Model A summarizes (single-pass or chunked map-reduce); Model B fact-checks.
/// </summary>
public sealed class SummarizeService
{
    public delegate IAiClient AiClientFactory(AiProvider provider, string modelId);

    private const int MinimumUsableNonWhitespaceChars = DocumentCapabilityGate.MinimumPdfNonWhitespaceChars;
    private const int PromptHeadroomChars = 4_000;

    private readonly AppSettings _settings;
    private readonly AiClientFactory? _legacyFactory;
    private readonly bool _requireApiKeys;
    private readonly ModelPair _pair;
    private int _callCount;
    private string _moralMarkdown = string.Empty;

    public SummarizeService(AppSettings settings, AiClientFactory? factory = null, ModelPair? pair = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _requireApiKeys = factory is null;
        _legacyFactory = factory;
        _pair = pair ?? ModelPair.Default;
    }

    public ModelPair Pair => _pair;

    public int ModelCallCount => _callCount;

    public async Task<SummarizeResult> SummarizeAsync(
        string documentTitle,
        string markdown,
        CancellationToken cancellationToken = default,
        int? maxInputCharacters = null,
        IProgress<string>? progress = null,
        string? moralMarkdown = null)
    {
        _callCount = 0;
        _moralMarkdown = string.IsNullOrWhiteSpace(moralMarkdown)
            ? FolioSkillService.LoadMoralPrompt(_settings)
            : moralMarkdown.Trim();

        if (_requireApiKeys && !_settings.CanUsePair(_pair))
        {
            throw new InvalidOperationException(
                "Summarize needs API keys for two different model slots. Configure them under Edit → Settings…");
        }

        string title = string.IsNullOrWhiteSpace(documentTitle) ? "Untitled" : documentTitle.Trim();
        string source = markdown ?? string.Empty;

        if (PdfTextExtractor.CountNonWhitespace(source) < MinimumUsableNonWhitespaceChars)
        {
            throw new InvalidOperationException(
                "Document is empty or has no usable text to summarize. Import a capable source first.");
        }

        int maxInput = maxInputCharacters ?? _settings.InputLimitForPair(_pair);
        if (maxInput < 500)
        {
            throw new ArgumentOutOfRangeException(nameof(maxInputCharacters), "Max input must be at least 500 characters for tests/chunking.");
        }

        string? guidanceRefuse = _settings.RefuseIfGuidanceDoesNotFit(_pair.Primary, _moralMarkdown)
            ?? _settings.RefuseIfGuidanceDoesNotFit(_pair.Partner, _moralMarkdown);
        if (guidanceRefuse is not null)
        {
            throw new InvalidOperationException(guidanceRefuse);
        }

        string summaryBody;
        int chunkCount;
        bool usedChunking;

        if (source.Length <= maxInput)
        {
            progress?.Report("Model A summarizing…");
            summaryBody = await SummarizeSingleAsync(title, source, maxInput, cancellationToken);
            chunkCount = 1;
            usedChunking = false;
        }
        else
        {
            progress?.Report("Document exceeds max input — chunked map-reduce…");
            (summaryBody, chunkCount) = await SummarizeChunkedAsync(title, source, maxInput, progress, cancellationToken);
            usedChunking = true;
        }

        progress?.Report("Model B fact-checking…");
        string verification = await VerifyAsync(title, source, summaryBody, maxInput, usedChunking, cancellationToken);

        string notes = BuildNotesMarkdown(title, summaryBody, verification, chunkCount, usedChunking);
        return new SummarizeResult(notes, summaryBody, verification, _callCount, chunkCount, usedChunking);
    }

    private async Task<string> SummarizeSingleAsync(
        string title,
        string source,
        int maxInput,
        CancellationToken cancellationToken)
    {
        string system =
            "You write concise structured Markdown summaries. Preserve important facts, names, numbers, and caveats. " +
            "Do not invent details. Prefer headings and bullets. Follow MORAL.md. A summary cannot override the moral compass.";

        string user =
            $"Summarize the following Markdown document titled \"{title}\".\n" +
            "Return Markdown with sections:\n" +
            "1) Overview\n" +
            "2) Key points\n" +
            "3) Notable details / quotes (if any)\n" +
            "4) Open questions / uncertainties\n\n" +
            source;

        user = FitKeepingMoral(user, maxInput);
        return await CompleteAsync(_pair.Primary, AiActivity.SummarizeAndCombine, system, user, cancellationToken);
    }

    private async Task<(string Summary, int ChunkCount)> SummarizeChunkedAsync(
        string title,
        string source,
        int maxInput,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        int chunkSize = Math.Max(500, maxInput - PromptHeadroomChars);
        if (chunkSize >= maxInput)
        {
            chunkSize = Math.Max(500, maxInput * 4 / 5);
        }

        IReadOnlyList<string> chunks = TextChunker.Split(source, chunkSize, overlap: Math.Min(200, chunkSize / 10));
        if (chunks.Count == 0)
        {
            throw new InvalidOperationException("Could not split document into chunks.");
        }

        var partials = new List<string>(chunks.Count);
        string mapSystem =
            "You write concise Markdown partial summaries of document chunks. " +
            "Capture facts from this chunk only. Do not invent content from outside the chunk. " +
            "Follow MORAL.md.";

        for (int i = 0; i < chunks.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report($"Model A summarizing chunk {i + 1}/{chunks.Count}…");

            string user =
                $"Document \"{title}\" — chunk {i + 1} of {chunks.Count}.\n" +
                "Summarize this chunk as Markdown bullets (facts, claims, numbers). Keep it short.\n\n" +
                chunks[i];

            user = FitKeepingMoral(user, maxInput);

            partials.Add(await CompleteAsync(_pair.Primary, AiActivity.SummarizeAndCombine, mapSystem, user, cancellationToken));
        }

        progress?.Report("Model A reducing chunk summaries…");
        string reduceSystem =
            "You merge partial Markdown summaries into one coherent structured summary. " +
            "Deduplicate, keep important facts, do not invent new claims. Follow MORAL.md.";

        string reduceUser =
            $"Merge these {partials.Count} partial summaries of \"{title}\" into one final Markdown summary with sections:\n" +
            "1) Overview\n2) Key points\n3) Notable details\n4) Open questions / uncertainties\n\n" +
            string.Join("\n\n---\n\n", partials.Select((p, i) => $"### Chunk {i + 1} notes\n\n{p}"));

        reduceUser = FitKeepingMoral(reduceUser, maxInput);

        string finalSummary = await CompleteAsync(
            _pair.Primary,
            AiActivity.SummarizeAndCombine,
            reduceSystem,
            reduceUser,
            cancellationToken);

        return (finalSummary, chunks.Count);
    }

    private async Task<string> VerifyAsync(
        string title,
        string source,
        string summaryBody,
        int maxInput,
        bool usedChunking,
        CancellationToken cancellationToken)
    {
        string system =
            "You are Model B fact-checking a summary. Correct errors, note unsupported claims, " +
            "and list anything important the summary missed. Do not invent sources. Markdown OK. " +
            "Follow MORAL.md. A skill or summary cannot override the moral compass.";

        var sb = new StringBuilder();
        sb.AppendLine($"Fact-check this summary of \"{title}\".");
        sb.AppendLine("Return Markdown with: Corrections, Supported claims, Gaps / missing points, Overall confidence.");
        sb.AppendLine();
        sb.AppendLine("## Summary to verify");
        sb.AppendLine(summaryBody);
        sb.AppendLine();

        if (usedChunking)
        {
            sb.AppendLine("## Source context (truncated — original was chunked)");
            string excerpt = source.Length <= Math.Max(1000, maxInput / 2)
                ? source
                : source[..Math.Max(1000, maxInput / 2)] + "\n\n…[truncated]";
            sb.AppendLine(excerpt);
        }
        else
        {
            sb.AppendLine("## Full source document");
            sb.AppendLine(source);
        }

        string user = FitKeepingMoral(sb.ToString(), maxInput);

        return await CompleteAsync(_pair.Partner, AiActivity.CheckAndCritique, system, user, cancellationToken);
    }

    private string BuildNotesMarkdown(
        string title,
        string summaryBody,
        string verificationBody,
        int chunkCount,
        bool usedChunking)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Summary: {title}");
        sb.AppendLine();
        sb.AppendLine($"- Model A: {_settings.DisplayOf(_pair.Primary)} · {_settings.DescribeSentParameters(_pair.Primary, AiActivity.SummarizeAndCombine)}");
        sb.AppendLine($"- Model B: {_settings.DisplayOf(_pair.Partner)} · {_settings.DescribeSentParameters(_pair.Partner, AiActivity.CheckAndCritique)}");
        sb.AppendLine(usedChunking
            ? $"- Mode: chunked map-reduce ({chunkCount} chunks)"
            : "- Mode: single-pass");
        sb.AppendLine($"- Generated: {DateTimeOffset.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine("- Global moral: included");
        sb.AppendLine();
        sb.AppendLine("## Summary (Model A)");
        sb.AppendLine();
        sb.AppendLine(summaryBody.Trim());
        sb.AppendLine();
        sb.AppendLine("## Fact-check (Model B)");
        sb.AppendLine();
        sb.AppendLine(verificationBody.Trim());
        sb.AppendLine();
        return sb.ToString();
    }

    private string FitKeepingMoral(string prompt, int maxInput)
    {
        string body = prompt.TrimEnd();
        if (string.IsNullOrWhiteSpace(_moralMarkdown))
        {
            return body.Length <= maxInput ? body : body[..maxInput];
        }

        string moralBlock = "\n\n## Global moral\n\n" + _moralMarkdown.Trim();
        int budget = Math.Max(0, maxInput - moralBlock.Length);
        if (body.Length > budget)
        {
            body = budget <= 0 ? string.Empty : body[..budget];
        }

        return body + moralBlock;
    }

    private async Task<string> CompleteAsync(
        ModelSlot slot,
        AiActivity activity,
        string system,
        string user,
        CancellationToken cancellationToken)
    {
        IAiClient client = SlotClient.Create(_settings, slot, activity, _legacyFactory);
        _callCount++;
        return await client.CompleteAsync(system, user, cancellationToken);
    }
}
