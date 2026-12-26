using System.Windows;
using Folio.App;
using Folio.App.Ai;

namespace Folio.Tests;

public class ResearchWindowLoadTests
{
    [Fact]
    public void ResearchWindow_OpensWithoutNullReference_OnDefaultCheckedBoxes()
    {
        RunSta(() =>
        {
            var window = new ResearchWindow(
                "PLAN-sources-and-learning.md",
                "# Plan\n\nA short markdown document for window load.",
                _ => { },
                ResearchMode.Research);
            window.Close();
        });
    }

    [Fact]
    public void GapMapWindow_OpensWithoutNullReference()
    {
        RunSta(() =>
        {
            var window = new ResearchWindow(
                "PLAN-sources-and-learning.md",
                "# Plan\n\nA short markdown document for window load.",
                _ => { },
                ResearchMode.GapMap);
            window.Close();
        });
    }

    [Fact]
    public void DiscussWindow_OpensWithoutCallingAModel()
    {
        RunSta(() =>
        {
            var window = new DiscussWindow(
                () => new DiscussHostState(
                    new DiscussTabSnapshot("tab1", "Research notes", "# Notes\n\nTyped edges.", "Typed edges."),
                    [new DiscussTabSnapshot("tab1", "Research notes", "# Notes\n\nTyped edges.", "Typed edges.")]),
                _ => { },
                (_, _) => { },
                _ => { });
            window.Close();
        });
    }

    [Fact]
    public void ContinueResearchDialog_OpensWithoutNullReference()
    {
        RunSta(() =>
        {
            var window = new ContinueResearchDialog();
            window.Close();
        });
    }

    [Fact]
    public void BlogWindow_OpensWithoutCallingAModel()
    {
        RunSta(() =>
        {
            var window = new BlogWindow(
                "Workbench notes",
                "# Notes\n\nThe lamp goes on.",
                _ => { });
            window.Close();
        });
    }

    [Fact]
    public void BlogWindow_OpensWithSavedNoteBriefWithoutCallingAModel()
    {
        RunSta(() =>
        {
            var window = new BlogWindow(
                "Workbench lamp",
                "The lamp goes on.",
                _ => { },
                "Workbench lamp\n\nThe lamp goes on.");
            window.Close();
        });
    }

    [Fact]
    public void QuickNoteWindow_OpensWithoutCreatingAProject()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-notes-ui-" + Guid.NewGuid().ToString("N"));
        try
        {
            RunSta(() =>
            {
                var store = new Folio.App.Library.LibraryStore(root);
                var notes = new Folio.App.Library.QuickNoteStore(store);
                var window = new QuickNoteWindow((_, _) => { }, notes: notes);
                window.Close();
                Assert.Empty(store.ListProjects());
            });
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void RedTeamWindow_OpensWithoutNullReference_OnDefaultCheckedBoxes()
    {
        RunSta(() =>
        {
            var window = new RedTeamWindow(
                "PLAN-sources-and-learning.md",
                "# Plan\n\nA short markdown document for window load.",
                _ => { });
            window.Close();
        });
    }

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            throw new Xunit.Sdk.XunitException(error.ToString());
        }
    }
}
