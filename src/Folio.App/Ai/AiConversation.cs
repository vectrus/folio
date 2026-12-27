using System.Net.Http;

namespace Folio.App.Ai;

/// <summary>
/// Shared request pieces for the AI clients. A continuation sends the original question and the
/// partial answer again, so the source text and MORAL.md stay in view until the document is finished.
/// </summary>
internal static class AiConversation
{
    /// <summary>The longest time Folio waits because a server asks it to.</summary>
    public static readonly TimeSpan MaxRetryWait = TimeSpan.FromSeconds(60);

    public const string ContinueInstruction =
        "Continue the Markdown document exactly from where you stopped. " +
        "Do not repeat earlier content. Output only the continuation. " +
        "Use only the material above; the same instructions and limits still apply.";

    public static object[] Messages(string? systemPrompt, string userPrompt, string partialAnswer)
    {
        var messages = new List<object>();
        if (systemPrompt is not null)
        {
            messages.Add(new { role = "system", content = systemPrompt });
        }

        messages.Add(new { role = "user", content = userPrompt });
        if (partialAnswer.Length > 0)
        {
            messages.Add(new { role = "assistant", content = partialAnswer });
            messages.Add(new { role = "user", content = ContinueInstruction });
        }

        return messages.ToArray();
    }

    public static TimeSpan RetryDelay(HttpResponseMessage response, int attempt)
    {
        TimeSpan delay = TimeSpan.FromSeconds(Math.Pow(2, attempt - 1));
        if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests &&
            response.Headers.RetryAfter is { } retryAfter)
        {
            if (retryAfter.Delta is { } delta)
            {
                delay = delta;
            }
            else if (retryAfter.Date is { } date && date > DateTimeOffset.UtcNow)
            {
                delay = date - DateTimeOffset.UtcNow;
            }
        }

        return delay > MaxRetryWait ? MaxRetryWait : delay;
    }
}
