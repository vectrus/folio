namespace Folio.App.Ai;

internal static class SlotClient
{
    public static IAiClient Create(
        AppSettings settings,
        ModelSlot slot,
        AiActivity activity,
        Func<AiProvider, string, IAiClient>? legacyFactory)
    {
        if (legacyFactory is not null)
        {
            return legacyFactory(settings.ProviderOf(slot), settings.ModelIdOf(slot));
        }

        return AiClients.Create(settings, slot, activity);
    }

    public static IAiClient Create<TFactory>(
        AppSettings settings,
        ModelSlot slot,
        AiActivity activity,
        TFactory? legacyFactory)
        where TFactory : class
    {
        if (legacyFactory is Delegate del)
        {
            return (IAiClient)del.DynamicInvoke(settings.ProviderOf(slot), settings.ModelIdOf(slot))!;
        }

        return AiClients.Create(settings, slot, activity);
    }
}
