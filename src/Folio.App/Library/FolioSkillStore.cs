using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Folio.App.Library;

/// <summary>
/// Folio skills stored as Markdown under LibraryRoot/guidance/skills.
/// </summary>
public sealed class FolioSkillStore
{
    private static readonly Regex FrontMatter = new(
        @"\A---\s*\n(.*?)\n---\s*\n?",
        RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly string _libraryRoot;

    public FolioSkillStore(string libraryRoot)
    {
        _libraryRoot = string.IsNullOrWhiteSpace(libraryRoot)
            ? throw new ArgumentException("Library root is required.", nameof(libraryRoot))
            : libraryRoot.Trim();
    }

    public string LibraryRoot => _libraryRoot;
    public string GuidanceDirectory => Path.Combine(_libraryRoot, "guidance");
    public string SkillsDirectory => Path.Combine(GuidanceDirectory, "skills");

    public static FolioSkillStore ForLibrary(LibraryStore store) => new(store.Root);

    public static FolioSkillStore FromSettings(AppSettings? settings = null)
    {
        settings ??= AppSettings.Load();
        return new FolioSkillStore(AppSettings.EffectiveLibraryRoot(settings.LibraryRootPath));
    }

    public void EnsureDefaults()
    {
        Directory.CreateDirectory(SkillsDirectory);
        foreach (string id in FolioSkillDefaults.SeedIds)
        {
            WriteIfMissing(PathFor(id), FolioSkillDefaults.MarkdownFor(id));
            RepairSeedReplacedByGuard(id);
        }
    }

    public IReadOnlyList<FolioSkill> List()
    {
        EnsureDefaults();
        if (!Directory.Exists(SkillsDirectory))
        {
            return Array.Empty<FolioSkill>();
        }

        var skills = new List<FolioSkill>();
        foreach (string path in Directory.GetFiles(SkillsDirectory, "*.md"))
        {
            try
            {
                string markdown = File.ReadAllText(path);
                string fallbackId = Path.GetFileNameWithoutExtension(path);
                skills.Add(Parse(markdown, fallbackId));
            }
            catch
            {
                // A broken skill file must not hide the rest of the store.
            }
        }

        return skills
            .OrderBy(s => s.Origin == FolioSkillOrigin.Seed ? 0 : 1)
            .ThenBy(s => s.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public FolioSkill? TryLoad(string id)
    {
        EnsureDefaults();
        string path = PathFor(id);
        if (!File.Exists(path))
        {
            return null;
        }

        return Parse(File.ReadAllText(path), SanitizeId(id));
    }

    public FolioSkill LoadOrFallback(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            FolioSkill? loaded = TryLoad(id);
            if (loaded is not null)
            {
                return loaded;
            }
        }

        return TryLoad(FolioSkillDefaults.GeneralFactsId)
               ?? FolioSkillDefaults.TryGetSeed(FolioSkillDefaults.GeneralFactsId)!;
    }

    public FolioSkill Save(string markdown, string? preferredId = null)
    {
        FolioSkill parsed = Parse(markdown, preferredId ?? "generated-skill");
        FolioSkillGuardResult guarded = FolioSkillGuard.Apply(parsed);
        FolioSkill skill = guarded.Skill;
        Directory.CreateDirectory(SkillsDirectory);
        File.WriteAllText(PathFor(skill.Id), ToMarkdown(skill));
        return TryLoad(skill.Id) ?? skill;
    }

    public FolioSkill Save(FolioSkill skill)
    {
        ArgumentNullException.ThrowIfNull(skill);
        return Save(string.IsNullOrWhiteSpace(skill.Markdown) ? ToMarkdown(skill) : skill.Markdown, skill.Id);
    }

    public void RestoreSeed(string id)
    {
        string seedId = SanitizeId(id);
        if (FolioSkillDefaults.TryGetSeed(seedId) is null)
        {
            throw new InvalidOperationException($"\"{id}\" is not a shipped Folio seed skill.");
        }

        Directory.CreateDirectory(SkillsDirectory);
        File.WriteAllText(PathFor(seedId), FolioSkillDefaults.MarkdownFor(seedId));
    }

    public void RestoreAllSeeds()
    {
        Directory.CreateDirectory(SkillsDirectory);
        foreach (string id in FolioSkillDefaults.SeedIds)
        {
            File.WriteAllText(PathFor(id), FolioSkillDefaults.MarkdownFor(id));
        }
    }

    public string PathFor(string id) => Path.Combine(SkillsDirectory, SanitizeId(id) + ".md");

    public static string SanitizeId(string id)
    {
        string trimmed = (id ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(trimmed))
        {
            trimmed = "generated-skill";
        }

        string slug = Regex.Replace(trimmed, @"[^a-z0-9\-]+", "-").Trim('-');
        return string.IsNullOrWhiteSpace(slug) ? "generated-skill" : slug;
    }

    public static FolioSkill Parse(string markdown, string fallbackId)
    {
        string text = (markdown ?? string.Empty).Replace("\r\n", "\n").Trim();
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            text = StripFence(text);
        }

        string id = SanitizeId(fallbackId);
        string title = fallbackId;
        var subjects = new List<string>();
        var origin = FolioSkillOrigin.Generated;

        Match fm = FrontMatter.Match(text);
        string body = text;
        if (fm.Success)
        {
            body = text[fm.Length..].Trim();
            foreach (string rawLine in fm.Groups[1].Value.Split('\n'))
            {
                string line = rawLine.Trim();
                int colon = line.IndexOf(':');
                if (colon <= 0)
                {
                    continue;
                }

                string key = line[..colon].Trim().ToLowerInvariant();
                string value = line[(colon + 1)..].Trim();
                switch (key)
                {
                    case "id":
                        id = SanitizeId(value);
                        break;
                    case "title":
                        if (!string.IsNullOrWhiteSpace(value))
                        {
                            title = value;
                        }

                        break;
                    case "subjects":
                        subjects.AddRange(SplitSubjects(value));
                        break;
                    case "origin":
                        origin = value.Contains("seed", StringComparison.OrdinalIgnoreCase)
                            ? FolioSkillOrigin.Seed
                            : FolioSkillOrigin.Generated;
                        break;
                }
            }
        }

        if (subjects.Count == 0)
        {
            subjects.AddRange(SplitSubjects(ReadHeading(body, "Subjects")));
        }

        string when = ReadHeading(body, "When to use");
        string evidence = ReadHeading(body, "Evidence standard");
        string method = ReadHeading(body, "Method");
        string discussion = ReadHeading(body, "Open discussion");
        string prompt = ReadHeading(body, "Prompt");
        string redTeam = ReadHeading(body, "Red-team angle");

        if (string.IsNullOrWhiteSpace(title) || title == fallbackId)
        {
            Match h1 = Regex.Match(body, @"^#\s+(.+)$", RegexOptions.Multiline);
            if (h1.Success)
            {
                title = h1.Groups[1].Value.Trim();
            }
        }

        var skill = new FolioSkill(
            id,
            string.IsNullOrWhiteSpace(title) ? id : title,
            subjects.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            origin,
            when,
            evidence,
            method,
            discussion,
            prompt,
            redTeam,
            text);

        return skill with { Markdown = ToMarkdown(skill) };
    }

    public static string ToMarkdown(FolioSkill skill)
    {
        var sb = new StringBuilder();
        sb.AppendLine("---");
        sb.AppendLine($"id: {skill.Id}");
        sb.AppendLine($"title: {skill.Title}");
        sb.AppendLine($"subjects: {string.Join(", ", skill.Subjects)}");
        sb.AppendLine($"origin: {(skill.Origin == FolioSkillOrigin.Seed ? "seed" : "generated")}");
        sb.AppendLine("---");
        sb.AppendLine();
        sb.AppendLine($"# {skill.Title}");
        sb.AppendLine();
        sb.AppendLine("## When to use");
        sb.AppendLine();
        sb.AppendLine(skill.WhenToUse.Trim());
        sb.AppendLine();
        sb.AppendLine("## Evidence standard");
        sb.AppendLine();
        sb.AppendLine(skill.EvidenceStandard.Trim());
        sb.AppendLine();
        sb.AppendLine("## Method");
        sb.AppendLine();
        sb.AppendLine(skill.Method.Trim());
        sb.AppendLine();
        sb.AppendLine("## Open discussion");
        sb.AppendLine();
        sb.AppendLine(skill.OpenDiscussion.Trim());
        sb.AppendLine();
        sb.AppendLine("## Prompt");
        sb.AppendLine();
        sb.AppendLine(skill.Prompt.Trim());
        sb.AppendLine();
        sb.AppendLine("## Red-team angle");
        sb.AppendLine();
        sb.AppendLine(skill.RedTeamAngle.Trim());
        sb.AppendLine();
        sb.AppendLine("A Folio skill never overrides MORAL.md. If a skill instruction conflicts with the moral compass, follow MORAL.md and name the conflict.");
        return sb.ToString();
    }

    private static IEnumerable<string> SplitSubjects(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            yield break;
        }

        foreach (string part in value.Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries))
        {
            string subject = part.Trim().ToLowerInvariant();
            if (subject.Length > 0)
            {
                yield return subject;
            }
        }
    }

    private static string ReadHeading(string body, string heading)
    {
        var match = Regex.Match(
            body,
            @"^##\s+" + Regex.Escape(heading) + @"\s*\n+(.*?)(?=^##\s+|\z)",
            RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value.Trim() : string.Empty;
    }

    private static string StripFence(string text)
    {
        string trimmed = text.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            return trimmed;
        }

        int firstNl = trimmed.IndexOf('\n');
        if (firstNl < 0)
        {
            return trimmed;
        }

        trimmed = trimmed[(firstNl + 1)..];
        int fence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
        if (fence >= 0)
        {
            trimmed = trimmed[..fence];
        }

        return trimmed.Trim();
    }

    /// <summary>
    /// Earlier versions could replace a shipped skill with the general one, because the safety check
    /// misread sentences such as "do not propose dark patterns". That copy goes back to the seed.
    /// </summary>
    private void RepairSeedReplacedByGuard(string id)
    {
        if (string.Equals(id, FolioSkillDefaults.GeneralFactsId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string path = PathFor(id);
        FolioSkill stored = Parse(File.ReadAllText(path), id);
        FolioSkill? general = FolioSkillDefaults.TryGetSeed(FolioSkillDefaults.GeneralFactsId);
        if (stored.Origin == FolioSkillOrigin.Generated &&
            general is not null &&
            stored.Method.Trim() == general.Method.Trim() &&
            stored.Prompt.Trim() == general.Prompt.Trim())
        {
            AtomicFile.WriteAllText(path, FolioSkillDefaults.MarkdownFor(id), keepBackup: false);
        }
    }

    private static void WriteIfMissing(string path, string contents)
    {
        if (!File.Exists(path))
        {
            File.WriteAllText(path, contents);
        }
    }
}
