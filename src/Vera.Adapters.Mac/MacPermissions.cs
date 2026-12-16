namespace Vera.Adapters.Mac;

/// <summary>What macOS lets VERA do. macOS gives it to the app VERA was started from, e.g. Terminal. Looking never shows a system question.</summary>
public static class MacPermissions
{
    /// <summary>Find and press an app's buttons.</summary>
    public static bool Accessibility => !OperatingSystem.IsMacOS() || MacNative.AXIsProcessTrusted();

    /// <summary>Take pictures of an app.</summary>
    public static bool ScreenRecording => !OperatingSystem.IsMacOS() || MacNative.CGPreflightScreenCaptureAccess();

    /// <summary>Notice Esc while another app is in front. Without it VERA still works.</summary>
    public static bool InputMonitoring => !OperatingSystem.IsMacOS() || MacNative.CGPreflightListenEventAccess();

    /// <summary>These three ask: macOS then lists VERA's app in System Settings, where the tester turns it on.</summary>
    public static void AskForAccessibility() => _ = OperatingSystem.IsMacOS() && MacNative.AccessibilityAllowedOrPrompt();

    public static void AskForScreenRecording() => _ = OperatingSystem.IsMacOS() && MacNative.CGRequestScreenCaptureAccess();

    public static void AskForInputMonitoring() => _ = OperatingSystem.IsMacOS() && MacNative.CGRequestListenEventAccess();
}
