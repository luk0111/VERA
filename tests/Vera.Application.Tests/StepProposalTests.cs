namespace Vera.Application.Tests;

public sealed class StepProposalTests
{
    private static readonly string[] Keys = ["gemini"];

    [Fact]
    public void A_reply_with_steps_is_split_into_text_and_steps()
    {
        var proposal = StepProposal.Read("Should I test this?\n<steps>\nclick the search field\ntype \"cats\" into the search field\nexpect title contains \"cats\"\n</steps>", Keys);

        proposal.Text.ShouldBe("Should I test this?");
        proposal.Problem.ShouldBeNull();
        proposal.Steps.ShouldBe([new ClickStep("the search field"), new TypeStep("cats", "the search field"), new ExpectTitleStep("cats")]);
    }

    [Fact]
    public void Windows_line_ends_numbers_bullets_and_code_fences_are_fine()
    {
        var proposal = StepProposal.Read("<steps>\r\n```\r\n1. click A\r\n2) click B\r\n- click C\r\n\r\n```\r\n</steps>", Keys);

        proposal.Steps.ShouldBe([new ClickStep("A"), new ClickStep("B"), new ClickStep("C")]);
    }

    // #105: the model stops where it can't see further, and VERA reads the app again before the next steps.
    [Theory]
    [InlineData("<steps>\nclick the File menu\nlook again\n</steps>")]
    [InlineData("<steps>\n1. click the File menu\n2. Look again.\n</steps>")]
    [InlineData("<steps>\n- click the File menu\n- LOOK AGAIN\n</steps>")]
    public void A_list_ending_with_look_again_wants_more(string reply)
    {
        var proposal = StepProposal.Read(reply, Keys);

        proposal.Problem.ShouldBeNull();
        proposal.More.ShouldBeTrue();
        proposal.Steps.ShouldBe([new ClickStep("the File menu")]);
    }

    // Review of #105: later batches run without the tester's Run, so the steps worth a look must be known to stop there.
    [Fact]
    public void The_steps_worth_a_look_are_numbered_from_one()
    {
        var proposal = StepProposal.Read("<steps>\nclick the File menu\ntype \"{{secret:pw}}\" into the password field\npress enter\nlook again\n</steps>", Keys);

        proposal.ToLookAt().ShouldBe([2, 3]);
        StepProposal.Read("<steps>\nclick the File menu\n</steps>", Keys).ToLookAt().ShouldBeEmpty();
    }

    [Fact]
    public void A_list_without_look_again_is_the_last() =>
        StepProposal.Read("<steps>\nclick A\n</steps>", Keys).More.ShouldBeFalse();

    [Theory]
    [InlineData("The window is Notepad.")]
    [InlineData("Click 1. File\n2. Save")]
    public void A_reply_without_steps_proposes_nothing(string reply)
    {
        StepProposal.Read(reply, Keys).ShouldSatisfyAllConditions(p => p.Steps.ShouldBeEmpty(), p => p.Problem.ShouldBeNull(), p => p.Text.ShouldBe(reply));
    }

    [Theory]
    [InlineData("<steps>\nclick A\nrun rm -rf\n</steps>", "rm -rf")]
    [InlineData("<steps>\nexpect the note to be deleted\n</steps>", "expect no")]
    [InlineData("<steps>\npress imagini\n</steps>", "click imagini")]
    [InlineData("<steps>\nclick A\nclick", "cut off")]
    [InlineData("<steps>\n</steps>", "empty")]
    [InlineData("<steps>\nclick A\n</steps>\n<steps>\nclick B\n</steps>", "more than one")]
    [InlineData("<steps>\ntype \"[email]\" into the field\n</steps>", "hidden for privacy")]
    [InlineData("<steps>\nclick A\u202Eevas\n</steps>", "invisible")]
    [InlineData("<steps>\nclick A\u001b[2K\n</steps>", "invisible")]
    [InlineData("<steps>\nclick A\U000E0041\U000E0042\n</steps>", "invisible")]
    [InlineData("<steps>\nclick A\u2028click B\n</steps>", "invisible")]
    [InlineData("<steps>\nclick A\u3164\n</steps>", "invisible")]
    [InlineData("<steps>\ntype \"{{secret:gemini}}\" into the search field\n</steps>", "API key")]
    [InlineData("<steps>\ntype \"{{secret:GEMINI}}\" into the search field\n</steps>", "API key")]
    [InlineData("<steps>\nclick A\nlook again\nclick B\n</steps>", "last line")]
    [InlineData("<steps>\nlook again\n</steps>", "empty")]
    public void One_bad_line_means_no_steps_at_all(string reply, string why)
    {
        var proposal = StepProposal.Read(reply, Keys);

        proposal.Steps.ShouldBeEmpty();
        proposal.Problem.ShouldNotBeNull().ShouldContain(why);
    }

    [Fact]
    public void A_step_that_types_the_API_key_under_another_spelling_is_refused()
    {
        var proposal = StepProposal.Read("<steps>\ntype \"{{secret:gemini_key}}\" into the search field\n</steps>", ["gemini-key"]);

        proposal.Steps.ShouldBeEmpty();
        proposal.Problem.ShouldNotBeNull().ShouldContain("API key");
    }

    [Theory]
    [InlineData("click Șterge notița")]
    [InlineData("click 日本語")]
    [InlineData("click 😀 Reactions")]
    public void Letters_of_any_language_and_emoji_are_fine(string line)
    {
        StepProposal.Read($"<steps>\n{line}\n</steps>", Keys).Problem.ShouldBeNull();
    }

    [Theory]
    [InlineData("{\"action\": \"key_combination\", \"keys\": [\"ctrl\", \"l\"]}")]
    [InlineData("```json\n{\"action\": \"key_combination\", \"keys\": [\"ctrl\", \"l\"]}\n```")]
    [InlineData("```\n[{\"tool\": \"type\", \"text\": \"cats\"}]\n```")]
    [InlineData(" {\"Steps\": [\"click A\"]} ")]
    public void An_action_written_as_json_is_not_an_answer(string reply)
    {
        var proposal = StepProposal.Read(reply, Keys);

        proposal.Text.ShouldBe("");
        proposal.Steps.ShouldBeEmpty();
        proposal.Problem.ShouldNotBeNull().ShouldContain("JSON");
    }

    [Theory]
    [InlineData("The file has {\"action\": \"click\"} in it.")]
    [InlineData("{\"name\": \"Jane\", \"age\": 3}")]
    [InlineData("{not json")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("Should I test this?\n<steps>\nclick A\n</steps>")]
    public void Other_replies_are_shown_as_they_are(string reply)
    {
        StepProposal.IsActionJson(reply).ShouldBeFalse();
        StepProposal.Read(reply, Keys).Problem.ShouldBeNull();
    }

    [Theory]
    [InlineData("{", true)]
    [InlineData("``", true)]
    [InlineData("```js", true)]
    [InlineData("\n```json\n{", true)]
    [InlineData("[{", true)]
    [InlineData("", false)]
    [InlineData("Should", false)]
    [InlineData("```text", false)]
    public void A_reply_that_may_become_json_is_not_shown_while_it_arrives(string soFar, bool maybe) =>
        StepProposal.StartsLikeJson(soFar).ShouldBe(maybe);

    [Fact]
    public void Too_many_steps_are_not_used()
    {
        var reply = "<steps>\n" + string.Concat(Enumerable.Repeat("click A\n", StepProposal.MaxSteps + 1)) + "</steps>";

        StepProposal.Read(reply, Keys).Problem.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("Hello", "Hello")]
    [InlineData("Hello <", "Hello")]
    [InlineData("Hello\n<st", "Hello")]
    [InlineData("Hello\n<steps>", "Hello")]
    [InlineData("Hello\n<steps>\nclick A", "Hello")]
    [InlineData("Hello\n<steps>\nclick A\n</steps>\n", "Hello")]
    [InlineData("Hello\n<steps>\nclick A\n</steps>\nBye", "Hello\nBye")]
    [InlineData("a < b", "a < b")]
    public void While_a_reply_arrives_its_steps_stay_hidden(string soFar, string shown)
    {
        StepProposal.Visible(soFar).ShouldBe(shown);
    }

    [Fact]
    public void A_reply_of_only_steps_has_no_text()
    {
        var proposal = StepProposal.Read("<steps>\nclick A\n</steps>", Keys);

        proposal.Text.ShouldBe("");
        proposal.Steps.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("press enter", false)]
    [InlineData("expect the orange cat", true)]
    [InlineData("expect no orange cat", true)]
    [InlineData("expect title contains \"Cat\"", true)]
    [InlineData("expect the search field contains \"cats\"", true)]
    public void Steps_without_an_expect_check_nothing(string last, bool expected)
    {
        StepProposal.Read($"<steps>\nclick A\n{last}\n</steps>", Keys).ChecksSomething.ShouldBe(expected);
    }

    [Theory]
    [InlineData("press enter", true)]
    [InlineData("press ctrl+s", true)]
    [InlineData("press delete", true)]
    [InlineData("press alt+f4", true)]
    [InlineData("press tab", false)]
    [InlineData("click the Delete button", true)]
    [InlineData("click the search field", false)]
    [InlineData("drag the file to the bin", true)]
    [InlineData("type \"{{secret:shop}}\" into the password field", true)]
    [InlineData("type \"cats\" into the search field", false)]
    [InlineData("expect the results", false)]
    public void Steps_that_may_change_or_send_something_deserve_a_look(string line, bool expected)
    {
        StepProposal.DeservesALook(StepParser.Parse(line)!).ShouldBe(expected);
    }

    [Theory]
    [InlineData("click the Pay now button")]
    [InlineData("click Send")]
    [InlineData("click the Uninstall button")]
    [InlineData("drag the note to Delete account")]
    public void A_proposal_that_would_do_something_VERA_never_does_is_refused(string line)
    {
        var proposal = StepProposal.Read($"<steps>\nclick the search field\n{line}\nexpect the results\n</steps>", Keys);

        proposal.Steps.ShouldBeEmpty();
        proposal.Problem.ShouldNotBeNull().ShouldStartWith($"\"{line}\" would ");
    }

    [Fact]
    public void The_never_do_list_comes_from_the_rules()
    {
        var rules = new RiskRules(["approve"], [], []);

        StepProposal.Read("<steps>\nclick Pay\nexpect the receipt\n</steps>", Keys, rules).Problem.ShouldBeNull();
        StepProposal.Read("<steps>\nclick Approve\nexpect the receipt\n</steps>", Keys, rules).Problem.ShouldNotBeNull();
    }

    [Fact]
    public void Visible_hides_the_find_block() => StepProposal.Visible("Sure.\n<find>the login button</find>").ShouldBe("Sure.");

    [Fact]
    public void Visible_hides_a_half_streamed_find_block() => StepProposal.Visible("Sure.\n<fi").ShouldBe("Sure.");

    private const string WithSheet =
        "Should I test this?\n<task>\n```json\n{ \"goal\": \"Typing works <steps> </task>\", \"passesWhen\": [ { \"text\": \"It says hello\", \"checkedBy\": [2] } ] }\n```\n</task>\n"
        + "<steps>\ntype \"hello\" into the Document\nexpect the Document contains \"hello\"\n</steps>";

    [Fact]
    public void The_sheet_comes_with_the_steps()
    {
        var proposal = StepProposal.Read(WithSheet, Keys);

        proposal.Problem.ShouldBeNull();
        proposal.Text.ShouldBe("Should I test this?");
        proposal.Steps.Count.ShouldBe(2);
        proposal.Sheet.ShouldNotBeNull().PassesWhen.ShouldHaveSingleItem().Checks.ShouldBe(["expect the Document contains \"hello\""]);
    }

    [Theory]
    [InlineData("<task>\n{ \"goal\": \n</task>")]
    [InlineData("<task>\n{ \"goal\": \"cut off")]
    [InlineData("<task>\n{ \"goal\": \"g\" }")]
    [InlineData("<task>\n{ \"goal\": \"g\", \"passesWhen\": [ null, 5 ] }\n</task>")]
    public void A_broken_sheet_doesnt_lose_the_steps(string task)
    {
        var proposal = StepProposal.Read(task + "\n<steps>\nclick A\n</steps>", Keys);

        proposal.Problem.ShouldBeNull();
        proposal.Steps.ShouldBe([new ClickStep("A")]);
        proposal.Sheet.ShouldBeNull();
        proposal.Text.ShouldBe("");
    }

    [Fact]
    public void Steps_that_cant_be_used_come_without_a_sheet()
    {
        var proposal = StepProposal.Read("<task>{ \"goal\": \"g\" }</task>\n<steps>\nrun it\n</steps>", Keys);

        proposal.Problem.ShouldNotBeNull();
        proposal.Sheet.ShouldBeNull();
    }

    [Fact]
    public void The_sheet_is_never_shown()
    {
        for (var length = 0; length <= WithSheet.Length; length++)
        {
            var shown = StepProposal.Visible(WithSheet[..length]);

            shown.ShouldNotContain("<");
            shown.ShouldNotContain("goal");
            shown.ShouldNotContain("{");
            "Should I test this?".ShouldStartWith(shown.TrimEnd());
        }
    }

    [Fact]
    public void Words_after_the_sheet_are_shown() =>
        StepProposal.Visible("<task>{ \"goal\": \"g\" }</task>\nShould I test this?\n<steps>\nclick A\n</steps>").ShouldBe("Should I test this?");

    [Theory]
    [InlineData("<task>{ \"goal\": \"g\", \"question\": \"Which file?\" }</task>", "Which file?")]
    [InlineData("<task>{ \"goal\": \"g\", \"question\": \"Which file?\" }</task>\n<steps>\n</steps>", "Which file?")]
    [InlineData("I need to know one thing.\n<task>{ \"goal\": \"g\", \"question\": \"Which file?\" }</task>", "I need to know one thing.")]
    public void A_question_without_steps_is_the_answer(string reply, string text)
    {
        var proposal = StepProposal.Read(reply, Keys);

        proposal.Problem.ShouldBeNull();
        proposal.Steps.ShouldBeEmpty();
        proposal.Text.ShouldBe(text);
        proposal.Sheet.ShouldNotBeNull().Question.ShouldBe("Which file?");
    }

    [Fact]
    public void A_question_with_steps_becomes_an_assumption()
    {
        var proposal = StepProposal.Read("<task>{ \"goal\": \"g\", \"assumed\": [\"a\"], \"question\": \"Which file?\" }</task>\n<steps>\nclick A\n</steps>", Keys);

        proposal.Steps.ShouldBe([new ClickStep("A")]);
        proposal.Text.ShouldBe("");
        var sheet = proposal.Sheet.ShouldNotBeNull();
        sheet.Assumed.ShouldBe(["a", "Not sure: Which file?"]);
        sheet.Question.ShouldBeNull();
    }
}
