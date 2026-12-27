namespace Folio.App.Library;

/// <summary>
/// Labels text from a project with <see cref="ProjectSharing.LocalModelsOnly"/>. The label travels with
/// the text into every prompt, so one check at the client covers each window and every follow-up.
/// </summary>
public static class LocalOnlyText
{
    public const string Marker = "[folio:local-models-only]";

    public static string Label(string markdown) => Marker + "\n" + markdown;
}
