using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

using SkiaSharp;

namespace Vera.Application.Tests;

/// <summary>The page a tester sends to somebody without VERA.</summary>
public sealed partial class TestReportTests : IDisposable
{
    private const string Script = "<script>alert(1)</script>";

    private static readonly DateTimeOffset When = new(2026, 12, 23, 18, 40, 0, TimeSpan.FromHours(2));

    private readonly string _folder = Directory.CreateTempSubdirectory("vera-report-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Everything_the_tester_needs_is_in_it()
    {
        var page = Page(Test(
            new PastStep("click Insert", "Done", "Clicked the button Insert.", Picture()) { Detour = "Insert was hidden, so VERA opened the menu." },
            new PastStep("expect the rectangle", "CheckFailed", "There is no rectangle.", Picture()),
            new PastStep("click Save", "NotDone", "VERA didn't find Save.", null),
            new PastStep("click Close", null, null, null)) with
        {
            Title = "Rectangle",
            Verdict = "Failed",
            Sheet = Sheet(("A rectangle is shown", "expect the rectangle"), ("The menu opens", "click Insert"), ("It is blue", "expect blue")),
        });

        var text = Text(page);
        text.ShouldContain("Rectangle");
        text.ShouldContain("Insert a rectangle");
        text.ShouldContain("Word");
        text.ShouldNotContain("word.exe");
        text.ShouldContain("23 Dec 2026, 18:40 UTC+02:00");
        text.ShouldContain("Word didn't do what you expected.");
        text.ShouldContain("Clicked the button Insert.");
        text.ShouldContain("Insert was hidden, so VERA opened the menu.");
        text.ShouldContain("There is no rectangle.");
        text.ShouldContain("VERA didn't find Save.");
        Labels(page).ShouldBe([
            ("Not met", "problem"), ("Met", "done"), ("Not checked", "unfinished"),
            ("Done", "done"), ("Problem", "problem"), ("Couldn't be done", "unfinished"), ("Not run", "quiet")]);
        Classed(page, "text").ShouldBe(["1. click Insert", "2. expect the rectangle", "3. click Save", "4. click Close"]);
        page.Descendants("img").Count().ShouldBe(2);
        page.Descendants("title").Single().Value.ShouldBe("VERA test report: Rectangle");
    }

    // Messages as StepRunner writes them.
    [Theory]
    [InlineData("clicked button \"Search\" (element 3)", null, "Clicked button \"Search\"")]
    [InlineData("typed into field \"Search\" (element 1)", null, "Typed into field \"Search\"")]
    [InlineData("dragged link \"Results for cats\" (element 3) to field \"Search\" (element 1)", null, "Dragged link \"Results for cats\" to field \"Search\"")]
    [InlineData("scrolled down 3 in link \"Results for cats\" (element 3)", null, "Scrolled down 3 in link \"Results for cats\"")]
    [InlineData("found button \"Save\" after scrolling down twice (element 12)", null, "Found button \"Save\" after scrolling down twice")]
    [InlineData("button \"Search\" is shown", null, "Button \"Search\" is shown")]
    [InlineData("\"Saved\" is shown", null, "\"Saved\" is shown")]
    [InlineData("clicked button \"Row \\\"A\\\" (element 7)\" (element 3)", null, "Clicked button \"Row \\\"A\\\" (element 7)\"")]
    [InlineData(
        "typed into field \"Filter products\" (element 5). Typing into field \"Search\" did nothing, so VERA used this place.",
        "Typing into field \"Search\" did nothing, so VERA used field \"Filter products\".",
        "Typed into field \"Filter products\"")]
    [InlineData(
        "pressed enter. The site didn't open from the field its address was typed into, so VERA typed it into the address bar.",
        "The site didn't open from the first field, so VERA opened it from the address bar.",
        "Pressed enter")]
    [InlineData("clicked button \"Small\" (element 2)", "What VERA clicked looks greyed out, so the click may have done nothing.", "Clicked button \"Small\"")]
    public void A_step_says_what_it_did_in_plain_words(string message, string? detour, string said)
    {
        var page = Page(Test(new PastStep("click it", "Done", message, null) { Detour = detour }));

        page.Descendants("p").Where(p => Classes(p).Contains("said")).Select(p => p.Value).ShouldBe(detour is null ? [said] : [said, detour]);
    }

    [Theory]
    [InlineData("Passed", false, "Passed", "Word did what you expected.", "done")]
    [InlineData("Failed", false, "Found a problem", "It closed.", "problem")]
    [InlineData("Inconclusive", false, "VERA couldn't finish", "It closed. This doesn't mean Word is broken.", "unfinished")]
    [InlineData("Inconclusive", true, "You stopped the test", "VERA did 1 of 1 steps before that.", "stopped")]
    public void It_says_how_the_test_ended_as_the_result_does(string verdict, bool stopped, string headline, string details, string look)
    {
        var page = Page(Test(new PastStep("click Insert", "Done", null, null)) with { Verdict = verdict, StoppedByTester = stopped, Problem = "It closed." });

        var box = page.Descendants("div").Single(d => Classes(d).Contains("ending"));
        box.Elements("p").Select(p => p.Value).ShouldBe([headline, details]);
        Classes(box).ShouldBe(["ending", look]);
    }

    [Fact]
    public void Text_cant_become_html()
    {
        const string Quoted = "\"><img src=x onerror='alert(1)'>" + Script;
        var step = new PastStep(Quoted, "Done", Quoted, null) { Detour = Quoted };
        var test = new PastTest(Quoted, Quoted, When, "Inconclusive", [step], false, Problem: Quoted, Sheet: Sheet((Quoted, Quoted)));

        foreach (var html in (string[])[Html([test]), Html([test with { Title = Quoted }, test], [(Quoted, Quoted)])])
        {
            html.ShouldNotContain("<script", Case.Insensitive);
            html.ShouldNotContain("<img");
            html.ShouldNotContain("\">&lt;img src=x onerror='");

            // Still there to read, as the text it is.
            Text(Parse(html)).ShouldContain(Script);
        }
    }

    [Fact]
    public void Nothing_is_loaded_from_elsewhere()
    {
        var html = Html([Test(new PastStep("click Insert", "Done", null, Picture())), Test()], [("Other", "It isn't open.")]);

        foreach (var loads in (string[])["src=\"http", "href=\"http", "<link", "<script", "url(", "@import", "http://", "https://"])
        {
            html.ShouldNotContain(loads, Case.Insensitive);
        }

        // A browser is told so too.
        html.ShouldContain("default-src 'none'");
    }

    [Theory]
    [InlineData(3000, 1500, 1400, 700)]
    [InlineData(1400, 900, 1400, 900)]
    [InlineData(300, 200, 300, 200)]
    public void A_big_picture_is_made_smaller(int width, int height, int newWidth, int newHeight)
    {
        var page = Page(Test(new PastStep("click Insert", "Done", null, Picture(width, height))));

        using var shown = Shown(page);
        (shown.Width, shown.Height).ShouldBe((newWidth, newHeight));
        var img = page.Descendants("img").Single();
        ((int)img.Attribute("width")!, (int)img.Attribute("height")!).ShouldBe((newWidth, newHeight));
    }

    // As a Mac's window is, with its round corners.
    [Fact]
    public void What_a_picture_lets_through_is_white()
    {
        var path = Picture(40, 40, SKColors.Transparent);

        using var shown = Shown(Page(Test(new PastStep("click Insert", "Done", null, path))));

        shown.GetPixel(5, 5).ShouldBe(SKColors.White);
    }

    [Fact]
    public void A_missing_picture_is_said()
    {
        var broken = Path.Combine(_folder, "broken.png");
        File.WriteAllText(broken, "not a picture");

        var page = Page(Test(
            new PastStep("click 1", "Done", null, null),
            new PastStep("click 2", "Done", null, Path.Combine(_folder, "gone", "02.png")),
            new PastStep("click 3", "Done", null, broken),
            new PastStep("click 4", "Done", null, ""),
            new PastStep("click 5", "Done", null, Picture()),
            new PastStep("click 6", null, null, null)));

        // The last one didn't run: there is no picture to miss.
        Classed(page, "none").ShouldBe(["No picture", "No picture", "No picture", "No picture"]);
        page.Descendants("img").ShouldHaveSingleItem().Ancestors("li").Single().Value.ShouldContain("click 5");
    }

    [Fact]
    public void The_conversation_is_never_in_it()
    {
        var test = Test(new PastStep("click Insert", "Done", null, null)) with
        {
            Talk = [new TalkLine(false, "my boss is annoying", When), new TalkLine(true, "I see", When)],
        };

        foreach (var html in (string[])[Html([test]), Html([test, test])])
        {
            html.ShouldNotContain("annoying");
            html.ShouldNotContain("I see");
        }
    }

    [Fact]
    public void Several_tests_have_a_list_on_top()
    {
        var page = Page(
            [Test() with { Title = "First" }, Test() with { Title = "Second", Verdict = "Failed" }, Test() with { Title = "Third" }],
            [("Fourth", "Excel isn't open.")]);

        page.Descendants("h1").Single().Value.ShouldBe("2 of 4 passed");
        page.Descendants("title").Single().Value.ShouldBe("VERA test report: 2 of 4 passed");
        var list = page.Descendants("table").Single();
        list.Descendants("a").Select(a => a.Value).ShouldBe(["First", "Second", "Third"]);
        list.Descendants("span").Select(s => s.Value).ShouldBe(["Passed", "Found a problem", "Passed", "Not run"]);
        list.Value.ShouldContain("Fourth");
        list.Value.ShouldContain("Excel isn't open.");

        // Each link leads to its test, and no place is there twice.
        var tests = page.Descendants("section").ToList();
        tests.Select(t => t.Element("h2")!.Value).ShouldBe(["First", "Second", "Third"]);
        list.Descendants("a").Select(a => (string)a.Attribute("href")!).ShouldBe(tests.Select(t => $"#{(string)t.Attribute("id")!}"));
        page.Descendants().Attributes("id").Select(i => i.Value).ShouldBeUnique();
    }

    [Fact]
    public void One_test_has_no_list_unless_another_didnt_run()
    {
        Page(Test()).Descendants("table").ShouldBeEmpty();
        Page([Test()], [("Other", "It isn't open.")]).Descendants("table").ShouldHaveSingleItem();

        var none = Page([], [("Other", "It isn't open.")]);
        none.Descendants("h1").Single().Value.ShouldBe("0 of 1 passed");
        none.Descendants("section").ShouldBeEmpty();
    }

    [Fact]
    public void What_was_tested_is_said_once()
    {
        Text(Page(Test())).Split("Insert a rectangle").Length.ShouldBe(3, "the title of the page and of the test");

        // A long one is hard to read as a title, so all of it is below too.
        var name = string.Join(' ', Enumerable.Repeat("Insert a rectangle", 100));
        Page(Test() with { Name = name }).Descendants("dd").Select(d => d.Value).ShouldContain(name);
    }

    [Fact]
    public void A_long_name_is_cut_only_in_the_list()
    {
        var html = Html([Test(), Test()]);

        html.ShouldContain("td .name { display: -webkit-box;");
        html.ShouldNotContain("\n.name {");
        Regex.Count(html, "line-clamp").ShouldBe(1);
    }

    [Fact]
    public void Odd_characters_leave_a_page_that_opens()
    {
        const string Odd = "a\0b\u001b[31mc\ud800d\udc00e\u0085\nșț 🎉";
        var html = Html([Test(new PastStep(Odd, Odd, Odd, Odd) { Detour = Odd }) with { Name = Odd, App = Odd, Title = Odd, Problem = Odd, Verdict = Odd }], [(Odd, Odd)]);

        // The reader refuses a control character and half a sign.
        Text(Parse(html)).ShouldContain("șț 🎉");
        Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(html)).ShouldBe(html);
    }

    [Fact]
    public void Its_file_takes_the_place_of_the_one_before()
    {
        var path = Path.Combine(_folder, "report.html");
        File.WriteAllText(path, "old");

        TestReport.Save(path, [Test()], ct: TestContext.Current.CancellationToken);

        File.ReadAllText(path).ShouldBe(Html([Test()]));
        Directory.GetFiles(_folder).ShouldBe([path]);

        // A mark before the first tag is one more thing a program can trip over.
        File.ReadAllBytes(path)[0].ShouldBe((byte)'<');
    }

    [Fact]
    public void A_report_that_fails_leaves_the_file_before_and_no_half_one()
    {
        var path = Path.Combine(_folder, "report.html");
        File.WriteAllText(path, "old");

        // Half way: the steps of the second test can't be written.
        Should.Throw<NullReferenceException>(() => TestReport.Save(path, [Test(), Test() with { Steps = null! }], ct: TestContext.Current.CancellationToken));

        File.ReadAllText(path).ShouldBe("old");
        Directory.GetFiles(_folder).ShouldBe([path]);
    }

    [Fact]
    public void Writing_stops_between_two_pictures()
    {
        using var closing = new CancellationTokenSource();
        using var to = new CancelAtPicture(closing);
        var test = Test(new PastStep("click 1", "Done", null, Picture()), new PastStep("click 2", "Done", null, Picture()));

        Should.Throw<OperationCanceledException>(() => TestReport.Write(to, [test], null, closing.Token));

        Regex.Count(to.ToString(), "<img").ShouldBe(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_report_that_is_stopped_leaves_no_file_of_its_own(bool wasThere)
    {
        var path = Path.Combine(_folder, "report.html");
        if (wasThere)
        {
            File.WriteAllText(path, "old");
        }

        Should.Throw<OperationCanceledException>(() => TestReport.Save(path, [Test()], null, new CancellationToken(canceled: true)));

        Directory.GetFiles(_folder).ShouldBe(wasThere ? [path] : []);
        (wasThere ? File.ReadAllText(path) : "old").ShouldBe("old");
    }

    private sealed class CancelAtPicture(CancellationTokenSource closing) : StringWriter(CultureInfo.InvariantCulture)
    {
        public override void Write(string? value)
        {
            base.Write(value);
            if (value?.Contains("<img", StringComparison.Ordinal) == true)
            {
                closing.Cancel();
            }
        }
    }

    private static PastTest Test(params PastStep[] steps) => new("Insert a rectangle", "word.exe", When, "Passed", steps, ProposedByVera: true);

    private static TaskSheet Sheet(params (string Text, string Check)[] conditions) =>
        new("A rectangle", null, [.. conditions.Select(c => new PassCondition(c.Text, [c.Check]))], []);

    private static string Html(IReadOnlyList<PastTest> tests, IReadOnlyList<(string, string)>? notRun = null)
    {
        using var to = new StringWriter(CultureInfo.InvariantCulture);
        TestReport.Write(to, tests, notRun, TestContext.Current.CancellationToken);
        return to.ToString();
    }

    private static XDocument Page(params PastTest[] tests) => Page(tests, null);

    private static XDocument Page(IReadOnlyList<PastTest> tests, IReadOnlyList<(string, string)>? notRun) => Parse(Html(tests, notRun));

    // Stricter than a browser: a tag left open or a text that isn't encoded fails.
    private static XDocument Parse(string html)
    {
        using var reader = XmlReader.Create(new StringReader(html), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static string Text(XDocument page) => page.Root!.Value;

    private static string[] Classes(XElement element) => ((string?)element.Attribute("class") ?? "").Split(' ');

    private static IEnumerable<string> Classed(XDocument page, string name) => page.Descendants().Where(e => Classes(e).Contains(name)).Select(e => e.Value);

    private static IEnumerable<(string Text, string Look)> Labels(XDocument page) =>
        page.Descendants("span").Where(s => Classes(s) is ["label", _]).Select(s => (s.Value, Classes(s)[1]));

    private static SKBitmap Shown(XDocument page)
    {
        var data = JpegData().Match((string)page.Descendants("img").Single().Attribute("src")!);
        data.Success.ShouldBeTrue();
        return SKBitmap.Decode(Convert.FromBase64String(data.Groups[1].Value));
    }

    private string Picture(int width = 60, int height = 40, SKColor? color = null)
    {
        var path = Path.Combine(_folder, $"{Guid.NewGuid():N}.png");
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(color ?? SKColors.SteelBlue);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, png.ToArray());
        return path;
    }

    [GeneratedRegex("^data:image/jpeg;base64,([A-Za-z0-9+/=]+)$")]
    private static partial Regex JpegData();
}
