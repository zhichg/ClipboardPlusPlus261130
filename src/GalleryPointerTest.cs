using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        [DllImport("user32.dll", EntryPoint = "GetCursorPos")]
        private static extern bool GetGalleryTestCursor(out Native.Point point);
        [DllImport("user32.dll", EntryPoint = "SetCursorPos")]
        private static extern bool SetGalleryTestCursor(int x, int y);

        private async Task MoveGalleryTestCursor(FrameworkElement target, Point point)
        {
            if (!window.IsActive && !entryContextMenu.IsOpen) window.Activate();
            var screen = target.PointToScreen(point);
            // On an isolated, non-interactive desktop (no input, own clipboard) the real pointer cannot move. Carry on
            // with the posted move report below so the rest of the run still executes; pointer-only checks then fail
            // on their own instead of aborting every later assertion.
            if (SetGalleryTestCursor((int)Math.Round(screen.X), (int)Math.Round(screen.Y))) Mouse.Synchronize();
            // Supply the client move report as well, so WPF receives it in remote or synthetic input sessions.
            var source = (HwndSource)PresentationSource.FromVisual(window);
            var client = source.CompositionTarget.TransformToDevice.Transform(window.PointFromScreen(screen));
            int position = ((int)Math.Round(client.X) & 0xffff) | (((int)Math.Round(client.Y) & 0xffff) << 16);
            Native.PostMessage(source.Handle, 0x0200, IntPtr.Zero, new IntPtr(position));
            await Task.Delay(100); window.UpdateLayout();
            Native.Point actual; GetGalleryTestCursor(out actual);
            File.AppendAllText(Path.Combine(Store.Root, "..", "pointer-diagnostics.txt"), target.Name + " requested=" + screen +
                " actual=" + actual.X + "," + actual.Y + " list=" + Mouse.GetPosition(list) + " active=" + window.IsActive +
                " enabled=" + window.IsEnabled + " selected=" + list.SelectedIndex + "\r\n");
        }

        private async Task VerifyImageGallery(string output, Action<string, bool> assert)
        {
            // Without a readable pointer (isolated desktop) the pointer is never moved, so there is nothing to restore.
            Native.Point original;
            bool saved = GetGalleryTestCursor(out original);
            try
            {
                window.Activate();
                await MoveGalleryTestCursor(Get<Border>("TitleBar"), new Point(20, 20));
                await VerifyImageGalleryContent(output, assert);
            }
            finally
            {
                if (saved) assert("图库测试完成后恢复鼠标原位", SetGalleryTestCursor(original.X, original.Y));
            }
        }

        private async Task VerifyGallerySpacePreview(string label, Action<string, bool> assert)
        {
            bool opened = false, correct = false;
            ClipEntry expected = null;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            timer.Tick += delegate
            {
                var dialog = app.Windows.Cast<Window>().FirstOrDefault(w => w.IsVisible && w.Title.StartsWith("快速查看"));
                if (dialog == null) return;
                timer.Stop(); opened = true;
                var image = VisualChild<Image>(dialog);
                var bitmap = image == null ? null : image.Source as BitmapSource;
                correct = bitmap != null && bitmap.PixelWidth == expected.Width && bitmap.PixelHeight == expected.Height;
                dialog.Close();
            };
            timer.Start();
            try
            {
                var pointer = list.InputHitTest(Mouse.GetPosition(list)) as DependencyObject;
                var item = pointer == null ? null : ItemsControl.ContainerFromElement(list, pointer) as ListBoxItem;
                expected = item == null ? (ClipEntry)list.Items[0] : (ClipEntry)item.Content;
                var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), Environment.TickCount, Key.Space)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                window.RaiseEvent(key);
                for (int attempt = 0; attempt < 50 && !opened; attempt++) await Task.Delay(40);
                assert(label, key.Handled && opened && correct);
            }
            finally { timer.Stop(); }
            window.Activate(); await Task.Delay(80); window.UpdateLayout();
        }

        private async Task VerifyGalleryPointerSelection(string output, Action<string, bool> assert)
        {
            var first = (ClipEntry)list.Items[0]; var second = (ClipEntry)list.Items[1];
            var card = (FrameworkElement)list.ItemContainerGenerator.ContainerFromIndex(1);
            var center = new Point(card.ActualWidth / 2, card.ActualHeight / 2);
            list.Focus();
            await MoveGalleryTestCursor(card, center);
            assert("鼠标移入第二张图片卡片自动选中并更新详情", Selected == second && Get<TextBlock>("DetailKind").Text == "图片");
            Screenshot(Path.Combine(output, "鼠标动态选中.png"));

            // Space must resolve the current pointer even if a queued layout update has not run yet.
            list.SelectedItem = first;
            await VerifyGallerySpacePreview("空格即时打开按键时鼠标下的图片", assert);
            var panel = VisualChild<ImageGalleryPanel>(list);
            var scroll = panel.ScrollOwner;
            scroll.ScrollToVerticalOffset(ImageGalleryPanel.RowHeight); window.UpdateLayout(); await Task.Delay(150); window.UpdateLayout();
            var hit = list.InputHitTest(Mouse.GetPosition(list)) as DependencyObject;
            var hovered = hit == null ? null : ItemsControl.ContainerFromElement(list, hit) as ListBoxItem;
            assert("鼠标不移动，滚动后选中光标下新卡片", hovered != null && Selected == hovered.Content && Selected != second);
            double offset = scroll.VerticalOffset;
            await MoveGalleryTestCursor(Get<Border>("TitleBar"), new Point(20, 20));
            assert("鼠标离开卡片回到第一张且不改变滚动位置", Selected == first && Math.Abs(scroll.VerticalOffset - offset) < 1);
            list.SelectedItem = second;
            await VerifyGallerySpacePreview("离开卡片后空格根据当前鼠标位置打开图片", assert);

            scroll.ScrollToTop(); window.UpdateLayout(); await Task.Delay(100);
            card = (FrameworkElement)list.ItemContainerGenerator.ContainerFromIndex(1);
            await MoveGalleryTestCursor(card, center);
            PrepareEntryContextMenu(second);
            entryContextMenu.PlacementTarget = card; entryContextMenu.IsOpen = true;
            try
            {
                await MoveGalleryTestCursor(Get<Border>("TitleBar"), new Point(20, 20));
                assert("右键菜单打开期间保留操作对象", Selected == second);
            }
            finally { entryContextMenu.IsOpen = false; }
            await Task.Delay(100);
            assert("关闭右键菜单后恢复按鼠标位置选中", Selected == first);

            await MoveGalleryTestCursor(card, center);
            groupDragActive = true;
            try
            {
                await MoveGalleryTestCursor(Get<Border>("TitleBar"), new Point(20, 20));
                assert("拖动期间保留图片选中对象", Selected == second);
            }
            finally { groupDragActive = false; QueueGallerySelection(); }
            await Task.Delay(100);
            assert("拖动结束后恢复鼠标动态选择", Selected == first);

            search.Text = "没有匹配的动态图片"; await Task.Delay(220); window.UpdateLayout();
            assert("图片搜索无结果时清除选中项", list.Items.Count == 0 && Selected == null);
            search.Clear(); await Task.Delay(220); window.UpdateLayout();
            assert("清除搜索后默认选中结果第一张", Selected == list.Items[0]);
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            list.SelectedIndex = 1; var selected = Selected;
            RefreshGallerySelection(list);
            assert("普通历史列表保留原有选择方式", Selected == selected);
            Get<Button>("NavImage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(150); window.UpdateLayout();
        }
    }
}
