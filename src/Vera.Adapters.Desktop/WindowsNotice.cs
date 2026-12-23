using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Vera.Adapters.Desktop;

/// <summary>
/// A notification of Windows' own. It belongs to an icon beside the clock, which is there only as long as the notification.
/// Whatever fails is silent, as VERA's window says the same. Everything here is called on the window's thread and returns at once.
/// </summary>
public sealed class WindowsNotice
{
    // What Windows has room for, without the zero at the end.
    private const int LongestTitle = 63;
    private const int LongestText = 255;

    // A taskbar that hangs must not hold a test back for longer.
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(2);

    private Balloon? _last;

    /// <summary>Shows it for ten seconds, in place of the last one.</summary>
    public void Show(string title, string text)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(text);
        _last?.Close();
        _last = new Balloon(Cut(title, LongestTitle), Cut(text, LongestText));

        // Not a background thread: VERA would end before the icon is gone, and it would stay beside the clock.
        new Thread(_last.Run) { Name = "VERA notice" }.Start();
    }

    /// <summary>Takes the last one away.</summary>
    /// <returns>Done when its icon is gone, after two seconds at most; at once when there is none.</returns>
    public Task ClearAsync(CancellationToken ct)
    {
        _last?.Close();
        return _last is { Gone: { IsCompleted: false } gone } ? WaitAsync(gone, ct) : Task.CompletedTask;
    }

    /// <summary>The sound Windows has for information. Returns before it is over.</summary>
    // Not MB_ICONQUESTION: most likely Windows 10 and 11 have no sound set for a question.
    public static void Chime() => _ = PInvoke.MessageBeep(MESSAGEBOX_STYLE.MB_ICONINFORMATION);

    // An emoji is two characters, and half of one is none.
    internal static string Cut(string text, int longest) =>
        text.Length <= longest ? text : text[..(char.IsHighSurrogate(text[longest - 1]) ? longest - 1 : longest)];

    private static async Task WaitAsync(Task gone, CancellationToken ct)
    {
        try
        {
            await gone.WaitAsync(LongestWait, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Its thread still takes the icon away as soon as the taskbar answers.
        }
    }

    /// <summary>One icon with its notification. All of it is on a thread of its own, because the taskbar can take seconds to answer.</summary>
    private sealed class Balloon(string title, string text)
    {
        private const uint Milliseconds = 10_000;

        // HWND_MESSAGE, which CsWin32 has no name for: a window that is never on the screen.
        private static readonly HWND NoScreen = new(-3);

        private readonly TaskCompletionSource _gone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Lock _gate = new();
        private bool _isClosed;

        // 0 before the thread can be told to end, and once it has: Windows gives the number to another thread then.
        private uint _thread;

        /// <summary>Done when the icon is taken away and its thread ends.</summary>
        public Task Gone => _gone.Task;

        public void Close()
        {
            lock (_gate)
            {
                _isClosed = true;
                if (_thread != 0)
                {
                    PInvoke.PostThreadMessage(_thread, PInvoke.WM_QUIT, default, default);
                }
            }
        }

        public void Run()
        {
            try
            {
                // Makes the thread's message queue, so a close posted right away isn't lost.
                PInvoke.PeekMessage(out _, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE);
                lock (_gate)
                {
                    if (_isClosed)
                    {
                        return;
                    }

                    _thread = PInvoke.GetCurrentThreadId();
                }

                ShowUntilClosed();
            }
#pragma warning disable CA1031 // Nobody waits for this thread, and VERA must not end over a notification.
            catch (Exception)
#pragma warning restore CA1031
            {
            }
            finally
            {
                lock (_gate)
                {
                    _thread = 0;
                }

                _gone.SetResult();
            }
        }

        private unsafe void ShowUntilClosed()
        {
            using var vera = PInvoke.ExtractIcon(Environment.ProcessPath ?? "", 0);
            var owner = PInvoke.CreateWindowEx(default, "STATIC", null, default, 0, 0, 0, 0, NoScreen, null, null);
            var icon = new NOTIFYICONDATAW
            {
                cbSize = (uint)sizeof(NOTIFYICONDATAW),
                hWnd = owner,
                uID = 1,
                uFlags = NOTIFY_ICON_DATA_FLAGS.NIF_ICON | NOTIFY_ICON_DATA_FLAGS.NIF_INFO | NOTIFY_ICON_DATA_FLAGS.NIF_TIP,
                hIcon = vera.IsInvalid ? PInvoke.LoadIcon(default(HINSTANCE), PInvoke.IDI_INFORMATION) : new HICON(vera.DangerousGetHandle()),
                szTip = "VERA",
                szInfoTitle = title,
                szInfo = text,
                dwInfoFlags = NOTIFY_ICON_INFOTIP_FLAGS.NIIF_NONE,
            };
            try
            {
                if (!PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_ADD, icon) || PInvoke.SetTimer(owner, 1, Milliseconds, null) == 0)
                {
                    return;
                }

                // Until the time is up or Close ends it.
                while (PInvoke.GetMessage(out var message, HWND.Null, 0, 0) > 0 && message.message != PInvoke.WM_TIMER)
                {
                    PInvoke.DispatchMessage(message);
                }
            }
            finally
            {
                // Also when it couldn't be added: a taskbar that answered too late can have it all the same.
                PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_DELETE, icon);
                PInvoke.DestroyWindow(owner);
            }
        }
    }
}
