using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Circlo
{
    public enum WheelMode { Convert, Tools, Actions }

    /// <summary>A non-activating ring of file-drop targets.</summary>
    public class WheelWindow : Window
    {
        private const double Size = 432, Outer = 190, Inner = 79, Corner = 10, Gap = 0.047;
        private static readonly Color Target = Color.FromRgb(34, 36, 47), Selected = Color.FromRgb(62, 55, 96);
        private static readonly Color Accent = Color.FromRgb(193, 178, 255);
        private static WheelWindow _current;
        private readonly int _drag;
        private WheelMode _mode;
        private DispatcherTimer _closeTimer;
        private readonly Canvas _canvas = new() { Width = Size, Height = Size };
        private readonly Canvas _segments = new() { Width = Size, Height = Size };
        private readonly TextBlock _title = new() { FontSize = 19, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextAlignment = TextAlignment.Center };
        private readonly TextBlock _hint = new() { FontSize = 11, Foreground = Ink.Brush(Ink.Text2), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) };
        private readonly StackPanel _steps = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };

        public static bool IsOpenFor(int drag) => _current?._drag == drag;

        internal static void ShowForDrag(int drag, Native.POINT origin, int direction)
        {
            if (IsOpenFor(drag)) { _current.Cycle(direction); return; }
            _current?.Close();
            _current = new WheelWindow(WheelMode.Convert, drag, origin);
            _current.Show();
        }

        public static void Open(WheelMode mode)
        {
            if (_current != null) { _current.SetMode(mode); return; }
            Native.GetCursorPos(out var origin);
            _current = new WheelWindow(mode, -1, origin);
            _current.Show();
        }

        private void Cycle(int direction)
        {
            int size = Enum.GetValues<WheelMode>().Length;
            SetMode((WheelMode)(((int)_mode + direction + size) % size));
        }

        public static void CloseSoon(int drag)
        {
            if (!IsOpenFor(drag)) return;
            var window = _current;
            window._closeTimer?.Stop();
            window._closeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
            window._closeTimer.Tick += (s, e) => window.Close();
            window._closeTimer.Start();
        }

        private WheelWindow(WheelMode mode, int drag, Native.POINT origin)
        {
            _drag = drag;
            Title = "Circlo File Wheel";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            Width = Height = Size;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            UseLayoutRounding = true;

            AddDisc(Outer + 8, Ink.Brush(Color.FromRgb(19, 20, 27)), Ink.Hairline);
            _canvas.Children.Add(_segments);
            AddDisc(Inner - 5, Ink.Brush(Color.FromRgb(27, 28, 38)), Ink.Brush(Color.FromRgb(63, 63, 80)));
            var hub = new StackPanel { Width = 126, Height = 112, IsHitTestVisible = false };
            hub.Children.Add(_title);
            hub.Children.Add(_hint);
            hub.Children.Add(_steps);
            Canvas.SetLeft(hub, (Size - hub.Width) / 2);
            Canvas.SetTop(hub, Size / 2 - 36);
            _canvas.Children.Add(hub);
            Content = new Viewbox { Child = _canvas };
            SetMode(mode, animate: false);

            SourceInitialized += (s, e) => Position(origin);
            Loaded += (s, e) => Motion.Appear(_canvas);
            Closed += (s, e) =>
            {
                _closeTimer?.Stop();
                if (_current == this) _current = null;
            };
        }

        private void Position(Native.POINT origin)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE,
                Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW);
            var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(origin.X, origin.Y)).WorkingArea;
            const uint flags = Native.SWP_NOZORDER | Native.SWP_NOACTIVATE;
            // Move to the destination monitor before reading its DPI.
            Native.SetWindowPos(hwnd, IntPtr.Zero, origin.X, origin.Y, 0, 0, flags | Native.SWP_NOSIZE);
            double scale = Math.Max(96u, Native.GetDpiForWindow(hwnd)) / 96.0;
            int pixels = Math.Min((int)Math.Round(Size * scale), Math.Min(area.Width, area.Height));
            Native.SetWindowPos(hwnd, IntPtr.Zero,
                Math.Clamp(origin.X - pixels / 2, area.Left, area.Right - pixels),
                Math.Clamp(origin.Y - pixels / 2, area.Top, area.Bottom - pixels),
                pixels, pixels, flags);
        }

        private void AddDisc(double radius, Brush fill, Brush stroke)
        {
            var disc = new Ellipse { Width = 2 * radius, Height = 2 * radius, Fill = fill, Stroke = stroke, StrokeThickness = 1 };
            Canvas.SetLeft(disc, Size / 2 - radius);
            Canvas.SetTop(disc, Size / 2 - radius);
            _canvas.Children.Add(disc);
        }

        private void SetMode(WheelMode mode, bool animate = true)
        {
            _mode = mode;
            _title.Text = mode.ToString();
            _hint.Text = "Scroll to switch mode";
            _steps.Children.Clear();
            foreach (WheelMode entry in Enum.GetValues<WheelMode>())
                _steps.Children.Add(new Border { Width = entry == mode ? 16 : 5, Height = 4, Margin = new Thickness(2, 0, 2, 0),
                    CornerRadius = new CornerRadius(2), Background = Ink.Brush(entry == mode ? Accent : Color.FromRgb(82, 83, 103)) });

            _segments.Children.Clear();
            var items = Catalog.For(mode);
            double step = 2 * Math.PI / items.Length;
            for (int i = 0; i < items.Length; i++)
            {
                double angle = -Math.PI / 2 + i * step;
                AddSegment(items[i], angle - step / 2 + Gap, angle + step / 2 - Gap);
            }
            if (animate) Motion.Appear(_segments);
        }

        private static Point Polar(double radius, double angle) =>
            new(Size / 2 + radius * Math.Cos(angle), Size / 2 + radius * Math.Sin(angle));

        private static Geometry RoundedSector(double start, double end)
        {
            double outerInset = Corner / Outer, innerInset = Corner / Inner;
            var outline = new PathFigure { StartPoint = Polar(Inner + Corner, start), IsClosed = true };
            outline.Segments.Add(new LineSegment(Polar(Outer - Corner, start), true));
            outline.Segments.Add(new QuadraticBezierSegment(Polar(Outer, start), Polar(Outer, start + outerInset), true));
            outline.Segments.Add(new ArcSegment(Polar(Outer, end - outerInset), new Size(Outer, Outer), 0, false, SweepDirection.Clockwise, true));
            outline.Segments.Add(new QuadraticBezierSegment(Polar(Outer, end), Polar(Outer - Corner, end), true));
            outline.Segments.Add(new LineSegment(Polar(Inner + Corner, end), true));
            outline.Segments.Add(new QuadraticBezierSegment(Polar(Inner, end), Polar(Inner, end - innerInset), true));
            outline.Segments.Add(new ArcSegment(Polar(Inner, start + innerInset), new Size(Inner, Inner), 0, false, SweepDirection.Counterclockwise, true));
            outline.Segments.Add(new QuadraticBezierSegment(Polar(Inner, start), outline.StartPoint, true));
            var geometry = new PathGeometry(new[] { outline });
            geometry.Freeze();
            return geometry;
        }

        private void AddSegment(WheelItem item, double start, double end)
        {
            var fill = Ink.Brush(Target);
            var wedge = new Path { Data = RoundedSector(start, end), Fill = fill, AllowDrop = true,
                Stroke = Ink.Hairline, StrokeThickness = 1 };
            System.Windows.Automation.AutomationProperties.SetName(wedge, item.Label);
            _segments.Children.Add(wedge);

            var center = Polar(136, (start + end) / 2);
            string glyph = Glyphs.For(item.Label);
            var label = new StackPanel { Width = 94, IsHitTestVisible = false };
            if (glyph != null)
                label.Children.Add(new TextBlock { Text = glyph, FontFamily = Glyphs.Font, FontSize = 19,
                    Foreground = Ink.Brush(Color.FromRgb(196, 192, 216)), TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 6) });
            label.Children.Add(new TextBlock { Text = item.Label, FontSize = glyph == null ? 16 : 12, FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White, TextAlignment = TextAlignment.Center });
            label.Measure(new Size(label.Width, double.PositiveInfinity));
            Canvas.SetLeft(label, center.X - label.Width / 2);
            Canvas.SetTop(label, center.Y - label.DesiredSize.Height / 2);
            _segments.Children.Add(label);

            void Highlight(bool on)
            {
                fill.Color = on ? Selected : Target;
                wedge.Stroke = on ? Ink.Brush(Accent) : Ink.Hairline;
                _hint.Text = on ? $"Release to {item.Label.ToLowerInvariant()}" : "Scroll to switch mode";
                if (on) Motion.Appear(label);
            }
            void AcceptDrag(object sender, DragEventArgs e)
            {
                bool valid = e.Data.GetDataPresent(DataFormats.FileDrop) && (e.AllowedEffects & DragDropEffects.Copy) != 0;
                e.Effects = valid ? DragDropEffects.Copy : DragDropEffects.None;
                if (e.RoutedEvent == DragDrop.DragEnterEvent && valid) Highlight(true);
                e.Handled = true;
            }
            wedge.DragEnter += AcceptDrag;
            wedge.DragOver += AcceptDrag;
            wedge.DragLeave += (s, e) => Highlight(false);
            wedge.Drop += (s, e) =>
            {
                e.Handled = true;
                e.Effects = DragDropEffects.None;
                if ((e.AllowedEffects & DragDropEffects.Copy) != 0
                    && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
                {
                    e.Effects = DragDropEffects.Copy;
                    Close();
                    Run(item, files);
                }
            };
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

    public record WheelItem(string Label, string Hint, Action<string[]> Action, bool RunsOnUi = false);

    /// <summary>Segoe Fluent Icons glyphs for wheel items (formats show their name instead).</summary>
    internal static class Glyphs
    {
        public static readonly FontFamily Font = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        private static readonly Dictionary<string, string> Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Compress"] = "", ["Resize 50%"] = "", ["Strip metadata"] = "", ["Gray"] = "",
            ["Zip"] = "", ["Unzip"] = "", ["Extract audio"] = "",
            ["Copy"] = "", ["Move…"] = "", ["Copy path"] = "", ["Terminal"] = "",
            ["Shelf"] = "", ["Reveal"] = ""
        };
        public static string For(string label) => Map.TryGetValue(label, out var g) ? g : null;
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
