using System.IO;
using System.Runtime.InteropServices;

namespace Folio.App.Voice;

/// <summary>A voice that is installed in Windows. Not a copy of anyone; works without a speech server.</summary>
public sealed record WindowsVoice(string Id, string Name)
{
    public override string ToString() => Name;
}

public static class WindowsVoices
{
    private static readonly string[] Categories =
    [
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech_OneCore\Voices",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech\Voices",
    ];

    public static IReadOnlyList<WindowsVoice> List()
    {
        var voices = new List<WindowsVoice>();
        foreach (string category in Categories)
        {
            try
            {
                foreach (dynamic token in Tokens(category))
                {
                    var voice = new WindowsVoice((string)token.Id, (string)token.GetDescription(0));
                    if (voices.All(v => v.Name != voice.Name))
                    {
                        voices.Add(voice);
                    }
                }
            }
            catch (Exception ex) when (ex is COMException or PlatformNotSupportedException or InvalidOperationException)
            {
                // This category does not exist on every Windows version.
            }
        }

        return voices;
    }

    /// <summary>Speaks one part into WAV data. Blocks, so call it from a worker thread.</summary>
    public static byte[] Speak(WindowsVoice voice, string text)
    {
        string path = Path.Combine(Path.GetTempPath(), $"folio-{Guid.NewGuid():N}.wav");
        try
        {
            dynamic speaker = Create("SAPI.SpVoice");
            dynamic stream = Create("SAPI.SpFileStream");
            speaker.Voice = Categories.SelectMany(TokensOrNone).First(t => (string)t.Id == voice.Id);
            stream.Format.Type = 22; // 22 kHz, 16 bit, mono
            stream.Open(path, 3, false); // 3 = create for writing
            try
            {
                speaker.AudioOutputStream = stream;
                speaker.Speak(text, 16); // 16 = plain text, so markup in a document is not obeyed
            }
            finally
            {
                stream.Close();
            }

            return File.ReadAllBytes(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static List<dynamic> TokensOrNone(string category)
    {
        try
        {
            return Tokens(category);
        }
        catch (COMException)
        {
            return [];
        }
    }

    private static List<dynamic> Tokens(string category)
    {
        dynamic source = Create("SAPI.SpObjectTokenCategory");
        source.SetId(category, false);
        dynamic found = source.EnumerateTokens();
        var tokens = new List<dynamic>();
        for (int i = 0; i < (int)found.Count; i++)
        {
            tokens.Add(found.Item(i));
        }

        return tokens;
    }

    private static dynamic Create(string programId)
    {
        Type type = Type.GetTypeFromProgID(programId)
                    ?? throw new InvalidOperationException("Speech is not available in this Windows installation.");
        return Activator.CreateInstance(type)!;
    }
}
