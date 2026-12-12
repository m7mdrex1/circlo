using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Circlo
{
    public sealed class SettingsWindow : Window
    {
        private static SettingsWindow _open;
        private readonly AppSettings _settings = AppSettings.Current;
        private readonly Button _record = new() { MinWidth = 128 };
        private readonly TextBlock _shortcutStatus = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 0, 14, 12), Visibility = Visibility.Collapsed };
        private bool _recording;

        public static void ShowSingle()
        {
            if (_open != null)
            {
                if (_open.WindowState == WindowState.Minimized) _open.WindowState = WindowState.Normal;
                _open.Activate();
                return;
            }
            _open = new SettingsWindow();
            _open.Show();
            _open.Activate();
        }

        private SettingsWindow()
        {
            Title = "Circlo Settings";
            Width = 576;
            MaxWidth = SystemParameters.WorkArea.Width;
            MaxHeight = SystemParameters.WorkArea.Height - 24;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Ink.Brush(Ink.Canvas);
            Foreground = Ink.Brush(Ink.Text);
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            FontSize = 13;
#pragma warning disable WPF0001
            ThemeMode = System.Windows.ThemeMode.Dark;
#pragma warning restore WPF0001
            TitleBar.Darken(this, Ink.Canvas);

            var logo = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "circlo-256.png")));
            Icon = logo;
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            header.Children.Add(new Image { Source = logo, Width = 44, Height = 44, Margin = new Thickness(0, 0, 14, 0) });
            var heading = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            heading.Children.Add(Text("Settings", 25, Ink.Text, true));
            heading.Children.Add(Text("Shortcuts and preferences for Circlo", 13, Ink.Text2));
            header.Children.Add(heading);

            var root = new StackPanel { Margin = new Thickness(24, 20, 24, 22) };
            root.Children.Add(header);

            _record.Click += (s, e) => StartRecording();
            var reset = Command("Reset", () => ChangeShortcut(0, 0x24));
            reset.ToolTip = "Restore the Home shortcut";
            AutomationProperties.SetName(reset, "Reset Circle to Search shortcut to Home");
            var shortcut = new StackPanel { Orientation = Orientation.Horizontal };
            shortcut.Children.Add(_record);
            reset.Margin = new Thickness(6, 0, 0, 0);
            shortcut.Children.Add(reset);
            UpdateShortcut();
            if (Program.HotkeyAvailable == false)
                ShowShortcutStatus("Windows couldn’t register this shortcut. Choose another or reset it.", true);

            var engines = new[] { "Google", "Bing", "Yandex" };
            root.Children.Add(Section("Circle to Search",
                Row("Keyboard shortcut", "Click the shortcut, then press the keys you want.", shortcut),
                _shortcutStatus,
                Row("Image search engine", null, Choice(engines, Array.IndexOf(engines, _settings.DefaultEngine),
                    i => { _settings.DefaultEngine = engines[i]; _settings.Save(); }))));

            var triggers = new[] { "Middle mouse button", "Shift", "Ctrl", "Alt", "Off" };
            var wheelInstructions = Text("", 12, Ink.Text2);
            wheelInstructions.TextWrapping = TextWrapping.Wrap;
            wheelInstructions.Margin = new Thickness(14, 3, 14, 13);
            void UpdateWheelInstructions()
            {
                wheelInstructions.Text = !Program.MouseHookAvailable ? "Windows couldn’t start the mouse listener. Quit and reopen Circlo to try again."
                    : _settings.WheelTrigger == WheelTrigger.Off ? "Choose a trigger to turn the file menu on."
                    : _settings.WheelTrigger == WheelTrigger.MiddleClick
                    ? "In Explorer, hold the scroll wheel down on a file and drag. Hover over a category, then release on an action."
                    : $"Start dragging a file, then press {_settings.WheelTrigger}. Hover over a category, then release on an action.";
            }
            UpdateWheelInstructions();
            root.Children.Add(Section("File menu",
                Row("Open the menu with", null, Choice(triggers, (int)_settings.WheelTrigger,
                    i => { _settings.WheelTrigger = (WheelTrigger)i; _settings.Save(); UpdateWheelInstructions(); })),
                wheelInstructions,
                Row("Only open in File Explorer or on the desktop", null, Check(_settings.WheelOnlyFromExplorer,
                    value => { _settings.WheelOnlyFromExplorer = value; _settings.Save(); }))));

            root.Children.Add(Section("General",
                Row("Start with Windows", null, Check(_settings.StartWithWindows,
                    value => { _settings.StartWithWindows = value; _settings.Save(); Program.ApplyStartWithWindows(); })),
                ArabicRecognitionRow()));
            root.Children.Add(Section("Updates", UpdateRow()));

            Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            PreviewKeyDown += OnRecordKey;
            Deactivated += (s, e) => CancelRecording();
            Closed += (s, e) => { CancelRecording(); _open = null; };
        }

        private FrameworkElement UpdateRow()
        {
            var button = new Button { Content = "Check for updates", MinHeight = 32, Padding = new Thickness(11, 4, 11, 4) };
            var status = Text("", 12, Ink.Text2);
            status.TextWrapping = TextWrapping.Wrap;
            status.Margin = new Thickness(14, 0, 14, 10);
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            var panel = new StackPanel();
            panel.Children.Add(Row($"Circlo {AppUpdate.VersionText}", null, button));
            panel.Children.Add(status);

            void Render()
            {
                button.IsEnabled = !AppUpdate.Busy;
                status.Text = AppUpdate.Status;
                UIElementAutomationPeer.FromElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }

            button.Click += async (s, e) =>
            {
                if (await AppUpdate.CheckAsync()) Application.Current.Shutdown();
            };
            AppUpdate.Changed += Render;
            Closed += (s, e) => AppUpdate.Changed -= Render;
            Render();
            return panel;
        }

        private FrameworkElement ArabicRecognitionRow()
        {
            var button = new Button { MinWidth = 94, MinHeight = 32, Padding = new Thickness(11, 4, 11, 4) };
            var installed = Text("✓ Installed", 13, Color.FromRgb(154, 223, 181), true);
            var action = new Grid();
            action.Children.Add(button);
            action.Children.Add(installed);

            var status = Text("", 12, Ink.Text2);
            status.TextWrapping = TextWrapping.Wrap;
            status.Margin = new Thickness(14, 0, 14, 9);
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            var progress = new ProgressBar { Height = 4, Margin = new Thickness(14, 0, 14, 13) };
            AutomationProperties.SetName(progress, "Arabic language pack installation");
            var row = new StackPanel();
            row.Children.Add(Row("Arabic text recognition", "Recognize and copy Arabic text from your screen.", action));
            row.Children.Add(status);
            row.Children.Add(progress);

            void Render()
            {
                var state = ArabicOcrInstall.State;
                bool installedNow = state is ArabicOcrState.Installed or ArabicOcrState.ReopenCirclo or ArabicOcrState.RestartWindows;
                button.Visibility = installedNow ? Visibility.Collapsed : Visibility.Visible;
                installed.Visibility = installedNow ? Visibility.Visible : Visibility.Collapsed;
                button.IsEnabled = !ArabicOcrInstall.IsBusy;
                button.Content = state switch
                {
                    ArabicOcrState.AwaitingApproval => "Waiting…",
                    ArabicOcrState.Installing => "Installing…",
                    ArabicOcrState.Cancelled or ArabicOcrState.Failed => "Try again",
                    _ => "Add Arabic"
                };
                AutomationProperties.SetName(button, $"{button.Content} — Arabic text recognition");
                status.Text = state switch
                {
                    ArabicOcrState.AwaitingApproval => "Approve the Windows permission prompt to continue.",
                    ArabicOcrState.Installing => "Windows is downloading and installing the language pack.",
                    ArabicOcrState.ReopenCirclo => "Quit Circlo from the tray and reopen it to start using Arabic recognition.",
                    ArabicOcrState.RestartWindows => "Restart Windows to finish setting up Arabic recognition.",
                    ArabicOcrState.Cancelled => "Installation cancelled. You can try again anytime.",
                    ArabicOcrState.Failed => "Windows couldn’t install the language pack. Check Windows Update and try again.",
                    _ => ""
                };
                status.Foreground = Ink.Brush(state == ArabicOcrState.Failed ? Color.FromRgb(255, 172, 159) : Ink.Text2);
                status.Visibility = status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                bool showProgress = state == ArabicOcrState.Installing && SystemParameters.ClientAreaAnimation;
                progress.IsIndeterminate = showProgress;
                progress.Visibility = showProgress ? Visibility.Visible : Visibility.Collapsed;
                UIElementAutomationPeer.FromElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }

            button.Click += async (s, e) => await ArabicOcrInstall.InstallAsync();
            ArabicOcrInstall.Refresh();
            Render();
            ArabicOcrInstall.Changed += Render;
            Closed += (s, e) => ArabicOcrInstall.Changed -= Render;
            return row;
        }

        private static StackPanel Section(string title, params UIElement[] rows)
        {
            var section = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
            var heading = Text(title, 15, Ink.Text, true);
            heading.Margin = new Thickness(2, 0, 0, 7);
            AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
            section.Children.Add(heading);
            var list = new StackPanel();
            foreach (var row in rows) list.Children.Add(row);
            section.Children.Add(new Border { Background = Ink.Brush(Ink.Surface), BorderBrush = Ink.Hairline,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Child = list });
            return section;
        }

        private static FrameworkElement Row(string title, string description, FrameworkElement control)
        {
            var row = new Grid { Margin = new Thickness(14, 10, 14, 10), MinHeight = 32 };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            var label = Text(title, 13, Ink.Text, true);
            label.TextWrapping = TextWrapping.Wrap;
            labels.Children.Add(label);
            if (description != null)
            {
                var detail = Text(description, 12, Ink.Text2);
                detail.Margin = new Thickness(0, 3, 0, 0);
                detail.TextWrapping = TextWrapping.Wrap;
                labels.Children.Add(detail);
            }
            if (AutomationProperties.GetName(control).Length == 0)
                AutomationProperties.SetLabeledBy(control, label);
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            row.Children.Add(labels);
            row.Children.Add(control);
            return row;
        }

        private static TextBlock Text(string value, double size, Color color, bool strong = false) =>
            new() { Text = value, FontSize = size, Foreground = Ink.Brush(color), FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal };

        private static Button Command(string title, Action action)
        {
            var button = new Button { Content = title, MinHeight = 32, Padding = new Thickness(11, 4, 11, 4) };
            button.Click += (s, e) => action();
            return button;
        }

        private static ComboBox Choice(string[] items, int index, Action<int> changed)
        {
            var control = new ComboBox { ItemsSource = items, SelectedIndex = Math.Clamp(index, 0, items.Length - 1),
                MinWidth = 164, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center };
            control.SelectionChanged += (s, e) => { if (control.SelectedIndex >= 0) changed(control.SelectedIndex); };
            return control;
        }

        private static CheckBox Check(bool selected, Action<bool> changed)
        {
            var check = new CheckBox { IsChecked = selected, MinHeight = 29 };
            check.Checked += (s, e) => changed(true);
            check.Unchecked += (s, e) => changed(false);
            return check;
        }

        private void UpdateShortcut()
        {
            string shortcut = _settings.HotkeyText();
            _record.Content = shortcut;
            _record.MinHeight = 32;
            AutomationProperties.SetName(_record, $"Change Circle to Search shortcut. Current shortcut: {shortcut}");
        }

        private void ShowShortcutStatus(string message, bool error = false)
        {
            _shortcutStatus.Text = message;
            _shortcutStatus.Foreground = Ink.Brush(error ? Color.FromRgb(255, 172, 159) : Ink.Text2);
            _shortcutStatus.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void StartRecording()
        {
            if (_recording) return;
            _recording = true;
            Program.SuspendHotkey(true);
            _record.Content = "Press keys…";
            ShowShortcutStatus("Press a key or combination. Press Esc to cancel.");
        }

        private void CancelRecording()
        {
            if (!_recording) return;
            _recording = false;
            Program.SuspendHotkey(false);
            UpdateShortcut();
            ShowShortcutStatus("");
        }

        private void ChangeShortcut(int modifiers, int key)
        {
            _recording = false;
            bool success = Program.TrySetHotkey(modifiers, key);
            UpdateShortcut();
            ShowShortcutStatus(success ? "" : "That shortcut is unavailable. Choose another key or combination.", !success);
        }

        private void OnRecordKey(object sender, KeyEventArgs e)
        {
            if (!_recording) return;
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { CancelRecording(); return; }
            if (e.IsRepeat || key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (vk == 0) return;
            int mods = 0;
            var modifiers = Keyboard.Modifiers;
            if (modifiers.HasFlag(ModifierKeys.Control)) mods |= Native.MOD_CONTROL;
            if (modifiers.HasFlag(ModifierKeys.Alt)) mods |= Native.MOD_ALT;
            if (modifiers.HasFlag(ModifierKeys.Shift)) mods |= Native.MOD_SHIFT;
            if (modifiers.HasFlag(ModifierKeys.Windows)) mods |= Native.MOD_WIN;
            ChangeShortcut(mods, vk);
        }
    }
}
