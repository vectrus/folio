namespace Folio.App.Ai;

public interface IAiClient
{
    Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default);

    /// <summary>Lightweight connectivity check; throws on failure.</summary>
    Task TestConnectionAsync(CancellationToken cancellationToken = default);

    /// <summary>Returns currently available model ids from the provider API.</summary>
    Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default);
}
