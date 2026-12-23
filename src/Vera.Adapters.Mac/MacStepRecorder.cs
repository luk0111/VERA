using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;

using Vera.Adapters.Desktop;
using Vera.Core;
using Vera.Input;

namespace Vera.Adapters.Mac;

/// <summary>
/// Watches the tester's mouse and keyboard in one Mac app and tells what they did, so VERA can write it as steps (#48).
/// An event tap that only listens notes the left button, the wheel, pointer moves and keys; the Accessibility API then reads the element under the mouse.
/// The rules are the same as on Windows (<see cref="StepRecording"/>). Command is written as <c>ctrl</c> and Option as <c>alt</c>,
/// so a recorded step runs on both; the Control key isn't recorded. VERA's own clicks and typing are ignored.
/// In Pure CV the names come from the text in pictures of the window instead (<see cref="PictureElements"/>).
/// </summary>
public static class MacStepRecorder
{
    private const string NoAccess =
        "VERA isn't allowed to watch the mouse and keyboard. In System Settings > Privacy & Security, turn VERA's app (Terminal or Rider) on under " +
        "Input Monitoring and Accessibility, then restart VERA.";

    private const uint SessionEventTap = 1;
    private const uint HeadInsertEventTap = 0;
    private const uint ListenOnly = 1;
    private const uint LeftMouseDown = 1;
    private const uint LeftMouseUp = 2;
    private const uint RightMouseDown = 3;
    private const ulong ControlFlag = 0x40000;
    private const uint MouseMoved = 5;
    private const uint LeftMouseDragged = 6;
    private const uint KeyDown = 10;
    private const uint ScrollWheel = 22;
    private const uint TapDisabledByTimeout = 0xFFFFFFFE;
    private const uint TapDisabledByUserInput = 0xFFFFFFFF;
    private const uint KeycodeField = 9;
    private const uint SourceProcessField = 41;

    // kCGScrollWheelEventFixedPtDeltaAxis1 and 2: lines turned, with parts of a line, vertical and horizontal.
    private const uint ScrollVerticalField = 93;
    private const uint ScrollHorizontalField = 94;

    /// <summary>Messaging timeout for Accessibility reads, so an app that hangs can't stall the recording.</summary>
    private const float ReadTimeoutSeconds = 0.25f;

    private static readonly Dictionary<ushort, string> KeyNames =
        MacKeyCombo.MainKeys.ToDictionary(k => k.Value.KeyCode, k => k.Key);

    /// <summary>
    /// Records until <paramref name="ct"/> is cancelled, then still gives the text of the field the tester was typing in.
    /// The app is brought to the front first. Only clicks on its elements and keys pressed while it is in front count.
    /// </summary>
    /// <exception cref="InvalidOperationException">macOS doesn't let VERA watch the mouse and keyboard (Input Monitoring or Accessibility is off).</exception>
    internal static async IAsyncEnumerable<RecordedAction> RecordAsync(AppTarget target, MacPickedWindows? picked, [EnumeratorCancellation] CancellationToken ct)
    {
        CheckAccess();
        var processId = target.ProcessId.GetValueOrDefault();
        var events = Channel.CreateUnbounded<HookInput>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        using var tap = await Tap.StartAsync(events.Writer, processId, withText: false).ConfigureAwait(false);
        using var stop = ct.Register(tap.Stop);
        if (!await ToFrontAsync(processId, picked).ConfigureAwait(false))
        {
            yield return StepRecording.NotInFront;
        }

        using var elements = new AxElements(processId);

        // The channel ends when the tap stops, after the events already noted.
        await foreach (var action in StepRecording.RecordAsync(events.Reader, elements, DoubleClickTime(), CancellationToken.None).ConfigureAwait(false))
        {
            yield return action;
        }
    }

    /// <summary>
    /// Records like <see cref="RecordAsync"/>, in an app VERA can only see: clicks are named by the text on the screen, and typed text is taken from the keys
    /// and written only if it shows. Nothing is sent to the AI model.
    /// </summary>
    /// <exception cref="InvalidOperationException">The app has no window, or macOS doesn't let VERA see the screen or watch the mouse and keyboard.</exception>
    internal static async IAsyncEnumerable<RecordedAction> RecordPictureAsync(
        AppTarget target, MacPickedWindows? picked, IScreen screen, ITextReader reader, [EnumeratorCancellation] CancellationToken ct)
    {
        CheckAccess();
        await CheckScreenAsync(screen, ct).ConfigureAwait(false);
        var processId = target.ProcessId.GetValueOrDefault();
        var geometry = new MacWindowGeometry(picked);
        var window = geometry.Find(target);
        var systemWide = MacNative.AXUIElementCreateSystemWide();
        var app = MacNative.AXUIElementCreateApplication(processId);
        try
        {
            _ = MacNative.AXUIElementSetMessagingTimeout(systemWide, ReadTimeoutSeconds);
            _ = MacNative.AXUIElementSetMessagingTimeout(app, ReadTimeoutSeconds);
            var picture = new MacPictureWindow(
                processId, window, geometry, screen, reader, (x, y) => ProcessAt(systemWide, x, y), () => MacAdapter.ReadBool(app, "AXFrontmost") == true);
            var events = Channel.CreateUnbounded<HookInput>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
            using var tap = await Tap.StartAsync(events.Writer, processId, withText: true).ConfigureAwait(false);
            using var stop = ct.Register(tap.Stop);
            if (!await ToFrontAsync(processId, picked).ConfigureAwait(false))
            {
                yield return StepRecording.NotInFront;
            }

            await foreach (var action in StepRecording.RecordAsync(
                events.Reader, new PictureElements(picture, () => Environment.TickCount64), DoubleClickTime(), CancellationToken.None).ConfigureAwait(false))
            {
                yield return action;
            }
        }
        finally
        {
            MacNative.CFRelease(systemWide);
            MacNative.CFRelease(app);
            geometry.Release(window);
        }
    }

    private static void CheckAccess()
    {
        if (!MacNative.AccessibilityAllowedOrPrompt() || !(MacNative.CGPreflightListenEventAccess() || MacNative.CGRequestListenEventAccess()))
        {
            throw new InvalidOperationException(NoAccess);
        }
    }

    // While recording, a picture that can't be taken is only a look missed: without the permission none ever could.
    private static async Task CheckScreenAsync(IScreen screen, CancellationToken ct)
    {
        try
        {
            await screen.ScreenshotAreaAsync(0, 0, 1, 1, ct).ConfigureAwait(false);
        }
        catch (ScreenUnavailableException e)
        {
            throw new InvalidOperationException(e.Message, e);
        }
    }

    // The process whose element is at the point; null when macOS doesn't say.
    private static int? ProcessAt(IntPtr systemWide, int x, int y)
    {
        if (MacNative.AXUIElementCopyElementAtPosition(systemWide, x, y, out var e) != MacNative.AxSuccess || e == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return MacNative.AXUIElementGetPid(e, out var pid) == MacNative.AxSuccess ? pid : null;
        }
        finally
        {
            MacNative.CFRelease(e);
        }
    }

    // The tester can start right away, also when the app was hidden or its window minimized. False when macOS didn't put it in front.
    private static async Task<bool> ToFrontAsync(int processId, MacPickedWindows? picked)
    {
        var app = MacNative.AXUIElementCreateApplication(processId);
        try
        {
            _ = MacNative.AXUIElementSetMessagingTimeout(app, ReadTimeoutSeconds);
            if (MacAdapter.ReadBool(app, "AXHidden") == true)
            {
                _ = MacNative.AXUIElementSetAttributeValue(app, MacNative.Key("AXHidden"), MacNative.CfFalse());
            }

            var window = MacWindows.Copy(app, processId, picked, ReadTimeoutSeconds);
            if (window != IntPtr.Zero)
            {
                if (MacAdapter.ReadBool(window, "AXMinimized") == true)
                {
                    _ = MacNative.AXUIElementSetAttributeValue(window, MacNative.Key("AXMinimized"), MacNative.CfFalse());
                }

                MacWindows.BringToFront(app, window);
                MacNative.CFRelease(window);
            }
        }
        finally
        {
            MacNative.CFRelease(app);
        }

        return await new MacFrontWindow(new MacRunningApps()).BringBackAsync(new FrontWindow(processId), CancellationToken.None).ConfigureAwait(false);
    }

    // The double-click speed from System Settings > Mouse (or Trackpad), in seconds; macOS uses its default while the tester never changed it.
    private static long DoubleClickTime() =>
        MacNative.ReadGlobalDouble("com.apple.mouse.doubleClickThreshold") is > 0 and var seconds
            ? (long)Math.Round(seconds * 1000)
            : StepRecording.DoubleClickMilliseconds;

    /// <summary>VERA's name for a Mac key code (US positions), or null for one it has none for (modifiers included).</summary>
    internal static string? KeyName(ushort keyCode) => KeyNames.GetValueOrDefault(keyCode);

    /// <summary>
    /// The character a key gave, or null when it isn't typing: a combo with Command or Control (Option types letters such as ș), a control character such as
    /// Enter's, or one of the codes macOS gives for the arrow and function keys.
    /// </summary>
    internal static string? Typed(string? character, ulong flags) =>
        string.IsNullOrEmpty(character) || (flags & (MacKeyCombo.CommandFlag | ControlFlag)) != 0 || character.Any(c => char.IsControl(c) || c is >= '\uF700' and <= '\uF8FF')
            ? null
            : character;

    /// <summary>A retained Accessibility element, released when no longer used.</summary>
    private sealed class AxElement : SafeHandle
    {
        public AxElement(IntPtr element)
            : base(IntPtr.Zero, ownsHandle: true) => SetHandle(element);

        public override bool IsInvalid => handle == IntPtr.Zero;

        public IntPtr Ref => handle;

        protected override bool ReleaseHandle()
        {
            MacNative.CFRelease(handle);
            return true;
        }
    }

    private sealed class AxElements : IRecordedElements<AxElement>, IDisposable
    {
        private const int MaxParents = 30;

        private readonly int _processId;
        private readonly IntPtr _systemWide = MacNative.AXUIElementCreateSystemWide();
        private readonly IntPtr _app;

        public AxElements(int processId)
        {
            _processId = processId;
            _app = MacNative.AXUIElementCreateApplication(processId);
            _ = MacNative.AXUIElementSetMessagingTimeout(_systemWide, ReadTimeoutSeconds);
            _ = MacNative.AXUIElementSetMessagingTimeout(_app, ReadTimeoutSeconds);
        }

        public AxElement? At(int x, int y)
        {
            if (MacNative.AXUIElementCopyElementAtPosition(_systemWide, x, y, out var e) != MacNative.AxSuccess)
            {
                return null;
            }

            // From the deepest element up to the nearest one a tester can act on (a button rather than the text inside it).
            for (var i = 0; i < MaxParents && e != IntPtr.Zero; i++)
            {
                var element = new AxElement(e);
                if (MacNative.AXUIElementGetPid(e, out var pid) != MacNative.AxSuccess || pid != _processId)
                {
                    element.Dispose();
                    return null;
                }

                if (ElementNumbering.IsActionable(Role(element)))
                {
                    return element;
                }

                e = MacAdapter.Copy(e, "AXParent");
                element.Dispose();
            }

            if (e != IntPtr.Zero)
            {
                MacNative.CFRelease(e);
            }

            return null;
        }

        // When macOS doesn't say what is there, the turn counts.
        public bool IsOver(int x, int y) => (ProcessAt(_systemWide, x, y) ?? _processId) == _processId;

        public AxElement? FocusedTextField()
        {
            var e = MacAdapter.Copy(_app, "AXFocusedUIElement");
            if (e == IntPtr.Zero)
            {
                return null;
            }

            var element = new AxElement(e);
            if (Role(element) is "Edit" or "ComboBox" && !IsPassword(element))
            {
                return element;
            }

            element.Dispose();
            return null;
        }

        public string Role(AxElement element) => MacRoles.ToCommon(MacAdapter.ReadString(element.Ref, "AXRole") ?? "");

        public string Name(AxElement element) =>
            MacRoles.Name(
                MacAdapter.ReadString(element.Ref, "AXTitle"),
                MacAdapter.ReadString(element.Ref, "AXDescription"),
                MacAdapter.ReadString(element.Ref, "AXHelp"));

        public bool IsPassword(AxElement element) => MacAdapter.ReadString(element.Ref, "AXSubrole") == "AXSecureTextField";

        public bool IsTextArea(AxElement element) => MacAdapter.ReadString(element.Ref, "AXRole") == "AXTextArea";

        public string? Text(AxElement element) => MacAdapter.ReadString(element.Ref, "AXValue");

        // A menu item with a submenu holds that menu as its child.
        public bool HasSubmenu(AxElement element)
        {
            if (MacAdapter.ReadString(element.Ref, "AXRole") != "AXMenuItem")
            {
                return false;
            }

            var children = MacAdapter.Copy(element.Ref, "AXChildren");
            if (children == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                return MacNative.IsArray(children) && MacNative.CFArrayGetCount(children) > 0;
            }
            finally
            {
                MacNative.CFRelease(children);
            }
        }

        public void Dispose()
        {
            MacNative.CFRelease(_systemWide);
            MacNative.CFRelease(_app);
        }
    }

    /// <summary>
    /// The event tap, on its own thread with its own run loop. It only listens: macOS delivers every event unchanged.
    /// The callback only notes the event; the element is read elsewhere.
    /// </summary>
    private sealed class Tap : IDisposable
    {
        private readonly ChannelWriter<HookInput> _events;
        private readonly int _processId;
        private readonly bool _withText;
        private readonly int _ownProcessId = Environment.ProcessId;
        private readonly IntPtr _systemWide = MacNative.AXUIElementCreateSystemWide();
        private IntPtr _port;
        private volatile bool _stopping;

        // A password field has the keyboard, and the recorder was told.
        private bool _keysHidden;

        private Tap(ChannelWriter<HookInput> events, int processId, bool withText)
        {
            _events = events;
            _processId = processId;
            _withText = withText;
            _ = MacNative.AXUIElementSetMessagingTimeout(_systemWide, ReadTimeoutSeconds);
        }

        /// <param name="withText">Whether keys also give the character they type, which may be part of a password. Only for an app read as a picture.</param>
        public static Task<Tap> StartAsync(ChannelWriter<HookInput> events, int processId, bool withText)
        {
            var tap = new Tap(events, processId, withText);
            var started = new TaskCompletionSource<Tap>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() => tap.Run(started)) { IsBackground = true, Name = "VERA step recorder" };
            thread.Start();
            return started.Task;
        }

        public void Stop() => _stopping = true;

        public void Dispose() => Stop();

        private unsafe void Run(TaskCompletionSource<Tap> started)
        {
            var self = GCHandle.Alloc(this);
            var source = IntPtr.Zero;
            try
            {
                const ulong mask = (1UL << (int)LeftMouseDown) | (1UL << (int)LeftMouseUp) | (1UL << (int)RightMouseDown) | (1UL << (int)MouseMoved)
                    | (1UL << (int)LeftMouseDragged) | (1UL << (int)ScrollWheel) | (1UL << (int)KeyDown);
                _port = MacNative.CGEventTapCreate(SessionEventTap, HeadInsertEventTap, ListenOnly, mask, &OnEvent, GCHandle.ToIntPtr(self));
                if (_port == IntPtr.Zero)
                {
                    started.SetException(new InvalidOperationException(NoAccess));
                    return;
                }

                source = MacNative.CFMachPortCreateRunLoopSource(IntPtr.Zero, _port, 0);
                var mode = MacNative.RunLoopDefaultMode();
                MacNative.CFRunLoopAddSource(MacNative.CFRunLoopGetCurrent(), source, mode);
                MacNative.CGEventTapEnable(_port, enable: true);
                started.SetResult(this);

                // Short turns, so a stop is seen even if it came before the loop first ran.
                while (!_stopping)
                {
                    MacNative.CFRunLoopRunInMode(mode, 0.2, returnAfterSourceHandled: false);
                    if (_withText)
                    {
                        NoteHiddenKeys();
                    }
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                started.TrySetException(new InvalidOperationException("Recording steps works only on macOS.", e));
            }
            finally
            {
                if (_port != IntPtr.Zero)
                {
                    MacNative.CGEventTapEnable(_port, enable: false);
                    MacNative.CFMachPortInvalidate(_port);
                    MacNative.CFRelease(_port);
                }

                if (source != IntPtr.Zero)
                {
                    MacNative.CFRelease(source);
                }

                MacNative.CFRelease(_systemWide);
                self.Free();
                _events.TryComplete();
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static IntPtr OnEvent(IntPtr proxy, uint type, IntPtr cgEvent, IntPtr userInfo)
        {
            // Nothing may be thrown back into macOS; a missed event is better than a crash.
            try
            {
                (GCHandle.FromIntPtr(userInfo).Target as Tap)?.Note(type, cgEvent);
            }
#pragma warning disable CA1031 // See above.
            catch (Exception)
#pragma warning restore CA1031
            {
            }

            return cgEvent;
        }

        private void Note(uint type, IntPtr cgEvent)
        {
            // macOS turns off a tap it thinks is too slow; turn it back on.
            if (type is TapDisabledByTimeout or TapDisabledByUserInput)
            {
                MacNative.CGEventTapEnable(_port, enable: true);
                return;
            }

            if (MacNative.CGEventGetIntegerValueField(cgEvent, SourceProcessField) == _ownProcessId)
            {
                return;
            }

            if (type is LeftMouseDown or LeftMouseUp or RightMouseDown or MouseMoved or LeftMouseDragged or ScrollWheel)
            {
                var at = MacNative.CGEventGetLocation(cgEvent);
                var (x, y, now) = ((int)Math.Round(at.First), (int)Math.Round(at.Second), Environment.TickCount64);

                // Wheel turns in lines, with parts of one from a trackpad. macOS counts up and left as positive, the other way round from VERA.
                HookInput input = type switch
                {
                    // Control-click opens the context menu on a Mac, like a right click.
                    LeftMouseDown when (MacNative.CGEventGetFlags(cgEvent) & ControlFlag) != 0 => new RightClickInput(x, y, now),
                    LeftMouseDown => new ClickInput(x, y, now),
                    LeftMouseUp => new ReleaseInput(x, y, now),
                    RightMouseDown => new RightClickInput(x, y, now),
                    ScrollWheel => new WheelInput(
                        x,
                        y,
                        Down: -MacNative.CGEventGetDoubleValueField(cgEvent, ScrollVerticalField),
                        Right: -MacNative.CGEventGetDoubleValueField(cgEvent, ScrollHorizontalField),
                        now),
                    _ => new MoveInput(x, y, now),
                };
                _events.TryWrite(input);
            }
            else if (type == KeyDown && FrontProcessId() == _processId)
            {
                var flags = MacNative.CGEventGetFlags(cgEvent);
                _events.TryWrite(new KeyInput(
                    KeyName((ushort)MacNative.CGEventGetIntegerValueField(cgEvent, KeycodeField)),
                    Ctrl: (flags & MacKeyCombo.CommandFlag) != 0,
                    Shift: (flags & MacKeyCombo.ShiftFlag) != 0,
                    Alt: (flags & MacKeyCombo.OptionFlag) != 0,
                    _withText ? Typed(Character(cgEvent), flags) : null,
                    Environment.TickCount64));
            }
        }

        private void NoteHiddenKeys()
        {
            if (!MacNative.IsSecureEventInputEnabled())
            {
                _keysHidden = false;
            }
            else if (!_keysHidden && FrontProcessId() == _processId)
            {
                _keysHidden = true;
                _events.TryWrite(new HiddenKeysInput(Environment.TickCount64));
            }
        }

        // What the key types with the keyboard layout and the modifiers held; null for none.
        private static unsafe string? Character(IntPtr cgEvent)
        {
            const int Most = 8;
            var text = stackalloc char[Most];
            MacNative.CGEventKeyboardGetUnicodeString(cgEvent, Most, out var length, text);
            return length is > 0 and <= Most ? new string(text, 0, (int)length) : null;
        }

        private int? FrontProcessId()
        {
            var app = MacAdapter.Copy(_systemWide, "AXFocusedApplication");
            if (app == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                return MacNative.AXUIElementGetPid(app, out var pid) == MacNative.AxSuccess ? pid : null;
            }
            finally
            {
                MacNative.CFRelease(app);
            }
        }
    }
}
