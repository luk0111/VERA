# Workflow

## Commands

Run from the repo root.

```powershell
dotnet build Vera.slnx
dotnet run --project src/Vera.Cli
dotnet run --project src/Vera.Desktop
dotnet test --solution Vera.slnx
dotnet test --solution Vera.slnx -- --filter-not-trait "Category=Integration"
dotnet run --project tools/Vera.Input.Harness
dotnet run --project tools/Vera.Vision.Lab
```

The fourth command is the set CI runs: it skips tests marked `[Trait("Category", "Integration")]`, which need a real desktop, app or model. Locally it ends with "Zero tests ran" (exit code 8) because `Vera.Agent.Tests` is still empty. CI ignores that exit code.

Close any running VERA before building. Otherwise the build fails with "The file is locked by: Vera.Cli".

## Object and app kinds

The files are in `src/Vera.Knowledge`, one per kind: `Objects/*.json` (button, text field, writing area…) and `Apps/*.json` (chat, email, text editor…). They are built into the library, so rebuild after a change.

An object kind:

| Property | Meaning |
|---|---|
| `id` | The kind's name, the same as the file's |
| `roles` | The roles VERA lists such an object with, the usual one first |
| `modelWords` | Other words a model may answer with instead of a role |
| `testerWords` | What a step may call it |
| `can` | What can be done with it; without `type`, VERA doesn't type into it |
| `looksLike` | One line that tells the model what it looks like |
| `minShare`, `maxShare` | The smallest and largest part of the window it can cover (0.25 is a quarter); checked only for boxes drawn on the picture |

An app kind:

| Property | Meaning |
|---|---|
| `id` | The kind's name, the same as the file's |
| `name` | What the model is told it is ("This is a chat app") |
| `programs` | Program names, without `.exe`; case doesn't matter |
| `sites` | Names a site puts in a browser's title, e.g. `gmail` |
| `isBrowser` | Its window's title also counts, for `sites` |
| `writes` | The main place to write: `part` (`middle`, `bottom` or `any`) and `description`, which the model is told. With `any` the model is always asked |

To add an app, put its program name in `programs`, or its site's name in `sites`, of the file of its kind. For a new kind, add a file with at least `id` and `name`, and add it to the list in `Vera.Knowledge.Tests` (`AppKindTests`).

A wrong file fails `Vera.Knowledge.Tests`: a misspelled property, a needed value that is missing, an empty word, a role or model word two object files share, or a program or site two app files share.

## VERA as an app

`tools/make-app.sh` (on a Mac) makes `dist/VERA.app`; `tools/make-app.sh windows` makes the folder `dist/windows/VERA` with `VERA.exe`. .NET is inside. Opened that way, VERA keeps runs and past tests in its own folder (`WorkFolder`), not in the repo. On a Mac the permissions go to VERA itself, and they have to be given again after each new build, because the app is signed only for this computer. System Settings can show VERA as on while the entry still belongs to the old build, and switching it off and on doesn't help. Close VERA, run `tccutil reset Accessibility vera.desktop` (also `ScreenCapture` and `ListenEvent` if needed), then allow it again.

The icon is drawn by `tools/make-icon.swift`; the front page has the same drawing in `LogoView.axaml`.

## Icon on the screen

While `Vera.Desktop` runs, a faint icon sits over the other apps (`IconWindow`). A click opens VERA small beside it, ready to test the app that was in front; another click hides the window. It takes no picture and asks no model. Drag the icon to move it; its place is saved. Its menu (right click) also has the full window, hiding the icon and closing VERA. The X closes VERA completely, also the icon; to only hide the window, click the icon. Closing VERA asks first when a test is unsaved or running; a computer that shuts down isn't kept waiting. While VERA writes steps or runs a test, the icon is gone, so it is never in this app's own pictures. `Vera.Cli` running at the same time doesn't know about it and can have it in its pictures.

Turn it off, or on again, in VERA's Settings under "Icon on the screen" (`FloatingIcon` in `settings.json`). Without the icon VERA is a normal window.

On a Mac the icon doesn't show over an app in full screen: macOS allows that only for apps that aren't in the Dock.

## Saved tests, drafts and shortcuts

Saved tests and drafts are files in `runs/saved`. While a test has unsaved changes, VERA writes its draft there by itself (checked every second) and holds a `.open` file beside it, so that another window of VERA leaves that draft alone. The front page and the Saved tests page offer the drafts nobody is writing.

Ctrl+Enter (Cmd on a Mac) makes the steps or runs them, Ctrl+S saves, Ctrl+N starts a new test and Ctrl+F searches. Alt+Up and Alt+Down move a step. Esc stops a running test, or a whole row. A held shortcut acts once.

## Notifications

VERA shows a notification when a test, or a row of tests, is done, and only plays a sound when it has a question (both can be turned off in Settings). Before VERA looks at the app again, it takes the last notification away or waits for it to go.

- Windows: the notification belongs to an icon beside the clock, which is there only as long as the notification.
- macOS: notifications come from Script Editor, which must be allowed to show them. With the "Alerts" style the banner stays until it is clicked, and can get into VERA's pictures.

## Tests of the window

A test that starts a run waits with `FlowTests.RunToEndAsync`: VERA still works on its files when the result shows.

Try these by hand on a real Windows or Mac: dragging a step, the notification, the report's save dialog, and Cmd+Q.

## Local settings

`src/Vera.Cli/appsettings.json` is shared. To change settings only for yourself, such as using another Ollama model, create `src/Vera.Cli/appsettings.Local.json` next to it. Git ignores it, and its values override the shared file. For example, to add a profile and make it your default:

```json
{ "Llm": { "DefaultProfile": "local-4b", "Profiles": { "local-4b": {
  "Provider": "Ollama", "DisplayName": "Local 4B", "Endpoint": "http://127.0.0.1:11434",
  "Model": "qwen3-vl:4b", "ContextSize": 8192, "Think": false } } } }
```

Rebuild after creating or changing it, because it is copied to the build output. If you delete it, also delete the copy in `bin/`.

## Branches

- Flow: working branch → `internal` → `beta` → `main` (releases only). Hotfixes: `fix/*` → `main`. CI rejects PRs that break this order.
- Create `feat/<topic>` branches from `origin/internal`.

## Code rules

- Warnings are errors, and nullable is on.
- Add a setting only together with the feature that uses it.
- Package versions go in `Directory.Packages.props`, never in a `.csproj`.
- Windows-only projects target `$(VeraWindowsTfm)`, all others `$(VeraTfm)`. `Vera.Cli`, `Vera.Desktop`, `Vera.Application` and their tests target `$(VeraHostTfm)`, which is the Windows target on Windows and `$(VeraTfm)` elsewhere. Their Windows-only code goes inside `#if WINDOWS`.

## macOS

`Vera.Cli` runs on macOS, where chat, finding an element, clicking and typing in it, and running steps work. Mac mouse and keyboard live in `Vera.Adapters.Mac` (`MacScreen`). `Vera.Input` and the tools are Windows-only.

- Build and run with the same commands. Install the .NET 10 SDK and Ollama first.
- Reading a window and acting in it need two permissions, in System Settings > Privacy & Security: Accessibility, and Screen & System Audio Recording. Turn them on for the app VERA is started from (Terminal or Rider), then restart that app. Without Accessibility, macOS drops clicks and typing silently, so VERA checks it before every action.
- Key combos are written as on Windows: `ctrl` and `cmd` both press Command, `alt` is Option. So `ctrl+tab` becomes Cmd+Tab (switch apps) on a Mac. `win` and `insert` are refused there.
- `dotnet test` reports errors for `Vera.Input.Tests` and `Vera.Adapters.Desktop.Tests`, which can only start on Windows. The tests in the other projects still run.

## Issues

- Write every issue with `.github/ISSUE_TEMPLATE/task.md`: title `[Area] Short imperative summary`, then Description (with Platform and Layer), Acceptance criteria as Given/When/Then checkboxes, and Out of scope.
- Don't invent requirements. Mark any criterion you guessed with "(guessed, please confirm)".
- Never add Claude attribution to issues, PRs or commits: no Co-Authored-By lines, session links or "Generated with Claude" footers.
