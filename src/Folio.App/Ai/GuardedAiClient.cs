using System.Diagnostics;
using Folio.App.Library;

namespace Folio.App.Ai;

/// <summary>
/// Adds a line to <see cref="AiCallLog"/> for every question, also when it fails, and refuses to send
/// local-only library text to a model on the internet.
/// </summary>
internal sealed class GuardedAiClient(
    IAiClient inner,
    AiActivity activity,
    string connection,
    string host,
    bool local,
    string model) : IAiClient
{
    internal IAiClient Inner => inner;

    public async Task<string> CompleteAsync(
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken = default)
    {
        if (!local && (systemPrompt + userPrompt).Contains(LocalOnlyText.Marker, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"This session holds text from a library project that only local models may read, and {connection} is on the " +
                "internet. Nothing was sent. Choose a local model, detach the project, or change its sharing in the Library.");
        }

        var clock = Stopwatch.StartNew();
        int received = 0;
        string outcome = "failed";
        try
        {
            string answer = await inner.CompleteAsync(systemPrompt, userPrompt, cancellationToken);
            received = answer.Length;
            outcome = "ok";
            return answer;
        }
        catch (OperationCanceledException)
        {
            outcome = "cancelled";
            throw;
        }
        finally
        {
            AiCallLog.Append(
                activity,
                connection,
                host,
                local,
                model,
                (systemPrompt?.Length ?? 0) + (userPrompt?.Length ?? 0),
                received,
                clock.Elapsed,
                outcome);
        }
    }

    public Task TestConnectionAsync(CancellationToken cancellationToken = default) =>
        inner.TestConnectionAsync(cancellationToken);

    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
        inner.ListModelsAsync(cancellationToken);
}
