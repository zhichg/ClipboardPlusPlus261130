using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private DispatcherTimer hoverTimer;
        private Popup hoverPopup;
        private Image hoverImage;
        private TextBlock hoverMeta;
        private ClipEntry hoverEntry;
        private Point? hoverAnchor;
        private int hoverVersion;
        private bool gallerySelectionPending;
        private void InitializeImageHover()
        {
            hoverImage = new Image { Stretch = Stretch.Uniform, SnapsToDevicePixels = true, UseLayoutRounding = true };
            RenderOptions.SetBitmapScalingMode(hoverImage, BitmapScalingMode.HighQuality);
            hoverMeta = new TextBlock { FontSize = 11.5, Foreground = Color(Theme.Ink3), FontFamily = new System.Windows.Media.FontFamily("Sitka Small, Microsoft YaHei UI"), Margin = new Thickness(1, 8, 0, 0) };
            var panel = new StackPanel(); panel.Children.Add(hoverImage); panel.Children.Add(hoverMeta);
            hoverPopup = new Popup { AllowsTransparency = true, StaysOpen = true, IsHitTestVisible = false, PlacementTarget = list, Placement = PlacementMode.RelativePoint,
                Child = new Border { Background = Theme.Brush(Theme.Sheet), BorderBrush = Color(Theme.Line2), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(9), Margin = new Thickness(8), Child = panel, Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = System.Windows.Media.Color.FromRgb(0x46, 0x30, 0x18), BlurRadius = 16, ShadowDepth = 3, Opacity = 0.18 } } };
            hoverPopup.Opened += delegate
            {
                // IsHitTestVisible only affects WPF elements, not the popup's separate native window.
                // A large, edge-adjusted preview can cover its own thumbnail: pass input through it.
                var popupSource = PresentationSource.FromVisual(hoverPopup.Child) as HwndSource;
                if (popupSource != null)
                    Native.SetWindowLong(popupSource.Handle, -20, Native.GetWindowLong(popupSource.Handle, -20) | 0x20 | 0x08000000);
            };
            hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            hoverTimer.Tick += async delegate { hoverTimer.Stop(); await ShowHoverPreview(); };
            list.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (!hotkey.ImageHoverEnabled || groupDragActive || e.LeftButton == MouseButtonState.Pressed) { EndImageHover(); return; }
                var item = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
                var entry = item == null ? null : item.Content as ClipEntry;
                if (entry == null || entry.Category != "Image") { EndImageHover(); return; }
                if (hoverEntry == entry) return;
                EndImageHover(); hoverEntry = entry; hoverAnchor = e.GetPosition(list); hoverTimer.Start();
            };
            list.MouseLeave += delegate { EndImageHover(); };
            list.SelectionChanged += delegate { EndImageHover(); };
            list.PreviewMouseWheel += delegate { EndImageHover(); };
            window.PreviewMouseMove += delegate(object sender, MouseEventArgs e) { RefreshGallerySelection(e.OriginalSource as DependencyObject); };
            window.MouseLeave += delegate { RefreshGallerySelection(null); };
            window.PreviewMouseUp += delegate { QueueGallerySelection(); };
            window.Activated += delegate { QueueGallerySelection(); };
            list.MouseLeave += delegate { RefreshGallerySelection(null); };
            list.SizeChanged += delegate { QueueGallerySelection(); };
            list.ItemContainerGenerator.StatusChanged += delegate { QueueGallerySelection(); };
            list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(delegate { QueueGallerySelection(); }));
            view.CollectionChanged += delegate { QueueGallerySelection(); };
            window.Deactivated += delegate { EndImageHover(); };
            window.IsVisibleChanged += delegate { if (!window.IsVisible) EndImageHover(); };
            window.LocationChanged += delegate { EndImageHover(); };
            window.SizeChanged += delegate { EndImageHover(); };
        }
        private void RefreshGallerySelection(DependencyObject pointerSource)
        {
            if (exitRequested || notebookActive || (string)list.Tag != "Gallery" || !list.IsVisible || !window.IsActive || !window.IsEnabled ||
                groupDragActive || imagePreviewPending || Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed ||
                entryContextMenu != null && entryContextMenu.IsOpen) return;
            var item = pointerSource == null ? null : ItemsControl.ContainerFromElement(list, pointerSource) as ListBoxItem;
            var entry = item == null ? null : item.Content as ClipEntry;
            if (entry == null || entry.Category != "Image" || !list.Items.Contains(entry))
                entry = list.Items.Count == 0 ? null : list.Items[0] as ClipEntry;
            if (Selected != entry) list.SelectedItem = entry;
        }
        private void QueueGallerySelection()
        {
            if (exitRequested || (string)list.Tag != "Gallery" || gallerySelectionPending) return;
            gallerySelectionPending = true;
            // Re-hit-test after scrolling and container recycling, including when the mouse stays still.
            list.Dispatcher.BeginInvoke(new Action(delegate
            {
                gallerySelectionPending = false;
                if (!exitRequested && list.IsVisible)
                    RefreshGallerySelection(list.InputHitTest(Mouse.GetPosition(list)) as DependencyObject);
            }), DispatcherPriority.Input);
        }
        private async Task ShowHoverPreview()
        {
            var entry = hoverEntry; if (!hotkey.ImageHoverEnabled || entry == null || exitRequested || !window.IsVisible || hoverPopup.IsOpen) return;
            // Freeze the anchor before asynchronous decoding; motion inside the same card never repositions it.
            if (!hoverAnchor.HasValue) hoverAnchor = Mouse.GetPosition(list);
            var anchor = hoverAnchor.Value;
            int version = ++hoverVersion;
            try
            {
                var source = PresentationSource.FromVisual(window);
                double dpiX = source == null ? 1 : source.CompositionTarget.TransformToDevice.M11;
                double dpiY = source == null ? 1 : source.CompositionTarget.TransformToDevice.M22;
                double workWidth = SystemParameters.WorkArea.Width, workHeight = SystemParameters.WorkArea.Height;
                var pointer = list.PointToScreen(anchor);
                var bounds = new Native.Rect { Left = (int)pointer.X, Top = (int)pointer.Y, Right = (int)pointer.X + 1, Bottom = (int)pointer.Y + 1 };
                var monitor = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
                if (Native.GetMonitorInfo(Native.MonitorFromRect(ref bounds, 2), ref monitor))
                {
                    workWidth = (monitor.Work.Right - monitor.Work.Left) / dpiX;
                    workHeight = (monitor.Work.Bottom - monitor.Work.Top) / dpiY;
                }
                double maxWidth = Math.Min(1000, workWidth * 0.8);
                double maxHeight = Math.Min(720, Math.Max(1, workHeight * 0.7 - 48));
                double dpi = Math.Max(dpiX, dpiY);
                int edge = (int)Math.Ceiling(Math.Max(maxWidth * dpiX, maxHeight * dpiY));
                var image = await ImageCache.Read(entry, edge);
                if (!hotkey.ImageHoverEnabled || version != hoverVersion || entry != hoverEntry || image == null || exitRequested || !window.IsVisible) return;
                double scale = Math.Min(1 / dpi, Math.Min(maxWidth / image.Width, maxHeight / image.Height));
                hoverImage.Width = Math.Max(1, image.Width * scale); hoverImage.Height = Math.Max(1, image.Height * scale);
                hoverImage.Source = image.Bitmap; hoverMeta.Text = entry.ShortTime + "   ·   " + image.Dimensions;
                hoverPopup.HorizontalOffset = anchor.X + 16;
                hoverPopup.VerticalOffset = anchor.Y + 16;
                hoverPopup.IsOpen = true;
            }
            catch { EndImageHover(); }
        }
        private void EndImageHover()
        {
            ++hoverVersion; hoverEntry = null; hoverAnchor = null;
            if (hoverTimer != null) hoverTimer.Stop();
            if (hoverPopup != null) hoverPopup.IsOpen = false;
            if (hoverImage != null) hoverImage.Source = null;
        }
    }
}
