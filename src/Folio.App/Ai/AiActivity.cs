namespace Folio.App.Ai;

/// <summary>What a model call is for. Temperature is chosen per activity in a later milestone.</summary>
public enum AiActivity
{
    CheckAndCritique,
    SummarizeAndCombine,
    Research,
    Ideas,
    Write,
    Discuss,
}
