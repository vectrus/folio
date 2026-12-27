using System.Windows;
using System.Windows.Threading;
using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.App.Search;

namespace Folio.Tests.Ui;

/// <summary>From research notes in a tab to an edited, checked, and saved article. Every model is a fake.</summary>
public sealed class BlogArticleFlowTests : IDisposable
{
    private readonly string _root = WpfTestHost.TempFolder("Folio-blogflow-");
    private readonly Queue<string> _answers = new();
    private readonly List<string> _prompts = [];

    public BlogArticleFlowTests()
    {
        SettingsIsolation.ResetFolder();
        var settings = AppSettings.Load();
        settings.LibraryRootPath = _root;
        settings.Save();
        BlogWindow.ClientFactoryForTests = (_, _) => new Fake(this);
    }

    public void Dispose()
    {
        BlogWindow.ClientFactoryForTests = null;
        BlogWindow.CloseAnswerForTests = null;
        BlogWindow.ConfirmAnswerForTests = null;
        SettingsIsolation.ResetFolder();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void ResearchNotes_OpenBlogPost_WithTheirSources_WhichCanBeRemoved()
    {
        WpfTestHost.RunSta(() =>
        {
            var store = LibraryStore.FromSettings();
            var project = store.CreateProject("Plan");
            LibraryItem original = store.AddMarkdownItem(project.Id, "Plan", "My plan.", LibraryItemKind.Source);
            string? notes = null;
            OpenedNotes? opened = null;
            var research = new ResearchWindow("Other", "Other text.", _ => { })
            {
                OpenNotesTab = (markdown, origin) => (notes, opened) = (markdown, origin),
            };
            research.PrefillContinue(new ResearchDossierLoad
            {
                Dossier = new ResearchDossier { ProjectId = project.Id, OriginalItemId = original.Id },
                ProjectName = "Plan",
                DocumentTitle = "Plan",
                DocumentMarkdown = "My plan.",
                PriorNotes = string.Empty,
                Sources = [new SessionSource("Letter 18", SessionSourceKind.Text, "Set aside some days.")],
                FurtherReading = [new WebSearchHit("Study", "https://example.com/study", "", "web")],
            });
            research.KeepOrigin();
            string id = Path.GetFileNameWithoutExtension(Assert.Single(Directory.GetFiles(Path.Combine(_root, ResearchOriginStore.FolderName))));
            notes = "# Research notes: Plan\n\n" + ResearchOriginStore.FormatLine(id) + "\n\n## A\n\nFound things.\n";
            research.Close();

            var blog = new BlogWindow("Een dagje geen AI research", notes, _ => { });
            blog.Prefill(ArticleInput.FromDocument("Een dagje geen AI research", notes));
            Assert.Equal(["Plan (library)", "Letter 18 (text)"], blog.SourceList.Items.Cast<SessionSource>().Select(s => s.DisplayLabel));
            Assert.Single(blog.FurtherReadingList.Items);
            Assert.True(blog.FurtherReadingExpander.IsExpanded);
            Assert.Equal(Visibility.Visible, blog.SourcesNote.Visibility);

            blog.SourceList.SelectedIndex = 0;
            blog.RemoveSourceButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.Single(blog.SourceList.Items);

            // Another document takes its own sources along, and leaves those of the first one behind.
            blog.Prefill(ArticleInput.FromDocument("Else", "# Else"));
            Assert.Empty(blog.SourceList.Items);
            blog.Close();
        });
    }

    [Fact]
    public void DiscardedNotes_LeaveNoRecord_SavedNotesKeepIt()
    {
        WpfTestHost.RunSta(() =>
        {
            var origins = new ResearchOriginStore(LibraryStore.FromSettings());
            foreach (bool saved in new[] { false, true })
            {
                string id = ResearchOriginStore.NewId();
                origins.Keep(id, new SessionSource("Doc", SessionSourceKind.Text, "Text."), [], []);
                var tab = new MarkdownTabView();
                tab.LoadText("# Research notes: Doc");
                tab.SetResearchOrigin(new OpenedNotes(id, SavedInLibrary: false));
                if (saved)
                {
                    tab.BindSavedPath(Path.Combine(_root, "notes.md"));
                }

                tab.Cleanup();
                Assert.Equal(saved, origins.TryLoad(id) is not null);
            }
        });
    }

    [Fact]
    public void OwnText_IsEditedCheckedAndSaved_AndChangesOnlyAfterAccept()
    {
        RunWithDispatcher(async () =>
        {
            const string text = "# Lamp\n\nThe lamp uses 5 watts. I like it.";
            LibraryItemRef? saved = null;
            var window = new BlogWindow("Lamp", text, _ => { }) { OpenLibraryItem = (_, _, item) => saved = item };
            window.Prefill(ArticleInput.FromDocument("Lamp", text) with
            {
                Sources = [new SessionSource("Lamp data", SessionSourceKind.Text, "This lamp uses 7 watts.")],
            });
            window.Show();
            await window.EditDocumentAsync();
            Assert.Empty(_prompts);
            Assert.Equal(text, window.DraftBox.Text);

            _answers.Enqueue("<finding><passage>The lamp uses 5 watts.</passage><problem>It is 7.</problem><basis>S1</basis>" +
                             "<basis_quote>uses 7 watts</basis_quote><suggestion>The lamp uses 7 watts.</suggestion></finding>");
            _answers.Enqueue("<no_findings/>");
            _answers.Enqueue("<no_findings/>");
            await window.RunChecksAsync(Enum.GetValues<BlogCheckKind>());

            var reports = window.SessionForTests!.Reports;
            Assert.Equal(BlogCheckStatus.Findings, reports[BlogCheckKind.Facts].Status);
            Assert.Equal(["Lamp data"], reports[BlogCheckKind.Facts].ComparedWith);
            Assert.Equal(["MORAL.md"], reports[BlogCheckKind.Moral].ComparedWith);
            Assert.Equal(BlogCheckStatus.NothingToCompare, reports[BlogCheckKind.Thinking].Status);
            Assert.Equal(3, _prompts.Count);
            Assert.Equal(text, window.DraftBox.Text);

            BlogChange change = Assert.Single(window.SessionForTests.Changes);
            Assert.Null(window.Accept(change));
            Assert.Contains("uses 7 watts. I like it.", window.DraftBox.Text);
            Assert.Equal(Visibility.Collapsed, window.AskBButton.Visibility);
            Assert.NotNull(window.Accept(change));
            Assert.True(window.DraftBox.Undo());
            Assert.Equal(text, window.DraftBox.Text);
            Assert.True(window.DraftBox.Redo());

            _answers.Enqueue("I would cut it.\n<change><why>short</why><old>I like it.</old><new></new></change>");
            window.UserInput.Text = "Shorter?";
            await window.AskAsync(askA: true, askB: false);
            Assert.Contains("I like it.", window.DraftBox.Text);

            BlogWindow.CloseAnswerForTests = MessageBoxResult.Yes;
            window.Close();
            Assert.NotNull(saved);
            var store = LibraryStore.FromSettings();
            string stored = store.ReadItemMarkdown(saved.ProjectId, saved.ItemId);
            Assert.Contains("uses 7 watts. I like it.", stored);
            Assert.Null(store.GetProject(saved.ProjectId)!.Items[0].Publication);

            // Opened again later, the article still knows its sources.
            Assert.Equal("Lamp data", Assert.Single(ResearchSourceFinder.Find(store, stored, saved).Sources).Title);
        });
    }

    [Fact]
    public void Close_WithUnsavedEdits_AsksFirst()
    {
        RunWithDispatcher(async () =>
        {
            var window = new BlogWindow("Lamp", "# Lamp", _ => { });
            await window.EditDocumentAsync();
            window.Show();
            window.DraftBox.Text += " more";
            BlogWindow.CloseAnswerForTests = MessageBoxResult.Cancel;
            window.Close();
            Assert.True(window.IsVisible);
            BlogWindow.CloseAnswerForTests = MessageBoxResult.No;
            window.Close();
            Assert.False(window.IsVisible);
            Assert.DoesNotContain(LibraryStore.FromSettings().ListProjects(), p => p.Role == ArticleStore.DraftRole);
        });
    }

    [Fact]
    public void SecondModel_IsNoneByDefault_AndOneUsableModelIsEnough()
    {
        var settings = AppSettings.Load();
        settings.SetApiKey(AiProvider.Anthropic, "test-key");
        settings.Save();
        WpfTestHost.RunSta(() =>
        {
            var window = new BlogWindow("Lamp", "# Lamp", _ => { });
            Assert.Equal(ModelPairUi.NoSecondModel, window.PartnerModelCombo.SelectedItem);
            Assert.True(window.StartButton.IsEnabled, window.StatusText.Text);
            window.PartnerModelCombo.SelectedIndex = 2;
            Assert.False(window.StartButton.IsEnabled);
            Assert.Contains("None", window.StatusText.Text);
            window.Close();
        });
    }

    internal static void RunWithDispatcher(Func<Task> test) => WpfTestHost.RunSta(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var frame = new DispatcherFrame();
        Task task = test();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
        if (!task.IsCompleted)
        {
            Dispatcher.PushFrame(frame);
        }

        task.GetAwaiter().GetResult();
    });

    private sealed class Fake(BlogArticleFlowTests owner) : IAiClient
    {
        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
        {
            owner._prompts.Add(userPrompt);
            return Task.FromResult(owner._answers.Dequeue());
        }

        public Task TestConnectionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
    }
}
