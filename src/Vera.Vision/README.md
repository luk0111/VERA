# Vera.Vision

The image chain: every screenshot goes through these steps before the model sees it, and VERA saves what it sent, so you can look at it (#104).

For a model that doesn't run on this computer, private things are covered before the chain (`ScreenPrivacy`, #31), so the first stage you see is already covered.

## The chain

Choose the steps in the `Vision` section of `appsettings.json`, or better in your own `appsettings.Local.json`:

```json
{ "Vision": { "Steps": [
  { "Name": "Grayscale" },
  { "Name": "Contrast", "Amount": 1.8 },
  { "Name": "Resize", "MaxWidth": 1280 }
] } }
```

They run in that order. VERA reads them when it starts, so restart it after a change. A misspelled step or parameter, or a bad value, stops VERA at start and names the step.

| Step | Parameters | What it does |
|---|---|---|
| `Resize` | `MaxWidth` (1280) | Scales wider images down. Never enlarges. |
| `Grayscale` | | Removes colour. |
| `Contrast` | `Amount` (1.5) | 1 changes nothing, 2 doubles the contrast. |
| `Sharpen` | `Amount` (1.0) | 0 changes nothing. |

For Pure Computer Vision, where the model draws the boxes, keep `Contrast` at 1.2 or less: from about 1.5 the light greys of Windows 11 borders turn white and buttons look like plain text. `Sharpen` makes control borders stronger and keeps colour. A suggested chain, tried on Notepad with Gemini Flash Lite:

```json
"Steps": [
  { "Name": "Sharpen", "Amount": 1 },
  { "Name": "Resize", "MaxWidth": 1280 }
]
```

With no `Vision:Steps` the chain is only `Resize 1280`, which is what the model got before the chain existed. The shared `appsettings.json` has no `Steps` on purpose: .NET merges arrays by index, so a shared list would mix into yours. Leave a `Resize` at the end of your own chains too, or big screens cost the model more time.

The numbered marks are not a step. They are always drawn last, on the chain's image, because the model answers with those numbers.

## Reading and locating (Pure Computer Vision)

| Setting | Values | What it does |
|---|---|---|
| `Vision:Reading` | `Ocr` (default), `ModelList` | `Ocr` reads the window's text on this computer and asks the model "where is X?" with the matching lines marked as numbered candidates. `ModelList` has the model list every element of the picture instead (slower, and what it did before OCR). |
| `Vision:Locate:ZoomBelow` | pixels, 40 by default; 0 turns it off | A box the model drew whose larger side is under this many pixels of the screenshot gets a close-up, so the model can check it. |
| `Vision:Detection:ReuseThreshold` | 0 to 255 | How different two screens must be before the model reads the screen again. |

## Adding a step

1. Write a class in `Steps/` that implements `IImageStep`. Return a new bitmap and never change the one you get.
2. If it resizes or crops, return the `PixelTransform` (`processed = (input - offset) * scale`), so marks and clicks still land on the right pixel. Colour filters return `PixelTransform.Identity`. Other changes, like rotating, aren't supported.
3. Add one line for it in `StepFactory`.
4. Add tests in `tests/Vera.Vision.Tests/StepTests.cs`.

## Frames

Each image sent to the model is saved as a frame in `runs/vision/` (settings: `Vision:Frames`, `Save`, `Folder`, `Keep`; the newest 100 are kept). `/preview` in the chat saves one without calling the model.

A frame is a folder with a PNG after each step (`00-original.png`, `01-resize.png`, ...), the image the model got (`NN-marks.png`) and `frame.json`:

```json
{
  "schema": 1,
  "createdAt": "2026-12-08T15:01:21+00:00",
  "source": "model",
  "windowTitle": "Untitled - Notepad",
  "stages": [ { "name": "original", "parameters": {}, "file": "00-original.png" }, ... ],
  "sent": "02-marks.png",
  "map": { "scaleX": 0.5, "scaleY": 0.5, "offsetX": 0, "offsetY": 0 },
  "boundaries": { "origin": "uiTree", "items": [ { "id": 3, "role": "Button", "name": "Save", "rect": [10, 20, 80, 24] } ] },
  "answer": { "action": "Click", "target": 3, "reason": "..." }
}
```

`rect` is in pixels of the sent image. `answer` is null for a preview and until the model answers. `frame.json` is written last, so a reader never sees half a frame. It is the only link between VERA and any viewer: add fields freely, but a breaking change needs a new `schema`.

## Looking at frames

In Pure Computer Vision mode (chosen in Start testing, before the app, on Windows or macOS) VERA opens the Lab by itself, from `lab/` next to `Vera.Cli.exe` (`Vera.Cli` on a Mac), on the folder in `Vision:Frames:Folder`. It does not open it twice. If `Vision:Frames:Save` is false the Lab stays empty, and VERA says so.

To start the Lab yourself, from the same folder as VERA (the repo root), so both use `runs/vision`:

```powershell
dotnet run --project tools/Vera.Vision.Lab
dotnet run --project tools/Vera.Vision.Lab -- C:\other\frames
```

New frames show up within a second, newest first. **Stages** shows the image after each step. **Compare** shows the processed image with the boundaries on the left of the slider (the model's choice in green) and without them on the right.

The switch in the top right picks **System** (follow Windows or macOS), **Light** or **Dark**; the Lab remembers it in `vision-lab.json` under `%AppData%\VERA` (`~/.config/VERA` on Linux and macOS). Keys: Ctrl+O opens another folder, Ctrl+1 shows Stages, Ctrl+2 Compare. Drag the line next to the frame list to make it wider.

The views live in `src/Vera.Vision.Viewer` and know only the frame format, so another app can host `FrameBrowserView` (or the whole `LabShellView`) as it is. All colours and shared styles are in `Themes/VisionTheme.axaml`, with a Dark and a Light set: add `<themes:VisionTheme />` to an app's styles to get the same look.

The UI tests in `tests/Vera.Vision.Viewer.Tests/Ui` run the views headless. To get screenshots of both themes, set `VERA_LAB_SCREENSHOTS` to a folder and run the `Screenshots` test.

Avalonia 12.2 is built on SkiaSharp 3.119 and VERA uses 4.153; the Lab keeps only the newer one. If Avalonia complains about SkiaSharp after an update, that is the first place to look.
