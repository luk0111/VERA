using Vera.Core;

namespace Vera.Vision.Tests;

/// <summary>One picture is covered up to three times in a step; what is on it needs to be looked for only once.</summary>
public sealed class SamePictureTests
{
    private static readonly byte[] First = [1, 2, 3];
    private static readonly byte[] Second = [1, 2, 4];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_text_of_the_same_picture_is_read_once()
    {
        var inner = new CountingReader();
        var reader = new SamePictureTextReader(inner);

        var a = await reader.ReadAsync(First, Ct);
        var b = await reader.ReadAsync(First.ToArray(), Ct);
        var other = await reader.ReadAsync(Second, Ct);

        b.ShouldBe(a);
        other.ShouldNotBe(a);
        inner.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task Only_a_few_pictures_are_remembered()
    {
        var inner = new CountingReader();
        var reader = new SamePictureTextReader(inner);

        for (byte i = 0; i < 10; i++)
        {
            await reader.ReadAsync(new[] { i }, Ct);
        }

        await reader.ReadAsync(new byte[] { 9 }, Ct);
        inner.Calls.ShouldBe(10);
        await reader.ReadAsync(new byte[] { 0 }, Ct);
        inner.Calls.ShouldBe(11);
    }

    // A failure stops the picture from being sent; the next try must really read again.
    [Fact]
    public async Task A_failed_reading_is_not_remembered()
    {
        var inner = new CountingReader { FailFirst = true };
        var reader = new SamePictureTextReader(inner);

        await Should.ThrowAsync<InvalidOperationException>(() => reader.ReadAsync(First, Ct));

        (await reader.ReadAsync(First, Ct)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Faces_and_cards_are_looked_for_once_too()
    {
        var inner = new CountingFinder();
        var finder = new SamePictureFinder(inner);

        await finder.FindAsync(First, Ct);
        await finder.FindAsync(First, Ct);

        inner.Calls.ShouldBe(1);
    }

    private sealed class CountingReader : ITextReader
    {
        public int Calls { get; private set; }

        public bool FailFirst { get; init; }

        public Task<IReadOnlyList<ScreenText>> ReadAsync(ReadOnlyMemory<byte> png, CancellationToken ct)
        {
            Calls++;
            return FailFirst && Calls == 1
                ? throw new InvalidOperationException("No text recognition.")
                : Task.FromResult<IReadOnlyList<ScreenText>>([new ScreenText($"Reading {Calls}", new ScreenRect(0, 0, 10, 10), 1)]);
        }
    }

    private sealed class CountingFinder : IPictureFinder
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<FoundPicture>> FindAsync(ReadOnlyMemory<byte> png, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<FoundPicture>>([]);
        }
    }
}
