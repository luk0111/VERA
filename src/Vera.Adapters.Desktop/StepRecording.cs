using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;

using Vera.Core;

namespace Vera.Adapters.Desktop;

/// <summary>One thing the tester did while VERA recorded (#48).</summary>
public abstract record RecordedAction;

/// <summary>A click on an element, e.g. a <c>Button</c> named <c>Save</c>.</summary>
public sealed record RecordedClick(string Role, string Name) : RecordedAction;

/// <summary>The text a field holds after the tester typed in it.</summary>
public sealed record RecordedType(string Role, string Name, string Text) : RecordedAction;

/// <summary>A key or combo in VERA's names, e.g. <c>enter</c> or <c>ctrl+s</c>.</summary>
public sealed record RecordedPress(string Keys) : RecordedAction;

/// <summary>Wheel turns over an element, e.g. 3 notches <c>down</c>. An empty role and name mean the window.</summary>
/// <param name="Direction"><c>up</c>, <c>down</c>, <c>left</c> or <c>right</c>.</param>
public sealed record RecordedScroll(string Role, string Name, string Direction, int Notches) : RecordedAction;

/// <summary>An element dragged onto another one.</summary>
public sealed record RecordedDrag(string Role, string Name, string ToRole, string ToName) : RecordedAction;

/// <summary>The pointer resting on a menu item that opens a submenu, without clicking it.</summary>
public sealed record RecordedHover(string Role, string Name) : RecordedAction;

/// <summary>A right click on an element, which usually opens its context menu.</summary>
public sealed record RecordedRightClick(string Role, string Name) : RecordedAction;

/// <summary>Two quick left clicks on the same element.</summary>
public sealed record RecordedDoubleClick(string Role, string Name) : RecordedAction;

/// <summary>Something the tester did that VERA can't write as a step yet, with the reason to show them.</summary>
public sealed record RecordedSkip(string Reason) : RecordedAction;

/// <summary>What the platform's hook saw: the mouse or a key.</summary>
internal abstract record HookInput;

// Times are Environment.TickCount64 when the hook saw the event. 0 means unknown: what VERA saw there before isn't trusted then.

/// <summary>The left button going down, in the coordinates the platform's element reader uses.</summary>
internal sealed record ClickInput(int X, int Y, long Time = 0) : HookInput;

/// <summary>The left button coming up.</summary>
internal sealed record ReleaseInput(int X, int Y, long Time = 0) : HookInput;

/// <summary>The right button going down.</summary>
internal sealed record RightClickInput(int X, int Y, long Time = 0) : HookInput;

/// <summary>A wheel turn, in notches (a touchpad gives parts of one). Positive <paramref name="Down"/> scrolls down, positive <paramref name="Right"/> right.</summary>
internal sealed record WheelInput(int X, int Y, double Down, double Right, long Time = 0) : HookInput;

/// <summary>The pointer moving.</summary>
internal sealed record MoveInput(int X, int Y, long Time) : HookInput;

/// <summary>A key going down in the app, by VERA's key name (null for keys VERA has no name for), with the modifiers held.</summary>
/// <param name="Text">The character it types, only when the app is read as a picture (<see cref="IRecordedElements{TElement}.TypesFromKeys"/>); null for combos. May be part of a password: never log it.</param>
internal sealed record KeyInput(string? Key, bool Ctrl, bool Shift, bool Alt, string? Text = null, long Time = 0) : HookInput;

/// <summary>Keys are going to a password field of the app and the system hides them: macOS gives them to no other program. Only when the app is read as a picture.</summary>
/// <param name="Again">They were hidden already before the last click: it may have gone into another password field, or left the keyboard where it was.</param>
internal sealed record HiddenKeysInput(long Time = 0, bool Again = false) : HookInput;

/// <summary>Where the keyboard is: in a one-line field, a text area (where Enter and Tab are part of the text), or elsewhere.</summary>
internal enum Focus
{
    Other,
    Field,
    TextArea,
}

/// <summary>How typed text can be written, when it is taken from the keys.</summary>
internal enum TypedAs
{
    /// <summary>It shows on the screen: written as typed.</summary>
    Visible,

    /// <summary>It doesn't show, so it may be a password: never written.</summary>
    Hidden,

    /// <summary>It is a line under the text typed before it.</summary>
    NextLine,
}

/// <summary>Where typed text went (an empty name when that isn't known), and how it can be written.</summary>
internal sealed record TypedInto(string Role, string Name, TypedAs As);

/// <summary>Reads the app's elements for the recorder, one implementation per platform. An element that is gone reads as null or empty.</summary>
internal interface IRecordedElements<TElement>
    where TElement : class
{
    /// <summary>The element under the point a tester could act on (a button rather than the text inside it), if it is the app's.</summary>
    TElement? At(int x, int y);

    /// <summary>The app's text field that has the keyboard focus, unless it is a password field.</summary>
    TElement? FocusedTextField();

    /// <summary>The role in VERA's words, e.g. <c>Button</c> or <c>Edit</c>.</summary>
    string Role(TElement element);

    string Name(TElement element);

    bool IsPassword(TElement element);

    /// <summary>Whether Enter and Tab type into it (Notepad's page, a Mac text area).</summary>
    bool IsTextArea(TElement element);

    /// <summary>The text inside, or null when it can't be read.</summary>
    string? Text(TElement element);

    /// <summary>Whether it is a menu item that opens a submenu, such as File &gt; Recent.</summary>
    bool HasSubmenu(TElement element);

    // The rest is for an app read as a picture (#160). An app whose elements can be read leaves it as it is.

    /// <summary>The element that was under the point just before <paramref name="time"/>.</summary>
    TElement? At(int x, int y, long time) => At(x, y);

    /// <summary>Whether the app is what the pointer is on: the wheel turns what is under the pointer, in front or not.</summary>
    bool IsOver(int x, int y) => true;

    /// <summary>Why a click there can't be a step though it is in the app, to tell the tester; null when it isn't the app's.</summary>
    string? WhyUnseen(int x, int y) => null;

    /// <summary>The pointer is moving: a chance to look at the screen before the next click.</summary>
    void Look()
    {
    }

    /// <summary>The tester did something at <paramref name="time"/>: the app may look different from then on.</summary>
    void Changed(long time)
    {
    }

    /// <summary>Whether nothing readable is on it, so it is an icon or an empty field: what the tester does next tells which.</summary>
    bool NeedsNext(TElement element) => false;

    /// <summary>Whether typed text is taken from the keys, because no field's text can be read.</summary>
    bool TypesFromKeys => false;

    /// <summary>A text is about to be typed.</summary>
    void TypingStarts()
    {
    }

    /// <summary>Where the text just typed went, and whether it shows on the screen.</summary>
    /// <param name="clicked">What was clicked before it, or null when a key or something outside the app came in between.</param>
    TypedInto Typed(TElement? clicked, string text) => new("", "", TypedAs.Hidden);
}

/// <summary>
/// Turns what the tester did into recorded actions, the same way on every platform. The platform's hook gives raw mouse events and keys;
/// typing is not caught key by key: when the tester leaves a text field, its text is read. Only an app read as a picture has no text to read:
/// there the typed text is put together from the keys, and written only if it shows on the screen.
/// </summary>
internal static partial class StepRecording
{
    /// <summary>How far, in pixels, the pointer must move with the button down to be a drag, or between wheel turns to start a new scroll.</summary>
    internal const int DragDistance = 5;

    /// <summary>How long the pointer must rest on a menu item for a hover.</summary>
    internal const long RestMilliseconds = 500;

    /// <summary>How soon, after the first press, a second press on the same spot makes a double click, unless the system says otherwise (its default on Windows and macOS).</summary>
    internal const long DoubleClickMilliseconds = 500;

    /// <summary>What the tester is told when the system didn't let VERA bring the app to the front: they can still click its window themselves.</summary>
    internal static readonly RecordedSkip NotInFront = new("VERA couldn't bring the app to the front. Click its window, then do the steps.");

    /// <summary>The most notches one scroll step takes.</summary>
    internal const int MaxNotches = 50;

    /// <summary>How long the pointer stays still before VERA looks at what is under it.</summary>
    private static readonly TimeSpan StillTime = TimeSpan.FromMilliseconds(30);

    /// <summary>How often VERA looks again while the tester does nothing, so what it saw stays current.</summary>
    private static readonly TimeSpan LookAgain = TimeSpan.FromMilliseconds(300);

    private static readonly HashSet<string> TextRoles = new(StringComparer.Ordinal) { "Edit", "Document", "ComboBox" };

    /// <summary>Reads the hook's events until the channel ends, then still gives what was left open, such as the text of the field the tester was typing in.</summary>
    /// <param name="doubleClick">The double-click speed set on the system, in milliseconds.</param>
    public static async IAsyncEnumerable<RecordedAction> RecordAsync<TElement>(
        ChannelReader<HookInput> input,
        IRecordedElements<TElement> elements,
        long doubleClick = DoubleClickMilliseconds,
        [EnumeratorCancellation] CancellationToken ct = default)
        where TElement : class
    {
        var recorder = new Recorder<TElement>(elements, doubleClick);
        while (true)
        {
            if (input.TryRead(out var next))
            {
                foreach (var action in recorder.Add(next))
                {
                    yield return action;
                }

                continue;
            }

            // Caught up with the tester. Once the pointer is still, look at what is under it, and again now and then while nothing happens:
            // many apps react as the button goes down (a menu opens over the window), before VERA could read what was clicked.
            // A click held back in case a second one follows is written then too, once that can no longer happen.
            var more = input.WaitToReadAsync(ct).AsTask();
            var wait = StillTime;
            while (await Task.WhenAny(more, Task.Delay(wait, ct)).ConfigureAwait(false) != more)
            {
                ct.ThrowIfCancellationRequested();
                foreach (var action in recorder.Idle())
                {
                    yield return action;
                }

                wait = LookAgain;
            }

            if (!await more.ConfigureAwait(false))
            {
                break;
            }
        }

        foreach (var action in recorder.End())
        {
            yield return action;
        }
    }

    /// <summary>
    /// The key as a <c>press</c> step writes it, or null when it isn't one: plain typing (the field's text covers it)
    /// and editing keys inside a text field. Enter, Tab, Esc, F1–F12 and Ctrl/Alt combos count, select all (Ctrl+A) too.
    /// </summary>
    /// <param name="key">VERA's name for the key, e.g. <c>s</c> or <c>enter</c>.</param>
    internal static string? KeyName(string key, bool ctrl, bool shift, bool alt, Focus focus)
    {
        var isAction = key is "esc" || IsFunctionKey(key)
            || (key is "enter" or "tab" && focus != Focus.TextArea)
            || alt
            || (ctrl && !(focus != Focus.Other && IsEditingKey(key)));

        return isAction ? (ctrl ? "ctrl+" : "") + (shift ? "shift+" : "") + (alt ? "alt+" : "") + key : null;
    }

    // A name can span lines, e.g. a button with two lines of text. A step is one line: a saved file would split it in two and fail to load.
    internal static string OneLine(string name) => LineBreaks().Replace(name, " ");

    [GeneratedRegex(@"[ \t]*[\r\n  ]+[ \t]*", RegexOptions.CultureInvariant)]
    private static partial Regex LineBreaks();

    private static bool IsFunctionKey(string key) => key.Length is 2 or 3 && key[0] == 'f' && char.IsAsciiDigit(key[1]);

    // Ctrl with these only edits the text being typed (copy, paste, undo, move by word), which the field's text already shows.
    // Select all is not one of them: what comes next may act on the selection (bold, a menu item, paste somewhere else).
    private static bool IsEditingKey(string key) =>
        key is "c" or "v" or "x" or "z" or "y" or "left" or "right" or "up" or "down" or "home" or "end" or "backspace" or "delete";

    // Of those, the ones that only move around or copy: the text stays as it is. The arrows still change where the next character goes.
    private static bool IsMovingKey(string key) => key is "left" or "right" or "up" or "down" or "home" or "end" or "insert";

    private static bool Far(int x1, int y1, int x2, int y2) => Math.Abs(x2 - x1) >= DragDistance || Math.Abs(y2 - y1) >= DragDistance;

    /// <summary>
    /// What is still open between events: the field being typed in, a pressed button, wheel turns being added up, a hover not written yet.
    /// Each event gives the actions it completes, in the order the tester did them.
    /// </summary>
    private sealed class Recorder<TElement>(IRecordedElements<TElement> elements, long doubleClick)
        where TElement : class
    {
        private readonly List<RecordedAction> _done = [];

        // The text field being typed in, and its text when VERA last looked (null: not read yet, so give it at the end anyway).
        private TElement? _field;
        private string? _fieldText;

        // The left button is down: the element under it when it went down (read then, before the app changes), and where.
        private bool _buttonDown;
        private TElement? _pressed;
        private int _pressX;
        private int _pressY;
        private long _pressTime;

        // A click done but not written yet: a second press soon after (the system's double-click speed), on the same spot, makes it a double click. Its time is the first press.
        private (TElement Element, int X, int Y, long Time)? _held;

        private Scroll? _scroll;

        // Only when typing is taken from the keys: the text so far, whether it was started, and whether other keys moved in it or changed it.
        private readonly StringBuilder _typed = new();
        private bool _typing;
        private bool _moved;
        private bool _edited;

        // What was clicked last, while typing may still go there, and a click on something without text, not written yet: typing next means it was a field.
        private TElement? _clicked;
        private TElement? _waiting;

        // The password fields written since the system began to hide the keys.
        private readonly HashSet<string> _hiddenFields = new(StringComparer.OrdinalIgnoreCase);

        // The last key step, until the next click: only Enter makes what is typed after it a next line.
        private string? _lastPress;

        // Where the pointer is, and what VERA last saw under it while it was still (null element: nothing the tester could act on).
        // It is used for the next action there, as that read came before the app reacted to the action.
        private (int X, int Y)? _pointer;
        private (int X, int Y, TElement? Element, long Done)? _seen;

        // The last pointer move, to see how long the pointer rested there; cleared by anything else, so a rest before a click is no hover.
        private MoveInput? _lastMove;

        // A hover found but not written yet: a click on the same item makes it pointless. And the last hover written, so a rest there again isn't a second step.
        private (string Role, string Name)? _hover;
        private (string Role, string Name)? _lastHover;

        public List<RecordedAction> Add(HookInput next)
        {
            _done.Clear();
            _pointer = next switch
            {
                ClickInput e => (e.X, e.Y),
                RightClickInput e => (e.X, e.Y),
                ReleaseInput e => (e.X, e.Y),
                WheelInput e => (e.X, e.Y),
                MoveInput e => (e.X, e.Y),
                _ => _pointer,
            };

            switch (next)
            {
                case KeyInput key:
                    OnKey(key);
                    break;
                case HiddenKeysInput hidden:
                    OnHiddenKeys(hidden.Again);
                    break;
                case ClickInput down:
                    OnDown(down);
                    break;
                case RightClickInput right:
                    OnRightDown(right);
                    break;
                case ReleaseInput up:
                    OnUp(up);
                    break;
                case WheelInput wheel:
                    OnWheel(wheel);
                    break;
                case MoveInput move:
                    OnMove(move);
                    break;
            }

            if (next is MoveInput)
            {
                elements.Look();
            }
            else
            {
                elements.Changed(TimeOf(next));
            }

            return _done;
        }

        /// <summary>While the tester isn't doing anything: writes a held click once no second click can follow, and reads what is under the pointer now.</summary>
        public List<RecordedAction> Idle()
        {
            _done.Clear();
            if (_held is { } held && Environment.TickCount64 - held.Time > doubleClick)
            {
                WriteHeld();
            }

            if (_pointer is { } p)
            {
                var element = elements.At(p.X, p.Y);
                _seen = (p.X, p.Y, element, Environment.TickCount64);
            }

            return _done;
        }

        public List<RecordedAction> End()
        {
            _done.Clear();

            // A button still down (its release missed) counts as a click. A hover with nothing after it leads nowhere.
            ClickPressed();
            WriteScroll();
            WriteTyping();
            WriteWaiting();
            return _done;
        }

        private void OnKey(KeyInput key)
        {
            ClickPressed();
            WriteScroll();
            WriteHover();
            _lastMove = null;

            // A key can change what is under the pointer.
            _seen = null;

            if (elements.TypesFromKeys && key.Text is { Length: > 0 } character)
            {
                // The type step clicks the field itself.
                _waiting = null;
                StartTyping();
                _typed.Append(character);
                return;
            }

            // Typing can start without a click, e.g. in a field that had the focus already or one reached with Tab.
            if (_field is null && elements.FocusedTextField() is { } focused)
            {
                (_field, _fieldText) = (focused, null);
            }

            var inField = elements.TypesFromKeys && (_typed.Length > 0 || (_clicked is { } clicked && elements.NeedsNext(clicked)));
            var focus = inField ? Focus.Field : _field is null ? Focus.Other : elements.IsTextArea(_field) ? Focus.TextArea : Focus.Field;
            if (key.Key is null)
            {
                return;
            }

            if (KeyName(key.Key, key.Ctrl, key.Shift, key.Alt, focus) is not { } keys)
            {
                if (elements.TypesFromKeys)
                {
                    EditTyping(key.Key, key.Ctrl, inField);
                }

                return;
            }

            WriteTyping();

            // The key may move the focus (Tab) or close the field (Esc); the next typing finds the field again.
            // Select all leaves the focus where it is: typing over the selection goes on in the same field.
            if (keys != "ctrl+a")
            {
                (_field, _clicked) = (null, null);
            }

            _lastPress = key.Key;
            Write(new RecordedPress(keys));
        }

        // The field is a password's, and what is typed there won't come: a secret is what the tester needs.
        private void OnHiddenKeys(bool again)
        {
            ClickPressed();
            if (again && (_clicked is null || _typing))
            {
                return;
            }

            WriteScroll();
            WriteTyping();
            WriteHover();
            (_lastMove, _seen) = (null, null);

            StartTyping();
            var into = elements.Typed(_clicked, "");
            var name = OneLine(into.Name);
            _typing = false;
            if (!again)
            {
                _hiddenFields.Clear();
            }
            else if (!PasswordWords.Mentions(name) || _hiddenFields.Contains(name))
            {
                // A button, a check box or the same field: the click is all there was.
                return;
            }

            // The type step clicks the field itself.
            _waiting = null;
            (_clicked, _lastPress) = (null, null);
            _hiddenFields.Add(name);
            WriteSecret(into.Role, name,
                "macOS hides what is typed into a password field, also Tab and Enter. Put your secret's name in that step and add the keys you pressed after it, or delete it if you typed nothing there.");
        }

        private void OnDown(ClickInput down)
        {
            var first = _held is { } held && down.Time != 0 && down.Time - held.Time <= doubleClick && !Far(held.X, held.Y, down.X, down.Y) ? held.Element : null;

            // A picture may already show what the first press did; that doesn't make the second one a click on something else.
            var pressed = first is not null && elements.TypesFromKeys ? first : Under(down.X, down.Y, down.Time);
            if (first is not null && pressed is not null && Named(pressed) == Named(first))
            {
                // The second press of a double click: its release has nothing more to write.
                _held = null;
                Clicked(first, twice: true);
                (_buttonDown, _pressed) = (true, null);
                _lastMove = null;
                return;
            }

            ClickPressed();
            WriteScroll();
            if (_hover is not null && pressed is not null && _hover == Named(pressed))
            {
                // Clicking the item opens its submenu anyway.
                _hover = null;
            }

            WriteTyping();
            WriteWaiting();
            WriteHover();
            (_field, _clicked) = (null, null);
            _lastPress = null;
            (_buttonDown, _pressed, _pressX, _pressY, _pressTime) = (true, pressed, down.X, down.Y, down.Time);
            _lastMove = null;
            WriteUnseen(pressed, down.X, down.Y);
        }

        private void OnRightDown(RightClickInput right)
        {
            ClickPressed();
            WriteScroll();
            var element = Under(right.X, right.Y, right.Time);
            WriteTyping();
            WriteWaiting();
            WriteHover();
            (_field, _clicked) = (null, null);
            (_lastMove, _lastPress) = (null, null);
            if (element is null)
            {
                WriteUnseen(element, right.X, right.Y);
                return;
            }

            var (role, name) = Named(element);
            Write(string.IsNullOrWhiteSpace(name) ? Nameless("right click", $"on a {role}") : new RecordedRightClick(role, name));
            WarnOfName(role, name);
        }

        private void OnUp(ReleaseInput up)
        {
            if (!_buttonDown)
            {
                return;
            }

            var pressed = _pressed;
            (_buttonDown, _pressed) = (false, null);
            if (pressed is null)
            {
                return;
            }

            // Dragging inside a text field selects text: that's still a click on the field.
            if (!Far(_pressX, _pressY, up.X, up.Y) || TextRoles.Contains(elements.Role(pressed)))
            {
                Hold(pressed);
                return;
            }

            var (role, name) = Named(pressed);
            if (Under(up.X, up.Y, up.Time) is not { } target)
            {
                Write(new RecordedSkip(elements.TypesFromKeys
                    ? "Skipped a drag that didn't end in the app."
                    : $"Skipped a drag of a {role} that didn't end on something in the app VERA can name."));
                return;
            }

            var (toRole, toName) = Named(target);
            if ((toRole, toName) == (role, name))
            {
                Hold(pressed);
            }
            else if (string.IsNullOrWhiteSpace(name))
            {
                Write(Nameless("drag", $"of a {role}"));
            }
            else if (string.IsNullOrWhiteSpace(toName))
            {
                Write(Nameless("drag", $"onto a {toRole}"));
            }
            else
            {
                Write(new RecordedDrag(role, name, toRole, toName));
            }
        }

        private void OnWheel(WheelInput wheel)
        {
            // Turning the wheel while dragging only brings the drop target into view. In another app it isn't the tested app's.
            if (_buttonDown || !elements.IsOver(wheel.X, wheel.Y))
            {
                return;
            }

            WriteHeld();
            WriteWaiting();
            _lastMove = null;
            var (direction, notches) = Math.Abs(wheel.Down) >= Math.Abs(wheel.Right)
                ? (wheel.Down > 0 ? "down" : "up", Math.Abs(wheel.Down))
                : (wheel.Right > 0 ? "right" : "left", Math.Abs(wheel.Right));
            if (notches == 0)
            {
                return;
            }

            if (_scroll is not null && (_scroll.Direction != direction || Far(_scroll.X, _scroll.Y, wheel.X, wheel.Y)))
            {
                WriteScroll();
            }

            if (_scroll is null)
            {
                // The field keeps the focus: typing after the scroll goes on in it.
                WriteTyping();
                WriteHover();

                // Read at the first turn, before the content moves under the pointer. Nothing nameable there: the window.
                var (role, name) = Under(wheel.X, wheel.Y, wheel.Time) is { } element ? Named(element) : ("", "");
                _scroll = string.IsNullOrWhiteSpace(name) ? new Scroll(wheel.X, wheel.Y, "", "", direction) : new Scroll(wheel.X, wheel.Y, role, name, direction);
            }

            _scroll.Notches += notches;
            if (Math.Round(_scroll.Notches) >= MaxNotches)
            {
                WriteScroll();
            }
        }

        private void OnMove(MoveInput move)
        {
            if (_buttonDown)
            {
                return;
            }

            var rested = _lastMove is { } last && move.Time - last.Time >= RestMilliseconds ? last : null;
            _lastMove = move;

            // A picture doesn't tell which menu items open a submenu.
            if (rested is null || elements.TypesFromKeys || Under(rested.X, rested.Y, move.Time) is not { } element || !elements.HasSubmenu(element))
            {
                return;
            }

            var item = Named(element);
            if (string.IsNullOrWhiteSpace(item.Name) || item == _hover || item == _lastHover)
            {
                return;
            }

            WriteHeld();
            WriteScroll();
            WriteTyping();
            WriteHover();
            _hover = item;
        }

        // The click rules, for one click or two: a nameless element is skipped, a password field is never read, a text field is followed for typing.
        private void Clicked(TElement element, bool twice = false)
        {
            if (elements.TypesFromKeys)
            {
                // A double click opens something: typing after it goes there, not to the spot.
                _clicked = twice ? null : element;
                if (!twice && elements.NeedsNext(element))
                {
                    WriteWaiting();
                    _waiting = element;
                    return;
                }
            }

            WriteClick(element, twice);
        }

        private void WriteClick(TElement element, bool twice)
        {
            var (role, name) = Named(element);
            if (string.IsNullOrWhiteSpace(name))
            {
                Write(Nameless(twice ? "double click" : "click", $"on a {role}"));
                return;
            }

            // In a text field a double click selects a word; replaying it on the field would hit whatever is in its middle (#94).
            Write(!twice ? new RecordedClick(role, name)
                : TextRoles.Contains(role) ? new RecordedSkip($"Skipped a double click in the {role} \"{name}\": VERA can't record which word it selected yet.")
                : new RecordedDoubleClick(role, name));
            WarnOfName(role, name);

            // A password field's text is never read (#30).
            if (elements.IsPassword(element))
            {
                Write(new RecordedSkip($"VERA doesn't record typing into the password field \"{name}\". Add a step like: type \"{{{{secret:name}}}}\" into it."));
            }
            else if (TextRoles.Contains(role))
            {
                (_field, _fieldText) = (element, elements.Text(element));
            }
        }

        // In a picture one letter can be a button ("B" for bold) or an icon read as a letter: only the tester knows.
        // A click named as a field is one on a text that may be a password.
        private void WarnOfName(string role, string name)
        {
            if (elements.TypesFromKeys && name.Length > 0 && role is "FieldNear" or "TextUnder")
            {
                Write(new RecordedSkip("VERA didn't use the text there as a name, because it may be a password. Check that step."));
            }
            else if (elements.TypesFromKeys && name.Length == 1 && char.IsLetter(name[0]))
            {
                Write(new RecordedSkip($"VERA read only \"{name}\" there. If it's an icon, change that step to say what it is, e.g. click the maximize button."));
            }
        }

        private void WriteUnseen(TElement? element, int x, int y)
        {
            if (element is null && elements.WhyUnseen(x, y) is { } why)
            {
                Write(new RecordedSkip(why));
            }
        }

        // A picture has no roles to tell the tester about.
        private RecordedSkip Nameless(string action, string what) =>
            new(elements.TypesFromKeys ? $"Skipped a {action} with no text near it." : $"Skipped a {action} {what} with no name.");

        // The click on something without text that waited for what comes next, once that isn't typing.
        private void WriteWaiting()
        {
            if (_waiting is { } waiting)
            {
                _waiting = null;
                WriteClick(waiting, twice: false);
            }
        }

        // A click whose press time is known waits for a second one; without a time it can't be a double click.
        private void Hold(TElement element)
        {
            if (_pressTime == 0)
            {
                Clicked(element);
            }
            else
            {
                _held = (element, _pressX, _pressY, _pressTime);
            }
        }

        private void WriteHeld()
        {
            if (_held is { } held)
            {
                _held = null;
                Clicked(held.Element);
            }
        }

        // A held click first, then a button still down (its release missed), as clicks.
        private void ClickPressed()
        {
            WriteHeld();
            if (_buttonDown)
            {
                _buttonDown = false;
                if (_pressed is { } pressed)
                {
                    Clicked(pressed);
                }

                _pressed = null;
            }
        }

        private void WriteScroll()
        {
            if (_scroll is { } scroll)
            {
                _scroll = null;
                Write(new RecordedScroll(scroll.Role, scroll.Name, scroll.Direction, (int)Math.Clamp(Math.Round(scroll.Notches), 1, MaxNotches)));
            }
        }

        private void WriteHover()
        {
            if (_hover is { } hover)
            {
                _hover = null;
                Write(new RecordedHover(hover.Role, hover.Name));
                _lastHover = hover;
            }
        }

        // The field's text, as a step if it changed since VERA last looked.
        private void WriteTyping()
        {
            if (elements.TypesFromKeys)
            {
                WriteTypedKeys();
                return;
            }

            if (_field is null || elements.Text(_field) is not { } text || text == _fieldText)
            {
                return;
            }

            _fieldText = text;

            // Lines end in \n whatever the app uses (Windows' text areas give \r): typing \n presses Enter.
            var (role, name) = Named(_field);
            Write(new RecordedType(role, name, text.ReplaceLineEndings("\n")));
        }

        private void StartTyping()
        {
            if (!_typing)
            {
                _typing = true;
                elements.TypingStarts();
            }
        }

        // A key that isn't a step and types nothing: it can still change the text being typed, in ways the keys don't tell.
        private void EditTyping(string key, bool ctrl, bool inField)
        {
            if (key == "backspace" && !ctrl)
            {
                if (_typed.Length > 0)
                {
                    _typed.Length--;
                }
            }
            else if (inField && IsMovingKey(key))
            {
                _moved = true;
            }
            else if (inField && (key == "delete" || (ctrl && key is "v" or "x" or "z" or "y" or "backspace")))
            {
                StartTyping();
                _edited = true;
            }
        }

        // The text put together from the keys. It may be a password: only text that shows on the screen is written, and no message has it.
        private void WriteTypedKeys()
        {
            var text = _typed.ToString();

            // Text that starts with a space goes on after text that was there: replaying it alone would replace that.
            var edited = _edited || (text.Length > 0 && (_moved || (text[0] == ' ' && !string.IsNullOrWhiteSpace(text))));
            _typed.Clear();
            (_typing, _moved, _edited) = (false, false, false);
            if (text.Length == 0 && !edited)
            {
                return;
            }

            var into = elements.Typed(_clicked, text);
            var name = OneLine(into.Name);
            if (edited)
            {
                var near = name.Length == 0 ? "" : $" near \"{name}\"";
                Write(new RecordedSkip($"Skipped text that was pasted or edited{near}. Add a step like: type \"your text\" into the field{near}."));
            }
            else if (into.As == TypedAs.NextLine && _lastPress == "enter")
            {
                Write(new RecordedSkip("Skipped a line of text: VERA can't record text over several lines yet. Add it to the step before, with \\n between the lines."));
            }
            else if (into.As != TypedAs.Hidden)
            {
                Write(name.Length == 0
                    ? new RecordedSkip("Skipped typing with no text near it. Add a step like: type \"your text\" into the field.")
                    : new RecordedType(into.Role, name, text));
            }
            else
            {
                WriteSecret(into.Role, name, $"VERA couldn't see the text typed near \"{name}\" on the screen, so it may be a password. Put your secret's name in that step, or the text if it isn't one.");
            }
        }

        private void WriteSecret(string role, string name, string message)
        {
            if (name.Length == 0)
            {
                Write(new RecordedSkip("Skipped typing VERA couldn't see on the screen: it may be a password. Add a step like: type \"{{secret:name}}\" into the password field."));
                return;
            }

            Write(new RecordedType(role, name, "{{secret:name}}"));
            Write(new RecordedSkip(message));
        }

        private void Write(RecordedAction action)
        {
            WriteWaiting();

            // A hover is worth writing once until the tester does something else.
            if (action is not RecordedHover)
            {
                _lastHover = null;
            }

            _done.Add(action);
        }

        // What VERA saw at the point while the pointer rested there, else what is there now. A read still going on when the event
        // happened may show the app's reaction to it, so only one finished by then counts. A click, a release or a wheel turn changes
        // the app, so what was seen is used once.
        private TElement? Under(int x, int y, long time)
        {
            // A picture keeps its own readings: one covers the whole window, not only this point.
            if (!elements.TypesFromKeys && _seen is { } seen && seen.X == x && seen.Y == y && seen.Done <= time)
            {
                _seen = null;
                return seen.Element;
            }

            _seen = null;
            return elements.At(x, y, time);
        }

        private static long TimeOf(HookInput input) => input switch
        {
            ClickInput e => e.Time,
            ReleaseInput e => e.Time,
            RightClickInput e => e.Time,
            WheelInput e => e.Time,
            MoveInput e => e.Time,
            KeyInput e => e.Time,
            HiddenKeysInput e => e.Time,
            _ => 0,
        };

        private (string Role, string Name) Named(TElement element) => (elements.Role(element), OneLine(elements.Name(element)));
    }

    /// <summary>Wheel turns being added up: where they started, over what, which way, and how many notches so far.</summary>
    private sealed class Scroll(int x, int y, string role, string name, string direction)
    {
        public int X { get; } = x;

        public int Y { get; } = y;

        public string Role { get; } = role;

        public string Name { get; } = name;

        public string Direction { get; } = direction;

        public double Notches { get; set; }
    }
}
