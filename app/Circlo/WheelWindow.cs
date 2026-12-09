using System;
using System.Collections.Generic;
using System.Linq;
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

    /// <summary>
    /// The file wheel: a ring of drop targets around the cursor, opened mid-drag. Each segment is a
    /// drop target with an icon and label; the hub shows the mode. Scrolling or pressing the trigger
    /// again switches between Convert, Tools and Actions without closing.
    /// </summary>
    public class WheelWindow : Window
    {
        private const double Size = 440, Outer = 196, Inner = 74, Gap = 0.035; // gap between segments, radians
        private static WheelWindow _current;
        private WheelMode _mode;
        private DispatcherTimer _closeTimer;
        private readonly Canvas _canvas = new Canvas { Width = Size, Height = Size };
        private readonly Canvas _segments = new Canvas { Width = Size, Height = Size };
        private TextBlock _title;
        private StackPanel _dots;

        public static bool IsOpen => _current != null;

        public static void Open(WheelMode mode)
        {
            if (_current != null) { _current.SetMode(mode); return; }
            _current = new WheelWindow(mode);
            _current.Show();
        }

        /// <summary>Next (+1) or previous (-1) mode.</summary>
        public static void Cycle(int direction)
        {
            if (_current == null) return;
            int n = Enum.GetValues(typeof(WheelMode)).Length;
            _current.SetMode((WheelMode)((((int)_current._mode + direction) % n + n) % n));
        }

        public static void CloseSoon()
        {
            // The drop event arrives just after the button-up; give it time before closing.
            var w = _current;
            if (w == null) return;
            w._closeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            w._closeTimer.Tick += (s, e) => { w._closeTimer.Stop(); w.Close(); };
            w._closeTimer.Start();
        }

        private WheelWindow(WheelMode mode)
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            Topmost = true; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
            Width = Size; Height = Size;

            // Base disc behind the segments (also a drop surface, so dropping in a gap does nothing harmful).
            var disc = new Ellipse { Width = Outer * 2 + 16, Height = Outer * 2 + 16, Fill = new SolidColorBrush(Color.FromArgb(235, 22, 22, 28)), AllowDrop = true,
                Stroke = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), StrokeThickness = 1,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 0, Opacity = 0.55 } };
            Canvas.SetLeft(disc, Size / 2 - Outer - 8); Canvas.SetTop(disc, Size / 2 - Outer - 8);
            _canvas.Children.Add(disc);
            _canvas.Children.Add(_segments);

            // Hub: brand ring, mode title, mode dots, hint.
            var hubRing = new Ellipse { Width = Inner * 2 - 10, Height = Inner * 2 - 10, StrokeThickness = 3, Stroke = Brand.Gradient(), Fill = new SolidColorBrush(Color.FromRgb(28, 28, 36)) };
            Canvas.SetLeft(hubRing, Size / 2 - Inner + 5); Canvas.SetTop(hubRing, Size / 2 - Inner + 5);
            _canvas.Children.Add(hubRing);
            _title = new TextBlock { Foreground = Brushes.White, FontSize = 17, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
            _dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 4) };
            var hint = new TextBlock { Text = "scroll to switch", Foreground = new SolidColorBrush(Color.FromRgb(140, 140, 155)), FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center };
            var hub = new StackPanel { Width = Inner * 2, IsHitTestVisible = false };
            hub.Children.Add(_title); hub.Children.Add(_dots); hub.Children.Add(hint);
            hub.Measure(new Size(Inner * 2, double.PositiveInfinity));
            Canvas.SetLeft(hub, Size / 2 - Inner); Canvas.SetTop(hub, Size / 2 - 30);
            _canvas.Children.Add(hub);
            Content = _canvas;

            SetMode(mode);

            SourceInitialized += (s, e) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW);
                Native.GetCursorPos(out var p);
                double scale = Native.GetDpiForWindow(hwnd) / 96.0;
                int px = (int)(Size * scale);
                Native.SetWindowPos(hwnd, IntPtr.Zero, p.X - px / 2, p.Y - px / 2, px, px, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            };
            Loaded += (s, e) =>
            {
                if (!SystemParameters.ClientAreaAnimation) return;
                // Pop in: scale + fade from the cursor.
                var st = new ScaleTransform(0.96, 0.96, Size / 2, Size / 2);
                _canvas.RenderTransform = st;
                var ease = Motion.EaseOut;
                st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1, Motion.Fast) { EasingFunction = ease });
                st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1, Motion.Fast) { EasingFunction = ease });
                _canvas.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
            };
            Closed += (s, e) => { if (_current == this) _current = null; };
        }

        private void SetMode(WheelMode mode)
        {
            _mode = mode;
            _title.Text = mode.ToString();
            _dots.Children.Clear();
            foreach (WheelMode m in Enum.GetValues(typeof(WheelMode)))
                _dots.Children.Add(new Ellipse { Width = 6, Height = 6, Margin = new Thickness(3, 0, 3, 0),
                    Fill = m == mode ? (Brush)Brand.Gradient() : new SolidColorBrush(Color.FromRgb(70, 70, 82)) });

            _segments.Children.Clear();
            var items = Catalog.For(mode);
            double step = 2 * Math.PI / items.Length;
            for (int i = 0; i < items.Length; i++)
            {
                double a0 = -Math.PI / 2 - step / 2 + i * step + Gap, a1 = a0 + step - 2 * Gap;
                AddSegment(items[i], a0, a1);
            }
            Motion.Appear(_segments);
        }

        private static Point Polar(double r, double a) => new Point(Size / 2 + r * Math.Cos(a), Size / 2 + r * Math.Sin(a));

        private void AddSegment(WheelItem item, double a0, double a1)
        {
            // Ring wedge from the inner to the outer radius.
            var fig = new PathFigure { StartPoint = Polar(Inner, a0), IsClosed = true };
            fig.Segments.Add(new LineSegment(Polar(Outer, a0), true));
            fig.Segments.Add(new ArcSegment(Polar(Outer, a1), new Size(Outer, Outer), 0, a1 - a0 > Math.PI, SweepDirection.Clockwise, true));
            fig.Segments.Add(new LineSegment(Polar(Inner, a1), true));
            fig.Segments.Add(new ArcSegment(Polar(Inner, a0), new Size(Inner, Inner), 0, a1 - a0 > Math.PI, SweepDirection.Counterclockwise, true));
            var normal = new SolidColorBrush(Color.FromRgb(38, 38, 48));
            var wedge = new Path { Data = new PathGeometry(new[] { fig }), Fill = normal, AllowDrop = true, ToolTip = item.Hint,
                Stroke = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)), StrokeThickness = 1 };
            _segments.Children.Add(wedge);

            // Icon + label at the middle of the wedge.
            double mid = (a0 + a1) / 2, r = (Inner + Outer) / 2 + 4;
            var c = Polar(r, mid);
            string glyph = Glyphs.For(item.Label);
            var label = new StackPanel { Width = 88, IsHitTestVisible = false };
            var icon = new TextBlock
            {
                Text = glyph ?? item.Label, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Brushes.White,
                FontFamily = glyph != null ? Glyphs.Font : new FontFamily("Segoe UI Variable Display, Segoe UI"),
                FontSize = glyph != null ? 22 : 17, FontWeight = glyph != null ? FontWeights.Normal : FontWeights.Bold
            };
            label.Children.Add(icon);
            if (glyph != null)
                label.Children.Add(new TextBlock { Text = item.Label, Foreground = new SolidColorBrush(Color.FromRgb(200, 200, 212)), FontSize = 11.5,
                    HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            label.Measure(new Size(88, double.PositiveInfinity));
            Canvas.SetLeft(label, c.X - 44); Canvas.SetTop(label, c.Y - label.DesiredSize.Height / 2);
            _segments.Children.Add(label);

            void Hot(bool on)
            {
                wedge.Fill = on ? Brand.Gradient() : normal;
                label.RenderTransform = new ScaleTransform(on ? 1.08 : 1, on ? 1.08 : 1, 44, label.DesiredSize.Height / 2);
            }
            wedge.DragEnter += (s, e) => { Hot(true); e.Effects = DragDropEffects.Copy; };
            wedge.DragOver += (s, e) => { e.Effects = DragDropEffects.Copy; e.Handled = true; };
            wedge.DragLeave += (s, e) => Hot(false);
            wedge.Drop += (s, e) =>
            {
                e.Handled = true;
                if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                {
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
