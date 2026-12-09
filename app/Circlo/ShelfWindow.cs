using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Circlo
{
    /// <summary>A floating shelf pinned to the right screen edge. Drop files in, drag them out to any app.</summary>
    public class ShelfWindow : Window
    {
        private static ShelfWindow _instance;
        public static ShelfWindow Instance => _instance ??= new ShelfWindow();

        private readonly ObservableCollection<string> _files = new ObservableCollection<string>();
        private readonly ListBox _list;
        private Point _dragStart;

        private ShelfWindow()
        {
            Title = "Shelf"; Width = 240; Height = 360; Topmost = true; ShowInTaskbar = false;
            WindowStyle = WindowStyle.ToolWindow; AllowDrop = true;
            Background = new SolidColorBrush(Color.FromRgb(32, 32, 32));

            _list = new ListBox
            {
                ItemsSource = _files, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Foreground = Brushes.White, SelectionMode = SelectionMode.Extended
            };
            _list.ItemTemplate = new DataTemplate();
            var tb = new FrameworkElementFactory(typeof(TextBlock));
            tb.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding { Converter = new FileNameConverter() });
            tb.SetValue(TextBlock.PaddingProperty, new Thickness(4));
            _list.ItemTemplate.VisualTree = tb;

            _list.PreviewMouseLeftButtonDown += (s, e) => _dragStart = e.GetPosition(null);
            _list.PreviewMouseMove += (s, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) return;
                var d = _dragStart - e.GetPosition(null);
                if (System.Math.Abs(d.X) < 6 && System.Math.Abs(d.Y) < 6) return;
                var sel = _list.SelectedItems.Cast<string>().ToArray();
                if (sel.Length == 0) return;
                var data = new DataObject(DataFormats.FileDrop, sel);
                if (DragDrop.DoDragDrop(_list, data, DragDropEffects.Copy | DragDropEffects.Move) == DragDropEffects.Move)
                    foreach (var f in sel) _files.Remove(f);
            };
            _list.KeyDown += (s, e) => { if (e.Key == Key.Delete) foreach (var f in _list.SelectedItems.Cast<string>().ToArray()) _files.Remove(f); };

            var hint = new TextBlock
            {
                Text = "Drop files here · drag out to use · Del removes", Foreground = new SolidColorBrush(Color.FromRgb(150, 150, 150)),
                FontSize = 11, Margin = new Thickness(6), TextWrapping = TextWrapping.Wrap
            };
            var dock = new DockPanel();
            DockPanel.SetDock(hint, Dock.Bottom);
            dock.Children.Add(hint); dock.Children.Add(_list);
            Content = dock;

            Drop += (s, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] fs) Add(fs); };
            Closing += (s, e) => { e.Cancel = true; Hide(); };
        }

        public void Add(string[] files)
        {
            foreach (var f in files) if (!_files.Contains(f)) _files.Add(f);
            ShowShelf();
        }

        public void ShowShelf()
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - Width - 8; Top = wa.Top + (wa.Height - Height) / 2;
            if (!IsVisible) { Show(); Motion.Appear(_list); }
        }

        private class FileNameConverter : System.Windows.Data.IValueConverter
        {
            public object Convert(object v, System.Type t, object p, System.Globalization.CultureInfo c) => Path.GetFileName(((string)v).TrimEnd('\\'));
            public object ConvertBack(object v, System.Type t, object p, System.Globalization.CultureInfo c) => throw new System.NotSupportedException();
        }
    }
}
