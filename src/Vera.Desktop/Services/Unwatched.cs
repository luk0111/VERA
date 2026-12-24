namespace Vera.Desktop.Services;

/// <summary>Work that nothing waits for, e.g. a button's. When it fails, <see cref="Failed"/> says so instead of the error being lost.</summary>
internal static class Unwatched
{
    public static event Action<Exception>? Failed;

    public static void Start(Task work) => _ = WatchAsync(work);

    private static async Task WatchAsync(Task work)
    {
        try
        {
            await work;
        }
#pragma warning disable CA1031 // Whatever it was, the tester is told and it is written down.
        catch (Exception e)
#pragma warning restore CA1031
        {
            Failed?.Invoke(e);
        }
    }
}
