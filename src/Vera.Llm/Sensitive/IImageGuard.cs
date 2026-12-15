namespace Vera.Llm.Sensitive;

/// <summary>Checks a screenshot just before it is built into what a model gets, and may change it, e.g. cover sensitive text.</summary>
public interface IImageGuard
{
    /// <returns>The picture to send: the same bytes when nothing changed.</returns>
    Task<ReadOnlyMemory<byte>> GuardAsync(ReadOnlyMemory<byte> png, CancellationToken ct);
}

/// <summary>Sends the picture as it is: for models on this computer, or when the company didn't turn the check on.</summary>
public sealed class NoImageGuard : IImageGuard
{
    public static readonly NoImageGuard Instance = new();

    private NoImageGuard()
    {
    }

    public Task<ReadOnlyMemory<byte>> GuardAsync(ReadOnlyMemory<byte> png, CancellationToken ct) => Task.FromResult(png);
}
