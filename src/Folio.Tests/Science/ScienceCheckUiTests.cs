using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Folio.App;
using Folio.App.Ai;
using Folio.App.Science;
using Folio.Tests.Ui;

namespace Folio.Tests.Science;

public class ScienceCheckUiTests
{
    private const string FalseClaim = "The box needs 3 kg * 4 m/s^2 = 15 N of force.";
    private const string OpenClaim = "Newton was born in 1643.";

    private static ScienceCheckWindow Checked(ScienceCheckRequest request)
    {
        var window = new ScienceCheckWindow(request);
        window.CheckNow();
        return window;
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static MarkdownTabView CurrentView(MainWindow window) =>
        (MarkdownTabView)((TabItem)window.Tabs.SelectedItem).Content;

    private static void Select(MarkdownTabView view, string text) =>
        view.Editor.Select(view.Editor.Text.IndexOf(text, StringComparison.Ordinal), text.Length);

    // ---- S4: the window ----

    [Fact]
    public void FalseCalculation_ShowsDisagrees_AndOffersOnlyWhatTheHostAllows()
    {
        WpfTestHost.RunSta(() =>
        {
            var window = Checked(new ScienceCheckRequest("Notes", "Selection", FalseClaim));
            var line = Assert.IsType<ScienceResultLine>(Assert.Single(window.ResultList.Items));
            Assert.Equal("disagrees", line.Status);
            Assert.Contains("12", line.LocalResult);
            Assert.Contains("disagrees", window.SummaryText.Text);
            Assert.Contains("Model tokens: 0", window.ReportBox.Text);
            Assert.True(window.CopyButton.IsEnabled);
            foreach (var hidden in new[] { window.NotesTabButton, window.InsertButton, window.AddSourceButton, window.ResearchUncheckedButton })
            {
                Assert.Equal(Visibility.Collapsed, hidden.Visibility);
            }

            window.Close();
        });
    }

    [Fact]
    public void ShownWindow_ChecksByItself()
    {
        WpfTestHost.RunSta(() =>
        {
            var window = new ScienceCheckWindow(new ScienceCheckRequest("Notes", "Selection", FalseClaim));
            var frame = new System.Windows.Threading.DispatcherFrame();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
            int ticks = 0;
            timer.Tick += (_, _) =>
            {
                if (window.Report is not null || ++ticks > 500)
                {
                    timer.Stop();
                    frame.Continue = false;
                }
            };
            SynchronizationContext.SetSynchronizationContext(
                new System.Windows.Threading.DispatcherSynchronizationContext(window.Dispatcher));
            window.Show();
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            Assert.NotNull(window.Report);
            Assert.Single(window.ResultList.Items);
            window.Close();
        });
    }

    [Fact]
    public void MissingPack_ShowsTheReason_AndOnlyClose()
    {
        string empty = WpfTestHost.TempFolder("Folio-no-pack-");
        try
        {
            ScienceCatalog.UseDirectoryForTests(empty);
            WpfTestHost.RunSta(() =>
            {
                var window = Checked(new ScienceCheckRequest("Notes", "Selection", FalseClaim) { OpenNotes = _ => { } });
                Assert.Null(window.Report);
                Assert.False(string.IsNullOrWhiteSpace(window.StatusText.Text));
                Assert.Equal(Visibility.Collapsed, window.ActionPanel.Visibility);
                Assert.Equal(Visibility.Visible, window.CloseButton.Visibility);
                window.Close();
            });
        }
        finally
        {
            ScienceCatalog.UseDirectoryForTests(null);
            Directory.Delete(empty, recursive: true);
        }
    }

    [Fact]
    public void CheckWindow_HasNoModelOrNetworkCode()
    {
        string app = UiInventory.FindAppDirectory();
        string code = File.ReadAllText(Path.Combine(app, "ScienceCheckWindow.xaml.cs")) +
                      File.ReadAllText(Path.Combine(app, "ScienceCheckWindow.xaml"));
        foreach (string banned in new[] { "IAiClient", "SlotClient", "Folio.App.Ai", "Ai.", "HttpClient", "System.Net", "WebSearch", "AppSettings" })
        {
            Assert.DoesNotMatch(new Regex(@"(?<![\w])" + Regex.Escape(banned)), code);
        }
    }

    // ---- S4: the editor ----

    [Fact]
    public void EditorCheck_LeavesTheDocumentAlone_AndNotesGoToANewTab()
    {
        WpfTestHost.RunSta(() =>
        {
            var main = new MainWindow();
            string text = "Intro.\n\n" + FalseClaim + "\n\nOutro.";
            main.OpenUntitledWithText(text, "Source");
            var view = CurrentView(main);
            string before = view.MarkdownText;
            Select(view, FalseClaim);

            var window = Checked(main.BuildScienceCheckRequest(view));
            Assert.Contains("disagrees", window.SummaryText.Text);
            Assert.Equal(before, view.MarkdownText);

            int tabs = main.Tabs.Items.Count;
            Click(window.NotesTabButton);
            Assert.Equal(tabs + 1, main.Tabs.Items.Count);
            Assert.StartsWith("# Local science check", CurrentView(main).MarkdownText);
            Assert.Equal(before, view.MarkdownText);
            window.Close();
        });
    }

    [Fact]
    public void Insert_AsksFirst_GoesBelowTheParagraph_AndCanBeUndone()
    {
        WpfTestHost.RunSta(() =>
        {
            var main = new MainWindow();
            main.OpenUntitledWithText("Intro.\n\n" + FalseClaim + "\nSecond line of the paragraph.\n\nOutro.", "Source");
            var view = CurrentView(main);
            view.Editor.Measure(new Size(600, 400)); // the undo history needs the applied template
            view.Editor.IsUndoEnabled = false;
            view.Editor.IsUndoEnabled = true;
            string before = view.MarkdownText;
            Select(view, "3 kg * 4 m/s^2 = 15 N");
            var window = Checked(main.BuildScienceCheckRequest(view));

            window.ConfirmInsert = () => false;
            Click(window.InsertButton);
            Assert.Equal(before, view.MarkdownText);
            Assert.True(window.InsertButton.IsEnabled);

            window.ConfirmInsert = () => true;
            Click(window.InsertButton);
            string after = view.MarkdownText;
            Assert.False(window.InsertButton.IsEnabled);
            Assert.True(after.IndexOf("Second line", StringComparison.Ordinal) < after.IndexOf("# Local science check", StringComparison.Ordinal));
            Assert.True(after.IndexOf("# Local science check", StringComparison.Ordinal) < after.IndexOf("Outro.", StringComparison.Ordinal));
            Assert.Contains(FalseClaim, after);
            Assert.Matches(@"\r?\n\r?\nOutro\.$", after);

            Assert.True(view.Editor.Undo());
            Assert.Equal(before, view.MarkdownText);
            window.Close();
        });
    }

    [Fact]
    public void Insert_IsRefused_WhenTheDocumentChanged()
    {
        WpfTestHost.RunSta(() =>
        {
            var main = new MainWindow();
            main.OpenUntitledWithText(FalseClaim, "Source");
            var view = CurrentView(main);
            Select(view, FalseClaim);
            var window = Checked(main.BuildScienceCheckRequest(view));
            window.ConfirmInsert = () => true;
            view.Editor.Text = "Something else entirely, and longer than the claim that was checked before.";
            string changed = view.MarkdownText;

            Click(window.InsertButton);
            Assert.Equal(changed, view.MarkdownText);
            Assert.Contains("nothing was inserted", window.StatusText.Text);
            window.Close();
        });
    }

    [Fact]
    public void EditorMenu_KeepsTheAiActions_AndAddsTheCheck()
    {
        WpfTestHost.RunSta(() =>
        {
            var view = new MarkdownTabView();
            var headers = view.Editor.ContextMenu!.Items.OfType<MenuItem>()
                .Where(i => i.Command is null).Select(i => (string)i.Header).ToList();
            Assert.Equal(["Edit selection with AI…", "Research selection…", "Red-team selection…", "Check science…"], headers);

            var actions = new List<string>();
            view.SelectionAssistRequested += (_, a) => actions.Add(a.ToString());
            view.ScienceCheckRequested += (_, _) => actions.Add("Check");
            foreach (var item in new[] { view.AiEditMenuItem, view.AiResearchMenuItem, view.AiRedTeamMenuItem, view.ScienceCheckMenuItem })
            {
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }

            Assert.Equal(["Edit", "Research", "RedTeam", "Check"], actions);
        });
    }

    // ---- S5 ----

    [Fact]
    public void ResearchResult_IsCheckedLocally_AndAddToChatStaysAsItWas()
    {
        WpfTestHost.RunSta(() =>
        {
            var window = new ResearchWindow("Notes", "# Notes", _ => { });
            Assert.False(window.CheckModelASelectionButton.IsEnabled);
            Assert.False(window.AddModelASelectionButton.IsEnabled);

            window.ModelAResultBox.Text = "Result. " + FalseClaim;
            Assert.Null(window.ResultScienceRequest(window.ModelAResultBox, "Model A"));
            Assert.Equal("Select part of the Model A result first.", window.StatusTextForTests);

            window.ModelAResultBox.Select(8, FalseClaim.Length);
            var request = window.ResultScienceRequest(window.ModelAResultBox, "Model A")!;
            Assert.Equal(FalseClaim, request.Text);
            var check = Checked(request);
            Assert.Contains("disagrees", check.SummaryText.Text);
            Assert.Equal(string.Empty, window.UserInput.Text);
            Assert.False(window.IsBusyForTests);
            check.Close();
            window.Close();
        });
    }

    [Fact]
    public void Discuss_ChecksTheQuoteFirst_ThenTheSelection_AndSendsNothing()
    {
        WpfTestHost.RunSta(() =>
        {
            var tab = new DiscussTabSnapshot("tab1", "Notes", "# Notes\n\n" + OpenClaim, OpenClaim);
            var window = new DiscussWindow(() => new DiscussHostState(tab, [tab]), _ => { }, (_, _) => { }, _ => { });
            bool sendBefore = window.SendButton.IsEnabled;
            Assert.Equal(OpenClaim, window.BuildScienceRequest()!.Text);

            window.QuoteBox.Text = FalseClaim;
            var request = window.BuildScienceRequest()!;
            Assert.Equal(FalseClaim, request.Text);
            Assert.Equal("Quoted passage", request.Scope);
            var check = Checked(request);
            Assert.Contains("disagrees", check.SummaryText.Text);
            Assert.Equal(sendBefore, window.SendButton.IsEnabled);
            Assert.Equal(string.Empty, window.UserInput.Text);
            check.Close();
            window.Close();
        });
    }

    [Fact]
    public void BlogDraft_SelectionIsCheckedLocally()
    {
        WpfTestHost.RunSta(() =>
        {
            var window = new BlogWindow("Notes", "# Notes", _ => { });
            var draft = new TextBox { Text = "Draft. " + FalseClaim };
            Assert.Null(window.DraftScienceRequest(draft, "Model A"));
            draft.Select(7, FalseClaim.Length);
            var check = Checked(window.DraftScienceRequest(draft, "Model A")!);
            Assert.Contains("disagrees", check.SummaryText.Text);
            check.Close();
            window.Close();
        });
    }

    // ---- S6 ----

    [Fact]
    public void ResearchAndBlog_AttachOnlyAfterTheClick_AndStartNothing()
    {
        WpfTestHost.RunSta(() =>
        {
            var research = new ResearchWindow("Notes", FalseClaim, _ => { }) { EditorSelection = FalseClaim };
            Assert.True(research.CheckEditorSelectionMenuItem.IsEnabled);
            AttachStaysManual(research.ScienceRequest(FalseClaim, "Selection", "")!, research.SourceList, research.PreferLocalCheck);
            Assert.False(research.IsBusyForTests);
            Assert.Empty(research.TranscriptPanel.Children);
            research.Close();

            var blog = new BlogWindow("Notes", FalseClaim, _ => { }) { EditorSelection = "" };
            Assert.False(blog.CheckEditorSelectionMenuItem.IsEnabled);
            AttachStaysManual(blog.ScienceRequest(FalseClaim, "Current document", "")!, blog.SourceList, blog.PreferLocalCheck);
            Assert.Empty(blog.TranscriptPanel.Children);
            blog.Close();
        });
    }

    private static void AttachStaysManual(ScienceCheckRequest request, ListBox sources, CheckBox prefer)
    {
        var check = Checked(request);
        Assert.Empty(sources.Items);
        Assert.Equal(Visibility.Collapsed, prefer.Visibility);

        Click(check.AddSourceButton);
        Assert.Single(sources.Items);
        Assert.False(check.AddSourceButton.IsEnabled);
        Assert.Equal(Visibility.Visible, prefer.Visibility);
        Assert.True(prefer.IsChecked);
        check.Close();
    }

    // ---- S7 ----

    [Fact]
    public void ResearchUnchecked_IsOffWhenAllIsChecked_AndOnlyAsksTheCaller()
    {
        WpfTestHost.RunSta(() =>
        {
            var numeric = Checked(new ScienceCheckRequest("Notes", "Selection", "2 + 2 = 4") { CanResearchUnchecked = true });
            Assert.False(numeric.ResearchUncheckedButton.IsEnabled);
            numeric.Close();
            Assert.False(numeric.ResearchRequested);

            var open = Checked(new ScienceCheckRequest("Notes", "Selection", OpenClaim) { CanResearchUnchecked = true });
            Assert.True(open.ResearchUncheckedButton.IsEnabled);
            Assert.False(open.ResearchRequested);
            Click(open.ResearchUncheckedButton);
            Assert.True(open.ResearchRequested);

            var assist = new SelectionAssistWindow("Notes", OpenClaim, 0, OpenClaim.Length, SelectionAssistAction.Research, open.Report);
            Assert.Contains("Newton was born in 1643", assist.InstructionBox.Text);
            Assert.Contains("Newton was born in 1643", assist.SearchQueriesBox.Text);
            Assert.Equal(string.Empty, assist.ResearchBox.Text);
            Assert.False(assist.StopButton.IsEnabled);
            assist.Close();
        });
    }
}
