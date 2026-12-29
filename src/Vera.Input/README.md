# Vera.Input

This part of VERA is its eyes and hands. It looks at the screen by taking screenshots and uses the mouse and keyboard the way a person does.

It only works with what's visible on the screen, so it doesn't need to know how the app being tested was built.

## What works today

| Feature | Ready? |
|---|---|
| Take a screenshot, at full size or smaller | Yes |
| Take a screenshot of one area, such as an app's window | Yes |
| Work out where a point in a screenshot is on the real screen | Yes |
| Move the mouse and click (left, right, middle; single, double, triple) | Yes |
| Type text in any language, with symbols and emoji (Enter and Tab too) | Yes |
| Press keys and combinations, such as Enter, Ctrl+S or Alt+F4 | Yes |
| Scroll (up, down, left, right), drag and drop, and hover (for tooltips and menus) | Yes, not yet tried by hand |

## Through Remote Desktop

Tried in December 2026 on a Windows 11 virtual machine reached through Windows' Remote Desktop Connection (`mstsc`). Clicks, double and right clicks, typing (ă, ș and € too) and key combos all reached the remote computer. Other remote tools, such as AnyDesk or Citrix, haven't been tried.

- **Send key combos to the remote computer.** By default, Remote Desktop sends combos such as Win+R and Alt+Tab to the remote computer only in full screen. In a normal window, they act on your own PC. In Remote Desktop's options, set **Local Resources → Apply Windows key combinations** to **On the remote computer**, or add `keyboardhook:i:1` to the `.rdp` file. With that set and a normal window, Win+R, Win+E and Alt+Tab acted on the remote computer.
- **Getting back to VERA from full screen:** Alt+Tab and the Windows key go to the remote computer, so use the minimize button on Remote Desktop's bar at the top of the screen. You can leave it minimized: VERA brings it back, full screen and in front, before each step.
- **Keep the Remote Desktop window in front** while VERA acts: the mouse and keyboard go to the window in front.
- **Pure Computer Vision sees only the remote screen:** VERA leaves out Remote Desktop's title bar, scrollbars and black borders, and clicks only inside the remote screen. In full screen, Remote Desktop's connection bar still sits over the top of the remote screen, and its close button ends the session: add `displayconnectionbar:i:0` to the `.rdp` file to hide it.
- **Recording steps works through Remote Desktop** in Pure Computer Vision. Clicks get their name from the text on the remote screen: an icon is named by the text near it (`click the icon near "Search"`), or skipped when there is none. Typed text that VERA can't see, such as a password's dots, becomes `{{secret:name}}`: put your secret's name there. Pasted text, text over several lines and hovers aren't recorded; VERA tells you when it skips text or a click. After switching to the Remote Desktop window, wait a moment before typing.
- **Ctrl+Alt+Del and Win+L never reach the remote computer**, and VERA refuses both. Remote Desktop's stand-in for Ctrl+Alt+Del is Ctrl+Alt+End.
- **RDP checks:** when the app you test is Remote Desktop, VERA checks before each screenshot and action that its window is still open, not minimized and in front, and stops with a message if not. Full screen and a normal window both work. `Rdp:Enabled` set to `true` in `appsettings.json` turns the checks on for every app, as the input harness uses them; then the Remote Desktop window has to fill the screen.

## Try it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). Open a terminal in the main VERA folder and run:

```powershell
dotnet run --project tools/Vera.Input.Harness
```

A small menu opens where you can take a screenshot, click a point, type text, press keys or check the screen setup. Screenshots are saved in `runs/manual/`, and details of each run go in `logs/`.

## If something goes wrong

VERA stops and shows a message explaining the problem. The most common causes are:

- **The PC is locked or asleep:** unlock it and try again.
- **The screenshot is completely black:** the screen is probably off, asleep or disconnected.
- **A setting is wrong:** the message names the setting. Settings are in `appsettings.json`.
- **Input rejected:** Windows refused the mouse or keyboard input. Usually the app being tested runs as administrator and VERA doesn't; run both the same way.
- **A drop, or a hover menu, doesn't happen:** the app didn't notice the pointer moving. Raise `Delays:BetweenMoveSteps` (default 15 ms) or `Delays:HoverDwell` (default 500 ms).
- **Some typed characters are missing:** the app can't keep up. Raise `Delays:BetweenKeys` in `appsettings.json` (default 20 ms; the Windows 11 Notepad needs at least 15).
- **A key combo is refused:** the message lists the key names VERA knows. `Win+L` (locks the PC) and `Ctrl+Alt+Del` (Windows ignores it from programs) are always refused.
- **Typed characters show as boxes:** the app's font doesn't have them, but they did arrive. Copy them into another app to check.

## For developers

- **Writing agent code or tests:** use `Vera.Input.Abstractions`. It has no Windows-specific code.
- **Testing without a real screen:** use `FakeScreen`. It plays back saved PNG images and records every action.
- **Starting VERA in a program:** only the program that starts VERA uses `Vera.Input`. Call `AddVeraInput` when setting up the program, and copy `app.manifest` from `tools/Vera.Input.Harness`.
- **Coordinates:** a position always means a pixel in the most recent screenshot.
- **Features not built yet:** calling them on the real screen throws `NotImplementedException`. `FakeScreen` accepts them, so tests can already use them.
