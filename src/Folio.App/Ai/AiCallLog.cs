using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Folio.App.Ai;

/// <summary>
/// A local record of which service was asked what kind of question, and when. It never holds
/// the text, the answer or a key, so it can be kept and read without exposing a source.
/// </summary>
public static class AiCallLog
{
    private const long MaxBytes = 2_000_000;
    private static readonly object Gate = new();

    public static string FilePath => Path.Combine(AppSettings.SettingsDirectory, "ai-calls.jsonl");

    public static void Append(
        AiActivity activity,
        string connection,
        string host,
        bool local,
        string model,
        int charactersSent,
        int charactersReceived,
        TimeSpan duration,
        string outcome)
    {
        try
        {
            string line = JsonSerializer.Serialize(new
            {
                utc = DateTimeOffset.UtcNow,
                activity = activity.ToString(),
                connection,
                host,
                local,
                model,
                sent = charactersSent,
                received = charactersReceived,
                seconds = Math.Round(duration.TotalSeconds, 1),
                outcome,
            });
            lock (Gate)
            {
                Directory.CreateDirectory(AppSettings.SettingsDirectory);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxBytes)
                {
                    File.Move(FilePath, FilePath + ".old", overwrite: true);
                }

                File.AppendAllText(FilePath, line + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine("AI call log: " + ex.Message);
        }
    }
}
