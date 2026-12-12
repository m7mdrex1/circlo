using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Drawing = System.Drawing;
using PixelFormat = System.Drawing.Imaging.PixelFormat;
using Path = System.Windows.Shapes.Path;

namespace Circlo
{
    /// <summary>
    /// Circle to Search for Windows, modelled on the Android Circle to Search flow:
    /// frozen screen with a light Google-colour tint and border, a header (close · engine · menu),
    /// a bottom bar of actions, gradient-glow drawing, a Lens-style bracketed selection with
    /// resizable corners, and actions that open results in the default browser.
    /// Pressing on text selects it word by word for copying.
    /// </summary>
    public class CaptureOverlay : Window
    {
        private static CaptureOverlay _open;

        private static readonly Color GBlue = Color.FromRgb(66, 133, 244), GRed = Color.FromRgb(234, 67, 53),
                                      GYellow = Color.FromRgb(251, 188, 5), GGreen = Color.FromRgb(52, 168, 83);
        private static readonly Color Surface = Color.FromRgb(31, 31, 31), SurfaceHi = Color.FromRgb(45, 46, 49);
        private static Brush GoogleGradient(byte a, bool vertical = true) => new LinearGradientBrush(
            new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(a, GBlue.R, GBlue.G, GBlue.B), 0),
                new GradientStop(Color.FromArgb(a, GRed.R, GRed.G, GRed.B), 0.33),
                new GradientStop(Color.FromArgb(a, GYellow.R, GYellow.G, GYellow.B), 0.66),
                new GradientStop(Color.FromArgb(a, GGreen.R, GGreen.G, GGreen.B), 1)
            }, vertical ? 90 : 0);

        private enum Engine { Google, Bing, Yandex }

        // ---- screen state ----
        private readonly Drawing.Bitmap _shot;
        private readonly bool _preview;
        private readonly int _vx, _vy;
        private double _sx = 1, _sy = 1; // screenshot pixels per overlay DIP

        // ---- visual layers ----
        private readonly Canvas _canvas = new Canvas { Background = Brushes.Transparent, ClipToBounds = true };
        private readonly Path _tint = new Path { IsHitTestVisible = false };
        private readonly Canvas _wordLayer = new Canvas { IsHitTestVisible = false };
        private readonly Canvas _selLayer = new Canvas { IsHitTestVisible = false };
        private BitmapSource _frozen;            // the frozen screenshot, also used by the magnifier
        private Border _loupe;                   // Android-style magnifier shown while dragging a selection
        private readonly Polyline _glow, _core;
        private readonly Path _brackets = new Path { Stroke = Brushes.White, StrokeThickness = 5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false };
        private Border _header, _bottomBar, _actionBar;
        private TextBlock _engineTitle, _hint;
        private TextBox _searchBox;

        // ---- interaction state ----
        private enum Mode { None, Lasso, Select, StartHandle, EndHandle, Resize }
        private Mode _mode;
        private readonly List<Point> _points = new List<Point>();
        private Rect? _selection;
        private string _activeCorner;

        private List<OcrWord> _words = new List<OcrWord>();
        private Rect[] _wordRects = Array.Empty<Rect>();
        private SelectionModel _text = new SelectionModel(new List<OcrWord>(), Array.Empty<Rect>());
        private Ellipse _startHandle, _endHandle;

        // ---- search state ----
        private Engine _engine = Enum.TryParse<Engine>(AppSettings.Current.DefaultEngine, out var e) ? e : Engine.Google;
        private Drawing.Bitmap _crop;
        private readonly System.Threading.CancellationTokenSource _recognition = new();

        public static void Start()
        {
            if (_open != null) { _open.Activate(); return; }
            _open = new CaptureOverlay();
            _open.Show();
            _open.Activate();
        }

        internal static CaptureOverlay Preview()
        {
            var sample = new Drawing.Bitmap(960, 540, PixelFormat.Format32bppArgb);
            using (var graphics = Drawing.Graphics.FromImage(sample))
            using (var background = new Drawing.Drawing2D.LinearGradientBrush(new Drawing.Rectangle(0, 0, 960, 540),
                Drawing.Color.FromArgb(21, 31, 56), Drawing.Color.FromArgb(55, 29, 64), 35))
            using (var logo = Drawing.Image.FromFile(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "circlo-256.png")))
            {
                graphics.FillRectangle(background, 0, 0, 960, 540);
                graphics.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(logo, 370, 132, 220, 220);
            }
            return new CaptureOverlay(sample);
        }

        private CaptureOverlay(Drawing.Bitmap sample = null)
        {
            _preview = sample != null;
            _vx = _preview ? 0 : Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN);
            _vy = _preview ? 0 : Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN);
            int w = sample?.Width ?? Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN);
            int h = sample?.Height ?? Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN);
            _shot = sample ?? new Drawing.Bitmap(w, h, PixelFormat.Format32bppArgb);
            if (_preview) { Width = w; Height = h; }
            else using (var g = Drawing.Graphics.FromImage(_shot)) g.CopyFromScreen(_vx, _vy, 0, 0, _shot.Size);

            Title = "Circlo Circle to Search";
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Topmost = true; ShowInTaskbar = false;
            Background = Brushes.Black; Cursor = Cursors.Cross;

            _glow = new Polyline { Stroke = GoogleGradient(255, false), StrokeThickness = 22, Opacity = 0.6, IsHitTestVisible = false, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            _core = new Polyline { Stroke = Brushes.White, StrokeThickness = 8, IsHitTestVisible = false, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };

            _canvas.Children.Add(_tint);
            _canvas.Children.Add(_wordLayer);
            _canvas.Children.Add(_selLayer);
            _canvas.Children.Add(_brackets);
            _canvas.Children.Add(_glow);
            _canvas.Children.Add(_core);

            var root = new Grid();
            _frozen = Imaging.ToBitmapSource(_shot);
            root.Children.Add(new Image { Source = _frozen, Stretch = Stretch.Fill });
            root.Children.Add(_canvas);
            Content = root;

            if (!_preview) SourceInitialized += (s, e) =>
                Native.SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, _vx, _vy, w, h, Native.SWP_NOZORDER);
            Loaded += OnLoaded;
            PreviewKeyDown += (s, e) =>
            {
                bool typing = Keyboard.FocusedElement is TextBox;
                if (typing && e.Key != Key.Escape) return; // let the search box handle its own keys (Ctrl+C, arrows…)
                if (e.Key == Key.Escape && typing && _searchBox.Text.Length > 0) { _searchBox.Clear(); e.Handled = true; return; }
                if (e.Key == Key.Escape) { if (_text.HasSelection) { ClearTextSelection(); HideActionBar(); } else Close(); e.Handled = true; }
                else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && _text.HasSelection) { CopySelection(); e.Handled = true; }
            };
            _canvas.MouseLeftButtonDown += OnDown;
            _canvas.MouseMove += OnMove;
            _canvas.MouseLeftButtonUp += OnUp;
            Closed += (s, e) => { _open = null; _recognition.Cancel(); _recognition.Dispose(); _crop?.Dispose(); _shot.Dispose(); };
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            _sx = _shot.Width / _canvas.ActualWidth; _sy = _shot.Height / _canvas.ActualHeight;
            UpdateTint();
            if (_preview)
            {
                BuildHeader();
                BuildBottomBar();
                _hint.Text = "Circle to search";
                SearchRect(new Rect(344, 112, 272, 260));
                return;
            }

            // Gradient frame around every monitor, as on the phone.
            foreach (var scr in System.Windows.Forms.Screen.AllScreens)
            {
                var r = MonitorRect(scr);
                var frame = new Rectangle { Width = r.Width, Height = r.Height, Stroke = GoogleGradient(230), StrokeThickness = 3, RadiusX = 10, RadiusY = 10, IsHitTestVisible = false };
                Canvas.SetLeft(frame, r.X); Canvas.SetTop(frame, r.Y);
                _canvas.Children.Insert(1, frame);
            }

            BuildHeader();
            BuildBottomBar();

            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            if (!IsVisible) return;
            using var snapshot = new Drawing.Bitmap(_shot);
            var token = _recognition.Token;
            try { _words = await Task.Run(() => Ocr.WordsAsync(snapshot, token), token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch { _words = new List<OcrWord>(); }
            if (!IsVisible) return;
            _wordRects = _words.Select(wd => new Rect(wd.Bounds.X / _sx, wd.Bounds.Y / _sy, wd.Bounds.Width / _sx, wd.Bounds.Height / _sy)).ToArray();
            _text = new SelectionModel(_words, _wordRects) { Region = _selection };
            ShowWordHints();
            _hint.Text = _words.Count > 0 ? "Circle or tap text to search" : "Circle to search";
        }

        private Rect MonitorRect(System.Windows.Forms.Screen scr) =>
            new Rect((scr.Bounds.X - _vx) / _sx, (scr.Bounds.Y - _vy) / _sy, scr.Bounds.Width / _sx, scr.Bounds.Height / _sy);

        private Rect PrimaryRect() => _preview ? new Rect(_canvas.RenderSize) : MonitorRect(System.Windows.Forms.Screen.PrimaryScreen);

        private Rect MonitorOf(Rect r)
        {
            if (_preview) return PrimaryRect();
            var px = new Drawing.Point((int)((r.X + r.Width / 2) * _sx) + _vx, (int)((r.Y + r.Height / 2) * _sy) + _vy);
            return MonitorRect(System.Windows.Forms.Screen.FromPoint(px));
        }

        // ================= chrome: header & bottom bar =================

        private void BuildHeader()
        {
            var close = RoundIcon("\uE711", Close, "Close", glyph: true);
            _engineTitle = new TextBlock { FontSize = 22, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 18, 0) };
            SetEngineTitle();
            var menu = RoundIcon("\uE712", null, "More", glyph: true);
            menu.MouseLeftButtonUp += (s, e) => ShowMenu(menu);

            var row = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(close, System.Windows.Controls.Dock.Left); DockPanel.SetDock(menu, System.Windows.Controls.Dock.Right);
            row.Children.Add(close); row.Children.Add(menu); row.Children.Add(_engineTitle);
            _engineTitle.HorizontalAlignment = HorizontalAlignment.Center;

            _header = new Border { Child = row, Padding = new Thickness(6), Width = 360 };
            var p = PrimaryRect();
            Canvas.SetLeft(_header, p.X + (p.Width - _header.Width) / 2); Canvas.SetTop(_header, p.Y + 14);
            _canvas.Children.Add(_header);
        }

        private void SetEngineTitle()
        {
            _engineTitle.Inlines.Clear();
            if (_engine == Engine.Google)
            {
                // The Google wordmark letters in brand colours.
                var colours = new[] { GBlue, GRed, GYellow, GBlue, GGreen, GRed };
                for (int i = 0; i < 6; i++) _engineTitle.Inlines.Add(new System.Windows.Documents.Run("Google"[i].ToString()) { Foreground = new SolidColorBrush(colours[i]) });
            }
            else _engineTitle.Inlines.Add(new System.Windows.Documents.Run(_engine.ToString()) { Foreground = Brushes.White });
        }

        private void ShowMenu(FrameworkElement anchor)
        {
            var m = DarkMenu.Create(anchor);
            void Item(string label, Action a, bool enabled = true, string glyph = null) => DarkMenu.Add(m, label, a, enabled, glyph);
            Item("Select all text", () => { if (_words.Count > 0) { _text.SelectAll(); DrawTextSelection(); ShowActionBar(); } }, _words.Count > 0, "\uE8B3");
            Item("Search whole screen", () => { SearchRect(PrimaryRect()); RunSearch(); }, true, "\uE740");
            Item("Search an image file…", OpenImageFile, true, "\uEB9F");
            Item("Copy screenshot", () => { Clipboard.SetImage(Imaging.ToBitmapSource(CurrentImage())); Toast.Show("Image copied"); }, true, "\uE8C8");
            Item("Save screenshot…", SaveImage, true, "\uE74E");
            m.Items.Add(DarkMenu.Separator());
            foreach (Engine en in Enum.GetValues(typeof(Engine)))
            {
                var e2 = en;
                Item((en == _engine ? "● " : "    ") + "Search with " + en, () => { _engine = e2; SetEngineTitle(); });
            }
            m.IsOpen = true;
        }

        private void BuildBottomBar()
        {
            // Android layout: one floating pill (Google "G" · search field · Lens) and a round
            // translate button beside it. Everything else lives in the ⋮ menu.
            _hint = new TextBlock { Text = "Reading screen…", Foreground = new SolidColorBrush(Color.FromRgb(154, 160, 166)), FontSize = 15.5, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            _searchBox = new TextBox
            {
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brushes.White, CaretBrush = Brushes.White,
                FontSize = 15.5, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(-2, 0, 0, 0)
            };
            _searchBox.TextChanged += (s, e) => _hint.Visibility = _searchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _searchBox.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(_searchBox.Text)) { e.Handled = true; SearchText(_searchBox.Text.Trim()); }
            };
            var field = new Grid { Cursor = Cursors.IBeam, Margin = new Thickness(12, 0, 8, 0) };
            field.Children.Add(_hint); field.Children.Add(_searchBox);
            field.MouseLeftButtonDown += (s, e) => { e.Handled = true; _searchBox.Focus(); };

            var g = new TextBlock { Text = "G", FontSize = 22, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 2),
                Foreground = new LinearGradientBrush(new GradientStopCollection { new GradientStop(GBlue, 0.25), new GradientStop(GRed, 0.45), new GradientStop(GYellow, 0.62), new GradientStop(GGreen, 0.8) }, 0) };
            var lens = RoundIcon("\uE722", () =>
            {
                if (!string.IsNullOrWhiteSpace(_searchBox.Text)) SearchText(_searchBox.Text.Trim());
                else if (_text.HasSelection) SearchText(SelectedText());
                else { if (_crop == null) SearchRect(PrimaryRect()); RunSearch(); }
            }, "Search in your browser", 42, glyph: true);
            lens.Background = Brushes.Transparent;
            var row = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(g, System.Windows.Controls.Dock.Left); DockPanel.SetDock(lens, System.Windows.Controls.Dock.Right);
            row.Children.Add(g); row.Children.Add(lens); row.Children.Add(field);
            var pill = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(32, 33, 36)), CornerRadius = new CornerRadius(28), Height = 56, Padding = new Thickness(0, 0, 7, 0),
                BorderBrush = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)), BorderThickness = new Thickness(1), Child = row,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.45 }
            };
            var translate = RoundIcon("\uF2B7", TranslateScreenText, "Translate text on screen", 56, glyph: true);
            translate.Background = new SolidColorBrush(Color.FromRgb(32, 33, 36));
            translate.BorderBrush = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)); translate.BorderThickness = new Thickness(1);
            translate.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.45 };
            translate.Margin = new Thickness(12, 0, 0, 0);
            var bar = new DockPanel();
            DockPanel.SetDock(translate, System.Windows.Controls.Dock.Right);
            bar.Children.Add(translate); bar.Children.Add(pill);

            const double w = 600;
            _bottomBar = new Border { Width = w, Child = bar, Background = Brushes.Transparent };
            var p = PrimaryRect();
            Canvas.SetLeft(_bottomBar, p.X + (p.Width - w) / 2); Canvas.SetTop(_bottomBar, p.Bottom - 56 - 36);
            _bottomBar.MouseLeftButtonDown += (s, e) => e.Handled = true; // clicks on the bar never start a circle
            _canvas.Children.Add(_bottomBar);
        }

        private static DockPanel DockRight(UIElement left, UIElement fill)
        {
            var d = new DockPanel();
            System.Windows.Controls.DockPanel.SetDock(left, System.Windows.Controls.Dock.Right);
            d.Children.Add(left); d.Children.Add(fill);
            return d;
        }

        private Border RoundIcon(string text, Action act, string tip, double size = 40, bool glyph = false)
        {
            var normal = Color.FromArgb(200, 32, 33, 36);
            var label = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = glyph ? size * 0.38 : size * 0.42, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (glyph) label.FontFamily = Glyphs.Font;
            var b = new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = new SolidColorBrush(normal),
                Cursor = Cursors.Hand, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center, Child = label
            };
            Motion.PressFeedback(b, hoverOverlay: true);
            b.MouseLeftButtonDown += (s, e) => e.Handled = true;
            if (act != null) b.MouseLeftButtonUp += (s, e) => { e.Handled = true; act(); };
            return b;
        }

        private static void SlideIn(FrameworkElement el, double from)
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            var t = new TranslateTransform(0, from);
            el.RenderTransform = t;
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, 0, Motion.Fast) { EasingFunction = Motion.EaseOut });
            el.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.Fast));
        }

        // ================= tint with a rounded hole over the selection =================

        private void UpdateTint()
        {
            var full = new RectangleGeometry(new Rect(0, 0, _canvas.ActualWidth, _canvas.ActualHeight));
            Geometry g = full;
            if (_selection is Rect r)
            {
                double rad = Math.Min(24, Math.Min(r.Width, r.Height) / 2);
                g = new CombinedGeometry(GeometryCombineMode.Exclude, full, new RectangleGeometry(r, rad, rad));
            }
            _tint.Data = g;
            // A light black dim plus a faint Google-colour wash, as on Android.
            var brush = new DrawingBrush(new DrawingGroup
            {
                Children =
                {
                    new GeometryDrawing(new SolidColorBrush(Color.FromArgb(_selection == null ? (byte)30 : (byte)110, 0, 0, 0)), null, new RectangleGeometry(new Rect(0, 0, 1, 1))),
                    new GeometryDrawing(GoogleGradient(22), null, new RectangleGeometry(new Rect(0, 0, 1, 1)))
                }
            }) { Stretch = Stretch.Fill };
            _tint.Fill = brush;
            DrawBrackets();
            ShowWordHints();
        }

        private void DrawBrackets()
        {
            if (!(_selection is Rect r)) { _brackets.Data = null; return; }
            double rad = Math.Min(24, Math.Min(r.Width, r.Height) / 2), arm = Math.Max(rad, Math.Min(34, Math.Min(r.Width, r.Height) / 2));
            var g = new PathGeometry();
            void Corner(Point a, Point arcStart, Point arcEnd, Point b, SweepDirection dir)
            {
                var f = new PathFigure { StartPoint = a };
                f.Segments.Add(new LineSegment(arcStart, true));
                f.Segments.Add(new ArcSegment(arcEnd, new Size(rad, rad), 0, false, dir, true));
                f.Segments.Add(new LineSegment(b, true));
                g.Figures.Add(f);
            }
            Corner(new Point(r.Left, r.Top + arm), new Point(r.Left, r.Top + rad), new Point(r.Left + rad, r.Top), new Point(r.Left + arm, r.Top), SweepDirection.Clockwise);
            Corner(new Point(r.Right - arm, r.Top), new Point(r.Right - rad, r.Top), new Point(r.Right, r.Top + rad), new Point(r.Right, r.Top + arm), SweepDirection.Clockwise);
            Corner(new Point(r.Right, r.Bottom - arm), new Point(r.Right, r.Bottom - rad), new Point(r.Right - rad, r.Bottom), new Point(r.Right - arm, r.Bottom), SweepDirection.Clockwise);
            Corner(new Point(r.Left + arm, r.Bottom), new Point(r.Left + rad, r.Bottom), new Point(r.Left, r.Bottom - rad), new Point(r.Left, r.Bottom - arm), SweepDirection.Clockwise);
            _brackets.Data = g;
        }

        private string CornerAt(Point p)
        {
            if (!(_selection is Rect r)) return null;
            const double hit = 26;
            if ((p - r.TopLeft).Length < hit) return "tl";
            if ((p - r.TopRight).Length < hit) return "tr";
            if ((p - r.BottomLeft).Length < hit) return "bl";
            if ((p - r.BottomRight).Length < hit) return "br";
            return null;
        }

        // ================= gestures =================

        private void OnDown(object sender, MouseButtonEventArgs e)
        {
            var p = e.GetPosition(_canvas);
            HideActionBar();
            _canvas.CaptureMouse();

            if (_startHandle != null && Near(p, _startHandle)) { _mode = Mode.StartHandle; _text.GrabHandle(true); return; }
            if (_endHandle != null && Near(p, _endHandle)) { _mode = Mode.EndHandle; _text.GrabHandle(false); return; }
            if ((_activeCorner = CornerAt(p)) != null) { _mode = Mode.Resize; return; }

            // Forgiving press: on a word, or in the gap between words / just beside a line.
            int hit = _text.PressTarget(p);
            if (hit >= 0)
            {
                _mode = Mode.Select;
                // Press = word (phone long-press); triple-click = the whole paragraph / cell.
                if (e.ClickCount >= 3) _text.SelectBlock(hit); else _text.Press(hit);
                DrawTextSelection();
                return;
            }

            ClearTextSelection();
            _mode = Mode.Lasso;
            _points.Clear(); _glow.Points.Clear(); _core.Points.Clear();
            _glow.BeginAnimation(OpacityProperty, null); _core.BeginAnimation(OpacityProperty, null);
            _glow.Opacity = 0.6; _core.Opacity = 1;
            AddPoint(p);
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            var p = e.GetPosition(_canvas);
            if (_mode == Mode.None)
            {
                string c = CornerAt(p);
                Cursor = c == "tl" || c == "br" ? Cursors.SizeNWSE : c != null ? Cursors.SizeNESW : WordAt(p) is int w && w >= 0 && Selectable(w) ? Cursors.IBeam : Cursors.Cross;
                return;
            }
            if (e.LeftButton != MouseButtonState.Pressed) return;
            switch (_mode)
            {
                case Mode.Lasso: AddPoint(p); break;
                case Mode.Select:
                case Mode.StartHandle:
                case Mode.EndHandle:
                    if (_text.DragTo(p)) DrawTextSelection();
                    ShowLoupe(p);
                    break;
                case Mode.Resize:
                {
                    var r = _selection.Value;
                    double l = r.Left, t = r.Top, rt = r.Right, b = r.Bottom;
                    if (_activeCorner[1] == 'l') l = Math.Min(p.X, rt - 30); else rt = Math.Max(p.X, l + 30);
                    if (_activeCorner[0] == 't') t = Math.Min(p.Y, b - 30); else b = Math.Max(p.Y, t + 30);
                    _selection = new Rect(new Point(l, t), new Point(rt, b)); _text.Region = _selection;
                    UpdateTint();
                    break;
                }
            }
        }

        private void OnUp(object sender, MouseButtonEventArgs e)
        {
            _canvas.ReleaseMouseCapture();
            var mode = _mode;
            _mode = Mode.None;
            if (mode == Mode.Lasso) FinishLasso();
            else if (mode == Mode.Resize) SearchRect(_selection.Value);
            else if (_text.HasSelection) ShowActionBar();
            _text.Release();
            HideLoupe();
        }

        private void AddPoint(Point p) { _points.Add(p); _glow.Points.Add(p); _core.Points.Add(p); }

        private void FinishLasso()
        {
            if (_points.Count < 2) return;
            var bounds = new Rect(new Point(_points.Min(q => q.X), _points.Min(q => q.Y)), new Point(_points.Max(q => q.X), _points.Max(q => q.Y)));
            if (bounds.Width < 14 || bounds.Height < 14)
            {
                // A tap, not a circle: on the phone a tap searches the thing under the finger.
                ClearStroke();
                return;
            }

            // Circling over text also selects that text.
            var area = new PathGeometry(new[] { new PathFigure(_points[0], new[] { new PolyLineSegment(_points.Skip(1), true) }, true) });
            var inside = Enumerable.Range(0, _wordRects.Length)
                .Where(i => area.FillContains(new Point(_wordRects[i].X + _wordRects[i].Width / 2, _wordRects[i].Y + _wordRects[i].Height / 2))).ToList();

            bounds.Inflate(8, 8);
            SearchRect(bounds);
            if (inside.Count > 0) { _text.SelectWords(inside); DrawTextSelection(); }
        }

        private void ClearStroke()
        {
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
            _glow.BeginAnimation(OpacityProperty, fade);
            _core.BeginAnimation(OpacityProperty, fade);
            _points.Clear();
        }

        // ================= search =================

        private void SearchRect(Rect r)
        {
            r.Intersect(new Rect(0, 0, _canvas.ActualWidth, _canvas.ActualHeight));
            if (r.IsEmpty || r.Width < 8 || r.Height < 8) return;
            ClearStroke();
            _glow.BeginAnimation(OpacityProperty, null); _core.BeginAnimation(OpacityProperty, null);
            _glow.Points.Clear(); _core.Points.Clear();
            _selection = r; _text.Region = r;
            UpdateTint();
            if (SystemParameters.ClientAreaAnimation)
            {
            var snap = new ScaleTransform(1.06, 1.06, r.X + r.Width / 2, r.Y + r.Height / 2);
            _brackets.RenderTransform = snap;
            snap.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.06, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = Motion.EaseOut });
            snap.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.06, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = Motion.EaseOut });
            _brackets.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.Fast));
            }

            int x0 = Math.Max(0, (int)(r.X * _sx)), y0 = Math.Max(0, (int)(r.Y * _sy));
            int x1 = Math.Min(_shot.Width, (int)(r.Right * _sx)), y1 = Math.Min(_shot.Height, (int)(r.Bottom * _sy));
            _crop?.Dispose();
            _crop = _shot.Clone(new Drawing.Rectangle(x0, y0, x1 - x0, y1 - y0), PixelFormat.Format32bppArgb);
            HideActionBar();
            _actionBar = new Border { Background = new SolidColorBrush(SurfaceHi), CornerRadius = new CornerRadius(16),
                Child = Chip("Search image", RunSearch) };
            _canvas.Children.Add(_actionBar);
            _actionBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var monitor = MonitorOf(r);
            Canvas.SetLeft(_actionBar, Math.Clamp(r.X, monitor.Left, Math.Max(monitor.Left, monitor.Right - _actionBar.DesiredSize.Width)));
            Canvas.SetTop(_actionBar, Math.Clamp(r.Bottom + 6, monitor.Top, monitor.Bottom - _actionBar.DesiredSize.Height));
            Motion.Appear(_actionBar);
            ShowCodeChip(r);
        }

        // ================= QR codes and barcodes =================

        private Border _codeChip;

        /// <summary>
        /// Like Android, a circled QR code or barcode is read on the device and offered as a chip
        /// above the selection: Open (for links) and Copy.
        /// </summary>
        private async void ShowCodeChip(Rect r)
        {
            if (_codeChip != null) { _canvas.Children.Remove(_codeChip); _codeChip = null; }
            if (_crop == null) return;
            var crop = new Drawing.Bitmap(_crop);
            string text = await System.Threading.Tasks.Task.Run(() => Codes.Read(crop));
            crop.Dispose();
            if (string.IsNullOrEmpty(text) || !IsVisible || _selection != r) return;

            bool isLink = Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https");
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = "\uED14", FontFamily = Glyphs.Font, FontSize = 16, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 10, 0) });
            row.Children.Add(new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 340, TextTrimming = TextTrimming.CharacterEllipsis });
            if (isLink) row.Children.Add(Chip("Open", () => OpenUrl(text)));
            row.Children.Add(Chip("Copy", () => { Clipboard.SetText(text); Toast.Show("Copied"); }));
            _codeChip = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(32, 33, 36)), CornerRadius = new CornerRadius(22), Padding = new Thickness(12, 5, 6, 5), Child = row,
                BorderBrush = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)), BorderThickness = new Thickness(1),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.5 }
            };
            _codeChip.MouseLeftButtonDown += (s, e) => e.Handled = true;
            _canvas.Children.Add(_codeChip);
            _codeChip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double top = r.Top - _codeChip.DesiredSize.Height - 16;
            if (top < 80) top = r.Bottom + 16;
            Canvas.SetLeft(_codeChip, Math.Max(8, r.X + r.Width / 2 - _codeChip.DesiredSize.Width / 2)); Canvas.SetTop(_codeChip, top);
            SlideIn(_codeChip, 10);
        }

        private async void RunSearch()
        {
            if (_crop == null) return;
            using var image = new Drawing.Bitmap(_crop);
            var engine = _engine.ToString();
            Close();
            try { await Task.Run(() => Lens.OpenInBrowserAsync(image, engine)); }
            catch (Exception ex) { Toast.Show("Image search failed: " + ex.Message); }
        }
        // ================= bottom-bar actions =================

        private Drawing.Bitmap CurrentImage() => _crop ?? _shot;

        private void SaveImage()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "PNG image|*.png", FileName = $"Circle to Search {DateTime.Now:yyyy-MM-dd HHmmss}.png" };
            Topmost = false;
            try
            {
                if (dlg.ShowDialog(this) == true) { CurrentImage().Save(dlg.FileName, ImageFormat.Png); Toast.Show("Saved"); }
            }
            catch (Exception ex) { Toast.Show("Could not save screenshot: " + ex.Message); }
            finally { Topmost = true; }
        }

        private void OpenImageFile()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif;*.tiff" };
            Topmost = false;
            bool ok = dlg.ShowDialog(this) == true;
            Topmost = true;
            if (!ok) return;
            try
            {
                using var img = new Drawing.Bitmap(dlg.FileName);
                _crop?.Dispose();
                _crop = new Drawing.Bitmap(img);
                RunSearch();
            }
            catch (Exception ex) { Toast.Show("Couldn't open image: " + ex.Message); }
        }

        private void TranslateScreenText()
        {
            string text = _text.HasSelection ? SelectedText() : string.Join(" ", _words.Select(w => w.Text));
            if (string.IsNullOrWhiteSpace(text)) { Toast.Show("No text found on screen."); return; }
            if (text.Length > 4500) text = text.Substring(0, 4500);
            OpenUrl("https://translate.google.com/?sl=auto&tl=en&op=translate&text=" + Uri.EscapeDataString(text));
        }

        // ================= text selection =================

        private int WordAt(Point p) => _text.WordAt(p);

        /// <summary>
        /// Before circling, any word can be selected; after circling, only words inside the circled box
        /// (like Google's Circle to Search, where the circled area's text becomes selectable).
        /// </summary>
        private bool Selectable(int i) => _text.Selectable(i);

        /// <summary>Faint boxes over the words that can be selected (all of them, or those in the circled box).</summary>
        private void ShowWordHints()
        {
            _wordLayer.Children.Clear();
            if (_selection == null) return;
            for (int i = 0; i < _wordRects.Length; i++)
            {
                if (!Selectable(i)) continue;
                var r = _wordRects[i]; r.Inflate(2, 2);
                var el = new Rectangle { Width = r.Width, Height = r.Height, Fill = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255)), RadiusX = 3, RadiusY = 3 };
                Canvas.SetLeft(el, r.X); Canvas.SetTop(el, r.Y);
                _wordLayer.Children.Add(el);
            }
        }

        /// <summary>Redraws the highlight bars and the two handles from the selection model (logic lives in SelectionModel).</summary>
        private void DrawTextSelection()
        {
            _selLayer.Children.Clear();
            _startHandle = _endHandle = null;
            if (!_text.HasSelection) return;
            // One shape for the whole highlight: the line bars are unioned into a single geometry, so
            // multi-line selections render as one continuous, evenly tall band without seams.
            Geometry shape = Geometry.Empty;
            foreach (var b in _text.Bars())
            {
                var bar = b; bar.Inflate(2, 0);
                shape = Geometry.Combine(shape, new RectangleGeometry(bar, 3, 3), GeometryCombineMode.Union, null);
            }
            _selLayer.Children.Add(new Path { Data = shape, Fill = new SolidColorBrush(Color.FromArgb(105, GBlue.R, GBlue.G, GBlue.B)) });
            // Right-to-left lines (Arabic, Hebrew) start on the right edge of a word and end on its left.
            var (hs, he) = _text.Handles();
            _startHandle = Handle(hs);
            _endHandle = Handle(he);
        }

        /// <summary>
        /// Magnifier bubble above the pointer showing the text under it at 1.8x, like Android's
        /// selection loupe, so the letters being selected aren't hidden by the cursor.
        /// </summary>
        private void ShowLoupe(Point p)
        {
            const double w = 150, h = 56, zoom = 1.8;
            if (_loupe == null)
            {
                _loupe = new Border
                {
                    Width = w, Height = h, CornerRadius = new CornerRadius(h / 2), IsHitTestVisible = false,
                    BorderBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), BorderThickness = new Thickness(1),
                    Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.5 },
                    Background = new ImageBrush(_frozen) { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill }
                };
                _canvas.Children.Add(_loupe);
            }
            // Viewbox is in screenshot pixels; the canvas is in DIPs.
            double vw = w / zoom * _sx, vh = h / zoom * _sy;
            ((ImageBrush)_loupe.Background).Viewbox = new Rect(p.X * _sx - vw / 2, p.Y * _sy - vh / 2, vw, vh);
            double top = p.Y - h - 34;
            if (top < 4) top = p.Y + 34;
            Canvas.SetLeft(_loupe, Math.Max(4, Math.Min(_canvas.ActualWidth - w - 4, p.X - w / 2)));
            Canvas.SetTop(_loupe, top);
            _loupe.Visibility = Visibility.Visible;
        }

        private void HideLoupe() { if (_loupe != null) _loupe.Visibility = Visibility.Collapsed; }

        private Ellipse Handle(Point at)
        {
            const double d = 18;
            var el = new Ellipse { Width = d, Height = d, Fill = new SolidColorBrush(GBlue), Stroke = Brushes.White, StrokeThickness = 2 };
            Canvas.SetLeft(el, at.X - d / 2); Canvas.SetTop(el, at.Y + 2);
            _selLayer.Children.Add(el);
            return el;
        }

        private static bool Near(Point p, Ellipse h) =>
            (p - new Point(Canvas.GetLeft(h) + h.Width / 2, Canvas.GetTop(h) + h.Height / 2)).Length < 18;

        private void ClearTextSelection()
        {
            _text.Clear();
            _startHandle = _endHandle = null;
            _selLayer.Children.Clear();
        }

        private string SelectedText() => _text.Text();

        private void CopySelection()
        {
            string text = SelectedText();
            if (text.Length == 0) return;
            Clipboard.SetText(text);
            ClearTextSelection(); HideActionBar();
            Toast.Show("Copied to clipboard");
        }

        private void ShowActionBar()
        {
            HideActionBar();
            if (!_text.HasSelection) return;
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(Chip("Search", () => SearchText(SelectedText())));
            panel.Children.Add(Chip("Copy", CopySelection));
            panel.Children.Add(Chip("Select all", () => { _text.SelectAll(); DrawTextSelection(); ShowActionBar(); }));
            panel.Children.Add(Chip("Translate", TranslateScreenText));
            _actionBar = new Border
            {
                Background = new SolidColorBrush(SurfaceHi), CornerRadius = new CornerRadius(22), Padding = new Thickness(6), Child = panel,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.5 }
            };
            _canvas.Children.Add(_actionBar);
            _actionBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            // Above the selection, or below it (clear of the handles) when there is no room above.
            var box = _text.Bounds();
            var size = _actionBar.DesiredSize;
            double top = box.Top - size.Height - 14;
            if (top < 70) top = box.Bottom + 34;
            if (top + size.Height > _canvas.ActualHeight - 80) top = Math.Max(70, box.Top + 8); // selection fills the screen
            double left = Math.Max(8, Math.Min(box.Left + box.Width / 2 - size.Width / 2, _canvas.ActualWidth - size.Width - 8));
            Canvas.SetLeft(_actionBar, left); Canvas.SetTop(_actionBar, top);
            Motion.Appear(_actionBar);
        }

        private void HideActionBar()
        {
            if (_actionBar != null) { _canvas.Children.Remove(_actionBar); _actionBar = null; }
        }

        private void SearchText(string text) =>
            OpenUrl("https://www.google.com/search?q=" + Uri.EscapeDataString(text));

        private Button Chip(string label, Action act)
        {
            var b = new Button { Content = label, Margin = new Thickness(2), Padding = new Thickness(14, 7, 14, 7), FontSize = 14, Foreground = Brushes.White, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = Cursors.Hand };
            b.Click += (s, e) => { e.Handled = true; act(); };
            return b;
        }

        private void OpenUrl(string url)
        {
            try { Lens.OpenBrowser(url); Close(); }
            catch (Exception ex) { Toast.Show("Could not open browser: " + ex.Message); }
        }
    }

    internal static class Imaging
    {
        public static BitmapSource ToBitmapSource(Drawing.Bitmap bmp)
        {
            var bits = bmp.LockBits(new Drawing.Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var image = BitmapSource.Create(bmp.Width, bmp.Height, 96, 96, PixelFormats.Bgr32, null,
                    bits.Scan0, checked(bits.Stride * bits.Height), bits.Stride);
                image.Freeze();
                return image;
            }
            finally { bmp.UnlockBits(bits); }
        }
    }
}


