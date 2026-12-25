using Vera.Application;
using Vera.Core;
using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Tests;

/// <summary>Moving, copying and inserting steps, and bringing a deleted one back.</summary>
public sealed class StepRowsTests : IDisposable
{
    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;

    public StepRowsTests() => _app = _vera.NewApp();

    public void Dispose() => _vera.Dispose();

    [Fact]
    public async Task Up_and_down_move_a_step_and_the_numbers_follow()
    {
        var steps = Page("click a", "click b", "click c");
        var focused = new List<StepRow>();
        steps.Focus += (_, row) => focused.Add(row);
        var a = steps.Steps[0];

        await a.DownCommand.RunAsync();
        await a.DownCommand.RunAsync();
        Texts(steps).ShouldBe(["click b", "click c", "click a"]);
        await a.UpCommand.RunAsync();

        Texts(steps).ShouldBe(["click b", "click a", "click c"]);
        steps.Steps.Select(s => s.Number).ShouldBe([1, 2, 3]);
        steps.Steps[1].ShouldBeSameAs(a);
        focused.ShouldBe([a, a, a]);
    }

    [Fact]
    public async Task The_first_cant_go_up_and_the_last_cant_go_down()
    {
        var steps = Page("click a", "click b", "click c");
        var first = steps.Steps[0];
        var told = 0;
        first.UpCommand.CanExecuteChanged += (_, _) => told++;
        Ends(steps);

        await first.DownCommand.RunAsync();
        Ends(steps);
        told.ShouldBeGreaterThan(0);
        await steps.Steps[2].InsertBelowCommand.RunAsync();
        Ends(steps);
        await steps.Steps[0].DeleteCommand.RunAsync();
        Ends(steps);
        await steps.UndoCommand.RunAsync();
        Ends(steps);
        await steps.AddCommand.RunAsync();
        Ends(steps);
    }

    [Fact]
    public void A_move_past_an_end_stops_there_and_one_to_its_own_place_changes_nothing()
    {
        var steps = Page("click a", "click b", "click c");
        var b = steps.Steps[1];

        steps.Move(b, 9);
        Texts(steps).ShouldBe(["click a", "click c", "click b"]);
        steps.Move(b, -9);
        Texts(steps).ShouldBe(["click b", "click a", "click c"]);

        var focused = 0;
        steps.Focus += (_, _) => focused++;
        steps.Move(b, -1);
        focused.ShouldBe(0);
    }

    [Fact]
    public async Task A_step_that_is_gone_isnt_moved()
    {
        var steps = Page("click a");
        var a = steps.Steps[0];
        await a.DeleteCommand.RunAsync();

        steps.Move(a, 0);

        steps.Steps.ShouldBeEmpty();
    }

    [Fact]
    public async Task Insert_above_and_below()
    {
        var steps = Page("click a", "click b");
        var focused = new List<StepRow>();
        steps.Focus += (_, row) => focused.Add(row);
        var b = steps.Steps[1];

        await b.InsertAboveCommand.RunAsync();
        await b.InsertBelowCommand.RunAsync();

        Texts(steps).ShouldBe(["click a", "", "click b", ""]);
        steps.Steps.Select(s => s.Number).ShouldBe([1, 2, 3, 4]);
        focused.ShouldBe([steps.Steps[1], steps.Steps[3]]);
    }

    [Fact]
    public async Task A_new_step_gets_the_cursor()
    {
        var steps = Page("click a");
        StepRow? focused = null;
        steps.Focus += (_, row) => focused = row;

        await steps.AddCommand.RunAsync();

        focused.ShouldBeSameAs(steps.Steps[1]);
    }

    [Fact]
    public async Task Inserting_a_step_moves_the_numbers_in_the_warning_too()
    {
        var steps = Page("click Delete", "expect the list");
        steps.Warning.ShouldNotBeNull().ShouldStartWith("Look at step 1:");

        await steps.Steps[0].InsertAboveCommand.RunAsync();

        steps.Warning.ShouldNotBeNull().ShouldStartWith("Look at step 2:");
    }

    [Fact]
    public async Task A_copy_stands_right_under()
    {
        var steps = Page("click a", "click b");
        var first = steps.Steps[0];
        StepRow? focused = null;
        steps.Focus += (_, row) => focused = row;

        await first.CopyCommand.RunAsync();

        Texts(steps).ShouldBe(["click a", "click a", "click b"]);
        focused.ShouldBeSameAs(steps.Steps[1]);
        steps.Steps[1].Text = "click c";
        first.Text.ShouldBe("click a");
    }

    [Fact]
    public async Task Undo_puts_steps_back_where_they_were()
    {
        var steps = Page("click a", "click b", "click c", "click d");
        var (a, c) = (steps.Steps[0], steps.Steps[2]);
        var raised = new List<string?>();
        steps.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        steps.DeletedText.ShouldBeNull();

        await c.DeleteCommand.RunAsync();
        steps.DeletedText.ShouldBe("Step 3 deleted.");
        raised.ShouldContain(nameof(StepsViewModel.DeletedText));
        await a.DeleteCommand.RunAsync();
        steps.DeletedText.ShouldBe("Step 1 deleted.");
        // Changed after the delete, so it must stay changed.
        steps.Steps[0].Text = "click e";

        await steps.UndoCommand.RunAsync();
        steps.DeletedText.ShouldBe("Step 3 deleted.");
        await steps.UndoCommand.RunAsync();

        Texts(steps).ShouldBe(["click a", "click e", "click c", "click d"]);
        steps.Steps[2].ShouldBeSameAs(c);
        steps.Steps.Select(s => s.Number).ShouldBe([1, 2, 3, 4]);
        steps.DeletedText.ShouldBeNull();
        await steps.UndoCommand.RunAsync();
        steps.Steps.Count.ShouldBe(4);
    }

    [Fact]
    public async Task Undo_after_the_list_got_shorter()
    {
        var steps = Page("click a", "click b", "click c");
        await steps.Steps[2].DeleteCommand.RunAsync();
        // Not by a delete, which Undo would bring back first.
        steps.Steps.RemoveAt(1);
        steps.Steps.RemoveAt(0);

        await steps.UndoCommand.RunAsync();

        Texts(steps).ShouldBe(["click c"]);
        steps.Steps[0].Number.ShouldBe(1);
    }

    [Fact]
    public async Task A_deleted_step_comes_back_with_its_error()
    {
        var steps = Page("click a", "click b");
        var b = steps.Steps[1];
        b.Text = "nonsense";
        await steps.RunCommand.RunAsync();
        var error = b.Error.ShouldNotBeNull();

        steps.Move(b, 0);
        await b.DeleteCommand.RunAsync();
        await steps.UndoCommand.RunAsync();

        steps.Steps[0].Error.ShouldBe(error);
    }

    [Fact]
    public async Task Moving_steps_makes_them_the_testers_own()
    {
        var steps = Page("click a", "click b");
        steps.Snapshot().ProposedByVera.ShouldBeTrue();

        steps.Move(steps.Steps[0], 1);
        steps.Snapshot().ProposedByVera.ShouldBeFalse();
        await steps.RunCommand.RunAsync();
        await FlowTests.Until(() => _app.Page is ResultViewModel);

        var plan = _vera.Session.Plans.ShouldHaveSingleItem();
        plan.ProposedByVera.ShouldBeFalse();
        plan.Steps.Select(s => s.ToString()).ShouldBe(FakeSession.Steps("click b", "click a").Select(s => s.ToString()));
    }

    [Fact]
    public async Task Steps_put_back_as_VERA_wrote_them_are_VERAs_again()
    {
        var steps = Page("click a", "click b", "click c");

        steps.Move(steps.Steps[0], 2);
        steps.Move(steps.Steps[2], 0);
        steps.Snapshot().ProposedByVera.ShouldBeTrue();
        await steps.Steps[1].DeleteCommand.RunAsync();
        steps.Snapshot().ProposedByVera.ShouldBeFalse();
        await steps.UndoCommand.RunAsync();

        steps.Snapshot().ProposedByVera.ShouldBeTrue();
    }

    [Fact]
    public void Moving_the_check_keeps_the_conditions_checked()
    {
        var sheet = new TaskSheet("A rectangle is inserted", null, [new PassCondition("A rectangle is shown", ["expect the rectangle"])], []);
        var steps = Page(new TestPlan(FakeSession.Steps("click Insert", "expect the rectangle"), LookAgain: false, ProposedByVera: true, sheet));

        steps.Move(steps.Steps[1], 0);

        steps.Warning.ShouldBeNull();
        steps.Understood!.Conditions.ShouldAllBe(c => !c.CanLeaveOut);
    }

    [Fact]
    public async Task Moving_the_step_that_opens_the_site_takes_the_note_away()
    {
        var plan = new TestPlan(FakeSession.Steps("type \"wikipedia.org\" into the address bar", "press enter", "click a"), LookAgain: true, ProposedByVera: true)
        {
            Note = "Chrome shows google.com, so VERA opens wikipedia.org first.",
        };
        var steps = Page(plan);
        steps.Note.ShouldBe(plan.Note);

        await steps.Steps[0].DownCommand.RunAsync();
        steps.Note.ShouldBeNull();
        await steps.Steps[1].UpCommand.RunAsync();

        steps.Note.ShouldBe(plan.Note);
    }

    [Fact]
    public async Task A_snapshot_after_a_move_is_unsaved()
    {
        var steps = Page("click a", "click b");
        var saving = steps.SaveCommand.RunAsync();
        _app.Question!.Close(Reply.Yes);
        await saving;
        _app.Keeper.IsUnsaved(steps.Snapshot()).ShouldBeFalse();

        steps.Move(steps.Steps[0], 1);

        _app.Keeper.IsUnsaved(steps.Snapshot()).ShouldBeTrue();
        steps.SavedNote.ShouldBeNull();
    }

    private static void Ends(StepsViewModel steps)
    {
        steps.Steps.Select(s => s.UpCommand.CanExecute()).ShouldBe(steps.Steps.Select((_, i) => i > 0));
        steps.Steps.Select(s => s.DownCommand.CanExecute()).ShouldBe(steps.Steps.Select((_, i) => i < steps.Steps.Count - 1));
    }

    private static IEnumerable<string> Texts(StepsViewModel steps) => steps.Steps.Select(s => s.Text);

    private StepsViewModel Page(params string[] lines) => Page(new TestPlan(FakeSession.Steps(lines), LookAgain: false, ProposedByVera: true));

    private StepsViewModel Page(TestPlan plan)
    {
        var steps = new StepsViewModel(_app, _vera.Session, "Insert a rectangle", plan);
        _app.Show(steps);
        return steps;
    }
}
