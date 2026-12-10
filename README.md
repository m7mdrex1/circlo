<p align="center">
  <img src="app/Circlo/Assets/circlo-256.png" width="108" alt="Circlo logo">
</p>

<h1 align="center">Circlo</h1>
<p align="center">Circle anything on your screen to search it. Drag a file to open a contextual action menu.</p>
<p align="center">
  <a href="https://github.com/m7mdrex1/circlo/releases/latest">Download for Windows</a>
  · <a href="#build-from-source">Build from source</a>
  · <a href="https://github.com/m7mdrex1/circlo/issues">Report an issue</a>
</p>

<p align="center">
  <img src="docs/screenshots/settings.png" width="43%" alt="Circlo Settings with keyboard shortcuts and file menu controls">
  <img src="docs/screenshots/wheel-convert.png" width="48%" alt="Circlo's file menu with an image conversion submenu and disabled video formats">
</p>

## What you can do

- **Search what you see.** Press **Home**, circle a region, and look it up with Google Lens, Bing, or Yandex.
- **Select text from an image.** Drag across recognized words to copy them. Recognition runs on your device and supports English and Arabic with the relevant Windows OCR packs.
- **Work with a file mid-drag.** In Explorer, press and hold the scroll wheel on a file, then move the mouse. Hover over **Convert**, **Edit image**, **Archive**, or **File actions** to reveal the choices. Release over an action to apply it. Circlo dims incompatible formats and explains why they’re unavailable.
- **Scan a code on your screen.** Circle a QR code or barcode to read it locally.

File tools, OCR, and QR decoding run locally. When you choose web search or translation, Circlo sends the selected image or text to that service. Image search uses provider endpoints that can change.

## Get started

1. Download **Circlo-Portable.zip** from the [latest release](https://github.com/m7mdrex1/circlo/releases/latest).
2. Extract the whole ZIP to a folder and run **Circlo.exe**. The portable package includes the Windows x64 runtime.
3. Find Circlo in the notification area. Right-click the tray icon to open **Settings**. Click the displayed Circle to Search shortcut to record a new one, or use **Open the menu with** to change the file menu trigger.

**Circlo-Setup.exe** is also available for per-user installation. The release binaries are unsigned. FFmpeg on your PATH is optional and enables video, audio, and WebP conversion.

## Build from source

You’ll need Windows x64 and the .NET 10 SDK. Circlo is written in C# and uses WPF and a Windows Forms tray icon.

```powershell
dotnet build app/Circlo/Circlo.csproj -c Release
& app/Circlo/bin/Release/net10.0-windows10.0.19041.0/Circlo.exe
```

To build the self-contained folder, ZIP, and setup executable in `installers/`:

```powershell
powershell -ExecutionPolicy Bypass -File app/publish-portable.ps1 -NoLaunch
```

The executable also supports `--render-ui <output-directory>` and `--select-test <suite.json> <output-directory>`. The selection suite under `app/Circlo/tests/selection/` reports omitted screenshot fixtures separately and still runs the public cases. OCR results can vary with installed recognizer languages.

## Contributing

Open an issue with your Windows version, steps to reproduce, and the behavior you saw. If you submit a pull request, describe how you tested it. Use synthetic examples when sharing screenshots or OCR inputs.

Circlo’s original code is [MIT-licensed](LICENSE). Bundled components retain their [own licenses](THIRD-PARTY-NOTICES.md).
