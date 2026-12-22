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
    // Gemini writes the whole test at once, also what it can't see yet. It writes those steps again once VERA has looked, so they aren't needed, or even right.
    [Theory]
    [InlineData("click B")]
    [InlineData("dance wildly\nlook again\nclick B")]
    public void Steps_after_look_again_are_left_out(string after)
    {
        var proposal = StepProposal.Read($"Sure.\n<steps>\nclick A\nlook again\n{after}\n</steps>", Keys);

        proposal.Problem.ShouldBeNull();
        proposal.Steps.Select(s => s.ToString()).ShouldBe(["click A"]);
        proposal.More.ShouldBeTrue();
    }

    // Gemini often clicks a field and then only says what to type.
    [Theory]
    [InlineData("click address bar", "type \"wikipedia.org\"", "type \"wikipedia.org\" into address bar")]
    [InlineData("click on the search box", "1. Type \"say \\\"hi\\\"\"", "type \"say \\\"hi\\\"\" into the search box")]
    public void Text_without_a_place_goes_where_the_step_before_clicked(string click, string type, string read)
    {
        var proposal = StepProposal.Read($"<steps>\n{click}\n{type}\npress enter\n</steps>", Keys);

        proposal.Problem.ShouldBeNull();
        proposal.Steps.Count.ShouldBe(3);
        proposal.Steps[0].ShouldBeOfType<ClickStep>();
        proposal.Steps[1].ToString().ShouldBe(read);
    }

    // Nothing says where it goes, or whether the words are the text or a description of it.
    [Theory]
    [InlineData("type \"cats\"")]
    [InlineData("click the search box\npress tab\ntype \"cats\"")]
    [InlineData("right click the search box\ntype \"cats\"")]
    [InlineData("click the search box\ntype your name")]
    public void Text_without_a_place_is_refused_when_nothing_was_clicked_or_it_isnt_only_text(string steps) =>
        StepProposal.Read($"<steps>\n{steps}\n</steps>", Keys).Problem.ShouldNotBeNull();

    // How Gemini wrote them: read as one step, enter would never be pressed, and "the address bar and press enter" would be looked for.
    [Theory]
    [InlineData("type \"wikipedia.org\" into the address bar and press enter", "type \"wikipedia.org\" into the address bar", "press enter")]
    [InlineData("type \"wikipedia.org\" in the address bar, then press the Enter key.", "type \"wikipedia.org\" into the address bar", "press Enter")]
    [InlineData("click the search input, type \"pisici\", and press enter", "click the search input", "type \"pisici\" into the search input", "press enter")]
    [InlineData("click the search input and then type \"a, b and press enter\"", "click the search input", "type \"a, b and press enter\" into the search input")]
    [InlineData("expect that the page contains an image", "expect an image in the page")]
    [InlineData("expect that the article contains images", "expect images in the article")]
    [InlineData("expect the article contains at least one picture", "expect at least one picture in the article")]
    public void Several_actions_or_loose_words_on_a_line_are_read(string line, params string[] read)
    {
        var proposal = StepProposal.Read($"<steps>\n{line}\n</steps>", Keys);

        proposal.Problem.ShouldBeNull();
        proposal.Steps.Select(s => s.ToString()).ShouldBe(read);
    }

    // Part of a name, or of a text to check.
    [Theory]
    [InlineData("click \"Save and press enter\"", "click Save and press enter")]
    [InlineData("click Search, print and share", "click Search, print and share")]
    [InlineData("expect the hint \"type and press enter\"", "expect the hint \"type and press enter\"")]
    [InlineData("expect the hint to type and press enter", "expect the hint to type and press enter")]
    [InlineData("expect the title of the page contains \"an image\"", "expect the title of the page contains \"an image\"")]
    public void A_name_that_sounds_like_two_actions_stays_one(string line, string read) =>
        StepProposal.Read($"<steps>\n{line}\n</steps>", Keys).Steps.Select(s => s.ToString()).ShouldBe([read]);

    // The model counted its own lines.
    [Fact]
    public void A_line_with_several_actions_counts_once_for_what_checks_a_condition()
    {
        const string Reply = """
            <task>{ "goal": "g", "passesWhen": [{ "text": "Cats are shown", "checkedBy": [2] }] }</task>
            <steps>
            type "cats" into the search box and press enter
            # now look
            expect the cats
            expect the dogs
            </steps>
            """;

        StepProposal.Read(Reply, Keys).Sheet.ShouldNotBeNull().PassesWhen.ShouldHaveSingleItem().Checks.ShouldBe(["expect the cats"]);
    }

    // Gemini often gives the number of another step. With one check for one condition it can only mean that one.
    [Theory]
    [InlineData("3", "expect to see pictures", true)]
    [InlineData("", "expect to see pictures", false)]
    [InlineData("9", "expect to see pictures", false)]
    [InlineData("3", "expect to see pictures\nexpect the cats", false)]
    [InlineData("3", "expect the results\nlook again\nexpect to see pictures", false)]
    public void A_wrong_number_means_the_only_check(string number, string checks, bool linked)
    {
        var reply = $$"""<task>{ "goal": "g", "passesWhen": [{ "text": "It has pictures", "checkedBy": [{{number}}] }] }</task>""" + $"\n<steps>\nclick A\nclick B\npress enter\n{checks}\n</steps>";

        StepProposal.Read(reply, Keys).Sheet.ShouldNotBeNull().PassesWhen.ShouldHaveSingleItem().Checks.ShouldBe(linked ? ["expect to see pictures"] : []);
    }

    [Fact]
    public void With_two_conditions_a_wrong_number_means_nothing()
    {
        const string Reply = """
            <task>{ "goal": "g", "passesWhen": [{ "text": "A opens", "checkedBy": [1] }, { "text": "It has pictures", "checkedBy": [2] }] }</task>
            <steps>
            click A
            expect to see pictures
            </steps>
            """;

        StepProposal.Read(Reply, Keys).Sheet.ShouldNotBeNull().PassesWhen.Select(c => c.Checks.Count).ShouldBe([0, 1]);
    }

    [Fact]
    public void A_reply_that_breaks_off_in_the_sheet_is_a_problem() =>
        StepProposal.Read("<task>\n{\"goal\": \"Search for cats on", Keys).Problem.ShouldBe("the reply was cut off.");

    [Theory]
    [InlineData("type \"{{secret:gemini}}\" into the search field and press enter")]
    [InlineData("click the search field, type \"{{secret:gemini}}\" and press enter")]
    public void The_API_key_is_refused_in_any_of_the_actions(string line) =>
        StepProposal.Read($"<steps>\n{line}\n</steps>", Keys).Problem.ShouldNotBeNull().ShouldContain("API key");

    [Fact]
    public void Look_again_before_every_step_leaves_none() =>
        StepProposal.Read("<steps>\nlook again\nclick B\n</steps>", Keys).Problem.ShouldNotBeNull().ShouldContain("empty");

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

    // What the test is about is still known, and nobody is asked: the steps were written anyway.
    [Fact]
    public void Steps_that_cant_be_used_keep_the_sheet_without_checks()
    {
        const string Reply = """
            <task>{ "goal": "g", "site": "wikipedia.org", "passesWhen": [{ "text": "Cats are shown", "checkedBy": [2] }], "question": "Which cats?" }</task>
            <steps>
            run it
            expect the cats
            </steps>
            """;

        var proposal = StepProposal.Read(Reply, Keys);

        proposal.Problem.ShouldNotBeNull();
        var sheet = proposal.Sheet.ShouldNotBeNull();
        (sheet.Goal, sheet.Site, sheet.Question).ShouldBe(("g", "wikipedia.org", null));
        sheet.PassesWhen.ShouldHaveSingleItem().Checks.ShouldBeEmpty();
        sheet.Assumed.ShouldBe(["Not sure: Which cats?"]);
    }

    private const string Json = "{ \"goal\": \"g\", \"question\": null }";
    private const string Steps = "\n<steps>\nclick A\n</steps>";

    [Theory]
    [InlineData(WithSheet, "Should I test this?")]
    [InlineData("Hi.\n<task>" + Json + "</task>\nShould I?" + Steps, "Hi.\nShould I?")]
    [InlineData("Hi.\n```json\n<task>\n" + Json + "\n</task>\n```" + Steps, "Hi.")]
    [InlineData("Hi.\n```xml\n<task>" + Json + "</task>\n```\nShould I?" + Steps, "Hi.\nShould I?")]
    [InlineData("Hi.\n<task>\n```json\n" + Json + "\n```\n</task>\nShould I?" + Steps, "Hi.\nShould I?")]
    [InlineData("Hi.\n<task>" + Json + "</task>\n<task>\n" + Json + "\n</task>\nShould I?" + Steps, "Hi.\nShould I?")]
    [InlineData("Hi." + Steps + "\n<task>" + Json + "</task>", "Hi.")]
    public void The_sheet_is_never_shown(string reply, string text)
    {
        for (var length = 0; length <= reply.Length; length++)
        {
            var shown = StepProposal.Visible(reply[..length]);

            shown.ShouldNotContain("<");
            shown.ShouldNotContain("goal");
            shown.ShouldNotContain("{");
            shown.ShouldNotContain("`");
            text.ShouldStartWith(shown.TrimEnd());
        }

        StepProposal.Read(reply, Keys).ShouldSatisfyAllConditions(p => p.Text.ShouldBe(text), p => p.Problem.ShouldBeNull(), p => p.Sheet.ShouldNotBeNull());
    }

    // A sheet that isn't an object can't be read, and its text is still VERA's to hide.
    [Theory]
    [InlineData("Hi.\n<task>\n[{ \"goal\": \"g\" }]\n</task>")]
    [InlineData("Hi.\n<task> \"the goal\" </task>")]
    [InlineData("Hi.\n<task>[\"the goal\"")]
    public void A_sheet_that_isnt_an_object_is_never_shown(string sheet)
    {
        var reply = sheet + Steps;
        for (var length = 0; length <= reply.Length; length++)
        {
            var shown = StepProposal.Visible(reply[..length]);

            shown.ShouldNotContain("goal");
            "Hi.".ShouldStartWith(shown.TrimEnd());
        }

        StepProposal.Read(reply, Keys).ShouldSatisfyAllConditions(
            p => p.Text.ShouldBe("Hi."), p => p.Sheet.ShouldBeNull(), p => p.Problem.ShouldBeNull(), p => p.Steps.Count.ShouldBe(1));
    }

    // The model left out the tags: it is a sheet all the same.
    [Theory]
    [InlineData(Json + "\nShould I?" + Steps, "Should I?")]
    [InlineData(" \n" + Json + Steps, "")]
    [InlineData("```json\n" + Json + "\n```\nShould I?" + Steps, "Should I?")]
    [InlineData("Hi.\n```\n" + Json + "\n```\nShould I?" + Steps, "Hi.\nShould I?")]
    [InlineData("Hi.\n```json\n" + Json + Steps, "Hi.")]
    [InlineData("{ \"question\": null, \"passesWhen\": [ { \"text\": \"a } <steps> b\" } ], \"goal\": \"g\" }\nShould I?" + Steps, "Should I?")]
    [InlineData("{\n  \"goal\": \"găsește ``` 🙂\"\n}\nShould I?" + Steps, "Should I?")]
    [InlineData(Json + "\n<task>" + Json + "</task>\nShould I?" + Steps, "Should I?")]
    public void A_sheet_without_its_tags_is_never_shown_and_still_read(string reply, string text)
    {
        for (var length = 0; length <= reply.Length; length++)
        {
            var shown = StepProposal.Visible(reply[..length]);

            shown.ShouldNotContain("goal");
            shown.ShouldNotContain("{");
            text.ShouldStartWith(shown.TrimEnd());
        }

        StepProposal.Read(reply, Keys).ShouldSatisfyAllConditions(
            p => p.Text.ShouldBe(text), p => p.Problem.ShouldBeNull(), p => p.Steps.ShouldBe([new ClickStep("A")]), p => p.Sheet.ShouldNotBeNull());
    }

    [Theory]
    [InlineData("{ \"goal\": \"g\", \"question\": \"Which file?\" }")]
    [InlineData("```json\n{ \"goal\": \"g\", \"question\": \"Which file?\" }\n```")]
    public void A_question_in_a_sheet_without_its_tags_is_the_answer(string reply)
    {
        var proposal = StepProposal.Read(reply, Keys);

        proposal.Text.ShouldBe("Which file?");
        proposal.Sheet.ShouldNotBeNull().Question.ShouldBe("Which file?");
    }

    // Nobody knows where such a sheet ends, so nothing after it is shown, and the steps are still read.
    [Theory]
    [InlineData("{ \"goal\": \"g\", }\nShould I?")]
    [InlineData("Hi.\n```json\n{ \"goal\": \"g\", 'x' }\n```")]
    public void A_broken_sheet_without_its_tags_doesnt_lose_the_steps(string sheet)
    {
        var proposal = StepProposal.Read(sheet + Steps, Keys);

        "Hi.".ShouldStartWith(proposal.Text);
        proposal.Steps.ShouldBe([new ClickStep("A")]);
        proposal.Sheet.ShouldBeNull();
    }

    // Other JSON, and a goal that isn't the object's own.
    [Theory]
    [InlineData("{ \"name\": \"x\" }")]
    [InlineData("{ \"a\": { \"goal\": \"g\" } }")]
    [InlineData("{name} is a placeholder.")]
    [InlineData("Use this:\n```json\n{ \"name\": \"goal\" }\n```")]
    [InlineData("Use this:\n```\n{ \"goal\": \"g\" }\nmore\n```")]
    [InlineData("It looks like { \"goal\": \"g\" }.")]
    public void Other_json_is_shown(string reply)
    {
        StepProposal.Visible(reply).ShouldBe(reply);
        StepProposal.Read(reply + Steps, Keys).ShouldSatisfyAllConditions(p => p.Text.ShouldBe(reply), p => p.Sheet.ShouldBeNull(), p => p.Steps.Count.ShouldBe(1));
    }

    [Fact]
    public void Json_inside_the_steps_is_the_steps_own_text()
    {
        const string Line = "type \"{ 'goal': 'g' }\" into A";

        var proposal = StepProposal.Read($"<steps>\n{Line}\n```\n{{ \"goal\": \"g\" }}\n```\n</steps>", Keys);

        // The line with JSON isn't a step: it wasn't taken out silently.
        proposal.Problem.ShouldNotBeNull().ShouldContain("{ \"goal\": \"g\" }");
        StepProposal.Read($"<steps>\n{Line}\n</steps>", Keys).Steps.ShouldHaveSingleItem().ToString().ShouldBe(Line);
    }

    [Fact]
    public void An_action_with_a_goal_is_still_an_action() =>
        StepProposal.IsActionJson("{ \"goal\": \"g\", \"steps\": [\"click A\"] }").ShouldBeTrue();

    // The tester's own text can be about tags: a step must do and check exactly what it says.
    [Theory]
    [InlineData("")]
    [InlineData("<task>{ \"goal\": \"real\" }</task>\n")]
    public void A_task_tag_inside_a_step_is_the_steps_own_text(string sheet)
    {
        var proposal = StepProposal.Read(
            sheet + "<steps>\ntype \"<task>buy milk</task>\" into the Document\ntype \"<task>{}</task>\" into the Document\n"
            + "expect the Document contains \"<task>x</task>\"\n</steps>",
            Keys);

        proposal.Problem.ShouldBeNull();
        proposal.Steps.ShouldBe([
            new TypeStep("<task>buy milk</task>", "the Document"), new TypeStep("<task>{}</task>", "the Document"),
            new ExpectContainsStep("the Document", "<task>x</task>")]);
        proposal.Sheet?.Goal.ShouldBe("real");
        (proposal.Sheet is null).ShouldBe(sheet.Length == 0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<task>{ \"goal\": \"real\" }</task>\n")]
    public void Task_tags_on_two_step_lines_dont_lose_the_steps_between(string sheet)
    {
        var proposal = StepProposal.Read(
            sheet + "<steps>\nclick <task>{ first\nclick Save\nclick } last</task>\n</steps>", Keys);

        proposal.Problem.ShouldBeNull();
        proposal.Steps.ShouldBe([new ClickStep("<task>{ first"), new ClickStep("Save"), new ClickStep("} last</task>")]);
        (proposal.Sheet is null).ShouldBe(sheet.Length == 0);
    }

    [Theory]
    [InlineData("The <task> tag holds the sheet.")]
    [InlineData("It goes between <task> and </task>.")]
    public void A_sentence_that_only_mentions_the_tag_is_shown(string sentence)
    {
        StepProposal.Read(sentence, Keys).Text.ShouldBe(sentence);

        var proposal = StepProposal.Read(sentence + "\n<task>" + Json + "</task>" + Steps, Keys);
        proposal.Text.ShouldBe(sentence);
        proposal.Steps.ShouldBe([new ClickStep("A")]);
        proposal.Sheet.ShouldNotBeNull().Goal.ShouldBe("g");
    }

    [Theory]
    [InlineData("Hi.\n<task>", "Hi.")]
    [InlineData("Hi.\n<task> \n ", "Hi.")]
    [InlineData("Hi.\n<task>\n``", "Hi.")]
    [InlineData("Hi.\n<task>\n```js", "Hi.")]
    [InlineData("Hi.\n```json\n<task>\n", "Hi.")]
    [InlineData("The <task> t", "The <task> t")]
    [InlineData("Hi.\n<task>{}</task>\n<ta", "Hi.")]
    public void A_tag_that_may_start_a_sheet_waits_until_it_is_clear(string soFar, string shown) => StepProposal.Visible(soFar).ShouldBe(shown);

    [Theory]
    [InlineData("Run this:\n```\ncode\n```")]
    [InlineData("```\na\n```\n\n```\nb\n```")]
    public void Other_code_fences_stay(string reply) => StepProposal.Visible(reply).ShouldBe(reply);

    [Fact]
    public void A_code_block_before_the_sheet_keeps_its_end() =>
        StepProposal.Visible("```\ncode\n```\n<task>" + Json + "</task>\nBye").ShouldBe("```\ncode\n```\nBye");

    [Theory]
    [InlineData("<task>{", "")]
    [InlineData("<task>{\\\"", "")]
    [InlineData("<task>{ \"a\": \"", "")]
    [InlineData("```\n<task>{</task>\n", "")]
    [InlineData("<task>{}</task>", "")]
    [InlineData("<task>", "")]
    [InlineData("<steps>", "")]
    [InlineData("```\n", "")]
    [InlineData(" ", "```json")]
    [InlineData(" ", "<task>")]
    [InlineData(" ", "<task>{ \"goal\": \"g\" }")]
    [InlineData(" ", "<task>```json")]
    [InlineData("```\n{", "")]
    [InlineData("```\n{ \"goal\": \"g\" }\nx", "")]
    [InlineData("```\n{ \"a\": \"", "")]
    [InlineData("{ \"a\": ", "")]
    [InlineData("\"a\", ", "{ \"goal\": [")]
    [InlineData(" ", "```json\n{")]
    public async Task A_long_odd_reply_is_read_quickly(string part, string start)
    {
        var reply = start + string.Concat(Enumerable.Repeat(part, 100_000 / part.Length));
        var stop = TestContext.Current.CancellationToken;

        await Task.Run(() => StepProposal.Read(reply + "x", Keys), stop).WaitAsync(TimeSpan.FromSeconds(5), stop);
        await Task.Run(() => StepProposal.Read(reply + "</task>", Keys), stop).WaitAsync(TimeSpan.FromSeconds(5), stop);
    }

    [Fact]
    public void Words_after_the_sheet_are_shown() =>
        StepProposal.Visible("<task>{ \"goal\": \"g\" }</task>\nShould I test this?\n<steps>\nclick A\n</steps>").ShouldBe("Should I test this?");

    [Theory]
    [InlineData("<task>{ \"goal\": \"g\", \"question\": \"Which file?\" }</task>", "Which file?")]
    [InlineData("<task>{ \"goal\": \"g\", \"question\": \"Which file?\" }</task>\n<steps>\n</steps>", "Which file?")]
    [InlineData("```json\n<task>{ \"goal\": \"g\", \"question\": \"Which file?\" }</task>\n```", "Which file?")]
    [InlineData("I need to know one thing.\n<task>{ \"goal\": \"g\", \"question\": \"Which file?\" }</task>", "I need to know one thing.\nWhich file?")]
    [InlineData("I need to know one thing.\n<task>{ \"goal\": \"g\", \"question\": \"Which file?\" }</task>\n<steps>\n</steps>", "I need to know one thing.\nWhich file?")]
    [InlineData("Tell me: which FILE?\n<task>{ \"goal\": \"g\", \"question\": \"Which file?\" }</task>", "Tell me: which FILE?")]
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
