using Vera.Adapters.Desktop;

namespace Vera.Adapters.Mac;

/// <summary>
/// When to tell the recorder that macOS hides the keys, because a password field has the keyboard. That can stay on from one password field to the next
/// (Password, Confirm password), so it is told again after a click.
/// </summary>
/// <param name="wait">How long after a click to look again, in milliseconds: the app needs time to move the keyboard, and a double click must be over.</param>
internal sealed class HiddenKeys(long wait)
{
    private bool _told;

    // The last click since the recorder was told, or null.
    private long? _click;

    public void Clicked(long time) => _click = time;

    /// <summary>What to tell the recorder now, or null for nothing new.</summary>
    /// <param name="inFront">Whether the recorded app is in front; asked only when it matters.</param>
    public HiddenKeysInput? Look(bool hidden, Func<bool> inFront, long now)
    {
        if (!hidden)
        {
            (_told, _click) = (false, null);
            return null;
        }

        if ((_told && !(now - _click > wait)) || !inFront())
        {
            return null;
        }

        var again = _told;
        (_told, _click) = (true, null);
        return new HiddenKeysInput(now, again);
    }
}
