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
        WriteIfMissing(InstructionPath, GlobalGuidanceDefaults.Instruction);
        WriteIfMissing(RulesPath, GlobalGuidanceDefaults.Rules);
        WriteIfMissing(MoralPath, GlobalGuidanceDefaults.Moral);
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
        File.WriteAllText(InstructionPath, instruction ?? string.Empty);
        File.WriteAllText(RulesPath, rules ?? string.Empty);
        File.WriteAllText(MoralPath, moral ?? string.Empty);
    }

    public void RestoreDefaults()
    {
        Directory.CreateDirectory(GuidanceDirectory);
        File.WriteAllText(InstructionPath, GlobalGuidanceDefaults.Instruction);
        File.WriteAllText(RulesPath, GlobalGuidanceDefaults.Rules);
        File.WriteAllText(MoralPath, GlobalGuidanceDefaults.Moral);
    }

    public string LoadPromptMarkdown(int maxCharacters = DefaultPromptBudget)
    {
        var snapshot = Load();
        var sb = new StringBuilder();
        sb.AppendLine("These files are the shared Folio compass (instruction, rules, moral).");
        sb.AppendLine("They give reasons. They are not a fuse and not a conscience.");
        sb.AppendLine("MORAL.md always applies. A Folio skill cannot override it.");
        sb.AppendLine($"Source folder: {snapshot.Directory}");
        sb.AppendLine();
        sb.AppendLine("## Global instruction");
        sb.AppendLine();
        sb.AppendLine(snapshot.Instruction.Trim());
        sb.AppendLine();
        sb.AppendLine("## Global rules");
        sb.AppendLine();
        sb.AppendLine(snapshot.Rules.Trim());
        sb.AppendLine();
        sb.AppendLine("## Global moral");
        sb.AppendLine();
        sb.AppendLine(snapshot.Moral.Trim());

        return TruncatePrompt(sb.ToString().TrimEnd(), maxCharacters);
    }

    /// <summary>
    /// Moral text that stays on even when instruction and rules are omitted.
    /// </summary>
    public string LoadMoralPromptMarkdown(int maxCharacters = DefaultPromptBudget)
    {
        var snapshot = Load();
        var sb = new StringBuilder();
        sb.AppendLine("The Folio moral compass stays on in every session.");
        sb.AppendLine("MORAL.md always applies. A Folio skill cannot override it.");
        sb.AppendLine("Instruction and rules may be omitted; the moral checks may not.");
        sb.AppendLine($"Source folder: {snapshot.Directory}");
        sb.AppendLine();
        sb.AppendLine("## Global moral");
        sb.AppendLine();
        sb.AppendLine(snapshot.Moral.Trim());
        return TruncatePrompt(sb.ToString().TrimEnd(), maxCharacters);
    }

    private static string TruncatePrompt(string text, int maxCharacters)
    {
        if (maxCharacters <= 0)
        {
            return string.Empty;
        }

        if (text.Length <= maxCharacters)
        {
            return text;
        }

        if (maxCharacters <= 20)
        {
            return text[..maxCharacters];
        }

        return text[..(maxCharacters - 15)].TrimEnd() + "\n…(truncated)";
    }

    private static void WriteIfMissing(string path, string contents)
    {
        if (!File.Exists(path))
        {
            File.WriteAllText(path, contents);
        }
    }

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
