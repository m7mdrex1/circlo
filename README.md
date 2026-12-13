<p align="center">
  <img src="app/Circlo/Assets/circlo-256.png" width="108" alt="Circlo logo">
</p>

<h1 align="center">Circlo</h1>
<p align="center"><strong>Circle to Search for Windows.</strong> Press Home, circle anything on your screen, and look it up.</p>
<p align="center">
  <a href="https://github.com/m7mdrex1/circlo/releases/latest">Download for Windows</a>
  · <a href="#build-from-source">Build from source</a>
  · <a href="https://github.com/m7mdrex1/circlo/issues">Report an issue</a>
</p>

## Circle to Search

<p align="center">
  <img src="https://raw.githubusercontent.com/m7mdrex1/circlo/main/docs/screenshots/circle-to-search.png" width="960" alt="Circle to Search in Circlo. A selected object is outlined with a Search image button below it.">
</p>

1. Press **Home** to freeze your screen.
2. Draw around what you want to look up.
3. Choose **Search image** to open the results in Google Lens, Bing, or Yandex.

You can also drag across on-screen text to copy it or circle a QR code to read it. Text recognition runs on your device and supports English and Arabic with the relevant Windows OCR packs.

File tools, OCR, and QR decoding run locally. When you choose web search or translation, Circlo sends the selected image or text to that service. Image search uses provider endpoints that can change.

## Get started

1. Download **Circlo-Portable.zip** from the [latest release](https://github.com/m7mdrex1/circlo/releases/latest).
2. Extract the whole ZIP to a folder and run **Circlo.exe**. The portable package includes the Windows x64 runtime.
3. Find Circlo in the notification area. Right-click the tray icon to open **Settings**. Click the displayed Circle to Search shortcut to record a new one, or use **Open the menu with** to change the file menu trigger.

**Circlo-Setup.exe** is also available for per-user installation. The release binaries are unsigned. FFmpeg on your PATH is optional and enables video, audio, and WebP conversion.

On **Circlo 1.3.0 or later**, open **Settings → Updates → Check for updates**. If a newer version is available, Circlo downloads it, checks its GitHub SHA-256 digest, installs it, and reopens the app. Versions before 1.3.0 need a one-time manual upgrade.

## File tools

In Explorer, hold the scroll wheel down on a file and drag. Choose **Convert**, **Edit image**, **Archive**, or **File actions**, then release over a command.

[See the file tools menu](docs/screenshots/wheel-convert.png).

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

For future updates, bump `Version` in `app/Circlo/Circlo.csproj`, build the packages, and publish a stable GitHub release with a matching tag such as `v1.3.1`. Attach `Circlo-Portable.zip` under that exact filename.

The executable also supports `--render-ui <output-directory>` and `--select-test <suite.json> <output-directory>`. The selection suite under `app/Circlo/tests/selection/` reports omitted screenshot fixtures separately and still runs the public cases. OCR results can vary with installed recognizer languages.

## Contributing

Open an issue with your Windows version, steps to reproduce, and the behavior you saw. If you submit a pull request, describe how you tested it. Use synthetic examples when sharing screenshots or OCR inputs.

Circlo’s original code is [MIT-licensed](LICENSE). Bundled components retain their [own licenses](THIRD-PARTY-NOTICES.md).
