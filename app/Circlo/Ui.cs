using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Circlo
{
    /// <summary>Shared motion: one ease-out curve and hover/press feedback, used everywhere for a consistent feel.</summary>
    internal static class Motion
    {
        /// <summary>Strong ease-out (≈ cubic-bezier(0.23, 1, 0.32, 1)).</summary>
        public static readonly IEasingFunction EaseOut = new QuinticEase { EasingMode = EasingMode.EaseOut };
        public static Duration Fast => TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 140 : 0);

        public static void Appear(UIElement element)
        {
            if (SystemParameters.ClientAreaAnimation)
                element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.65, 1, Fast) { EasingFunction = EaseOut });
        }

        /// <summary>
        /// Hover lightens the element's solid background a little; press scales it to 0.95 and back.
        /// Only transform, opacity and brush colour animate.
        /// </summary>
        public static void PressFeedback(Border el, bool hoverOverlay = true)
        {
            var st = new ScaleTransform(1, 1);
            el.RenderTransformOrigin = new Point(0.5, 0.5);
            el.RenderTransform = st;
            Color? baseColor = (el.Background as SolidColorBrush)?.Color;
            void Scale(double to) { if (!SystemParameters.ClientAreaAnimation) return; var a = new DoubleAnimation(to, Fast) { EasingFunction = EaseOut }; st.BeginAnimation(ScaleTransform.ScaleXProperty, a); st.BeginAnimation(ScaleTransform.ScaleYProperty, a); }
            void Tint(bool hot)
            {
                if (!hoverOverlay || baseColor == null) return;
                // Re-read in case the background was replaced after setup.
                if (!(el.Background is SolidColorBrush sb) || sb.IsFrozen) { el.Background = sb = new SolidColorBrush(baseColor.Value); }
                var c = baseColor.Value;
                var target = hot ? Color.FromArgb((byte)Math.Max(c.A, (byte)90), (byte)Math.Min(255, c.R + 22), (byte)Math.Min(255, c.G + 22), (byte)Math.Min(255, c.B + 26)) : c;
                sb.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(target, Fast));
            }
            el.MouseEnter += (s, e) => Tint(true);
            el.MouseLeave += (s, e) => { Tint(false); Scale(1); };
            el.PreviewMouseLeftButtonDown += (s, e) => Scale(0.95);
            el.PreviewMouseLeftButtonUp += (s, e) => Scale(1);
        }
    }

    /// <summary>Palette shared by Circlo's own (non-Google) surfaces: one cool-grey hue, lightness steps only.</summary>
    internal static class Ink
    {
        public static readonly Color Canvas = Color.FromRgb(15, 15, 20), Surface = Color.FromRgb(24, 24, 31), Raised = Color.FromRgb(31, 31, 40),
                                     Overlay = Color.FromRgb(37, 37, 48), Hover = Color.FromRgb(44, 44, 57),
                                     Text = Color.FromRgb(240, 240, 245), Text2 = Color.FromRgb(158, 158, 176), Text3 = Color.FromRgb(108, 108, 126);
        public static SolidColorBrush Brush(Color c) => new SolidColorBrush(c);
        public static readonly SolidColorBrush Hairline = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255));
    }

    /// <summary>A dark popup menu with Fluent icons, hover states and a quick fade (replaces the stock light ContextMenu).</summary>
    internal class DarkMenu : Popup
    {
        private readonly StackPanel _panel = new StackPanel { Margin = new Thickness(5) };
        public UIElementCollection Items => _panel.Children;

        public static DarkMenu Create(UIElement anchor) => new DarkMenu(anchor);

        private DarkMenu(UIElement anchor)
        {
            PlacementTarget = anchor; Placement = PlacementMode.Bottom; VerticalOffset = 6;
            StaysOpen = false; AllowsTransparency = true; PopupAnimation = SystemParameters.ClientAreaAnimation ? PopupAnimation.Fade : PopupAnimation.None;
            Child = new Border
            {
                Background = Ink.Brush(Ink.Overlay), CornerRadius = new CornerRadius(12), MinWidth = 230,
                BorderBrush = Ink.Hairline, BorderThickness = new Thickness(1), Margin = new Thickness(12), Child = _panel,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.5 }
            };
        }

        public static void Add(DarkMenu m, string label, Action act, bool enabled = true, string glyph = null) =>
            m.Items.Add(Row(label, () => { m.IsOpen = false; act(); }, enabled, glyph));

        /// <summary>One menu row; also used by the tray menu.</summary>
        public static Border Row(string label, Action act, bool enabled = true, string glyph = null, string hint = null)
        {
            var icon = new TextBlock { Text = glyph ?? "", FontFamily = Glyphs.Font, FontSize = 15, Width = 22, VerticalAlignment = VerticalAlignment.Center, Foreground = Ink.Brush(Ink.Text2) };
            var text = new TextBlock { Text = label, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Foreground = Ink.Brush(Ink.Text) };
            var dp = new DockPanel();
            DockPanel.SetDock(icon, Dock.Left);
            dp.Children.Add(icon);
            if (hint != null)
            {
                var h = new TextBlock { Text = hint, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = Ink.Brush(Ink.Text3), Margin = new Thickness(18, 0, 2, 0) };
                DockPanel.SetDock(h, Dock.Right);
                dp.Children.Add(h);
            }
            dp.Children.Add(text);
            var row = new Border { Height = 36, Padding = new Thickness(10, 0, 10, 0), CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(Colors.Transparent), Child = dp,
                Cursor = enabled ? Cursors.Hand : Cursors.Arrow, Opacity = enabled ? 1 : 0.4 };
            if (enabled)
            {
                var bg = (SolidColorBrush)row.Background;
                row.MouseEnter += (s, e) => bg.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Ink.Hover, Motion.Fast));
                row.MouseLeave += (s, e) => bg.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Colors.Transparent, Motion.Fast));
                row.MouseLeftButtonUp += (s, e) => { e.Handled = true; act(); };
            }
            return row;
        }

        public static UIElement Separator() => new Border { Height = 1, Background = Ink.Hairline, Margin = new Thickness(8, 5, 8, 5) };
    }

    /// <summary>The tray icon's menu: a borderless dark window near the cursor that closes when it loses focus.</summary>
    internal class TrayMenu : Window
    {
        private static TrayMenu _open;
        private bool _closing;
        public readonly StackPanel Panel = new StackPanel { Margin = new Thickness(5) };

        public static TrayMenu Begin()
        {
            _open?.Dismiss();
            return _open = new TrayMenu();
        }

        private TrayMenu()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true;
            ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            Content = new Border
            {
                Background = Ink.Brush(Ink.Overlay), CornerRadius = new CornerRadius(12), MinWidth = 250, Margin = new Thickness(14),
                BorderBrush = Ink.Hairline, BorderThickness = new Thickness(1), Child = Panel,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.5 }
            };
            Closing += (s, e) => _closing = true;
            Deactivated += (s, e) => Dismiss();
            KeyDown += (s, e) => { if (e.Key == Key.Escape) Dismiss(); };
            Closed += (s, e) => { if (_open == this) _open = null; };
        }

        private void Dismiss()
        {
            if (!_closing) Close();
        }

        public void Add(string label, Action act, string glyph = null, string hint = null) =>
            Panel.Children.Add(DarkMenu.Row(label, () =>
            {
                if (_closing) return;
                Dismiss();
                Dispatcher.BeginInvoke(act);
            }, true, glyph, hint));

        /// <summary>Shows the menu with its bottom-right corner at the cursor (above the taskbar), fading in.</summary>
        public void ShowAtCursor()
        {
            Show();
            Native.GetCursorPos(out var p);
            var src = PresentationSource.FromVisual(this);
            double sx = src?.CompositionTarget.TransformFromDevice.M11 ?? 1, sy = src?.CompositionTarget.TransformFromDevice.M22 ?? 1;
            var wa = SystemParameters.WorkArea;
            Left = Math.Max(wa.Left, Math.Min(p.X * sx - ActualWidth + 14, wa.Right - ActualWidth));
            Top = Math.Max(wa.Top, Math.Min(p.Y * sy - ActualHeight + 14, wa.Bottom - ActualHeight));
            Activate();
            Motion.Appear(this);
        }
    }

    /// <summary>Windows 11 title bar that matches a dark window (dark mode + caption colour).</summary>
    internal static class TitleBar
    {
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_CAPTION_COLOR = 35, DWMWA_TEXT_COLOR = 36;

        public static void Darken(Window w, Color caption)
        {
            w.SourceInitialized += (s, e) =>
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                int on = 1, cap = caption.R | caption.G << 8 | caption.B << 16, text = 0xF5F0F0;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, 4);
                DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref cap, 4);
                DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref text, 4);
            };
        }
    }
}
