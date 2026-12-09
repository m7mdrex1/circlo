# Circlo project guide

Circlo is a Windows x64 tray app for screen search, text selection, and drag-and-drop file actions. The C# project uses .NET 10, WPF windows, and a Windows Forms tray icon.

- Work in `app/Circlo`. Keep gesture and selection logic in `SelectionModel.cs`. Use the shared motion and menu components in `Ui.cs` and respect Windows animation preferences.
- Keep the hotkey path responsive. Paint the frozen screen first and run OCR asynchronously. Search results open in Chrome (or the Windows default browser if Chrome is unavailable).
- Build with `dotnet build app/Circlo/Circlo.csproj -c Release`. Run the built executable with `--render-ui <output-directory>` for Settings and wheel renders. Selection fixtures and the suite are in `app/Circlo/tests/selection`.
- Use `app/publish-portable.ps1` to rebuild the portable folder, ZIP, and setup executable in `installers`. The publisher relaunches the tray app. Keep Tesseract's native libraries in the folder build.
- See [README.md](README.md) for build and test commands. In the original workspace, the local handoff and archive contain historical notes, builds, and test material. Keep only the current setup, ZIP, and runnable folder in `installers`.
