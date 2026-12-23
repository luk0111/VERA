using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;

using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;

using Vera.Core;
using Vera.Input;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Vera.Adapters.Desktop;

/// <summary>
/// Watches the tester's mouse and keyboard in one Windows app and tells what they did, so VERA can write it as steps (#48).
/// Windows hooks only note the left button, the wheel, pointer moves and keys; UI Automation then reads the element under the mouse. The rules are in <see cref="StepRecording"/>.
/// In Pure CV the names come from the text in pictures of the window instead (<see cref="PictureElements"/>, #160).
/// Input sent by a program (such as VERA running steps) is ignored.
/// </summary>
public static class StepRecorder
{
    private const uint WmQuit = 0x0012;
    private const uint WmTimer = 0x0113;
    private const nuint WmMouseMove = 0x0200;
    private const nuint WmLButtonDown = 0x0201;
    private const nuint WmLButtonUp = 0x0202;
    private const nuint WmRButtonDown = 0x0204;
    private const nuint WmMouseWheel = 0x020A;
    private const nuint WmMouseHWheel = 0x020E;
    private const int WheelNotch = 120;
    private const nuint WmKeyDown = 0x0100;
    private const nuint WmSysKeyDown = 0x0104;
    private const uint MouseInjected = 0x01;
    private const uint KeyInjected = 0x10;
    private const uint KeyUp = 0x80;
    private const uint VkShift = 0x10;
    private const uint VkCtrl = 0x11;
    private const uint VkAlt = 0x12;
    private const uint VkCapsLock = 0x14;
    private const uint VkLeftWin = 0x5B;
    private const uint VkRightWin = 0x5C;

    // How often the keyboard hook is set again in Pure CV, in milliseconds.
    private const uint HookAgain = 200;

    // For ToUnicodeEx: asking what a key types must not change what the app gets, e.g. after an accent key.
    private const uint LeaveKeyboardAlone = 4;

    /// <summary>
    /// Records until <paramref name="ct"/> is cancelled, then still gives the text of the field the tester was typing in.
    /// The app is brought to the front first. Only clicks on its elements and keys pressed while it is in front count.
    /// </summary>
    /// <exception cref="InvalidOperationException">The app has no window, or Windows refused to let VERA watch the mouse and keyboard.</exception>
    public static async IAsyncEnumerable<RecordedAction> RecordAsync(AppTarget target, [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        var window = ProcessWindows.Find(target);
        var processId = target.ProcessId.GetValueOrDefault();
        var events = Channel.CreateUnbounded<HookInput>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        using var hooks = await Hooks.StartAsync(events.Writer, (uint)processId, withText: false).ConfigureAwait(false);
        using var stop = ct.Register(hooks.Stop);
        if (await ToFrontAsync(window).ConfigureAwait(false) is { } behind)
        {
            yield return behind;
        }

        using var automation = new UIA3Automation();

        // The channel ends when the hooks stop, after the events already noted.
        await foreach (var action in StepRecording.RecordAsync(events.Reader, new UiaElements(automation, processId), PInvoke.GetDoubleClickTime(), CancellationToken.None).ConfigureAwait(false))
        {
            yield return action;
        }
    }

    /// <summary>
    /// Records as <see cref="RecordAsync"/> does, in an app VERA can only see, e.g. inside Remote Desktop: clicks are named by the text on the screen,
    /// and typing is taken from the keys and written only if it shows on the screen. No AI model is asked.
    /// </summary>
    /// <exception cref="InvalidOperationException">The app has no window, Windows refused to let VERA watch the mouse and keyboard, or it can't read text.</exception>
    public static async IAsyncEnumerable<RecordedAction> RecordPictureAsync(AppTarget target, IScreen screen, ITextReader reader, [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(reader);
        var handle = ProcessWindows.Find(target);
        var window = new PictureWindow(handle, screen, reader);
        var events = Channel.CreateUnbounded<HookInput>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        using var hooks = await Hooks.StartAsync(events.Writer, (uint)target.ProcessId.GetValueOrDefault(), withText: true).ConfigureAwait(false);
        using var stop = ct.Register(hooks.Stop);
        if (await ToFrontAsync(handle).ConfigureAwait(false) is { } behind)
        {
            yield return behind;
        }

        await foreach (var action in StepRecording.RecordAsync(
            events.Reader, new PictureElements(window, () => Environment.TickCount64), PInvoke.GetDoubleClickTime(), CancellationToken.None).ConfigureAwait(false))
        {
            yield return action;
        }
    }

    // The tester can start right away. When Windows refuses, they can still click the window themselves.
    private static async Task<RecordedSkip?> ToFrontAsync(nint window)
    {
        try
        {
            await new Win32WindowGeometry().BringToFrontAsync(window, CancellationToken.None).ConfigureAwait(false);
            return null;
        }
        catch (InvalidOperationException)
        {
            return new RecordedSkip("VERA couldn't bring the app to the front. Click its window, then do the steps.");
        }
    }

    /// <summary>The character a key gave, or null when it isn't typing: a combo (Ctrl and Alt together is AltGr, which types) or a control character such as Enter's.</summary>
    internal static string? Typed(string? character, bool ctrl, bool alt) =>
        string.IsNullOrEmpty(character) || ctrl != alt || character.Any(char.IsControl) ? null : character;

    /// <summary>VERA's name for a Windows virtual key, or null for one it has none for (modifiers included).</summary>
    internal static string? KeyName(uint vk) => vk switch
    {
        0x0D => "enter",
        0x09 => "tab",
        0x1B => "esc",
        0x20 => "space",
        0x08 => "backspace",
        0x2D => "insert",
        0x2E => "delete",
        0x24 => "home",
        0x23 => "end",
        0x21 => "pageup",
        0x22 => "pagedown",
        0x25 => "left",
        0x26 => "up",
        0x27 => "right",
        0x28 => "down",
        >= 0x70 and <= 0x7B => $"f{vk - 0x6F}",
        >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)vk).ToString().ToLowerInvariant(),
        _ => null,
    };

    private static bool IsGone(Exception e) => e is COMException or FlaUI.Core.Exceptions.ElementNotAvailableException;

    private sealed class UiaElements(UIA3Automation automation, int processId) : IRecordedElements<AutomationElement>
    {
        public AutomationElement? At(int x, int y) => Read(() =>
        {
            var walker = automation.TreeWalkerFactory.GetControlViewWalker();
            for (var e = automation.FromPoint(new System.Drawing.Point(x, y)); e is not null; e = walker.GetParent(e))
            {
                if (e.Properties.ProcessId.ValueOrDefault != processId)
                {
                    return null;
                }

                if (ElementNumbering.IsActionable(Role(e)))
                {
                    return Overlaid(e, walker.GetParent(e), x, y) ?? e;
                }
            }

            return null;
        });

        // An element bigger than the part of the app that holds it is a layer laid over the window (e.g. one that closes an open menu
        // on the next click), not what the tester sees there: the smallest element they could act on under it, inside that part.
        private AutomationElement? Overlaid(AutomationElement element, AutomationElement? holder, int x, int y)
        {
            var size = Area(element);
            if (holder is null || size <= Area(holder))
            {
                return null;
            }

            AutomationElement? best = null;
            foreach (var e in holder.FindAllDescendants())
            {
                var r = e.Properties.BoundingRectangle.ValueOrDefault;
                if (r.Contains(x, y) && (long)r.Width * r.Height < size && !e.Equals(element)
                    && e.Properties.ProcessId.ValueOrDefault == processId && ElementNumbering.IsActionable(Role(e)))
                {
                    (best, size) = (e, (long)r.Width * r.Height);
                }
            }

            return best;
        }

        private static long Area(AutomationElement e)
        {
            var r = e.Properties.BoundingRectangle.ValueOrDefault;
            return (long)r.Width * r.Height;
        }

        // When Windows doesn't say what is there, the turn counts.
        public bool IsOver(int x, int y) => Read(() =>
            (bool?)(automation.FromPoint(new System.Drawing.Point(x, y))?.Properties.ProcessId.ValueOrDefault == processId)) ?? true;

        public AutomationElement? FocusedTextField() => Read(() =>
        {
            var e = automation.FocusedElement();
            return e is not null
                && e.Properties.ProcessId.ValueOrDefault == processId
                && Role(e) is "Edit" or "Document" or "ComboBox"
                && !e.Properties.IsPassword.ValueOrDefault
                ? e
                : null;
        });

        public string Role(AutomationElement element) => Read(() => element.Properties.ControlType.ValueOrDefault.ToString()) ?? "";

        public string Name(AutomationElement element) => Read(() => element.Properties.Name.ValueOrDefault) ?? "";

        public bool IsPassword(AutomationElement element) => Read(() => (bool?)element.Properties.IsPassword.ValueOrDefault) ?? false;

        public bool IsTextArea(AutomationElement element) => Role(element) == "Document";

        public string? Text(AutomationElement element) => Read(() =>
            element.Patterns.Value.PatternOrDefault?.Value.ValueOrDefault
            ?? element.Patterns.Text.PatternOrDefault?.DocumentRange.GetText(-1));

        // A menu item that can expand has a submenu; a plain one is a leaf.
        public bool HasSubmenu(AutomationElement element) => Read(() =>
            (bool?)(Role(element) == "MenuItem"
                && element.Patterns.ExpandCollapse.PatternOrDefault is { } expand
                && expand.ExpandCollapseState.ValueOrDefault != ExpandCollapseState.LeafNode)) ?? false;

        // An element can go away at any moment; it then reads as nothing.
        private static T? Read<T>(Func<T?> read)
        {
            try
            {
                return read();
            }
            catch (Exception e) when (IsGone(e))
            {
                return default;
            }
        }
    }

    /// <summary>
    /// The low-level mouse and keyboard hooks, on their own thread: Windows calls them from that thread's message loop.
    /// They only note the event; Windows drops a hook that takes too long, so all reading happens elsewhere.
    /// </summary>
    private sealed class Hooks : IDisposable
    {
        private readonly ChannelWriter<HookInput> _events;
        private readonly uint _processId;
        private readonly bool _withText;

        // Kept in fields so the garbage collector doesn't free them while Windows still calls them.
        private readonly HOOKPROC _mouseProc;
        private readonly HOOKPROC _keyProc;

        private uint _threadId;
        private bool _ctrl;
        private bool _shift;
        private bool _alt;

        // Only for the typed characters: with the Windows key held, a letter is a shortcut.
        private bool _win;
        private bool _capsLock;
        private bool _capsLockDown;

        private Hooks(ChannelWriter<HookInput> events, uint processId, bool withText)
        {
            _events = events;
            _processId = processId;
            _withText = withText;
            _mouseProc = OnMouse;
            _keyProc = OnKey;
        }

        /// <param name="withText">Whether keys also give the character they type, which may be part of a password. Only for an app read as a picture.</param>
        public static Task<Hooks> StartAsync(ChannelWriter<HookInput> events, uint processId, bool withText)
        {
            var hooks = new Hooks(events, processId, withText);
            var started = new TaskCompletionSource<Hooks>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() => hooks.Run(started)) { IsBackground = true, Name = "VERA step recorder" };
            thread.Start();
            return started.Task;
        }

        public void Stop() => PInvoke.PostThreadMessage(_threadId, WmQuit, default, default);

        public void Dispose() => Stop();

        private void Run(TaskCompletionSource<Hooks> started)
        {
            UnhookWindowsHookExSafeHandle? keyboard = null;
            try
            {
                using var module = PInvoke.GetModuleHandle((string?)null);
                using var mouse = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_MOUSE_LL, _mouseProc, module, 0);
                keyboard = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_KEYBOARD_LL, _keyProc, module, 0);
                if (mouse.IsInvalid || keyboard.IsInvalid)
                {
                    started.SetException(new InvalidOperationException("Windows did not let VERA watch the mouse and keyboard."));
                    return;
                }

                // Makes the thread's message queue, so a stop posted right away isn't lost.
                PInvoke.PeekMessage(out _, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE);
                _threadId = PInvoke.GetCurrentThreadId();

                // Read once and then followed: this thread gets no keys of its own, so Windows doesn't keep its Caps Lock current.
                _capsLock = (PInvoke.GetKeyState((int)VkCapsLock) & 1) != 0;

                // Remote Desktop sets a keyboard hook of its own each time it comes to the front, and passes nothing on: only a hook set after it
                // sees the keys. The new one is there before the old one goes, and both get their events on this thread, so no key is missed or doubled.
                if (_withText)
                {
                    PInvoke.SetTimer(HWND.Null, 0, HookAgain, null);
                }

                started.SetResult(this);

                while (PInvoke.GetMessage(out var message, HWND.Null, 0, 0) > 0)
                {
                    if (message.message != WmTimer)
                    {
                        continue;
                    }

                    // No window is in front while Windows shows its own screen (Ctrl+Alt+Del, a locked PC). The keys that opened it are let go there,
                    // where no hook sees it: still held, they would make steps of a password's letters.
                    if (PInvoke.GetForegroundWindow().IsNull)
                    {
                        (_ctrl, _shift, _alt, _win) = (false, false, false, false);
                    }

                    if (PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_KEYBOARD_LL, _keyProc, module, 0) is { IsInvalid: false } again)
                    {
                        keyboard.Dispose();
                        keyboard = again;
                    }
                }
            }
            catch (Exception e)
            {
                started.TrySetException(e);
            }
            finally
            {
                keyboard?.Dispose();
                _events.TryComplete();
            }
        }

        private unsafe LRESULT OnMouse(int code, WPARAM wParam, LPARAM lParam)
        {
            if (code >= 0)
            {
                var info = (MSLLHOOKSTRUCT*)lParam.Value;
                if ((info->flags & MouseInjected) == 0)
                {
                    var (x, y, now) = (info->pt.X, info->pt.Y, Environment.TickCount64);

                    // The wheel's turn is the signed high word, in 120ths of a notch: positive is up, or right for the side wheel.
                    var turn = (short)(info->mouseData >> 16) / (double)WheelNotch;
                    HookInput? input = wParam.Value switch
                    {
                        WmLButtonDown => new ClickInput(x, y, now),
                        WmLButtonUp => new ReleaseInput(x, y, now),
                        WmRButtonDown => new RightClickInput(x, y, now),
                        WmMouseMove => new MoveInput(x, y, now),
                        WmMouseWheel => new WheelInput(x, y, Down: -turn, Right: 0, now),
                        WmMouseHWheel => new WheelInput(x, y, Down: 0, Right: turn, now),
                        _ => null,
                    };
                    if (input is not null)
                    {
                        _events.TryWrite(input);
                    }
                }
            }

            return PInvoke.CallNextHookEx(HHOOK.Null, code, wParam, lParam);
        }

        private unsafe LRESULT OnKey(int code, WPARAM wParam, LPARAM lParam)
        {
            if (code >= 0)
            {
                var info = (KBDLLHOOKSTRUCT*)lParam.Value;
                var flags = (uint)info->flags;
                if ((flags & KeyInjected) == 0)
                {
                    var down = wParam.Value is WmKeyDown or WmSysKeyDown && (flags & KeyUp) == 0;
                    TrackTextKeys(info->vkCode, down);
                    if (!TrackModifier(info->vkCode, down) && down)
                    {
                        var thread = PInvoke.GetWindowThreadProcessId(PInvoke.GetForegroundWindow(), out var foreground);
                        if (foreground == _processId)
                        {
                            var text = _withText && !_win ? Typed(Character(info->vkCode, info->scanCode, thread), _ctrl, _alt) : null;
                            _events.TryWrite(new KeyInput(KeyName(info->vkCode), _ctrl, _shift, _alt, text, Environment.TickCount64));
                        }
                    }
                }
            }

            return PInvoke.CallNextHookEx(HHOOK.Null, code, wParam, lParam);
        }

        // What the key types with the app's keyboard layout and the modifiers held; null for none, or an accent that waits for its letter.
        private unsafe string? Character(uint vk, uint scanCode, uint thread)
        {
            const byte Down = 0x80;
            var keys = stackalloc byte[256];
            keys[VkShift] = _shift ? Down : (byte)0;
            keys[VkCtrl] = _ctrl ? Down : (byte)0;
            keys[VkAlt] = _alt ? Down : (byte)0;
            keys[VkCapsLock] = _capsLock ? (byte)1 : (byte)0;
            var text = stackalloc char[8];
            var length = PInvoke.ToUnicodeEx(vk, scanCode, keys, text, 8, LeaveKeyboardAlone, PInvoke.GetKeyboardLayout(thread));
            return length > 0 ? new string(text, 0, length) : null;
        }

        private void TrackTextKeys(uint vk, bool down)
        {
            if (vk is VkLeftWin or VkRightWin)
            {
                _win = down;
            }
            else if (vk == VkCapsLock)
            {
                // Held down it repeats, but switches only once.
                _capsLock ^= down && !_capsLockDown;
                _capsLockDown = down;
            }
        }

        // Modifiers are followed wherever they're pressed, so a combo started before switching to the app still reads right.
        private bool TrackModifier(uint vk, bool down)
        {
            switch (vk)
            {
                case 0x11 or 0xA2 or 0xA3:
                    _ctrl = down;
                    return true;
                case 0x10 or 0xA0 or 0xA1:
                    _shift = down;
                    return true;
                case 0x12 or 0xA4 or 0xA5:
                    _alt = down;
                    return true;
                default:
                    return false;
            }
        }
    }
}
