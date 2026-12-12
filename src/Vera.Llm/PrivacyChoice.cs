using System.Collections.Concurrent;

namespace Vera.Llm;

/// <summary>
/// What the tester chose to send to a model that doesn't run on this computer, by window title: the kinds of private things left uncovered.
/// The chat asks once per app or site and remembers the answer here for each title it reads. A window not answered for sends nothing:
/// everything private on it is covered, e.g. a page a steps run moved to. One per VERA run.
/// </summary>
public sealed class PrivacyChoice
{
    /// <summary>The key a model request carries in <see cref="Microsoft.Extensions.AI.ChatOptions.AdditionalProperties"/>: the window its screen is from.</summary>
    public const string WindowKey = "vera.window";

    private static readonly IReadOnlySet<PrivateKind> Nothing = new HashSet<PrivateKind>();

    private readonly ConcurrentDictionary<string, IReadOnlySet<PrivateKind>> _byTitle = new(StringComparer.Ordinal);
    private volatile IReadOnlySet<PrivateKind> _last = Nothing;

    /// <summary>The tester's answer for the window with this title; it also holds for the chat's own text from now on.</summary>
    public void Remember(string windowTitle, IReadOnlySet<PrivateKind> send)
    {
        ArgumentNullException.ThrowIfNull(windowTitle);
        ArgumentNullException.ThrowIfNull(send);
        var copy = send.ToHashSet();
        _byTitle[windowTitle] = copy;
        _last = copy;
    }

    /// <summary>The kinds to send for this window; for no window (the chat's own text), those of the window answered for last.</summary>
    public IReadOnlySet<PrivateKind> SendFor(string? windowTitle) =>
        windowTitle is null ? _last : _byTitle.GetValueOrDefault(windowTitle, Nothing);
}
