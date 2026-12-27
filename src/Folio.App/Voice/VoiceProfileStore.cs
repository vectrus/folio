using System.IO;
using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.App.Voice;

/// <summary>A text by the person himself, kept as an example of how he writes.</summary>
public sealed record WritingSample(string FileName, string Title, int Characters)
{
    public string DisplayLabel => $"{Title}  ·  {Characters:N0} characters";
}

/// <summary>
/// The person's writing style: one editable profile and a set of own texts per language, as plain
/// Markdown files under LibraryRoot/guidance/voice.
/// </summary>
public sealed class VoiceProfileStore(string libraryRoot)
{
    /// <summary>Room for examples in a prompt. A few good pages show a style better than a whole book.</summary>
    public const int SamplePromptBudget = 9_000;

    private const int CharactersPerSample = 3_000;

    private readonly string _folder = Path.Combine(libraryRoot, "guidance", "voice");

    public string Folder => _folder;

    public static VoiceProfileStore FromSettings(AppSettings? settings = null) =>
        new(AppSettings.EffectiveLibraryRoot((settings ?? AppSettings.Load()).LibraryRootPath));

    private static string Code(string language) => BlogVoice.IsDutch(language) ? "nl" : "en";

    private string ProfilePath(string language) => Path.Combine(_folder, $"VOICE.{Code(language)}.md");

    private string SampleFolder(string language) => Path.Combine(_folder, "samples-" + Code(language));

    public bool HasOwnProfile(string language) => File.Exists(ProfilePath(language));

    public string LoadProfile(string language)
    {
        try
        {
            string path = ProfilePath(language);
            string text = File.Exists(path) ? File.ReadAllText(path).Trim() : string.Empty;
            return text.Length > 0 ? text : BlogVoice.DefaultProfile(language);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashLog.Write("VoiceProfileStore.LoadProfile", ex);
            return BlogVoice.DefaultProfile(language);
        }
    }

    public void SaveProfile(string language, string profile)
    {
        if (string.IsNullOrWhiteSpace(profile) ||
            LibraryContentIdentity.SameContent(profile, BlogVoice.DefaultProfile(language)))
        {
            ResetProfile(language);
            return;
        }

        if (FolioSkillGuard.FindProblem(profile) is { } problem)
        {
            throw new InvalidOperationException("The voice profile was not saved. " + problem.Replace("The skill", "It"));
        }

        AtomicFile.WriteAllText(ProfilePath(language), profile.Trim() + "\n", keepBackup: true);
    }

    public void ResetProfile(string language)
    {
        string path = ProfilePath(language);
        if (File.Exists(path))
        {
            File.Move(path, path + AtomicFile.BackupSuffix, overwrite: true);
        }
    }

    public IReadOnlyList<WritingSample> ListSamples(string language)
    {
        string folder = SampleFolder(language);
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return Directory.GetFiles(folder, "*.md")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .Select(path => new WritingSample(
                Path.GetFileName(path),
                Path.GetFileNameWithoutExtension(path),
                (int)Math.Min(int.MaxValue, new FileInfo(path).Length)))
            .ToList();
    }

    public WritingSample AddSample(string language, string title, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException("This text is empty.");
        }

        string name = new((string.IsNullOrWhiteSpace(title) ? "Sample" : title.Trim())
            .Select(c => Path.GetInvalidFileNameChars().Contains(c) || "<>:\"/\\|?*".Contains(c) ? ' ' : c)
            .ToArray());
        name = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim('.', ' ');
        name = name.Length == 0 ? "Sample" : name.Length > 80 ? name[..80].Trim() : name;

        string body = text.Trim() + "\n";
        string path = Path.Combine(SampleFolder(language), name + ".md");
        for (int i = 2; File.Exists(path) && !LibraryContentIdentity.SameContent(File.ReadAllText(path), body); i++)
        {
            path = Path.Combine(SampleFolder(language), $"{name} {i}.md");
        }

        AtomicFile.WriteAllText(path, body);
        return new WritingSample(Path.GetFileName(path), Path.GetFileNameWithoutExtension(path), body.Length);
    }

    public void RemoveSample(string language, WritingSample sample) =>
        File.Delete(Path.Combine(SampleFolder(language), Path.GetFileName(sample.FileName)));

    /// <summary>The start of several texts, newest first, so one long text does not crowd out the others.</summary>
    public string ReadSample(string language, WritingSample sample) =>
        File.ReadAllText(Path.Combine(SampleFolder(language), sample.FileName));

    public string BuildSamplesPrompt(string language, int maxCharacters = SamplePromptBudget) =>
        string.Join("\n\n", LoadSamples(language, maxCharacters).Select(s => $"### {s.Title}\n\n{s.Text}"));

    /// <summary>The same parts as <see cref="BuildSamplesPrompt"/>, each with the title of its text.</summary>
    public IReadOnlyList<(string Title, string Text)> LoadSamples(string language, int maxCharacters = SamplePromptBudget)
    {
        var samples = new List<(string, string)>();
        int used = 0;
        foreach (WritingSample sample in ListSamples(language))
        {
            int room = Math.Min(CharactersPerSample, maxCharacters - used - sample.Title.Length - 10);
            if (room < 300)
            {
                break;
            }

            string text = File.ReadAllText(Path.Combine(SampleFolder(language), sample.FileName)).Trim();
            text = text.Length <= room ? text : CutAtParagraph(text, room);
            samples.Add((sample.Title, text));
            used += sample.Title.Length + text.Length + 8;
        }

        return samples;
    }

    private static string CutAtParagraph(string text, int room)
    {
        int cut = text.LastIndexOf("\n\n", room - 1, StringComparison.Ordinal);
        if (cut < room / 2)
        {
            cut = text.LastIndexOf('.', room - 1) + 1;
        }

        return text[..(cut < room / 2 ? room : cut)].TrimEnd();
    }
}
