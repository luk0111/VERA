# Input layer

How VERA sees and controls the app under test. It only works with pixels on the VERA machine's screen, so the app can be on the same PC or behind a remote tool. Guide with the harness and EchoApp: `src/Vera.Input/README.md`.

## Rules

- Agent and adapter code reference `Vera.Input.Abstractions` only. Only the wiring code references `Vera.Input`: `Vera.Application` (it calls `AddVeraInput`) and the tools.
- Coordinates are pixels in the most recent screenshot. Out-of-range values throw and are never moved to the edge.
- `ScreenUnavailableException` means stop the run. Retrying won't help.
- Key combos are written like `ctrl+s` or `shift+tab` (any case). The key names are in `src/Vera.Input/Injection/KeyCombo.cs`. `win+l` and `ctrl+alt+delete` are refused. `cmd` means `ctrl` on Windows, and on macOS both press Command (`src/Vera.Adapters.Mac/MacKeyCombo.cs`), so one saved step works on both.
- Methods not built yet throw `NotImplementedException`, naming the milestone.
- `MoveAsync` is hover: the pointer glides there from where it is (some apps, like the Windows 11 Notepad menus, ignore a jump), then waits `Delays:HoverDwell`. Drag glides the same way with the button held. Scroll takes wheel notches, positive = down or right.
- `DesktopAdapter` (and `MacAdapter`) act through `IScreen`. They click (left, right or double), scroll in, drag from and to, and hover over the centre of an element's visible part, mapped with its latest window screenshot, so read the screen right before acting. Only a scroll also takes element 0, the window itself. They take numbered elements only: a point target, an element that is gone or one outside the window is an `ActionFailedException` (text lines VERA read are numbered too, but `StepRunner` and Find refuse them before they reach the adapter), and `RestartAsync` is not supported yet. If the window moved since then, it refuses. Typing clicks the field, presses Ctrl+A, then types, and the text is logged as sensitive (length only).
- An exe that uses `Vera.Input` needs a Per-Monitor V2 DPI manifest, a `VeraInput` config section and logging. Test projects that read windows need the manifest too (`Vera.Adapters.Desktop.Tests` and `Vera.Application.Tests` have one), or window bounds come out scaled until the first screenshot.
- Processes started by Claude Code may be unable to send mouse or keyboard input (`SendInput` fails with error 87). Then a person runs those tests from their own terminal.
- Tests in `tests/Vera.Input.Tests` use `FakeScreen` or a recording sink. Tests that move the real mouse are marked `Integration`.
