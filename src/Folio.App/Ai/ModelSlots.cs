namespace Folio.App;

/// <summary>Configured model slots in Settings. Dual-model rounds still use two roles.</summary>
public enum ModelSlot
{
    A,
    B,
    C,
}

/// <summary>
/// Which configured slots fill the dual-model roles for one session.
/// Primary is role A (investigate / write / summarize). Partner is role B (verify / critique).
/// </summary>
public readonly record struct ModelPair(ModelSlot Primary, ModelSlot Partner)
{
    public static ModelPair Default { get; } = new(ModelSlot.A, ModelSlot.B);

    public bool IsDistinct => Primary != Partner;
}

public static class ModelSlots
{
    public static string Letter(this ModelSlot slot) => slot.ToString();

    public static bool IsModelSpeaker(this Ai.RedTeamSpeaker speaker) =>
        speaker is Ai.RedTeamSpeaker.ModelA or Ai.RedTeamSpeaker.ModelB or Ai.RedTeamSpeaker.ModelC;

    public static ModelSlot SlotOf(this Ai.RedTeamSpeaker speaker) => speaker switch
    {
        Ai.RedTeamSpeaker.ModelB => ModelSlot.B,
        Ai.RedTeamSpeaker.ModelC => ModelSlot.C,
        _ => ModelSlot.A,
    };

    public static Ai.RedTeamSpeaker SpeakerOf(this ModelSlot slot) => slot switch
    {
        ModelSlot.B => Ai.RedTeamSpeaker.ModelB,
        ModelSlot.C => Ai.RedTeamSpeaker.ModelC,
        _ => Ai.RedTeamSpeaker.ModelA,
    };
}
