using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

using SkiaSharp;

namespace Vera.Application;

/// <summary>Tests that ran, as one HTML page that opens anywhere.</summary>
public static partial class TestReport
{
    private const int WidestPicture = 1400;
    private const int PictureQuality = 85;

    // A multiple of 3, so the parts of a picture fit together as base64.
    private const int PicturePart = 3 * 16 * 1024;

    // A longer name is hard to read as a title, so all of it is said below too.
    private const int LongName = 100;

    // The app's light colors. Nothing in here may load anything.
    private const string Style = """
        :root { color-scheme: light; }
        * { box-sizing: border-box; }
        body { margin: 0; background: #ffffff; color: #14213d; font: 16px/1.5 system-ui, -apple-system, "Segoe UI", Roboto, "Helvetica Neue", Arial, sans-serif; overflow-wrap: anywhere; }
        main { max-width: 940px; margin: 0 auto; padding: 28px 24px 56px; }
        p, h1, h2, h3, dl, dd, ol, table { margin: 0; padding: 0; }
        .brand { font-weight: 700; padding-bottom: 12px; border-bottom: 3px solid #fca311; margin-bottom: 24px; }
        .brand span { font-weight: 400; margin-left: 10px; }
        h1, h2.name { font-size: 26px; line-height: 1.25; font-weight: 700; }
        td .name { display: -webkit-box; -webkit-box-orient: vertical; -webkit-line-clamp: 3; overflow: hidden; }
        .part { font-size: 17px; font-weight: 700; margin: 28px 0 10px; }
        .ending { margin: 16px 0 20px; padding: 14px 16px; border: 1px solid #e5e5e5; border-left-width: 6px; }
        .ending .headline { font-size: 19px; font-weight: 700; }
        .done { background: #e6f6ea; border-color: #1a7f37; }
        .problem { background: #ffebe9; border-color: #cf222e; }
        .unfinished { background: #fff4dc; border-color: #8a5a00; }
        dl { display: grid; grid-template-columns: max-content 1fr; gap: 6px 18px; }
        dt, .quiet, .none { color: #59636e; }
        dd, .said { white-space: pre-line; }
        .label { flex: none; align-self: flex-start; font-size: 13px; font-weight: 700; line-height: 1.4; padding: 2px 8px; border: 1px solid #e5e5e5; white-space: nowrap; }
        .label.done { color: #1a7f37; border-color: #1a7f37; }
        .label.problem { color: #cf222e; border-color: #cf222e; }
        .label.unfinished { color: #8a5a00; border-color: #8a5a00; }
        ol { list-style: none; }
        li { padding: 14px 0; border-top: 1px solid #e5e5e5; }
        .row { display: flex; gap: 16px; justify-content: space-between; }
        .steps .text { font-weight: 600; }
        .said { margin-top: 4px; }
        .detour { color: #8a5a00; }
        img { display: block; max-width: 100%; width: auto; height: auto; margin-top: 12px; border: 1px solid #e5e5e5; }
        .none { margin-top: 12px; padding: 18px; border: 1px dashed #e5e5e5; text-align: center; }
        table { width: 100%; border-collapse: collapse; margin-top: 20px; }
        td { padding: 12px 0; border-top: 1px solid #e5e5e5; border-bottom: 1px solid #e5e5e5; vertical-align: top; }
        td:last-child { width: 1%; padding-left: 16px; text-align: right; }
        td .label { display: inline-block; }
        a { color: #14213d; font-weight: 600; text-decoration-color: #fca311; text-decoration-thickness: 2px; text-underline-offset: 3px; }
        .test + .test, table + .test { margin-top: 56px; padding-top: 28px; border-top: 3px solid #fca311; }
        @media (max-width: 560px) {
          main { padding: 18px 16px 40px; }
          h1, h2.name { font-size: 21px; }
          dl { display: block; }
          dd { margin-bottom: 8px; }
        }
        @media print {
          @page { margin: 14mm; }
          * { -webkit-print-color-adjust: exact; print-color-adjust: exact; }
          body { font-size: 11pt; }
          main { max-width: none; padding: 0; }
          .test + .test, table + .test { break-before: page; margin-top: 0; padding-top: 0; border-top: 0; }
          li, tr, .ending { break-inside: avoid; }
          .part { break-after: avoid; }
          img { max-height: 165mm; }
        }
        """;

    /// <param name="notRun">Tests of a row that didn't run, with the reason.</param>
    /// <param name="ct">Stops the writing between two pictures.</param>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    public static void Write(TextWriter to, IReadOnlyList<PastTest> tests, IReadOnlyList<(string Name, string Why)>? notRun = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(tests);
        notRun ??= [];
        var isRow = tests.Count + notRun.Count != 1 || tests.Count == 0;
        var name = isRow ? $"{tests.Count(t => EndingOf.Test(t) == Ending.Passed)} of {tests.Count + notRun.Count} passed" : tests[0].Shown;
        to.Write($"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8" />
            <meta name="viewport" content="width=device-width, initial-scale=1" />
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'" />
            <title>VERA test report: {Encoded(name)}</title>
            <style>
            {Style}
            </style>
            </head>
            <body>
            <main>
            <p class="brand">VERA<span>Test report</span></p>
            <h1 class="name">{Encoded(name)}</h1>

            """);
        if (isRow)
        {
            WriteList(to, tests, notRun);
        }

        for (var i = 0; i < tests.Count; i++)
        {
            WriteTest(to, tests[i], i + 1, isRow, ct);
        }

        // One that was stopped during its last picture must not take the place of a file either.
        ct.ThrowIfCancellationRequested();
        to.Write("</main>\n</body>\n</html>\n");
    }

    /// <summary>The same as a file. One that is there is written over, and stays as it was when this fails.</summary>
    /// <exception cref="IOException">The file couldn't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file can't be written to.</exception>
    public static void Save(string path, IReadOnlyList<PastTest> tests, IReadOnlyList<(string Name, string Why)>? notRun = null, CancellationToken ct = default) => WholeFile.Write(path, stream =>
    {
        using var to = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true);
        Write(to, tests, notRun, ct);
    });

    private static void WriteList(TextWriter to, IReadOnlyList<PastTest> tests, IReadOnlyList<(string Name, string Why)> notRun)
    {
        to.Write("<table>\n");
        for (var i = 0; i < tests.Count; i++)
        {
            var ending = EndingOf.Test(tests[i]);
            Row($"<a class=\"name\" href=\"#test-{i + 1}\">{Encoded(tests[i].Shown)}</a>", AppNames.Shown(tests[i].App), Label(EndingOf.Headline(ending), Look(ending)));
        }

        foreach (var (name, why) in notRun)
        {
            Row($"<p class=\"name\">{Encoded(name)}</p>", why, Label("Not run", "quiet"));
        }

        to.Write("</table>\n");

        void Row(string name, string details, string label) =>
            to.Write($"<tr><td>{name}<p class=\"quiet\">{Encoded(details)}</p></td><td>{label}</td></tr>\n");
    }

    private static void WriteTest(TextWriter to, PastTest test, int number, bool isInRow, CancellationToken ct)
    {
        var ending = EndingOf.Test(test);
        to.Write($"<section class=\"test\" id=\"test-{number}\">\n");
        if (isInRow)
        {
            to.Write($"<h2 class=\"name\">{Encoded(test.Shown)}</h2>\n");
        }

        to.Write($"""
            <div class="ending {Look(ending)}"><p class="headline">{Encoded(EndingOf.Headline(ending))}</p><p>{Encoded(EndingOf.Details(test))}</p></div>
            <dl>
            <dt>App</dt><dd>{Encoded(AppNames.Shown(test.App))}</dd>
            <dt>When</dt><dd>{test.When.ToString("d MMM yyyy, HH:mm 'UTC'zzz", CultureInfo.InvariantCulture)}</dd>

            """);
        if (test.Shown != test.Name || test.Name.Length > LongName)
        {
            to.Write($"<dt>What was tested</dt><dd>{Encoded(test.Name)}</dd>\n");
        }

        to.Write("</dl>\n");
        var part = isInRow ? "h3" : "h2";
        if (test.Sheet is { PassesWhen.Count: > 0 } sheet)
        {
            to.Write($"<{part} class=\"part\">Passes when</{part}>\n<ol>\n");
            foreach (var (text, state) in sheet.After(test.Steps.Select(s => (s.Text, ResultOf.Step(s)))))
            {
                to.Write($"<li class=\"row\"><p>{Encoded(text)}</p>{Label(state)}</li>\n");
            }

            to.Write("</ol>\n");
        }

        if (test.Steps.Count > 0)
        {
            to.Write($"<{part} class=\"part\">Steps</{part}>\n<ol class=\"steps\">\n");
            for (var i = 0; i < test.Steps.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                WriteStep(to, test.Steps[i], i + 1);
            }

            to.Write("</ol>\n");
        }

        to.Write("</section>\n");
    }

    private static void WriteStep(TextWriter to, PastStep step, int number)
    {
        var outcome = ResultOf.Step(step);
        to.Write($"<li><div class=\"row\"><p class=\"text\">{number}. {Encoded(step.Text)}</p>{Label(outcome)}</div>\n");
        if (!string.IsNullOrWhiteSpace(step.Message))
        {
            to.Write($"<p class=\"said\">{Encoded(Told(step.Message, step.Detour))}</p>\n");
        }

        if (!string.IsNullOrWhiteSpace(step.Detour))
        {
            to.Write($"<p class=\"said detour\">{Encoded(step.Detour)}</p>\n");
        }

        // A step that wasn't reached has none to miss.
        if (outcome is not null || step.Screenshot is not null)
        {
            WritePicture(to, step.Screenshot, number);
        }

        to.Write("</li>\n");
    }

    // A message is written for the run: the reader has no use for VERA's numbers, and what the detour below says is said once.
    // Messages of steps that are done stay, as nothing else says what a check found.
    private static string Told(string message, string? detour)
    {
        if (!string.IsNullOrWhiteSpace(detour))
        {
            message = SaidByDetour().Replace(message, "");
        }

        message = ElementNumber().Replace(message, "$1");
        return char.ToUpperInvariant(message[0]) + message[1..];
    }

    // What is quoted is from the tested app, and stays as it is.
    [GeneratedRegex("""("(?:[^"\\]|\\.)*")| \(element \d+\)""")]
    private static partial Regex ElementNumber();

    // The sentences StepRunner adds to a message when it sets a detour that says the same.
    [GeneratedRegex(@"\. (?:Typing into .+ did nothing, so VERA used this place|The site didn't open from the field its address was typed into, so VERA typed it into the address bar)\.$")]
    private static partial Regex SaidByDetour();

    // One picture in memory at a time: a row can have hundreds.
    private static void WritePicture(TextWriter to, string? path, int number)
    {
        using var jpeg = Jpeg(path, out var width, out var height);
        if (jpeg is null)
        {
            to.Write("<p class=\"none\">No picture</p>\n");
            return;
        }

        to.Write($"<img alt=\"What VERA saw at step {number}\" width=\"{width}\" height=\"{height}\" src=\"data:image/jpeg;base64,");
        for (var rest = jpeg.AsSpan(); rest.Length > 0; rest = rest[Math.Min(rest.Length, PicturePart)..])
        {
            to.Write(Convert.ToBase64String(rest[..Math.Min(rest.Length, PicturePart)]));
        }

        to.Write("\" />\n");
    }

    // The picture the result shows, as it was saved: what was covered then is covered here. Null when it can't be read.
    private static SKData? Jpeg(string? path, out int width, out int height)
    {
        (width, height) = (0, 0);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            // Another window may delete the test meanwhile.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var saved = SKBitmap.Decode(file);
            if (saved is null)
            {
                return null;
            }

            width = Math.Min(saved.Width, WidestPicture);
            height = Math.Max(1, (int)Math.Round((double)saved.Height * width / saved.Width, MidpointRounding.AwayFromZero));
            using var page = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
            using var canvas = new SKCanvas(page);
            using var image = SKImage.FromBitmap(saved);

            // A JPEG shows what is see-through as black.
            canvas.Clear(SKColors.White);
            canvas.DrawImage(image, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            return page.Encode(SKEncodedImageFormat.Jpeg, PictureQuality);
        }
#pragma warning disable CA1031 // Whatever is wrong with one picture, the rest of the report is still good.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    // As in the app: the words of a condition's and a step's result.
    private static string Label(ConditionState state) => Label(ResultOf.Condition(state), state switch
    {
        ConditionState.Met => "done",
        ConditionState.NotMet => "problem",
        _ => "unfinished",
    });

    private static string Label(StepOutcome? outcome) => outcome switch
    {
        null => Label("Not run", "quiet"),
        StepOutcome.Done => Label("Done", "done"),
        StepOutcome.CheckFailed => Label("Problem", "problem"),
        _ => Label("Couldn't be done", "unfinished"),
    };

    private static string Label(string text, string look) => $"<span class=\"label {look}\">{Encoded(text)}</span>";

    private static string Look(Ending ending) => ending switch
    {
        Ending.Passed => "done",
        Ending.Problem => "problem",
        Ending.Stopped => "stopped",
        _ => "unfinished",
    };

    // Every text goes through here. A control character has no place in a page; half a sign becomes the sign for one that is missing.
    private static string Encoded(string text) => WebUtility.HtmlEncode(string.Concat(text.Where(c => !char.IsControl(c) || c is '\n' or '\t')));
}
