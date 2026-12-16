namespace Vera.Adapters.Mac;

/// <summary>How VERA was started on this Mac: macOS gives permissions to that app.</summary>
public static class MacHost
{
    /// <summary>Opened as VERA.app, not from a terminal.</summary>
    public static bool IsApp { get; } = IsInApp(AppContext.BaseDirectory);

    /// <summary>What has to be turned on in Privacy &amp; Security.</summary>
    internal static string ToTurnOn { get; } = IsApp ? "VERA" : "the app you started VERA from (Terminal or Rider)";

    internal static bool IsInApp(string folder) => folder.Contains(".app/Contents/", StringComparison.Ordinal);
}
