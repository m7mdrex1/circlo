using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Circlo
{
    /// <summary>Circlo's settings: shortcut, search engine, file wheel trigger, startup. Changes save immediately.</summary>
    public class SettingsWindow : Window
    {
        private static SettingsWindow _open;
        private static readonly Color Bg = Ink.Canvas, Card = Ink.Surface, Line = Color.FromRgb(38, 38, 49), Text2 = Ink.Text2;
        private readonly AppSettings _s = AppSettings.Current;
        private Border _hotkeyBox; private TextBlock _hotkeyText; private bool _recording;

        public static void ShowSingle()
        {
            if (_open != null) { _open.Activate(); return; }
            _open = new SettingsWindow();
            _open.Show();
            _open.Activate();
        }

        private SettingsWindow()
        {
            Title = "Circlo Settings"; Width = 560; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; Background = new SolidColorBrush(Bg);
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            TitleBar.Darken(this, Bg);
            try { Icon = BitmapFrame.Create(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "circlo-256.png"))); } catch { }

            var root = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };
            root.Children.Add(Header());
            root.Children.Add(Status());

            root.Children.Add(Section("Circle to Search", "Freeze the screen, circle anything to search it, or select text to copy."));
            root.Children.Add(CardOf(
                Row("Shortcut", "Press it anywhere to start Circle to Search.", HotkeyRecorder()),
                Row("Search with", "Engine used first when you circle something.", Combo(new[] { "Google", "Bing", "Yandex" }, _s.DefaultEngine, v => { _s.DefaultEngine = v; _s.Save(); }))));

            root.Children.Add(Section("File wheel", "Drag a file, then open the wheel to convert it, use a tool, or copy / move it."));
            var triggers = new[] { "Middle mouse button", "Shift", "Ctrl", "Alt", "Off" };
            root.Children.Add(CardOf(
                Row("Open the wheel with", "Press it while you are holding a dragged file.",
                    Combo(triggers, triggers[(int)_s.WheelTrigger], v => { _s.WheelTrigger = (WheelTrigger)Array.IndexOf(triggers, v); _s.Save(); })),
                Row("Only files from File Explorer or the desktop", "Keeps the wheel out of other apps and games.",
                    Toggle(_s.WheelOnlyFromExplorer, v => { _s.WheelOnlyFromExplorer = v; _s.Save(); }))));

            root.Children.Add(Section("General", null));
            var arabic = Button("Add Arabic", () => Program.InstallOcrLanguage("ar-SA"));
            root.Children.Add(CardOf(
                Row("Start Circlo with Windows", null, Toggle(_s.StartWithWindows, v => { _s.StartWithWindows = v; _s.Save(); Program.ApplyStartWithWindows(); })),
                Row("Arabic text recognition", "Lets you select Arabic text (asks for admin once).", arabic)));

            root.Children.Add(Section("Quick guide", null));
            root.Children.Add(Guide());

            root.Children.Add(new TextBlock { Text = "Circlo " + (System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(2) ?? "") + " · settings save automatically", Foreground = new SolidColorBrush(Text2), FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0) });

            Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
            MaxHeight = SystemParameters.WorkArea.Height - 40;
            root.Opacity = 1;
            var lift = new TranslateTransform(0, 8); root.RenderTransform = lift;
            Loaded += (s, e) =>
            {
                if (!SystemParameters.ClientAreaAnimation) { lift.Y = 0; return; }
                root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
                lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(280)) { EasingFunction = Motion.EaseOut });
            };
            PreviewKeyDown += OnRecordKey;
            Closed += (s, e) => { if (_recording) Program.SuspendHotkey(false); _open = null; };
        }

        // ---------- building blocks ----------

        private UIElement Header()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            try
            {
                row.Children.Add(new Image { Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "circlo-256.png"))), Width = 44, Height = 44, Margin = new Thickness(0, 0, 14, 0) });
            }
            catch { }
            var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            title.Children.Add(new TextBlock { Text = "Circlo", FontSize = 26, FontWeight = FontWeights.Bold, Foreground = Brand.Gradient() });
            title.Children.Add(new TextBlock { Text = "Circle to Search and file tools for Windows", FontSize = 12.5, Foreground = new SolidColorBrush(Text2) });
            row.Children.Add(title);
            return row;
        }

        /// <summary>Live status line with the current shortcut.</summary>
        private UIElement Status()
        {
            var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(Color.FromRgb(52, 211, 153)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 10, 0) };
            var text = new TextBlock { FontSize = 12.5, Foreground = new SolidColorBrush(Text2), VerticalAlignment = VerticalAlignment.Center };
            void Fill() { text.Inlines.Clear(); text.Inlines.Add("Running in the tray · press "); text.Inlines.Add(new System.Windows.Documents.Run(_s.HotkeyText()) { Foreground = Brushes.White, FontWeight = FontWeights.SemiBold }); text.Inlines.Add(" to Circle to Search"); }
            Fill();
            void Refresh() => Dispatcher.BeginInvoke(new Action(Fill));
            AppSettings.Changed += Refresh;
            Closed += (s, e) => AppSettings.Changed -= Refresh;
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(dot); sp.Children.Add(text);
            return new Border { Background = new SolidColorBrush(Color.FromArgb(14, 255, 255, 255)), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 10, 0, 0), Child = sp };
        }

        /// <summary>Key-cap chips that teach the three gestures.</summary>
        private UIElement Guide()
        {
            UIElement Key(string k) => new Border { Background = Ink.Brush(Ink.Overlay), BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), BorderThickness = new Thickness(1, 1, 1, 2),
                CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 0),
                Child = new TextBlock { Text = k, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White } };
            UIElement Line(string what, params string[] keys)
            {
                var keysPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                foreach (var k in keys) keysPanel.Children.Add(Key(k));
                var label = new TextBlock { Text = what, FontSize = 13, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
                var dp = new DockPanel { Margin = new Thickness(16, 10, 16, 10) };
                DockPanel.SetDock(keysPanel, Dock.Right);
                dp.Children.Add(keysPanel); dp.Children.Add(label);
                return dp;
            }
            return CardOf(
                Line("Circle to Search", _s.HotkeyText()),
                Line("Select text", "Press", "Drag"),
                Line("File wheel", "Drag a file", "Wheel click"),
                Line("Switch wheel mode", "Scroll"),
                Line("Close", "Esc"));
        }

        private static UIElement Section(string title, string sub)
        {
            var sp = new StackPanel { Margin = new Thickness(2, 18, 0, 8) };
            sp.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
            if (sub != null) sp.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = new SolidColorBrush(Text2), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            return sp;
        }

        private static Border CardOf(params UIElement[] rows)
        {
            var sp = new StackPanel();
            for (int i = 0; i < rows.Length; i++)
            {
                if (i > 0) sp.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Line), Margin = new Thickness(16, 0, 16, 0) });
                sp.Children.Add(rows[i]);
            }
            return new Border { Background = new SolidColorBrush(Card), CornerRadius = new CornerRadius(12), BorderBrush = new SolidColorBrush(Line), BorderThickness = new Thickness(1), Child = sp };
        }

        private static UIElement Row(string title, string sub, FrameworkElement control)
        {
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            text.Children.Add(new TextBlock { Text = title, FontSize = 13.5, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap });
            if (sub != null) text.Children.Add(new TextBlock { Text = sub, FontSize = 11.5, Foreground = new SolidColorBrush(Text2), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            control.VerticalAlignment = VerticalAlignment.Center;
            var dp = new DockPanel { Margin = new Thickness(16, 14, 16, 14) };
            DockPanel.SetDock(control, Dock.Right);
            dp.Children.Add(control); dp.Children.Add(text);
            var bg = new SolidColorBrush(Colors.Transparent);
            var row = new Border { Background = bg, CornerRadius = new CornerRadius(11), Child = dp };
            row.MouseEnter += (s, e) => bg.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Color.FromArgb(10, 255, 255, 255), Motion.Fast));
            row.MouseLeave += (s, e) => bg.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Colors.Transparent, Motion.Fast));
            return row;
        }

        /// <summary>Dark dropdown: a button showing the value and a dark menu of choices (the stock ComboBox is light-themed).</summary>
        private static FrameworkElement Combo(string[] items, string selected, Action<string> changed)
        {
            if (Array.IndexOf(items, selected) < 0) selected = items[0];
            var value = new TextBlock { Text = selected, Foreground = Brushes.White, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            var chevron = new TextBlock { Text = "", FontFamily = Glyphs.Font, FontSize = 11, Foreground = new SolidColorBrush(Text2), VerticalAlignment = VerticalAlignment.Center };
            var dp = new DockPanel();
            DockPanel.SetDock(chevron, Dock.Right);
            dp.Children.Add(chevron); dp.Children.Add(value);
            var box = new Border { Width = 190, Padding = new Thickness(12, 7, 10, 7), CornerRadius = new CornerRadius(8), Cursor = Cursors.Hand, Child = dp,
                Background = new SolidColorBrush(Color.FromRgb(36, 36, 46)), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromRgb(64, 64, 78)) };
            Motion.PressFeedback(box);
            box.MouseLeftButtonUp += (s, e) =>
            {
                var menu = DarkMenu.Create(box);
                foreach (var item in items)
                    DarkMenu.Add(menu, item, () => { value.Text = item; changed(item); }, true, item == value.Text ? "\uE73E" : null);
                menu.IsOpen = true;
            };
            return box;
        }

        /// <summary>A Windows-11-style toggle switch.</summary>
        private static FrameworkElement Toggle(bool on, Action<bool> changed)
        {
            var knob = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(3, 0, 3, 0) };
            var track = new Border { Width = 44, Height = 22, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1), Child = knob, Cursor = Cursors.Hand };
            var tt = new TranslateTransform(); knob.RenderTransform = tt;
            void Paint(bool v, bool animate)
            {
                track.Background = v ? Brand.Gradient() : new SolidColorBrush(Color.FromRgb(36, 36, 44));
                track.BorderBrush = v ? Brushes.Transparent : new SolidColorBrush(Color.FromRgb(110, 110, 125));
                knob.Background = v ? Brushes.White : new SolidColorBrush(Color.FromRgb(170, 170, 185));
                double x = v ? 22 : 0;
                if (animate && SystemParameters.ClientAreaAnimation) tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, TimeSpan.FromMilliseconds(180)) { EasingFunction = Motion.EaseOut });
                else tt.X = x;
            }
            Paint(on, false);
            track.MouseLeftButtonUp += (s, e) => { on = !on; Paint(on, true); changed(on); };
            return track;
        }

        private static FrameworkElement Button(string label, Action act)
        {
            var b = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 7, 16, 7), Background = new SolidColorBrush(Color.FromRgb(44, 44, 56)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(64, 64, 78)), BorderThickness = new Thickness(1), Cursor = Cursors.Hand,
                Child = new TextBlock { Text = label, Foreground = Brushes.White, FontSize = 13 } };
            Motion.PressFeedback(b);
            b.MouseLeftButtonUp += (s, e) => act();
            return b;
        }

        // ---------- shortcut recorder ----------

        private FrameworkElement HotkeyRecorder()
        {
            _hotkeyText = new TextBlock { Text = _s.HotkeyText(), Foreground = Brushes.White, FontSize = 13.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
            _hotkeyBox = new Border { Width = 190, Padding = new Thickness(10, 7, 10, 7), CornerRadius = new CornerRadius(8), Cursor = Cursors.Hand, Child = _hotkeyText,
                Background = new SolidColorBrush(Color.FromRgb(36, 36, 46)), BorderThickness = new Thickness(1.5), BorderBrush = new SolidColorBrush(Color.FromRgb(64, 64, 78)),
                ToolTip = "Click, then press the key or key combination you want" };
            Motion.PressFeedback(_hotkeyBox);
            _hotkeyBox.MouseLeftButtonUp += (s, e) => StartRecording();
            return _hotkeyBox;
        }

        private void StartRecording()
        {
            _recording = true;
            Program.SuspendHotkey(true); // so pressing the current shortcut doesn't start a capture
            _hotkeyText.Text = "Press keys…  (Esc cancels)";
            _hotkeyBox.BorderBrush = Brand.Gradient();
            Focus();
        }

        private void OnRecordKey(object sender, KeyEventArgs e)
        {
            if (!_recording) return;
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return; // wait for the main key
            if (key != Key.Escape)
            {
                int mods = 0; var m = Keyboard.Modifiers;
                if (m.HasFlag(ModifierKeys.Control)) mods |= Native.MOD_CONTROL;
                if (m.HasFlag(ModifierKeys.Alt)) mods |= Native.MOD_ALT;
                if (m.HasFlag(ModifierKeys.Shift)) mods |= Native.MOD_SHIFT;
                if (m.HasFlag(ModifierKeys.Windows)) mods |= Native.MOD_WIN;
                _s.HotkeyModifiers = mods; _s.HotkeyKey = KeyInterop.VirtualKeyFromKey(key);
                _s.Save();
            }
            _recording = false;
            Program.SuspendHotkey(false); // re-registers with the (possibly new) shortcut
            bool ok = Program.HotkeyRegistered;
            _hotkeyText.Text = _s.HotkeyText() + (ok ? "" : "  (in use by another app)");
            _hotkeyBox.BorderBrush = new SolidColorBrush(ok ? Color.FromRgb(64, 64, 78) : Color.FromRgb(234, 67, 53));
        }
    }
}
