# Overview

VERA (Verified Execution & Replay Agent) tests Windows and web apps. A tester describes a check in plain language, an AI agent carries it out on the real app, and VERA reports a verdict, steps to reproduce, screenshots and a video. Failed tests are replayed three times without the AI, to separate real bugs from agent mistakes.

Stack: C# on .NET 10, Spectre.Console, SQLite. The model can be local, in-house or a hosted API.

## Folders

| Folder | Contents |
|---|---|
| `src/` | The product, one project per layer |
| `tests/` | Test projects, one per layer |
| `tools/` | Manual tools: the input layer's harness and EchoApp, and `Vera.Vision.Lab`, a window that shows the frames (Avalonia, Windows and macOS) |

## Layers

| Project | What it does now |
|---|---|
| `Vera.Core` | Shared types: test task, verdict, agent action and step, UI element, screen state, `IAppAdapter`, `ILlmClient`, `{{secret:name}}` placeholders. Contract v2 (#99): an action aims at an `ActionTarget`, a numbered element or a point on the screenshot (`ClickAsync(target, ClickKind)`); elements say where they were found (`ElementSource`: the UI tree or the picture), and `ScreenState.Texts` holds text read off the screen with boxes. `InteractionMode` and `AppPlatform.Screen` pick the adapter (`AdapterChooser` in `Vera.Application`; the screen adapter isn't built yet). `ActionFailedException` is a failed step, `InvalidOperationException` from an adapter a gone app. `JudgeAsync` returns a verdict with `Evidence` that `EvidenceEvaluator` checks in code. `ScreenFingerprint` tells when the screen didn't change. Model keys have their own `IApiKeyStore`, for now in the same place as test secrets (`VERA/<name>`). Repeated locators get `#2`, `#3`; compare with `Locators.WithoutCount` |
| `Vera.Input.Abstractions`, `Vera.Input` | Screenshots (whole monitor or one area), coordinate mapping, mouse move and click, typing text, key combos. See [input.md](input.md) |
| `Vera.Adapters.Desktop` | Reads a running window's elements with UI Automation (FlaUI), numbers them, and takes its screenshot through `Vera.Input`. Clicks, types into and presses keys in the window through `Vera.Input`. When a process has several windows (a browser), it uses the one with the picked title |
| `Vera.Adapters.Mac` | The macOS version of the desktop adapter: lists the apps in the Dock (also hidden, minimized, on another desktop or with no window open, `MacDockApps`), reads a window's elements with the Accessibility API, takes screenshots with `screencapture`, and clicks and types with CoreGraphics events (`MacScreen`). When an app has several windows, it stays with the one the picker showed (`MacPickedWindows`), whatever its title becomes, except for a window the app opens later, e.g. a dialog. It shares numbering with `Vera.Adapters.Desktop`. See [workflow.md](workflow.md#macos) |
| `Vera.Vision` | The image chain (#104): steps like `Resize`, `Grayscale`, `Contrast`, `Sharpen`, chosen in `Vision:Steps`, run on every screenshot before the model sees it. Keeps a `PixelMap` so marks and clicks land on the right pixel. Saves what was sent as frames in `runs/vision/` (`FolderFrameSink`) and reads them back (`FrameStore`). See `src/Vera.Vision/README.md` |
| `Vera.Vision.Viewer` | Avalonia views and view models that show frames: the image after each step, and a slider that compares the processed image with the boundaries on it. Knows only the frame format, so `tools/Vera.Vision.Lab` today and the future desktop app can both host it |
| `Vera.Llm` | Connects to the model (Ollama, or Gemini's free tier) through `Microsoft.Extensions.AI`. Runs the image chain, then draws element numbers on the result (Set-of-Marks, `ModelImage`), saves a frame and asks the model for one action |
| `Vera.Files` | Reads text files and the text layer of PDFs from disk (`IFileReader`, PdfPig): refuses secret files, cuts long text, reads PDF pages. Knows nothing about models or the chat |
| `Vera.Secrets` | Stores secrets such as API keys in Windows Credential Manager |
| `Vera.Reporting` | Draws a red box around an element on a screenshot |
| `Vera.Application` | Connects the layers for the UI: chat about the selected app (`/file` attaches a file to it), find an element in a running app and click it or type into it on request (it reads the window again and acts on the same element there). Run a chain of steps (`StepParser`, `StepRunner`): the command decides the action (click, type, press, expect), and the model finds each element as Find does. `scroll down until the orange cat` scrolls the window and looks again, up to 10 times, so it can ask the model up to 11 times. `expect no delete button` checks that something is gone. Before a risky click or double click, drop or key (Delete, Alt+F4, Ctrl+W…), VERA brings its own window to the front to ask (`IFrontWindow`), then reads the app again; a menu that closed meanwhile is opened once more. After every window read, Find, action and run, VERA's window gets the front back (except between batches, below), so the tester never has to click back into it. The words and keys are in the `Safety` section of `appsettings.json` (`RiskRules`): `AskFirst` and `AskFirstKeys` ask first, `NeverDo` (paying, buying, uninstalling, deleting an account, sending) is never done in steps the AI proposed, neither when proposed nor when the found element has such a name; the tester's own steps only ask first. When a chat starts, it reads the app's window once and tells the model the app's name, window title, system and its named elements (40 with the local model, half of its `MaxElements`; 250 with Gemini, all of it), as JSON in an `<app>` block. `/refresh` reads the window again. When the tester wants something tested, the model proposes steps in a `<steps>` block (`StepProposal`): every line must be a step `StepParser` knows, and nothing runs until the tester chooses Run. How a run went goes back to the model in a `<run>` block. When the next steps depend on what the model can't see yet (a closed menu's items, the next page), it ends the list with `look again` (#105): after one Run, VERA runs that batch, reads the app again and asks for the next one, up to 5 batches, then shows one verdict. Between batches the app keeps the front, so an open menu stays open |
| `Vera.Cli` | The console app: start testing (one chat per app: ask about it, run, edit or save the steps the model proposes, in batches when it asks to look again; `find the search button` shows the element, then adds it as a step or clicks or types into it at once; `/steps` writes, records, loads and runs steps, saved as text files in `steps/`; `/preview` saves the picture the model would get, without asking it; Esc stops a run; a live line shows what the running step is doing; unsaved steps of the tester's own are asked about before they are lost, `StepChain`), settings (including saving secrets for typing) |
| Everything else | Empty project so far: `Vera.Agent`, `Vera.Replay`, `Vera.Adapters.Web`, `Vera.Adapters.Remote`, `Vera.RemoteAgent`, `Vera.Protos`, `Vera.Storage` |

## Two ways to look at an app

Start testing first asks how VERA should look at the app. Classic reads the buttons and fields from the system (the UI tree: UI Automation on Windows, Accessibility on macOS). Pure Computer Vision (Windows and macOS) uses only the picture of the screen, and opens Vision Lab by itself to show the frames. Its adapter, `ScreenAdapter`, is one file shared by both: only the window geometry differs (`Win32WindowGeometry`, `MacWindowGeometry`). On a Retina Mac the window is in points and the screenshot in pixels; the adapter works in the screenshot's pixels. The choice lives in `InteractionMode`; the console app passes it to the factories in `Vera.Application`, which build the right pieces.

## Sensitive text in screenshots

A company can turn on an extra check in `appsettings.json`: `"Privacy": { "SensitiveImage": { "Enabled": true, "Keywords": [ "cod client" ] } }`. It is off by default.

When it is on and the model doesn't run on this computer (Gemini), VERA reads the screenshot's text on this PC (the OCR from #137) before the picture goes out, and paints over sensitive values with a dark box that says `[hidden]`. The rest of the picture is sent as it is and the test goes on.

- Covered: the value next to a keyword (password, AWB, CNP, IBAN, card number, buletin, passport, address, token... in English and Romanian, plus the company's `Keywords`), on the same line or the short line right under it. Number keywords need a digit in the value.
- Also covered with no keyword: a CNP, IBAN or card number that passes its check digit, emails and phone numbers.
- Windows OCR in English reads "ă" as "ä", splits a value from its keyword, and reads card numbers in groups; the finder allows for all three. It can't cover what OCR doesn't see at all (e.g. a row of "1111" groups).
- When in doubt it covers nothing, so a test keeps working.
- It happens before the image chain and the marks, so Vision Lab and `/preview` show exactly what was sent.
- If the check is on but Windows can't read text (no OCR language installed), the step stops with a message instead of sending an unchecked picture.

Code: `src/Vera.Llm/Sensitive/`.
