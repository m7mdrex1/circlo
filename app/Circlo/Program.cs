using System;
using System.Linq;
using System.Drawing;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace Circlo
{
    public static class Program
    {
        private const int HotkeyId = 0x5150;

        [STAThread]
        public static int Main(string[] args)
        {
            // Headless mode: Circlo.exe --run <WheelLabel> <file>...   (same actions as the wheel)
            if (args.Length >= 3 && args[0] == "--run")
            {
                var item = Catalog.For(WheelMode.Convert).Concat(Catalog.For(WheelMode.Tools))
                    .FirstOrDefault(i => string.Equals(i.Label, args[1], StringComparison.OrdinalIgnoreCase));
                if (item == null) { Console.Error.WriteLine("Unknown action " + args[1]); return 2; }
                try { item.Action(args.Skip(2).ToArray()); Console.WriteLine("ok"); return 0; }
                catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
            }

            // Headless: Circlo.exe --lens <image>   sends an image file to Google Lens
            if (args.Length == 2 && args[0] == "--lens")
            {
                try { using var bmp = new Bitmap(args[1]); Lens.OpenInBrowserAsync(bmp, "Google").GetAwaiter().GetResult(); return 0; }
                catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
            }

            // Headless: Circlo.exe --ocr <image> <out.txt>   writes recognised words, one per line
            if (args.Length == 3 && args[0] == "--ocr")
            {
                using var bmp = new Bitmap(args[1]);
                var words = Ocr.WordsAsync(bmp).GetAwaiter().GetResult();
                System.IO.File.WriteAllLines(args[2], words.Select(w => $"{w.Line}\t{(w.Rtl ? "rtl" : "ltr")}\t{w.Text}"));
                return 0;
            }

            // Headless: Circlo.exe --select-test <suite.json> <outDir>   replays text-selection gestures (see SelectTest)
            if (args.Length == 3 && args[0] == "--select-test")
                return SelectTest.Run(args[1], args[2]);

            // Headless: Circlo.exe --qr <image> <out.txt>   decodes a QR code / barcode (writes nothing if none)
            if (args.Length == 3 && args[0] == "--qr")
            {
                using var bmp = new Bitmap(args[1]);
                System.IO.File.WriteAllText(args[2], Codes.Read(bmp) ?? "");
                return 0;
            }

            // Headless: Circlo.exe --render-ui <outDir>   renders Settings and the wheel to PNGs for design review
            if (args.Length == 2 && args[0] == "--render-ui")
            {
                new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                System.IO.Directory.CreateDirectory(args[1]);
                void Snap(Window w, string name)
                {
                    w.Left = -10000; w.ShowActivated = false; w.Show();
                    var frame = new System.Windows.Threading.DispatcherFrame();
                    var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                    timer.Tick += (s, e) => { timer.Stop(); frame.Continue = false; };
                    timer.Start();
                    System.Windows.Threading.Dispatcher.PushFrame(frame);
                    var el = (FrameworkElement)w.Content;
                    double cw = el.ActualWidth + el.Margin.Left + el.Margin.Right, ch = el.ActualHeight + el.Margin.Top + el.Margin.Bottom;
                    var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)cw, (int)ch, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    var bg = new System.Windows.Media.DrawingVisual();
                    using (var dc = bg.RenderOpen()) dc.DrawRectangle(w.Background is System.Windows.Media.SolidColorBrush ? w.Background : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(90, 96, 110)), null, new Rect(0, 0, cw, ch));
                    rtb.Render(bg); rtb.Render(el);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                    using var fs = System.IO.File.Create(System.IO.Path.Combine(args[1], name + ".png"));
                    enc.Save(fs);
                    w.Close();
                }
                SettingsWindow.ShowSingle(); Snap(Application.Current.Windows.OfType<SettingsWindow>().First(), "settings");
                foreach (WheelMode m in Enum.GetValues(typeof(WheelMode)))
                {
                    WheelWindow.Open(m);
                    var ww = Application.Current.Windows.OfType<WheelWindow>().First();
                    Snap(ww, "wheel-" + m.ToString().ToLowerInvariant());
                }
                return 0;
            }

            using var mutex = new Mutex(true, "Circlo.SingleInstance", out bool first);
            if (!first) return 0;

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

            // Hidden message window for the global Circle to Search shortcut (default: Home).
            _hotkeySource = new HwndSource(new HwndSourceParameters("CircloHotkey") { Width = 0, Height = 0, WindowStyle = 0 });
            _hotkeySource.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg == Native.WM_HOTKEY && w.ToInt32() == HotkeyId) { CaptureOverlay.Start(); handled = true; }
                return IntPtr.Zero;
            });
            RegisterHotkey();
            ApplyStartWithWindows();

            var watcher = new DragWatcher();
            MouseHookAvailable = watcher.Start();

            var tray = new Forms.NotifyIcon
            {
                Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath) ?? SystemIcons.Application, // the Circlo logo embedded in the exe
                Visible = true
            };
            void Refresh() => tray.Text = $"Circlo - {AppSettings.Current.HotkeyText()} to Circle to Search";
            Refresh();
            AppSettings.Changed += () => app.Dispatcher.BeginInvoke(new Action(Refresh));
            // Right-click: Circlo's own dark menu instead of the stock light one.
            tray.MouseUp += (s, e) =>
            {
                if (e.Button != Forms.MouseButtons.Right) return;
                var m = TrayMenu.Begin();
                m.Add("Circle to Search", CaptureOverlay.Start, "\uE721", AppSettings.Current.HotkeyText());
                m.Add("Open shelf", () => ShelfWindow.Instance.ShowShelf(), "\uE840");
                m.Add("Settings", SettingsWindow.ShowSingle, "\uE713");
                m.Panel.Children.Add(DarkMenu.Separator());
                m.Add("Quit Circlo", app.Shutdown, "\uE7E8");
                m.ShowAtCursor();
            };
            tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) CaptureOverlay.Start(); };
            tray.MouseDoubleClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) SettingsWindow.ShowSingle(); };

            if (AppSettings.Current.ShowStartupTip)
            {
                tray.ShowBalloonTip(5000, "Circlo is running",
                    HotkeyRegistered
                        ? $"Press {AppSettings.Current.HotkeyText()} to Circle to Search. Hold the scroll wheel down on an Explorer file and drag for file tools. Right-click this icon for Settings."
                        : $"{AppSettings.Current.HotkeyText()} is taken by another app. Pick another shortcut in Settings.",
                    Forms.ToolTipIcon.None);
                AppSettings.Current.ShowStartupTip = false;
                AppSettings.Current.Save();
            }

            app.Exit += (s, e) =>
            {
                tray.Visible = false; tray.Dispose();
                watcher.Stop();
                Native.UnregisterHotKey(_hotkeySource.Handle, HotkeyId);
            };
            app.Run();
            return 0;
        }

        private static HwndSource _hotkeySource;
        public static bool HotkeyRegistered { get; private set; }
        internal static bool? HotkeyAvailable => _hotkeySource == null ? null : HotkeyRegistered;
        internal static bool MouseHookAvailable { get; private set; } = true;

        /// <summary>(Re)registers the Circle to Search shortcut from settings.</summary>
        private static void RegisterHotkey()
        {
            Native.UnregisterHotKey(_hotkeySource.Handle, HotkeyId);
            var s = AppSettings.Current;
            HotkeyRegistered = Native.RegisterHotKey(_hotkeySource.Handle, HotkeyId, s.HotkeyModifiers | Native.MOD_NOREPEAT, s.HotkeyKey);
        }

        /// <summary>Temporarily releases the shortcut (while recording a new one in Settings); false re-registers it.</summary>
        public static void SuspendHotkey(bool suspend)
        {
            if (_hotkeySource == null) return;
            if (suspend) Native.UnregisterHotKey(_hotkeySource.Handle, HotkeyId);
            else RegisterHotkey();
        }

        internal static bool TrySetHotkey(int modifiers, int key)
        {
            if (_hotkeySource == null) return false;
            var hwnd = _hotkeySource.Handle;
            Native.UnregisterHotKey(hwnd, HotkeyId);
            if (!Native.RegisterHotKey(hwnd, HotkeyId, modifiers | Native.MOD_NOREPEAT, key))
            {
                RegisterHotkey();
                return false;
            }

            HotkeyRegistered = true;
            var settings = AppSettings.Current;
            settings.HotkeyModifiers = modifiers;
            settings.HotkeyKey = key;
            settings.Save();
            return true;
        }

        /// <summary>Adds or removes the Startup-folder shortcut to match the setting.</summary>
        public static void ApplyStartWithWindows()
        {
            try
            {
                string lnk = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Circlo.lnk");
                // Older builds were called Pulp; drop their startup entry.
                string old = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Pulp.lnk");
                if (System.IO.File.Exists(old)) System.IO.File.Delete(old);
                if (!AppSettings.Current.StartWithWindows) { if (System.IO.File.Exists(lnk)) System.IO.File.Delete(lnk); return; }
                var shellType = Type.GetTypeFromProgID("WScript.Shell");
                dynamic shell = Activator.CreateInstance(shellType);
                dynamic sc = shell.CreateShortcut(lnk);
                sc.TargetPath = Environment.ProcessPath;
                sc.WorkingDirectory = AppContext.BaseDirectory;
                sc.Description = "Circlo";
                sc.Save();
            }
            catch { }
        }

        /// <summary>Installs a Windows OCR language pack. Needs admin, so Windows shows a UAC prompt.</summary>
        public static void InstallOcrLanguage(string tag)
        {
            try
            {
                var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe",
                    $"-NoProfile -Command \"Get-WindowsCapability -Online -Name 'Language.OCR~~~{tag}~*' | Add-WindowsCapability -Online\"")
                    { UseShellExecute = true, Verb = "runas" });
                p.WaitForExit();
                MessageBox.Show(p.ExitCode == 0 ? "Installed. Quit Circlo from the tray and start it again to use it." : "Install failed (exit " + p.ExitCode + ").", "Circlo");
            }
            catch (System.ComponentModel.Win32Exception) { /* user declined the UAC prompt */ }
        }
    }
}
