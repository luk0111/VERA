using System.Text.Json;

namespace Vera.Application.Tests;

public sealed class TaskSheetTests
{
    private static readonly StepCommand[] Notepad = [new TypeStep("hello", "the Document"), new ExpectContainsStep("the Document", "hello")];

    private const string Check = "expect the Document contains \"hello\"";

    // The spec's example.
    private const string Sheet = """
        {
          "goal": "Text typed in Notepad appears in the document",
          "startsFrom": "Notepad is open with an empty document",
          "passesWhen": [ { "text": "The document contains hello", "checkedBy": [2] } ],
          "assumed": ["The text goes into the main page, not into a search box"],
          "question": null
        }
        """;

    private static TaskSheet? Read(string json) => TaskSheet.Read($"Should I test this?\n<task>\n{json}\n</task>\n<steps>\n</steps>", Notepad);

    [Fact]
    public void A_sheet_is_read_with_its_checks()
    {
        var sheet = Read(Sheet).ShouldNotBeNull();

        sheet.Goal.ShouldBe("Text typed in Notepad appears in the document");
        sheet.StartsFrom.ShouldBe("Notepad is open with an empty document");
        var condition = sheet.PassesWhen.ShouldHaveSingleItem();
        condition.Text.ShouldBe("The document contains hello");
        condition.Checks.ShouldBe([Check]);
        sheet.Assumed.ShouldBe(["The text goes into the main page, not into a search box"]);
        sheet.Question.ShouldBeNull();
        sheet.Unchecked([Check]).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("```json\n{ \"goal\": \"g\" }\n```")]
    [InlineData("```\n{ \"goal\": \"g\" }\n```")]
    [InlineData("{ \"goal\": \"g\" }")]
    [InlineData("{ \"goal\": \"g\", \"startsFrom\": null, \"passesWhen\": null, \"assumed\": [null], \"question\": null, \"more\": { \"a\": [1] } }")]
    public void Only_the_goal_is_needed(string json)
    {
        var sheet = Read(json).ShouldNotBeNull();

        sheet.Goal.ShouldBe("g");
        sheet.StartsFrom.ShouldBeNull();
        sheet.PassesWhen.ShouldBeEmpty();
        sheet.Assumed.ShouldBeEmpty();
        sheet.Question.ShouldBeNull();
    }

    [Theory]
    [InlineData("[1]")]
    [InlineData("[0, -2, 3, 99999999999999999999, 1e400, 2.5]")]
    [InlineData("[\"2\", null, true, [2], {\"step\": 2}]")]
    [InlineData("null")]
    public void A_number_that_isnt_a_check_doesnt_count(string checkedBy)
    {
        var sheet = Read($$"""{ "goal": "g", "passesWhen": [ { "text": "typed", "checkedBy": {{checkedBy}} } ] }""").ShouldNotBeNull();

        sheet.PassesWhen.ShouldHaveSingleItem().Checks.ShouldBeEmpty();
        sheet.Unchecked([.. Notepad.Select(s => s.ToString()!)]).ShouldBe(["typed"]);
    }

    [Theory]
    [InlineData("{ \"goal\": \"g\", \"passesWhen\": [")]
    [InlineData("{ \"startsFrom\": \"s\" }")]
    [InlineData("{ \"goal\": \"  \" }")]
    [InlineData("{ \"goal\": 5 }")]
    [InlineData("[ { \"goal\": \"g\" } ]")]
    [InlineData("\"g\"")]
    [InlineData("null")]
    [InlineData("")]
    [InlineData("{ \"goal\": \"g\", \"startsFrom\": 1 }")]
    [InlineData("{ \"goal\": \"g\", \"question\": [\"a\"] }")]
    [InlineData("{ \"goal\": \"g\", \"assumed\": \"a\" }")]
    [InlineData("{ \"goal\": \"g\", \"assumed\": [ {} ] }")]
    [InlineData("{ \"goal\": \"g\", \"passesWhen\": {} }")]
    [InlineData("{ \"goal\": \"g\", \"passesWhen\": [ { \"text\": \"t\", \"checkedBy\": 2 } ] }")]
    [InlineData("{ \"goal\": \"g\", \"passesWhen\": [ \"it works\" ] }")]
    [InlineData("{ \"goal\": \"g\", \"passesWhen\": [ { \"text\": 3 } ] }")]
    [InlineData("{ \"goal\": \"a\\u202Eb\" }")]
    [InlineData("{ \"goal\": \"g\", \"assumed\": [ \"a\\nb\" ] }")]
    [InlineData("{ \"goal\": \"\\ud800\" }")]
    public void A_broken_sheet_is_no_sheet(string json) => Read(json).ShouldBeNull();

    // Written as the character itself, not as \ud800.
    [Fact]
    public void Half_a_character_in_the_reply_is_no_sheet() => Read("{ \"goal\": \"a" + '\ud800' + "\" }").ShouldBeNull();

    [Theory]
    [InlineData("Just a sentence.")]
    [InlineData("<task>\n{ \"goal\": \"g\" }")]
    [InlineData("<task>\n{ \"goal\": \"g\" }\n<steps>\nclick A\n</steps>\n</task>")]
    public void A_missing_or_unclosed_block_is_no_sheet(string reply) => TaskSheet.Read(reply, Notepad).ShouldBeNull();

    [Fact]
    public void A_very_deep_sheet_is_no_sheet() => Read("{ \"goal\": \"g\", \"x\": " + new string('[', 10_000) + new string(']', 10_000) + " }").ShouldBeNull();

    [Fact]
    public void A_closing_tag_inside_a_text_doesnt_end_the_block() =>
        Read("{ \"goal\": \"The file holds </task>\" }").ShouldNotBeNull().Goal.ShouldBe("The file holds </task>");

    [Fact]
    public void Long_lists_and_texts_are_cut()
    {
        var long_ = new string('a', 199) + "\U0001F600tail";
        var conditions = string.Join(",", Enumerable.Range(0, 15).Select(i => $$"""{ "text": "{{i}}{{long_}}" }"""));
        var assumed = string.Join(",", Enumerable.Range(0, 15).Select(_ => $"\"{long_}\""));

        var sheet = Read($$"""{ "goal": "g", "passesWhen": [{{conditions}}], "assumed": [{{assumed}}] }""").ShouldNotBeNull();

        sheet.PassesWhen.ShouldAllBe(c => c.Text.Length <= 200);
        sheet.Assumed.Count.ShouldBe(10);
        sheet.Assumed[0].ShouldBe(new string('a', 199)); // not half an emoji
    }

    // One left out here that nothing checks would let the test pass.
    [Fact]
    public void Every_condition_of_a_long_list_counts()
    {
        var conditions = string.Join(",", Enumerable.Range(1, 15).Select(i => $$"""{ "text": "c{{i}}", "checkedBy": [{{(i == 15 ? 1 : 2)}}] }"""));

        var sheet = Read($$"""{ "goal": "g", "passesWhen": [{{conditions}}] }""").ShouldNotBeNull();

        sheet.PassesWhen.Count.ShouldBe(15);
        sheet.Unchecked([Check]).ShouldBe(["c15"]);
    }

    [Fact]
    public void Conditions_with_the_same_text_are_joined()
    {
        var sheet = Read("""{ "goal": "g", "passesWhen": [ { "text": "Saved" }, { "text": "saved", "checkedBy": [2, 2] } ] }""").ShouldNotBeNull();

        var condition = sheet.PassesWhen.ShouldHaveSingleItem();
        condition.Text.ShouldBe("Saved");
        condition.Checks.ShouldBe([Check]);
    }

    // The model writes a condition again a little differently, and it is still the same one.
    [Theory]
    [InlineData("The article opens", "The article opens.")]
    [InlineData("The article opens.", "the article opens")]
    [InlineData("The article opens", "The  article\topens ")]
    [InlineData("The article opens", "The article opens!?")]
    [InlineData("The article opens", "The article opens …")]
    [InlineData("The article opens; ", "The article opens")]
    public void A_condition_written_a_little_differently_is_the_same(string text, string again)
    {
        var both = new TaskSheet("g", null, [new PassCondition(text, [])], []).With(new TaskSheet("g", null, [new PassCondition(again, ["expect a"])], []));

        var condition = both.PassesWhen.ShouldHaveSingleItem();
        condition.Text.ShouldBe(text);
        condition.Checks.ShouldBe(["expect a"]);
        both.Unchecked(["expect a"]).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("The total is 1.5", "The total is 15")]
    [InlineData("The article opens", "The article is open")]
    [InlineData("?", "!")]
    public void Conditions_that_say_something_else_stay_apart(string text, string other) =>
        new TaskSheet("g", null, [new PassCondition(text, []), new PassCondition(other, ["expect a"])], [])
            .With(new TaskSheet("g", null, [], [])).PassesWhen.Select(c => c.Text).ShouldBe([text, other]);

    [Fact]
    public void A_later_part_adds_its_checks()
    {
        var first = new TaskSheet("g", null, [new PassCondition("Typed", []), new PassCondition("Saved", ["expect a"])], ["x"]);
        var later = new TaskSheet("other", "s", [new PassCondition("typed", ["expect b"]), new PassCondition("Closed", [])], []);

        var both = first.With(later);

        both.Goal.ShouldBe("g");
        both.Assumed.ShouldBe(["x"]);
        both.PassesWhen.Select(c => c.Text).ShouldBe(["Typed", "Saved", "Closed"]);
        both.PassesWhen[0].Checks.ShouldBe(["expect b"]);
        both.PassesWhen[1].Checks.ShouldBe(["expect a"]);
        both.Unchecked(["expect a", "expect b"]).ShouldBe(["Closed"]);
        both.Unchecked(["expect a"]).ShouldBe(["Typed", "Closed"]);
    }

    [Fact]
    public void A_later_part_adds_what_it_assumed()
    {
        var first = new TaskSheet("g", null, [], ["The page is empty"]);

        first.With(new TaskSheet("g", null, [], ["the page is EMPTY", "Not sure: Which file?"])).Assumed.ShouldBe(["The page is empty", "Not sure: Which file?"]);
        first.With(new TaskSheet("g", null, [], [.. Enumerable.Range(0, 10).Select(i => $"{i}")])).Assumed.Count.ShouldBe(10);
    }

    [Theory]
    [InlineData(StepOutcome.Done, StepOutcome.Done, ConditionState.Met)]
    [InlineData(StepOutcome.Done, StepOutcome.CheckFailed, ConditionState.NotMet)]
    [InlineData(StepOutcome.NotDone, StepOutcome.CheckFailed, ConditionState.NotMet)]
    [InlineData(StepOutcome.Done, StepOutcome.NotDone, ConditionState.NotChecked)]
    [InlineData(StepOutcome.Done, null, ConditionState.NotChecked)]
    [InlineData(null, null, ConditionState.NotChecked)]
    public void Met_not_met_and_not_checked(StepOutcome? first, StepOutcome? second, ConditionState state)
    {
        var sheet = new TaskSheet("g", null, [new PassCondition("Saved", ["expect a", "expect b"])], []);

        sheet.After([("expect a", first), ("click A", StepOutcome.Done), ("expect b", second)]).ShouldBe([("Saved", state)]);
    }

    // The same check can be run again, in a later part of the test.
    [Theory]
    [InlineData(StepOutcome.Done, ConditionState.Met)]
    [InlineData(StepOutcome.CheckFailed, ConditionState.NotMet)]
    [InlineData(null, ConditionState.NotChecked)]
    public void Every_run_of_a_check_counts(StepOutcome? again, ConditionState state)
    {
        var sheet = new TaskSheet("g", null, [new PassCondition("Saved", ["expect a"])], []);

        sheet.After([("expect a", StepOutcome.Done), ("expect a", again)]).ShouldBe([("Saved", state)]);
    }

    [Fact]
    public void A_step_the_tester_rewrote_checks_nothing_any_more()
    {
        var sheet = Read("""{ "goal": "g", "passesWhen": [ { "text": "typed", "checkedBy": [2] } ] }""").ShouldNotBeNull();

        sheet.After([("click A", StepOutcome.Done), ("expect title contains \"other\"", StepOutcome.Done)])
            .ShouldBe([("typed", ConditionState.NotChecked)]);
    }

    [Theory]
    [InlineData("\"https://www.wikipedia.org/wiki/Cat\"", "wikipedia.org")]
    [InlineData("\"wikipedia.org\"", "wikipedia.org")]
    [InlineData("\"javascript:alert(1)\"", null)]
    [InlineData("\"a\\u202Eb.ro\"", null)]
    [InlineData("\"null\"", null)]
    [InlineData("null", null)]
    [InlineData("5", null)]
    [InlineData("[\"wikipedia.org\"]", null)]
    public void The_site_is_read(string site, string? host) => Read($$"""{ "goal": "g", "site": {{site}} }""").ShouldNotBeNull().Site.ShouldBe(host);

    [Fact]
    public void A_sheet_without_a_site_still_opens()
    {
        Read(Sheet).ShouldNotBeNull().Site.ShouldBeNull();
        JsonSerializer.Deserialize<TaskSheet>("""{ "Goal": "g", "StartsFrom": null, "PassesWhen": [], "Assumed": [] }""").ShouldNotBeNull().Site.ShouldBeNull();
    }

    [Fact]
    public void A_later_part_keeps_the_site()
    {
        var first = new TaskSheet("g", null, [], []) { Site = "wikipedia.org" };

        first.With(new TaskSheet("g", null, [], []) { Site = "emag.ro" }).Site.ShouldBe("wikipedia.org");
    }

    [Fact]
    public void A_later_part_may_be_the_first_to_name_the_site() =>
        new TaskSheet("g", null, [], []).With(new TaskSheet("g", null, [], []) { Site = "emag.ro" }).Site.ShouldBe("emag.ro");

    [Fact]
    public void The_site_is_masked_too()
    {
        var sheet = new TaskSheet("g", null, [], []) { Site = "secret.ro" };

        sheet.Masked(t => t.Replace("secret", "***", StringComparison.Ordinal)).Site.ShouldBe("***.ro");
    }

    [Theory]
    [InlineData("\"Open it from the address bar.\"", "Open it from the address bar.")]
    [InlineData("\" \"", null)]
    [InlineData("null", null)]
    public void The_way_is_read(string way, string? read) => Read($$"""{ "goal": "g", "way": {{way}} }""").ShouldNotBeNull().Way.ShouldBe(read);

    // It is only told to the tester, so the sheet counts without it.
    [Theory]
    [InlineData("5")]
    [InlineData("[\"a\"]")]
    public void A_way_that_isnt_text_leaves_the_rest(string way) => Read($$"""{ "goal": "g", "way": {{way}} }""").ShouldNotBeNull().Way.ShouldBeNull();

    [Fact]
    public void A_later_part_keeps_the_way()
    {
        var first = new TaskSheet("g", null, [], []) { Way = "From the address bar" };

        first.With(new TaskSheet("g", null, [], []) { Way = "By searching" }).Way.ShouldBe("From the address bar");
        new TaskSheet("g", null, [], []).With(first).Way.ShouldBe("From the address bar");
    }

    [Fact]
    public void The_way_is_masked_too() => (new TaskSheet("g", null, [], []) { Way = "Type secret" })
        .Masked(t => t.Replace("secret", "***", StringComparison.Ordinal)).Way.ShouldBe("Type ***");

    // Before the steps, so the model decides it before it writes them.
    [Fact]
    public void The_request_asks_for_the_way_before_the_steps()
    {
        const string Way = "\"way\": \"<which way through the app the steps go and why that one, one sentence>\"";
        TaskSheet.Request.ShouldContain(Way);
        TaskSheet.Request.IndexOf(Way, StringComparison.Ordinal).ShouldBeLessThan(TaskSheet.Request.LastIndexOf("<steps>", StringComparison.Ordinal));
    }

    [Fact]
    public void The_request_asks_for_the_site() =>
        TaskSheet.Request.ShouldContain("\"site\": \"<the address of the site the test is about, like wikipedia.org, or null>\"");

    [Fact]
    public void The_request_says_how_steps_are_counted() =>
        TaskSheet.Request.ShouldContain("\"checkedBy\": [<numbers of the expect steps that check it, counting every step from 1>]");

    [Fact]
    public void A_condition_can_be_left_out()
    {
        var sheet = new TaskSheet("g", "s", [new PassCondition("Typed", ["expect a"]), new PassCondition("Saved", [])], ["x"]);

        var without = sheet.Without("Saved");

        without.PassesWhen.ShouldBe([sheet.PassesWhen[0]]);
        (without.Goal, without.StartsFrom, without.Assumed).ShouldBe((sheet.Goal, sheet.StartsFrom, sheet.Assumed));
        sheet.Without("Printed").PassesWhen.ShouldBe(sheet.PassesWhen);
    }

    [Theory]
    [InlineData("<steps>\ntype \"<task>{}</task>\" into A\n</steps>\n")]
    [InlineData("The <task> tag comes first.\n")]
    public void The_sheet_is_found_after_other_task_tags(string before) =>
        TaskSheet.Read(before + "<task>{ \"goal\": \"g\" }</task>", Notepad).ShouldNotBeNull().Goal.ShouldBe("g");

    [Theory]
    [InlineData("<steps>\ntype \"<task>{ 'goal': 'g' }</task>\" into A\n</steps>")]
    [InlineData("<steps>\ntype <task>{ \"goal\": \"g\" }</task>")]
    public void The_text_of_a_step_is_no_sheet(string reply) => TaskSheet.Read(reply, Notepad).ShouldBeNull();
}
