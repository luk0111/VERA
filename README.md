# VERA

VERA is an application for testing Windows and web apps. You describe the check in plain language, and an AI agent inside VERA carries it out on the real app.

You write the task the way you'd explain it to a colleague, for example "Log in with a wrong password, an error message should appear". No code and no selectors. The agent reads the app's screen, works through the steps and checks whether the expected result shows up.

VERA is still being built. This page says what works today and what is planned.

## What works today

You pick a running app from a list, then you can:

- **Chat about it.** VERA reads the app's window and tells the model what is on it. Ask a question, or say what you want tested, and the model proposes steps. Nothing runs until you choose Run, and the result goes back to the chat. `/file` attaches a text file or PDF, `/refresh` reads the window again, `/preview` saves the picture the model would get and `/clear` starts over.
- **Find an element.** Describe it, for example "the search button", and VERA boxes it on a screenshot. You can then click it, type into it or add it as a step.
- **Write and run steps.** Steps are plain lines like `click the Save button`, `type hello into the name field` or `expect an error message`. VERA can click, double click, right click, type, press keys, scroll, drag, hover and check what is on screen. Steps are saved as text files in `steps/`, and Esc stops a run.
- **Record steps.** VERA watches your clicks and typing and writes the steps for you. Password fields are skipped. It also works in Pure Computer Vision, e.g. for an app inside Remote Desktop: clicks are named from the text on the screen, and typed text is written only if VERA can see it there. On a Mac, clicks in the menu bar can't be recorded this way, because it isn't part of the window.

A few things keep a run safe:

- Passwords are written as `{{secret:name}}`. The real value is kept in Windows Credential Manager and is typed in only at the last moment, so the model never sees it.
- Risky actions, like deleting something or closing a window, ask you first. Steps the model proposes never pay, buy, uninstall or send.
- Personal data is hidden from the text sent to hosted models.

The model can run on your machine (Ollama with `qwen3-vl:8b`) or be Gemini's free tier. You choose it in Settings.

For now VERA finds elements through the app's UI tree (Windows UI Automation), on the local machine. On macOS the chat, Find, steps and recorder work too.

## Planned

- **Seeing through pixels.** VERA will read the screen itself, with screenshots and OCR, so it can also test apps inside a remote desktop (RDP) window, where there is no UI tree.
- **The agent.** You give one task, and the agent plans, acts and checks on its own until it reaches a verdict.
- **Replay.** If a test fails, VERA replays the steps three times without the AI, so you can tell a real bug in the app from a mistake made by the agent.
- **Reports.** A verdict, the shortest steps to reproduce the problem, a screenshot for every step and a video of the run.
- **More ways in.** Web apps through Playwright, the UI tree as a faster option where there is one, and Claude as a model.
- **A desktop window** in place of the console.

## Built with

VERA is written in C# on .NET 10. For now it runs as a console app built with Spectre.Console. It reads desktop apps through Windows UI Automation (FlaUI) and talks to models through Microsoft.Extensions.AI.

## Project layout

The code lives in `src/`, split into layers. Each layer gets its own test project in `tests/`.

- `Core`: the shared types and interfaces. It depends on nothing else.
- `Input`: screenshots, mouse, keyboard and screen coordinates.
- `Adapters.Desktop` and `Adapters.Mac`: read a window's elements and act on them, on Windows and on macOS.
- `Vision`: the image steps every screenshot goes through before the model sees it, and the frames that save what it got.
- `Llm`: talks to the model.
- `Files`: reads the files you attach in the chat.
- `Secrets`: keeps secrets and API keys in the system's credential store.
- `Reporting`: draws a box around an element on a screenshot.
- `Application`: the chat, Find, steps and recorder.
- `Cli`: the console app.

`Agent`, `Replay`, `Storage`, `Adapters.Web`, `Adapters.Remote` and `RemoteAgent` are still empty. `tools/` holds manual tools for testing the input layer, and `Vision.Lab`, a window that shows the frames: the picture after each image step, and the boxes the model saw.

## Getting started

You'll need the [.NET 10 SDK](https://dotnet.microsoft.com/download). Then build, run and test from the repo root:

```powershell
dotnet build Vera.slnx
dotnet run --project src/Vera.Cli
dotnet test --solution Vera.slnx
```

To use a local model, install [Ollama](https://ollama.com) and run `ollama pull qwen3-vl:8b`. To use Gemini, get a free API key from Google AI Studio and save it in VERA under Settings.

In VERA, choose Start testing an app, pick a window, and start chatting.

## Contributing

Work goes on a branch made from `internal`, and pull requests go into `internal`. To report a security problem, see [SECURITY.md](SECURITY.md).
