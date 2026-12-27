using System.Windows.Controls;
using Folio.App.Ai;

namespace Folio.App;

internal sealed class SlotChoice
{
    public required ModelSlot Slot { get; init; }
    public required string Label { get; init; }

    public override string ToString() => Label;
}

internal static class ModelPairUi
{
    public static void FillPairCombos(
        ComboBox primaryCombo,
        ComboBox partnerCombo,
        AppSettings settings,
        ModelPair pair)
    {
        FillSlotCombo(primaryCombo, settings, pair.Primary);
        FillSlotCombo(partnerCombo, settings, pair.Partner);
    }

    public static void FillSlotCombo(ComboBox combo, AppSettings settings, ModelSlot selected)
    {
        combo.Items.Clear();
        foreach (ModelSlot slot in settings.ConfiguredSlots())
        {
            combo.Items.Add(new SlotChoice
            {
                Slot = slot,
                Label = settings.RoleDisplay(slot),
            });
        }

        ModelSlot want = settings.NormalizeSlot(selected);
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is SlotChoice choice && choice.Slot == want)
            {
                combo.SelectedIndex = i;
                return;
            }
        }

        if (combo.Items.Count > 0)
        {
            combo.SelectedIndex = 0;
        }
    }

    public static ModelSlot SelectedSlot(ComboBox combo, ModelSlot fallback = ModelSlot.A) =>
        combo.SelectedItem is SlotChoice choice ? choice.Slot : fallback;

    public static ModelPair SelectedPair(ComboBox primaryCombo, ComboBox partnerCombo, AppSettings settings) =>
        new(settings.NormalizeSlot(SelectedSlot(primaryCombo)), settings.NormalizeSlot(SelectedSlot(partnerCombo, ModelSlot.B)));

    public static string HeaderLine(AppSettings settings, ModelPair pair) =>
        $"Role A: {settings.RoleDisplay(pair.Primary)} · Role B: {settings.RoleDisplay(pair.Partner)} · Text goes to {settings.DescribeDestination(pair)}";

    public const string NoSecondModel = "None";

    /// <summary>One model for the work, and a second one that the person can leave out.</summary>
    public static void FillOptionalPairCombos(
        ComboBox primaryCombo, ComboBox secondCombo, AppSettings settings, ModelPair pair, bool useSecond)
    {
        FillSlotCombo(primaryCombo, settings, pair.Primary);
        FillSlotCombo(secondCombo, settings, pair.Partner);
        secondCombo.Items.Insert(0, NoSecondModel);
        if (!useSecond)
        {
            secondCombo.SelectedIndex = 0;
        }
    }

    /// <summary>The same slot twice means that there is no second model.</summary>
    public static ModelPair SelectedOptionalPair(ComboBox primaryCombo, ComboBox secondCombo, AppSettings settings)
    {
        ModelSlot primary = settings.NormalizeSlot(SelectedSlot(primaryCombo));
        return new ModelPair(primary, settings.NormalizeSlot(SelectedSlot(secondCombo, primary)));
    }

    /// <summary>Null when the chosen model or models can be used.</summary>
    public static string? OptionalPairProblem(AppSettings settings, ModelPair pair) =>
        !settings.CanUseSlot(pair.Primary) ? settings.DescribeSlotBlocker(pair.Primary)
        : !settings.CanUseSlot(pair.Partner) ? settings.DescribeSlotBlocker(pair.Partner) + " Or choose None as second model."
        : null;

    public static string OptionalHeaderLine(AppSettings settings, ModelPair pair) =>
        pair.IsDistinct
            ? $"Writer: {settings.RoleDisplay(pair.Primary)} · Second model: {settings.RoleDisplay(pair.Partner)} · Text goes to {settings.DescribeDestination(pair)}"
            : $"Model: {settings.RoleDisplay(pair.Primary)} · Text goes to {settings.DescribeDestination(pair)}";

    public static string DualModelNeedKeysMessage(string activity) =>
        $"{activity} needs API keys for two different model slots. Configure them under Edit → Settings…";

    public static string PairNeedKeysMessage(AppSettings settings, ModelPair pair)
    {
        if (!pair.IsDistinct)
        {
            return "Pick two different model slots for this round.";
        }

        if (!settings.CanUseSlot(pair.Primary))
        {
            return settings.DescribeSlotBlocker(pair.Primary);
        }

        if (!settings.CanUseSlot(pair.Partner))
        {
            return settings.DescribeSlotBlocker(pair.Partner);
        }

        return DualModelNeedKeysMessage("This round");
    }
}
