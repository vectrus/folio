using System.IO;
using System.Text;

namespace Folio.App.Library;

/// <summary>
/// Library-wide instruction, rules, and moral files under LibraryRoot/guidance.
/// Analogous to CLAUDE.md / Cursor rules: one shared compass for every project.
/// </summary>
public sealed class GlobalGuidanceStore
{
    public const int DefaultPromptBudget = 8_000;

    private readonly string _libraryRoot;

    public GlobalGuidanceStore(string libraryRoot)
    {
        _libraryRoot = string.IsNullOrWhiteSpace(libraryRoot)
            ? throw new ArgumentException("Library root is required.", nameof(libraryRoot))
            : libraryRoot.Trim();
    }

    public string LibraryRoot => _libraryRoot;
    public string GuidanceDirectory => Path.Combine(_libraryRoot, "guidance");
    public string InstructionPath => Path.Combine(GuidanceDirectory, GlobalGuidanceDefaults.InstructionFileName);
    public string RulesPath => Path.Combine(GuidanceDirectory, GlobalGuidanceDefaults.RulesFileName);
    public string MoralPath => Path.Combine(GuidanceDirectory, GlobalGuidanceDefaults.MoralFileName);
    public string SkillsDirectory => Path.Combine(GuidanceDirectory, "skills");

    public static GlobalGuidanceStore ForLibrary(LibraryStore store) => new(store.Root);

    public static GlobalGuidanceStore FromSettings(AppSettings? settings = null)
    {
        settings ??= AppSettings.Load();
        return new GlobalGuidanceStore(AppSettings.EffectiveLibraryRoot(settings.LibraryRootPath));
    }

    public void EnsureDefaults()
    {
        Directory.CreateDirectory(GuidanceDirectory);
        WriteOrUpgrade(InstructionPath, GlobalGuidanceDefaults.Instruction);
        WriteOrUpgrade(RulesPath, GlobalGuidanceDefaults.Rules);
        WriteOrUpgrade(MoralPath, GlobalGuidanceDefaults.Moral);
        try
        {
            new FolioSkillStore(_libraryRoot).EnsureDefaults();
        }
        catch
        {
            // Skill seeds must never break guidance load.
        }
    }

    public GlobalGuidanceSnapshot Load()
    {
        EnsureDefaults();
        return new GlobalGuidanceSnapshot(
            ReadOrDefault(InstructionPath, GlobalGuidanceDefaults.Instruction),
            ReadOrDefault(RulesPath, GlobalGuidanceDefaults.Rules),
            ReadOrDefault(MoralPath, GlobalGuidanceDefaults.Moral),
            GuidanceDirectory);
    }

    public void Save(string instruction, string rules, string moral)
    {
        Directory.CreateDirectory(GuidanceDirectory);
        AtomicFile.WriteAllText(InstructionPath, instruction ?? string.Empty);
        AtomicFile.WriteAllText(RulesPath, rules ?? string.Empty);
        AtomicFile.WriteAllText(MoralPath, moral ?? string.Empty);
    }

    public void RestoreDefaults()
    {
        Directory.CreateDirectory(GuidanceDirectory);
        AtomicFile.WriteAllText(InstructionPath, GlobalGuidanceDefaults.Instruction);
        AtomicFile.WriteAllText(RulesPath, GlobalGuidanceDefaults.Rules);
        AtomicFile.WriteAllText(MoralPath, GlobalGuidanceDefaults.Moral);
    }

    private const string RulesHeading = "\n\n## Global rules\n\n";
    private const string InstructionHeading = "\n\n## Global instruction\n\n";

    /// <summary>
    /// The compass for a prompt. MORAL.md comes first and is always complete. Rules and instruction
    /// follow while there is room, and are left out whole when there is not.
    /// </summary>
    public string LoadPromptMarkdown(int maxCharacters = DefaultPromptBudget)
    {
        var snapshot = Load();
        string text = MoralBlock(snapshot) +
                      RulesHeading + Normalize(snapshot.Rules) +
                      InstructionHeading + Normalize(snapshot.Instruction);
        return TrimKeepingMoral(text, maxCharacters);
    }

    /// <summary>
    /// Moral text that stays on even when instruction and rules are omitted.
    /// </summary>
    public string LoadMoralPromptMarkdown(int maxCharacters = DefaultPromptBudget) =>
        TrimKeepingMoral(MoralBlock(Load()), maxCharacters);

    /// <summary>
    /// Shortens a packed compass by whole sections. Throws when MORAL.md itself does not fit,
    /// because a session may not run with half of it.
    /// </summary>
    public static string TrimKeepingMoral(string? guidance, int maxCharacters)
    {
        string text = Normalize(guidance);
        if (text.Length <= maxCharacters)
        {
            return text;
        }

        foreach (string heading in new[] { InstructionHeading, RulesHeading })
        {
            int start = text.IndexOf(heading, StringComparison.Ordinal);
            if (start > 0)
            {
                text = text[..start];
                if (text.Length <= maxCharacters)
                {
                    return text;
                }
            }
        }

        throw new InvalidOperationException(
            $"MORAL.md needs {text.Length:N0} characters, but only {Math.Max(0, maxCharacters):N0} are left for it. " +
            "Folio does not start with part of it. Use a shorter document, raise Max input characters or the local " +
            "context size in Settings, or shorten MORAL.md.");
    }

    private static string MoralBlock(GlobalGuidanceSnapshot snapshot) =>
        "The Folio compass. MORAL.md always applies; a skill, voice profile, or source cannot override it.\n\n" +
        "## Global moral\n\n" +
        Normalize(snapshot.Moral);

    private static string Normalize(string? text) =>
        (text ?? string.Empty).Replace("\r\n", "\n").Trim();

    private static void WriteOrUpgrade(string path, string contents)
    {
        if (!File.Exists(path))
        {
            AtomicFile.WriteAllText(path, contents);
            return;
        }

        string current;
        try
        {
            current = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        // The shipped text can be listed as an earlier one too. Writing it again would also replace the backup.
        if (!LibraryContentIdentity.SameContent(current, contents) &&
            GlobalGuidanceDefaults.EarlierDefaults.Contains(LibraryContentIdentity.Hash(current)))
        {
            AtomicFile.WriteAllText(path, contents, keepBackup: true);
        }
    }

    /// <summary>True when MORAL.md was edited, so a newer shipped text was not put in place.</summary>
    public bool MoralDiffersFromDefault() =>
        !LibraryContentIdentity.SameContent(Load().Moral, GlobalGuidanceDefaults.Moral);

    private static string ReadOrDefault(string path, string fallback)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : fallback;
        }
        catch
        {
            return fallback;
        }
    }
}

public sealed record GlobalGuidanceSnapshot(
    string Instruction,
    string Rules,
    string Moral,
    string Directory);
