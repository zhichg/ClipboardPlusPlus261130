using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        // The window of the history's quick view and of notebook pictures. It opens maximized with the whole picture in view
        // and keeps the picture fitted while the window changes size, until the user zooms.
        private void ShowPicture(string title, BitmapSource bitmap, Action<Image> prepare = null)
        {
            int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
            var dialog = NewDialog(title, 880, 630);
            dialog.MinWidth = 500; dialog.MinHeight = 350;
            DialogFrame.Attach(dialog);
            dialog.SourceInitialized += delegate { dialog.WindowState = WindowState.Maximized; };
            dialog.Resources["DialogSurfaceBrush"] = Color("#2A241F");
            dialog.Resources["ScrollThumbBrush"] = Color("#4DFFF8EC"); dialog.Resources["ScrollThumbHoverBrush"] = Color("#8CFFF8EC");
            var layout = new Grid(); layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
            var transform = new ScaleTransform(0.01, 0.01);
            var image = new Image { Source = bitmap, Width = width, Height = height, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, LayoutTransform = transform };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            if (prepare != null) prepare(image);
            var scroll = new ScrollViewer { Content = image, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(20) };
            layout.Children.Add(scroll);
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var minus = new Button { Content = "−", Background = Brushes.Transparent, Foreground = Brushes.White, FontSize = 18, Width = 38 };
            var plus = new Button { Content = "+", Background = Brushes.Transparent, Foreground = Brushes.White, FontSize = 18, Width = 38 };
            var label = new TextBlock { Foreground = Color("#D8CCBB"), Width = 60, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
            var fit = new Button { Content = "适应窗口", Background = Brushes.Transparent, Foreground = Color("#E5DACB"), Margin = new Thickness(15, 0, 0, 0) };
            var actual = new Button { Content = "100%", Background = Brushes.Transparent, Foreground = Color("#E5DACB") };
            toolbar.Children.Add(minus); toolbar.Children.Add(label); toolbar.Children.Add(plus); toolbar.Children.Add(fit); toolbar.Children.Add(actual);
            Grid.SetRow(toolbar, 1); layout.Children.Add(toolbar);

            bool fitted = true;
            Action<double> apply = value => { transform.ScaleX = transform.ScaleY = value; label.Text = (value * 100).ToString("0") + "%"; };
            // A fitted picture never needs scroll bars, so the scroll area's own size is what it can fill.
            Func<double> fitting = () => Math.Min(1, Math.Min(Math.Max(10, scroll.ActualWidth - 20) / width, Math.Max(10, scroll.ActualHeight - 20) / height));
            // Zooming keeps the given point of the picture where it is on screen.
            Action<double, Point> zoom = (value, at) =>
            {
                fitted = false;
                var anchor = new Point(Math.Max(0, Math.Min(width, at.X)), Math.Max(0, Math.Min(height, at.Y)));
                var before = image.TranslatePoint(anchor, scroll);
                apply(Math.Max(Math.Min(0.05, fitting()), Math.Min(4, value))); scroll.UpdateLayout();
                var after = image.TranslatePoint(anchor, scroll);
                scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + after.X - before.X); scroll.ScrollToVerticalOffset(scroll.VerticalOffset + after.Y - before.Y);
            };
            Func<Point> middle = () => scroll.TranslatePoint(new Point(scroll.ActualWidth / 2, scroll.ActualHeight / 2), image);
            scroll.SizeChanged += delegate { if (fitted) apply(fitting()); };
            minus.Click += delegate { zoom(transform.ScaleX / 1.2, middle()); }; plus.Click += delegate { zoom(transform.ScaleX * 1.2, middle()); };
            actual.Click += delegate { zoom(1, middle()); };
            fit.Click += delegate { fitted = true; apply(fitting()); };
            dialog.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e) { zoom(transform.ScaleX * (e.Delta > 0 ? 1.15 : 1 / 1.15), e.GetPosition(image)); e.Handled = true; };
            dialog.PreviewKeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Escape || e.Key == Key.Space) { dialog.Close(); e.Handled = true; } };
            dialog.Content = layout; dialog.ShowDialog(); image.Source = null;
        }
    }
}
