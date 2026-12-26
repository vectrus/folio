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
        $"Role A: {settings.RoleDisplay(pair.Primary)} · Role B: {settings.RoleDisplay(pair.Partner)}";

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
            return $"Configure an API key for Model {pair.Primary.Letter()} under Edit → Settings…";
        }

        if (!settings.CanUseSlot(pair.Partner))
        {
            return $"Configure an API key for Model {pair.Partner.Letter()} under Edit → Settings…";
        }

        return DualModelNeedKeysMessage("This round");
    }
}
