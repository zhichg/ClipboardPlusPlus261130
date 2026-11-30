using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private static T VisualChild<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null) return null;
            if (root is T) return (T)root;
            for (int child = 0; child < VisualTreeHelper.GetChildrenCount(root); child++)
            {
                var found = VisualChild<T>(VisualTreeHelper.GetChild(root, child)); if (found != null) return found;
            }
            return null;
        }
        private bool GalleryCardIsAttached(int index)
        {
            var container = list.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
            var image = VisualChild<Image>(container);
            var panel = VisualChild<ImageGalleryPanel>(list);
            if (container == null || image == null || image.Source == null || panel == null) return false;
            var position = container.TranslatePoint(new Point(), panel);
            return VisualTreeHelper.GetParent(container) == panel && container.DataContext == list.Items[index]
                && container.IsVisible && container.ActualWidth > 0 && container.ActualHeight > 0
                && position.Y < panel.ActualHeight && position.Y + container.ActualHeight > 0;
        }
        private async Task GalleryWheel(int direction, int steps)
        {
            var panel = VisualChild<ImageGalleryPanel>(list);
            for (int step = 0; step < steps; step++)
            {
                panel.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, direction * 120) { RoutedEvent = UIElement.MouseWheelEvent });
                window.UpdateLayout(); await Task.Delay(16);
            }
        }
        private async Task VerifyImageGalleryContent(string output, Action<string, bool> assert)
        {
            var originals = entries.ToArray(); entries.Clear();
            string fixtureDir = Path.Combine(output, "fixtures");
            foreach (var file in Directory.GetFiles(fixtureDir, "*.png"))
            {
                var bitmap = ClipEntry.ReadBitmap(file, 0);
                entries.Add(ClipboardService.Materialize(new CapturePayload { Kind = "Image", Image = bitmap, Time = DateTime.Today.AddHours(16).AddMinutes(-entries.Count) }));
            }
            Get<Button>("NavImage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            list.SelectedIndex = 0; await Task.Delay(700); window.UpdateLayout();
            var first = list.ItemContainerGenerator.ContainerFromIndex(0) as FrameworkElement;
            var second = list.ItemContainerGenerator.ContainerFromIndex(1) as FrameworkElement;
            assert("图片分类显示虚拟化网格", VisualChild<ImageGalleryPanel>(list) != null && first != null && second != null && second.TranslatePoint(new Point(), list).X > first.TranslatePoint(new Point(), list).X);
            assert("缩略图完整显示且已异步加载", VisualChild<Image>(first).Stretch == Stretch.Uniform && VisualChild<Image>(first).Source != null);
            list.SelectedIndex = 1; list.SelectedIndex = 0; await Task.Delay(300);
            var history = Get<Grid>("HistoryWorkspace");
            assert("图片网格利用全部横向空间且不加载隐藏预览", !Get<Border>("DetailWorkspace").IsVisible &&
                Get<Image>("DetailImage").Source == null && Math.Abs(history.ActualWidth - (window.ActualWidth - 186)) < 2);
            Get<Border>("ToastBorder").Visibility = Visibility.Collapsed;
            Screenshot(Path.Combine(output, "图库.png"));
            hoverEntry = Selected; await ShowHoverPreview(); await Task.Delay(100);
            assert("悬停预览可打开并保持完整图片比例", hoverPopup.IsOpen && hoverImage.Source != null && hoverImage.Stretch == Stretch.Uniform);
            var hoverBitmap = (BitmapSource)hoverImage.Source;
            var transform = PresentationSource.FromVisual(window).CompositionTarget.TransformToDevice;
            assert("悬停预览按屏幕缩放解码，像素足够覆盖实际显示尺寸",
                hoverBitmap.PixelWidth + 1 >= hoverImage.Width * transform.M11 && hoverBitmap.PixelHeight + 1 >= hoverImage.Height * transform.M22);
            assert("悬停预览扩大可查看范围", hoverImage.Width > 480 || hoverImage.Height > 380);
            var preview = hoverPopup.Child as FrameworkElement;
            if (preview != null)
            {
                preview.UpdateLayout();
                var render = new RenderTargetBitmap((int)Math.Ceiling(preview.ActualWidth), (int)Math.Ceiling(preview.ActualHeight), 96, 96, PixelFormats.Pbgra32); render.Render(preview);
                using (var stream = File.Create(Path.Combine(output, "悬停预览.png"))) { var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(render)); encoder.Save(stream); }
            }
            EndImageHover(); assert("悬停结束释放预览", !hoverPopup.IsOpen && hoverImage.Source == null);
            var fixtures = entries.ToArray(); entries.Clear();
            for (int index = 0; index < 20; index++) { var value = fixtures[index % fixtures.Length].Clone(); value.Id = "gallery-wheel-" + index; value.CopiedAt = DateTime.Today.AddSeconds(-index); entries.Add(value); }
            RefreshUi(); list.SelectedIndex = 0; await Task.Delay(150); window.UpdateLayout();
            await VerifyGalleryPointerSelection(output, assert);
            var wheelPanel = VisualChild<ImageGalleryPanel>(list);
            int wheelSteps = (int)Math.Ceiling(Math.Max(0, wheelPanel.ExtentHeight - wheelPanel.ViewportHeight) / (ImageGalleryPanel.RowHeight / 2)) + 1;
            for (int round = 0; round < 3; round++)
            {
                await GalleryWheel(-1, wheelSteps);
                assert("20 张图片滚轮下滑到末尾，第 " + (round + 1) + " 次", GalleryCardIsAttached(19));
                await GalleryWheel(1, wheelSteps);
                assert("20 张图片滚轮返回顶部，首行图片仍显示，第 " + (round + 1) + " 次", GalleryCardIsAttached(0) && GalleryCardIsAttached(1));
            }
            Screenshot(Path.Combine(output, "图库-滚轮返回顶部.png"));
            entries.Clear();
            for (int index = 0; index < 500; index++) { var value = fixtures[index % fixtures.Length].Clone(); value.Id = "gallery-bulk-" + index; value.CopiedAt = DateTime.Today.AddSeconds(-index); entries.Add(value); }
            RefreshUi(); list.SelectedIndex = 0; await Task.Delay(150); window.UpdateLayout();
            assert("500 张图片仅生成可见网格容器", list.Items.Count == 500 && list.ItemContainerGenerator.ContainerFromIndex(499) == null);
            list.ScrollIntoView(entries.Last()); await Task.Delay(150); window.UpdateLayout();
            assert("图片网格滚动至最后一项", list.ItemContainerGenerator.ContainerFromIndex(499) != null && list.ItemContainerGenerator.ContainerFromIndex(0) == null);
            VisualChild<ImageGalleryPanel>(list).ScrollOwner.ScrollToTop(); await Task.Delay(150); window.UpdateLayout();
            assert("500 张图片从末尾返回顶部，首行图片重新显示", GalleryCardIsAttached(0) && GalleryCardIsAttached(1));
            await GalleryWheel(-1, 20); await GalleryWheel(1, 20);
            assert("500 张图片连续往返滚动后首行图片仍显示", GalleryCardIsAttached(0) && GalleryCardIsAttached(1));
            await GalleryWheel(-1, 8);
            window.Width = 980; await Task.Delay(150); window.UpdateLayout();
            VisualChild<ImageGalleryPanel>(list).ScrollOwner.ScrollToTop(); await Task.Delay(150); window.UpdateLayout();
            first = list.ItemContainerGenerator.ContainerFromIndex(0) as FrameworkElement;
            second = list.ItemContainerGenerator.ContainerFromIndex(1) as FrameworkElement;
            var fourth = (FrameworkElement)list.ItemContainerGenerator.ContainerFromIndex(3);
            assert("缩窄窗口后网格调整列数且图片完整", GalleryCardIsAttached(0) && GalleryCardIsAttached(1) &&
                fourth.TranslatePoint(new Point(), list).Y > first.TranslatePoint(new Point(), list).Y);
            await GalleryWheel(-1, 12); await GalleryWheel(1, 12);
            assert("窄窗口网格往返滚动后首张图片仍显示", GalleryCardIsAttached(0));
            window.Width = 1220; await Task.Delay(150); window.UpdateLayout();
            first = list.ItemContainerGenerator.ContainerFromIndex(0) as FrameworkElement;
            second = list.ItemContainerGenerator.ContainerFromIndex(1) as FrameworkElement;
            var third = (FrameworkElement)list.ItemContainerGenerator.ContainerFromIndex(2);
            assert("恢复窗口宽度后增加网格列数且记录对应", GalleryCardIsAttached(0) && GalleryCardIsAttached(1) &&
                Math.Abs(third.TranslatePoint(new Point(), list).Y - first.TranslatePoint(new Point(), list).Y) < 1);
            await GalleryWheel(-1, 8);
            Get<Button>("NavText").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(150);
            Get<Button>("NavImage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(150); window.UpdateLayout();
            assert("滚动后切换分类再返回图片，卡片正常显示", list.Items.Count == 500 && GalleryCardIsAttached(0) && GalleryCardIsAttached(1));
            list.ScrollIntoView(entries.Last()); await Task.Delay(150); window.UpdateLayout();
            list.SelectedItem = entries.Last(); ToggleFavorite();
            assert("图片网格收藏保持选中记录", Selected != null && Selected.Favorite);
            ToggleFavorite(); DeleteSelected(); assert("图片网格删除更新计数", list.Items.Count == 499);
            search.Text = "没有匹配的图片测试"; await Task.Delay(200);
            assert("网格搜索空态正常", list.Items.Count == 0 && Get<StackPanel>("EmptyPanel").Visibility == Visibility.Visible);
            search.Clear(); await Task.Delay(200);
            window.Width = 980; window.Height = 660; await Task.Delay(200); window.UpdateLayout(); Screenshot(Path.Combine(output, "图库-最小窗口.png"));
            PrepareEntryContextMenu(Selected);
            assert("最小窗口图片网格铺满且右键操作可用", list.ItemContainerGenerator.ContainerFromIndex(0) != null &&
                !Get<Border>("DetailWorkspace").IsVisible && EntryAction("Copy").IsEnabled && EntryAction("Preview").IsEnabled);
            window.Width = 1120; window.Height = 760;
            entries.Clear(); foreach (var entry in originals) entries.Add(entry);
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); RefreshUi(); await Task.Delay(100);
            assert("返回历史后恢复详情布局", Get<Border>("DetailWorkspace").IsVisible && Grid.GetColumnSpan(history) == 1);
        }
    }
}
