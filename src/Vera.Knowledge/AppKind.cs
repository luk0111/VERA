namespace Vera.Knowledge;

/// <summary>The part of a window where something is.</summary>
public enum WindowPart
{
    /// <summary>Anywhere in the window.</summary>
    Any,

    /// <summary>The middle of the window.</summary>
    Middle,

    /// <summary>The bottom of the window.</summary>
    Bottom,
}

/// <summary>The main place to write in a kind of app, such as the message box of a chat.</summary>
/// <param name="Part">Where in the window it is.</param>
/// <param name="Description">One line that says what it looks like and where.</param>
public sealed record MainPlace([property: System.Text.Json.Serialization.JsonRequired] WindowPart Part, string Description);

/// <summary>A kind of app, such as a text editor or a chat app, as its JSON file describes it.</summary>
/// <param name="Id">The kind's name, the same as its file's.</param>
/// <param name="Name">What the kind is called in a sentence.</param>
/// <param name="Programs">The names of the programs of this kind, without ".exe".</param>
/// <param name="Sites">The names a site of this kind puts in a browser's title.</param>
/// <param name="IsBrowser">Whether it shows sites, so the window's title says more about it.</param>
/// <param name="Writes">The main place to write; null when the kind has none.</param>
public sealed record AppKind(
    string Id, string Name, IReadOnlyList<string> Programs, IReadOnlyList<string> Sites,
    bool IsBrowser = false, MainPlace? Writes = null)
{
    /// <summary>An app VERA knows nothing about.</summary>
    public static AppKind Unknown { get; } = new("unknown", "app", [], []);
}
