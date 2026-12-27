using System.Windows;
using System.Windows.Input;
using Folio.App.Library;

namespace Folio.App;

public partial class ContinueResearchDialog : Window
{
    private readonly string? _currentDocumentTitle;

    public ContinueResearchDialog(string? currentDocumentTitle = null)
    {
        InitializeComponent();
        Folio.App.Theme.FolioDialogTheme.Apply(this);
        _currentDocumentTitle = currentDocumentTitle;
        Reload();
    }

    public ResearchDossierLoad? SelectedLoad { get; private set; }

    private void Reload()
    {
        try
        {
            var store = LibraryStore.FromSettings();
            var sessions = ResearchDossierStore.ListRecent(store)
                .Select(d => new SessionChoice(d, store.GetProject(d.ProjectId)?.Name ?? d.Title))
                .ToList();
            SessionList.ItemsSource = sessions;
            if (!string.IsNullOrWhiteSpace(_currentDocumentTitle))
            {
                var current = sessions.FirstOrDefault(s =>
                    s.DisplayLabel.Contains(_currentDocumentTitle, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(s.Dossier.Title, _currentDocumentTitle, StringComparison.OrdinalIgnoreCase));
                if (current is not null)
                {
                    SessionList.SelectedItem = current;
                }
            }

            StatusText.Text = sessions.Count == 0
                ? "No saved research yet. Library projects with research notes or source files appear here."
                : $"{sessions.Count} saved research session(s). The opened document, its source files, mentioned books, and links stay together.";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void Continue_Click(object sender, RoutedEventArgs e) => Accept();

    private void SessionList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Accept();

    private void Accept()
    {
        if (SessionList.SelectedItem is not SessionChoice choice)
        {
            StatusText.Text = "Select a saved research session first.";
            return;
        }

        try
        {
            SelectedLoad = ResearchDossierStore.LoadForContinue(LibraryStore.FromSettings(), choice.Dossier.ProjectId);
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private sealed class SessionChoice
    {
        public SessionChoice(ResearchDossier dossier, string projectName)
        {
            Dossier = dossier;
            DisplayLabel = $"{dossier.UpdatedUtc.ToLocalTime():yyyy-MM-dd HH:mm}  {projectName}  ·  {dossier.Title}";
        }

        public ResearchDossier Dossier { get; }
        public string DisplayLabel { get; }
    }
}
