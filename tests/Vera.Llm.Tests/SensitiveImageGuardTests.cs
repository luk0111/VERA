using SkiaSharp;

using Vera.Core;
using Vera.Llm.Sensitive;

namespace Vera.Llm.Tests;

/// <summary>All numbers here are made up.</summary>
public sealed class SensitiveImageGuardTests
{
    private static readonly string[] NoWords = [];
    private static readonly SKColor Cover = SKColor.Parse("#14213D");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static byte[] WhitePng(int width = 300, int height = 100)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private sealed class FakeReader(Func<IReadOnlyList<ScreenText>> read) : ITextReader
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<ScreenText>> ReadAsync(ReadOnlyMemory<byte> png, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(read());
        }
    }

    [Fact]
    public async Task The_value_is_painted_over_and_the_rest_is_untouched()
    {
        var reader = new FakeReader(() => [new ScreenText("AWB: 1234567890", new ScreenRect(0, 0, 150, 20), 1)]);

        var result = await new SensitiveImageGuard(reader, NoWords).GuardAsync(WhitePng(), Ct);

        using var bitmap = SKBitmap.Decode(result.ToArray());
        bitmap.Width.ShouldBe(300);
        bitmap.Height.ShouldBe(100);
        bitmap.GetPixel(146, 2).ShouldBe(Cover);
        bitmap.GetPixel(10, 60).ShouldBe(SKColors.White);
        bitmap.GetPixel(10, 10).ShouldBe(SKColors.White);
    }

    [Fact]
    public async Task A_big_screenshot_is_read_smaller_and_covered_at_full_size()
    {
        (int Width, int Height) seen = default;
        var reader = new SizeReader(size =>
        {
            seen = size;
            // The value at the same place in the smaller picture: half size.
            return [new ScreenText("AWB: 1234567890", new ScreenRect(0, 0, 150, 20), 1)];
        });

        var result = await new SensitiveImageGuard(reader, NoWords).GuardAsync(WhitePng(5200, 200), Ct);

        Math.Max(seen.Width, seen.Height).ShouldBeLessThanOrEqualTo(SensitiveImageGuard.MaxReadSize);
        using var bitmap = SKBitmap.Decode(result.ToArray());
        bitmap.Width.ShouldBe(5200);
        bitmap.GetPixel(292, 4).ShouldBe(Cover);
        bitmap.GetPixel(310, 4).ShouldBe(SKColors.White);
    }

    private sealed class SizeReader(Func<(int Width, int Height), IReadOnlyList<ScreenText>> read) : ITextReader
    {
        public Task<IReadOnlyList<ScreenText>> ReadAsync(ReadOnlyMemory<byte> png, CancellationToken ct)
        {
            using var bitmap = SKBitmap.Decode(png.ToArray());
            return Task.FromResult(read((bitmap.Width, bitmap.Height)));
        }
    }

    [Fact]
    public async Task No_text_gives_back_the_same_bytes()
    {
        var png = WhitePng();
        var result = await new SensitiveImageGuard(new FakeReader(() => []), NoWords).GuardAsync(png, Ct);
        result.Span.SequenceEqual(png).ShouldBeTrue();
    }

    [Fact]
    public async Task Nothing_sensitive_gives_back_the_same_bytes()
    {
        var png = WhitePng();
        var reader = new FakeReader(() => [new ScreenText("Save", new ScreenRect(0, 0, 40, 20), 1)]);
        var result = await new SensitiveImageGuard(reader, NoWords).GuardAsync(png, Ct);
        result.Span.SequenceEqual(png).ShouldBeTrue();
    }

    [Fact]
    public async Task A_reader_that_fails_stops_with_a_clear_message()
    {
        var reader = new FakeReader(() => throw new InvalidOperationException("no OCR language"));
        var error = await Should.ThrowAsync<SensitiveCheckUnavailableException>(() => new SensitiveImageGuard(reader, NoWords).GuardAsync(WhitePng(), Ct));
        error.Message.ShouldContain("can't read text");
        error.Message.ShouldContain("no OCR language");
        error.ShouldBeAssignableTo<InvalidOperationException>();
    }

    [Fact]
    public async Task No_reader_stops_with_a_clear_message() =>
        await Should.ThrowAsync<SensitiveCheckUnavailableException>(() => new SensitiveImageGuard(null, NoWords).GuardAsync(WhitePng(), Ct));

    [Fact]
    public async Task Cancelling_is_passed_on_as_it_is()
    {
        var reader = new FakeReader(() => throw new OperationCanceledException());
        await Should.ThrowAsync<OperationCanceledException>(() => new SensitiveImageGuard(reader, NoWords).GuardAsync(WhitePng(), Ct));
    }

    [Fact]
    public async Task The_no_guard_gives_back_the_same_bytes()
    {
        var png = WhitePng();
        (await NoImageGuard.Instance.GuardAsync(png, Ct)).Span.SequenceEqual(png).ShouldBeTrue();
    }
}
