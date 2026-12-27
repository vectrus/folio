using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.App.Voice;

/// <summary>
/// Describes a writing style from the person's own texts. It only proposes; the person edits and saves.
/// </summary>
public static class VoiceProfileService
{
    public static async Task<string> ProposeAsync(
        AppSettings settings,
        ModelSlot slot,
        string language,
        string currentProfile,
        string samples,
        CancellationToken cancellationToken = default,
        Func<ModelSlot, IAiClient>? factory = null)
    {
        if (string.IsNullOrWhiteSpace(samples))
        {
            throw new InvalidOperationException("Add one or more of your own texts first.");
        }

        IAiClient client = factory?.Invoke(slot) ?? AiClients.Create(settings, slot, AiActivity.SummarizeAndCombine);
        string languageName = BlogVoice.IsDutch(language) ? "Dutch" : "English";
        string answer = await client.CompleteAsync(
            "You describe how one author writes, so that a later draft can sound like him. " +
            "Describe only what the texts show. Do not judge his character, health, beliefs, or background, " +
            "and do not copy facts or anecdotes from the texts into the profile. " +
            PromptContextPacker.SourceNotice + "\n\n" + FolioSkillService.LoadMoralPrompt(settings),
            $"Write an improved voice profile in {languageName}. Keep the parts of the current profile that the texts " +
            "support or do not touch, above all the rules about sources and invention. Change or add what the texts show " +
            "differently: sentence length and rhythm, openings and endings, word choice, humour, how he addresses the " +
            "reader, how he explains hard ideas, how he shows doubt, and what he avoids. Give short examples of phrasing " +
            "where they help. Return only the profile, in the same plain form as the current one, at most 500 words.\n\n" +
            "## Current profile\n\n" + currentProfile.Trim() + "\n\n" +
            "## The author's own texts\n\n" + samples.Trim(),
            cancellationToken);
        return answer.Trim();
    }
}
