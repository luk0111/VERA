using System.Diagnostics;

namespace Vera.Adapters.Mac;

/// <summary>How VERA was started on this Mac: macOS gives permissions to that app.</summary>
public static class MacHost
{
    /// <summary>Opened as VERA.app, not from a terminal.</summary>
    public static bool IsApp { get; } = IsInApp(AppContext.BaseDirectory);

    /// <summary>What has to be turned on in Privacy &amp; Security.</summary>
    internal static string ToTurnOn { get; } = IsApp ? "VERA" : "the app you started VERA from (Terminal or Rider)";

    /// <summary>Opens another VERA; this one has to close.</summary>
    public static void OpenAgain()
    {
        // -n: else the one that is closing would come to the front.
        using var opened = Process.Start(new ProcessStartInfo("/usr/bin/open", ["-n", AppOf(AppContext.BaseDirectory)]));
    }

    internal static string AppOf(string folder) => folder[..(folder.IndexOf(".app/Contents/", StringComparison.Ordinal) + ".app".Length)];

    internal static bool IsInApp(string folder) => folder.Contains(".app/Contents/", StringComparison.Ordinal);
}
