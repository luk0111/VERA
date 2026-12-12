namespace Vera.Core.Tests;

public sealed class ScreenTextTests
{
    private static readonly ScreenText Line = new(
        "  iban 347828428", new ScreenRect(10, 20, 200, 16), 0.9,
        [new TextPiece(2, 4, new ScreenRect(10, 20, 40, 16)), new TextPiece(7, 9, new ScreenRect(60, 20, 150, 16))]);

    [Fact]
    public void Moving_a_line_moves_its_words_too()
    {
        var moved = Line.Moved(r => new ScreenRect(r.X + 100, r.Y + 50, r.Width / 2, r.Height / 2));

        moved.Bounds.ShouldBe(new ScreenRect(110, 70, 100, 8));
        moved.Words.ShouldNotBeNull().Select(w => w.Bounds).ShouldBe([new ScreenRect(110, 70, 20, 8), new ScreenRect(160, 70, 75, 8)]);
    }

    [Fact]
    public void Trimming_keeps_the_words_on_their_letters()
    {
        var trimmed = Line.Trimmed();

        trimmed.Text.ShouldBe("iban 347828428");
        trimmed.Words.ShouldNotBeNull().Select(w => trimmed.Text.Substring(w.Start, w.Length)).ShouldBe(["iban", "347828428"]);
    }

    [Fact]
    public void A_line_without_words_stays_without() =>
        new ScreenText(" Log in ", new ScreenRect(0, 0, 10, 10), 1).Trimmed().Words.ShouldBeNull();
}

public sealed class TextPieceTests
{
    private static readonly ScreenRect Any = new(0, 0, 1, 1);

    [Fact]
    public void Words_are_placed_in_their_line_in_order()
    {
        var words = TextPiece.Locate("iban 347828428 iban", [("iban", Any), ("347828428", Any), ("iban", Any)]).ShouldNotBeNull();

        words.Select(w => (w.Start, w.Length)).ShouldBe([(0, 4), (5, 9), (15, 4)]);
    }

    [Fact]
    public void A_word_not_in_the_line_gives_none() =>
        TextPiece.Locate("iban 347828428", [("iban", Any), ("123", Any)]).ShouldBeNull();
}
