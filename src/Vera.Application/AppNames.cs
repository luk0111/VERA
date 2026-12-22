namespace Vera.Application;

/// <summary>How an app is named to the tester.</summary>
public static class AppNames
{
    /// <summary><c>notepad.exe</c> is shown as Notepad. Everything saved per app keeps the system's own name.</summary>
    public static string Shown(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var plain = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        return plain.Length == 0 ? name : char.ToUpperInvariant(plain[0]) + plain[1..];
    }
}
