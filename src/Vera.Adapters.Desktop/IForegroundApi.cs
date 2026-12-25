namespace Vera.Adapters.Desktop;

/// <summary>The Windows calls <see cref="ForegroundSwitch"/> needs, so its retry order can be tested without a desktop.</summary>
internal interface IForegroundApi
{
    /// <summary>
    /// Whether <paramref name="window"/> or something of its own is in front: a dialog of the app counts as the app, and bringing the main window
    /// forward would take the focus from it. Another main window of the same process, e.g. a second browser window, does not count (#44).
    /// </summary>
    bool IsInFront(nint window);

    /// <summary>Asks Windows to bring the window to the front. Windows may refuse without saying so.</summary>
    void Request(nint window);

    /// <summary>Sends an input event that does nothing, which makes this process the last one to get input.</summary>
    void SendEmptyInput();

    /// <summary>Asks again while sharing the input state of the window that is in front now.</summary>
    void RequestAttached(nint window);

    bool IsMinimized(nint window);

    /// <summary>Takes the window out of the taskbar to the size it had, e.g. back to full screen for Remote Desktop (#155).</summary>
    void Restore(nint window);
}
