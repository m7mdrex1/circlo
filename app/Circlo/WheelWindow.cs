using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Circlo
{
    /// <summary>A non-activating drop menu with one level of contextual choices.</summary>
    public sealed class WheelWindow : Window
    {
        private const int MenuWidth = 212, OptionsWidth = 246, Gap = 6, MenuHeight = 354;
        private const int TotalWidth = MenuWidth + Gap + OptionsWidth;
        private static readonly Brush Clear = Brushes.Transparent, Active = Ink.Brush(Color.FromRgb(54, 47, 82));
        private static readonly Brush Muted = Ink.Brush(Color.FromRgb(160, 158, 174));
        private static WheelWindow _current;
        private readonly int _drag;
        private readonly Canvas _surface = new() { Width = TotalWidth, Height = MenuHeight };
        private readonly StackPanel _categoryPanel = new(), _optionPanel = new();
        private readonly TextBlock _fileName = Text("Drag files here", 12, Ink.Brush(Ink.Text2));
        private readonly List<(Border Row, FileMenuGroup Group)> _categories = new();
        private readonly List<(Border Row, WheelItem Item, bool Enabled)> _options = new();
        private readonly Border _menu, _flyout;
        private string[] _files;
        private FileKind _kinds;
        private FileMenuGroup _group;
        private DispatcherTimer _closeTimer;

        internal static void ShowForDrag(int drag, Native.POINT origin)
        {
            if (_current?._drag == drag) return;
            _current?.Close();
            _current = new WheelWindow(drag, origin);
            _current.Show();
        }

        internal static WheelWindow Preview(bool expanded)
        {
            var window = new WheelWindow(-1, default);
            window.SetFiles(new[] { "Photo.png" });
            if (expanded) window.Expand(Catalog.Groups[0]);
            return window;
        }

        public static void CloseSoon(int drag)
        {
            var window = _current;
            if (window?._drag != drag) return;
            window._closeTimer?.Stop();
            window._closeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
            window._closeTimer.Tick += (s, e) => window.Close();
            window._closeTimer.Start();
        }

        private WheelWindow(int drag, Native.POINT origin)
        {
            _drag = drag;
            Title = "Circlo File Menu";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = ShowActivated = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            Width = TotalWidth;
            Height = MenuHeight;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            UseLayoutRounding = true;
            AllowDrop = true;

            var source = new StackPanel { Margin = new Thickness(9, 6, 9, 9) };
            source.Children.Add(Text("File menu", 16, Ink.Brush(Ink.Text), true));
            source.Children.Add(_fileName);
            _categoryPanel.Children.Add(source);
            foreach (var group in Catalog.Groups)
            {
                var chevron = new TextBlock { Text = "\uE76C", FontFamily = Glyphs.Font, FontSize = 10, Foreground = Muted,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                var content = new DockPanel();
                DockPanel.SetDock(chevron, Dock.Right);
                content.Children.Add(chevron);
                var glyph = new TextBlock { Text = group.Glyph, FontFamily = Glyphs.Font, FontSize = 15,
                    Width = 25, Foreground = Ink.Brush(Ink.Text2), VerticalAlignment = VerticalAlignment.Center };
                content.Children.Add(glyph);
                content.Children.Add(Text(group.Label, 13, Ink.Brush(Ink.Text), true));
                var row = Row(content, 42, group.Label);
                _categories.Add((row, group));
                _categoryPanel.Children.Add(row);
            }

            _menu = Card(MenuWidth, _categoryPanel);
            _flyout = Card(OptionsWidth, _optionPanel);
            _flyout.Visibility = Visibility.Collapsed;
            Canvas.SetLeft(_flyout, MenuWidth + Gap);
            _surface.Children.Add(_menu);
            _surface.Children.Add(_flyout);
            Content = new Viewbox { Child = _surface };

            if (drag >= 0) SourceInitialized += (s, e) => Position(origin);
            PreviewDragEnter += Track;
            PreviewDragOver += Track;
            PreviewDrop += DropFile;
            Closed += (s, e) =>
            {
                _closeTimer?.Stop();
                if (_current == this) _current = null;
            };
        }

        private static TextBlock Text(string value, double size, Brush brush, bool strong = false) =>
            new() { Text = value, FontSize = size, Foreground = brush, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

        private static Border Card(double width, UIElement child) =>
            new() { Width = width, CornerRadius = new CornerRadius(13), Padding = new Thickness(6),
                Background = Ink.Brush(Ink.Surface), BorderBrush = Ink.Brush(Color.FromRgb(49, 49, 62)), BorderThickness = new Thickness(1), Child = child };

        private static Border Row(UIElement child, double height, string description)
        {
            var row = new Border { Height = height, Padding = new Thickness(9, 0, 9, 0), CornerRadius = new CornerRadius(7),
                Background = Clear, Child = child };
            AutomationProperties.SetName(row, description);
            return row;
        }

        private void Position(Native.POINT origin)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE,
                Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW);
            var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(origin.X, origin.Y)).WorkingArea;
            const uint flags = Native.SWP_NOZORDER | Native.SWP_NOACTIVATE;
            Native.SetWindowPos(hwnd, IntPtr.Zero, origin.X, origin.Y, 0, 0, flags | Native.SWP_NOSIZE);
            double dpi = Native.GetDpiForWindow(hwnd) / 96.0;
            double scale = Math.Min(dpi > 0 ? dpi : 1, Math.Min(area.Width / (double)TotalWidth, area.Height / (double)MenuHeight));
            int width = (int)(TotalWidth * scale), height = (int)(MenuHeight * scale);
            bool left = origin.X + width - 24 * scale > area.Right && origin.X - area.Left > area.Right - origin.X;
            if (left)
            {
                Canvas.SetLeft(_menu, OptionsWidth + Gap);
                Canvas.SetLeft(_flyout, 0);
                foreach (var entry in _categories)
                    ((TextBlock)((DockPanel)entry.Row.Child).Children[0]).Text = "\uE76B";
            }
            double offset = left ? OptionsWidth + Gap + 24 : 24;
            Native.SetWindowPos(hwnd, IntPtr.Zero, Math.Clamp(origin.X - (int)(offset * scale), area.Left, area.Right - width),
                Math.Clamp(origin.Y - (int)(25 * scale), area.Top, area.Bottom - height), width, height, flags);
        }

        private void SetFiles(string[] files)
        {
            _files = files;
            _kinds = files.Aggregate((FileKind)0, (kinds, file) => kinds | Catalog.KindOf(file));
            _fileName.Text = files.Length == 1 ? Path.GetFileName(files[0]) : $"{files.Length} items";
        }

        private void Expand(FileMenuGroup group)
        {
            if (_group == group) return;
            _group = group;
            foreach (var entry in _categories) entry.Row.Background = entry.Group == group ? Active : Clear;
            _options.Clear();
            _optionPanel.Children.Clear();
            var title = Text(group.Label, 13, Ink.Brush(Ink.Text), true);
            title.Margin = new Thickness(9, 6, 9, 7);
            _optionPanel.Children.Add(title);
            foreach (var item in group.Items)
            {
                string unavailable = item.UnavailableFor(_files, _kinds);
                var content = new DockPanel();
                if (unavailable != null)
                {
                    var reason = Text(unavailable, 11, Muted);
                    reason.Margin = new Thickness(8, 0, 0, 0);
                    DockPanel.SetDock(reason, Dock.Right);
                    content.Children.Add(reason);
                }
                content.Children.Add(Text(item.Label, 13, unavailable == null ? Ink.Brush(Ink.Text) : Muted, unavailable == null));
                var row = Row(content, 34, unavailable == null ? $"{item.Label}. {item.Hint}" : $"{item.Label}. Unavailable: {unavailable}");
                _options.Add((row, item, unavailable == null));
                _optionPanel.Children.Add(row);
            }
            _flyout.Visibility = Visibility.Visible;
        }

        private static bool Over(DragEventArgs e, Border row)
        {
            Point p = e.GetPosition(row);
            return row.RenderSize.Width > 0 && new Rect(row.RenderSize).Contains(p);
        }

        private void Track(object sender, DragEventArgs e)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            if ((e.AllowedEffects & DragDropEffects.Copy) == 0) return;
            if (_files == null)
            {
                if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
                SetFiles(files);
            }

            foreach (var entry in _categories)
                if (Over(e, entry.Row)) { Expand(entry.Group); break; }

            foreach (var entry in _options)
            {
                bool active = entry.Enabled && Over(e, entry.Row);
                entry.Row.Background = active ? Active : Clear;
                if (active) e.Effects = DragDropEffects.Copy;
            }
        }

        private void DropFile(object sender, DragEventArgs e)
        {
            e.Handled = true;
            e.Effects = DragDropEffects.None;
            if ((e.AllowedEffects & DragDropEffects.Copy) == 0 || _files == null) return;
            foreach (var entry in _options)
            {
                if (!entry.Enabled || !Over(e, entry.Row)) continue;
                e.Effects = DragDropEffects.Copy;
                Close();
                Run(entry.Item, _files.Where(path => !entry.Item.IsSameFormat(path)).ToArray());
                return;
            }
        }

        private static void Run(WheelItem item, string[] files)
        {
            if (item.RunsOnUi) { Guard(() => item.Action(files)); return; }
            Toast.Show($"{item.Label}: working on {files.Length} file(s)…");
            Task.Run(() =>
            {
                string msg;
                try { item.Action(files); msg = $"{item.Label}: done."; }
                catch (Exception ex) { msg = $"{item.Label} failed: {ex.Message}"; }
                Application.Current.Dispatcher.BeginInvoke(new Action(() => Toast.Show(msg)));
            });
        }

        private static void Guard(Action a)
        {
            try { a(); } catch (Exception ex) { Toast.Show("Failed: " + ex.Message); }
        }
    }

    [Flags]
    public enum FileKind { Image = 1, Video = 2, Audio = 4, Zip = 8, Folder = 16, Other = 32, All = 63 }

    public record FileMenuGroup(string Label, string Glyph, WheelItem[] Items);

    public record WheelItem(string Label, string Hint, Action<string[]> Action, bool RunsOnUi = false,
        FileKind Allowed = FileKind.All, string Restriction = null, string Extension = null, string AlternateExtension = null)
    {
        public string UnavailableFor(string[] files, FileKind selection)
        {
            if ((selection & ~Allowed) != 0) return Restriction;
            if (Extension != null && files.All(IsSameFormat)) return $"Already {Label}";
            return null;
        }

        public bool IsSameFormat(string path)
        {
            if (Extension == null) return false;
            string ext = Path.GetExtension(path);
            return Extension.Equals(ext, StringComparison.OrdinalIgnoreCase)
                || string.Equals(AlternateExtension, ext, StringComparison.OrdinalIgnoreCase);
        }
    }

    internal static class Glyphs
    {
        public static readonly FontFamily Font = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    }

    /// <summary>Circlo brand colours.</summary>
    internal static class Brand
    {
        public static readonly Color Violet = Color.FromRgb(124, 92, 255), Cyan = Color.FromRgb(34, 211, 238), Pink = Color.FromRgb(244, 114, 182);
        public static LinearGradientBrush Gradient() => new LinearGradientBrush(new GradientStopCollection
        {
            new GradientStop(Cyan, 0), new GradientStop(Violet, 0.55), new GradientStop(Pink, 1)
        }, 35);
    }

    /// <summary>Small transient notification near the bottom-right of the work area.</summary>
    public static class Toast
    {
        public static void Show(string text)
        {
            var bar = new Border { Width = 4, CornerRadius = new CornerRadius(2), Background = Brand.Gradient(), Margin = new Thickness(0, 0, 12, 0) };
            var row = new DockPanel();
            DockPanel.SetDock(bar, Dock.Left);
            row.Children.Add(bar);
            row.Children.Add(new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            var w = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true,
                ShowInTaskbar = false, ShowActivated = false, SizeToContent = SizeToContent.WidthAndHeight,
                Content = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(242, 26, 26, 32)), CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(12, 12, 18, 12), MaxWidth = 440, Margin = new Thickness(16),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), BorderThickness = new Thickness(1),
                    Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 20, ShadowDepth = 0, Opacity = 0.5 },
                    Child = row
                }
            };
            w.Loaded += (s, e) =>
            {
                var wa = SystemParameters.WorkArea;
                w.Left = wa.Right - w.ActualWidth - 8; w.Top = wa.Bottom - w.ActualHeight - 8;
                Motion.Appear(w);
            };
            w.Show();
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
            t.Tick += (s, e) => { t.Stop(); w.Close(); };
            t.Start();
        }
    }
}
