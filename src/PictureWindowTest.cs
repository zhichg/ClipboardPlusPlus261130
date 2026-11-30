using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendTestMessage(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam);
        private static BitmapSource TestPicture(int width, int height)
        {
            var pixels = new byte[width * height * 4];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4; bool edge = x < 6 || y < 6 || x >= width - 6 || y >= height - 6;
                pixels[i] = (byte)(edge ? 0x20 : x * 255 / width); pixels[i + 1] = (byte)(edge ? 0x30 : y * 255 / height); pixels[i + 2] = (byte)(edge ? 0xE0 : 0x60); pixels[i + 3] = 255;
            }
            var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4); bitmap.Freeze(); return bitmap;
        }
        private sealed class PictureView
        {
            internal readonly Window Dialog; internal readonly Image Picture; internal readonly ScrollViewer Scroll; internal readonly ScaleTransform Zoom;
            internal PictureView(Window dialog)
            {
                Dialog = dialog; Picture = VisualDescendants<Image>(dialog).First(); Scroll = VisualDescendants<ScrollViewer>(dialog).First(); Zoom = (ScaleTransform)Picture.LayoutTransform;
            }
            internal Button Find(string label) { return VisualDescendants<Button>(Dialog).First(b => b.Content as string == label); }
            internal string Label { get { return VisualDescendants<TextBlock>(Dialog).First(t => t.Text.EndsWith("%", StringComparison.Ordinal) && FindAncestor<Button>(t) == null).Text; } }
            // All of the picture is in view, as large as the window allows but never above its real size.
            internal bool Whole
            {
                get
                {
                    Dialog.UpdateLayout(); var bounds = Picture.TransformToAncestor(Scroll).TransformBounds(new Rect(0, 0, Picture.ActualWidth, Picture.ActualHeight));
                    bool inside = bounds.Left >= -.5 && bounds.Top >= -.5 && bounds.Right <= Scroll.ActualWidth + .5 && bounds.Bottom <= Scroll.ActualHeight + .5;
                    bool largest = Zoom.ScaleX == 1 || Math.Abs(bounds.Width - (Scroll.ActualWidth - 20)) < 2 || Math.Abs(bounds.Height - (Scroll.ActualHeight - 20)) < 2;
                    return inside && largest && Zoom.ScaleX <= 1 && Scroll.ComputedHorizontalScrollBarVisibility != Visibility.Visible && Scroll.ComputedVerticalScrollBarVisibility != Visibility.Visible;
                }
            }
            internal void Click(string label) { Find(label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dialog.UpdateLayout(); }
            internal int Hit(Func<Native.Rect, int> x, Func<Native.Rect, int> y)
            {
                var handle = new WindowInteropHelper(Dialog).Handle; Native.Rect r; Native.GetWindowRect(handle, out r);
                return SendTestMessage(handle, 0x84, IntPtr.Zero, new IntPtr(unchecked((y(r) << 16) | (x(r) & 0xFFFF)))).ToInt32();
            }
            internal string Edges
            {
                get
                {
                    Func<Native.Rect, int> left = r => r.Left + 2, right = r => r.Right - 3, middle = r => (r.Left + r.Right) / 2, top = r => r.Top + 2, bottom = r => r.Bottom - 3, half = r => (r.Top + r.Bottom) / 2;
                    return string.Join(",", new[] { Hit(left, half), Hit(right, half), Hit(middle, top), Hit(middle, bottom), Hit(left, top), Hit(right, top), Hit(left, bottom), Hit(right, bottom), Hit(r => r.Right - 14, r => r.Bottom - 14), Hit(middle, half) });
                }
            }
        }
        private const string ResizableEdges = "10,11,12,15,13,14,16,17,17,1", FixedEdges = "1,1,1,1,1,1,1,1,1,1";

        private void TestPictureWindow(string title, Action open, Action<PictureView> action)
        {
            bool shown = false;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            timer.Tick += delegate
            {
                var dialog = app.Windows.Cast<Window>().FirstOrDefault(w => w.Title.StartsWith(title, StringComparison.Ordinal) && w.IsLoaded);
                if (dialog == null) return;
                timer.Stop(); shown = true;
                try { dialog.UpdateLayout(); action(new PictureView(dialog)); }
                finally { if (dialog.IsVisible) dialog.Close(); }
            };
            timer.Start(); try { open(); } finally { timer.Stop(); }
            if (!shown) throw new InvalidOperationException("picture window did not open: " + title);
        }

        private async Task VerifyPictureWindow(string output, Action<string, bool> assert)
        {
            assert("窗口边缘与四角各归其位，内部不受影响", DialogFrame.HitTest(0, 100, 400, 300) == DialogFrame.Left && DialogFrame.HitTest(399, 100, 400, 300) == DialogFrame.Right &&
                DialogFrame.HitTest(200, 0, 400, 300) == DialogFrame.Top && DialogFrame.HitTest(200, 299, 400, 300) == DialogFrame.Bottom && DialogFrame.HitTest(3, 12, 400, 300) == DialogFrame.TopLeft &&
                DialogFrame.HitTest(390, 2, 400, 300) == DialogFrame.TopRight && DialogFrame.HitTest(10, 298, 400, 300) == DialogFrame.BottomLeft && DialogFrame.HitTest(385, 285, 400, 300) == DialogFrame.BottomRight &&
                DialogFrame.HitTest(200, 150, 400, 300) == 0 && DialogFrame.HitTest(380, 12, 400, 300) == 0 && DialogFrame.HitTest(-1, 5, 400, 300) == 0 && DialogFrame.HitTest(5, 300, 400, 300) == 0);

            TestPictureWindow("记事本图片 · 2338 × 650", () => ShowNotebookImage(TestPicture(2338, 650)), view =>
            {
                var dialog = view.Dialog; var maximize = (Button)dialog.Template.FindName("DialogMaximizeButton", dialog); var glyph = (TextBlock)dialog.Template.FindName("DialogMaximizeGlyph", dialog);
                assert("记事本图片默认最大化，整张图片完整可见", dialog.WindowState == WindowState.Maximized && view.Whole && view.Label == (view.Zoom.ScaleX * 100).ToString("0") + "%");
                assert("最大化时标题栏按钮可还原，边缘不参与调整大小", maximize.IsVisible && (string)maximize.ToolTip == "还原" && glyph.Text == "" && view.Edges == FixedEdges);
                ScreenshotWindow(dialog, Path.Combine(output, "记事本图片-最大化.png"));
                maximize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); dialog.UpdateLayout(); FlushDispatcher();
                assert("还原为普通窗口后图片自动缩到完整可见", dialog.WindowState == WindowState.Normal && Math.Abs(dialog.ActualWidth - 880) <= 1 && Math.Abs(dialog.ActualHeight - 630) <= 1 && view.Whole && (string)maximize.ToolTip == "最大化" && glyph.Text == "");
                assert("四边、四角和右下角调整柄都能拖动调整大小（" + view.Edges + "）", view.Edges == ResizableEdges && ((FrameworkElement)dialog.Template.FindName("DialogResizeGrip", dialog)).IsVisible);
                assert("图片窗口四角透明且无黑色边块", HasCleanPopupCorners(dialog));
                ScreenshotWindow(dialog, Path.Combine(output, "记事本图片.png"));
                dialog.Width = 520; dialog.Height = 360; dialog.UpdateLayout(); FlushDispatcher(); bool small = view.Whole; double smallScale = view.Zoom.ScaleX;
                dialog.Width = 1300; dialog.Height = 500; dialog.UpdateLayout(); FlushDispatcher(); bool wide = view.Whole;
                assert("拖动窗口大小时图片始终完整并随之缩放", small && wide && view.Zoom.ScaleX > smallScale * 2);
                var minimum = Marshal.AllocHGlobal(40);
                try
                {
                    for (int i = 0; i < 40; i += 4) Marshal.WriteInt32(minimum, i, 0);
                    SendTestMessage(new WindowInteropHelper(dialog).Handle, 0x24, IntPtr.Zero, minimum);
                    var device = PresentationSource.FromVisual(dialog).CompositionTarget.TransformToDevice;
                    assert("拖小时不小于最小尺寸", Marshal.ReadInt32(minimum, 24) == (int)Math.Ceiling(500 * device.M11) && Marshal.ReadInt32(minimum, 28) == (int)Math.Ceiling(350 * device.M22));
                }
                finally { Marshal.FreeHGlobal(minimum); }
                view.Click("100%");
                assert("100% 按原始大小显示，超出部分可滚动", view.Zoom.ScaleX == 1 && view.Label == "100%" && view.Scroll.ScrollableWidth > 0);
                dialog.Width = 1100; dialog.UpdateLayout(); FlushDispatcher();
                assert("手动缩放后调整窗口不改变比例", view.Zoom.ScaleX == 1);
                view.Click("适应窗口"); assert("适应窗口恢复完整显示并继续跟随窗口", view.Whole); dialog.Width = 900; dialog.UpdateLayout(); FlushDispatcher(); assert("适应窗口之后再调整大小仍完整显示", view.Whole);
                double before = view.Zoom.ScaleX; view.Click("+"); bool larger = Math.Abs(view.Zoom.ScaleX - before * 1.2) < .001; view.Click("−"); assert("加减按钮逐级缩放", larger && Math.Abs(view.Zoom.ScaleX - before) < .001);
                view.Click("100%"); view.Scroll.ScrollToHorizontalOffset(400); dialog.UpdateLayout(); FlushDispatcher();
                var center = new Point(view.Scroll.ActualWidth / 2, view.Scroll.ActualHeight / 2); var under = view.Scroll.TranslatePoint(center, view.Picture);
                view.Click("+"); FlushDispatcher(); var still = view.Picture.TranslatePoint(under, view.Scroll);
                assert("放大时画面中心保持不动", view.Zoom.ScaleX > 1.1 && Math.Abs(still.X - center.X) < 1.5);
                dialog.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(dialog), 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                assert("Esc 关闭图片窗口", !dialog.IsVisible);
            });
            TestPictureWindow("记事本图片 · 600 × 16000", () => ShowNotebookImage(TestPicture(600, 16000)), view =>
            {
                assert("很长的截图也能完整显示", view.Whole && view.Zoom.ScaleX < 0.1);
                for (int i = 0; i < 4; i++) view.Click("−");
                assert("缩小有下限，不会小到看不见", Math.Abs(view.Zoom.ScaleX - 0.05) < .0001);
                view.Click("+"); view.Click("适应窗口"); assert("长截图缩放后可一键回到完整显示", view.Whole);
                ScreenshotWindow(view.Dialog, Path.Combine(output, "记事本图片-长截图.png"));
                view.Dialog.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(view.Dialog), 0, Key.Space) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                assert("空格关闭图片窗口", !view.Dialog.IsVisible);
            });
            TestPictureWindow("记事本图片 · 200 × 120", () => ShowNotebookImage(TestPicture(200, 120)), view =>
                assert("小图按原始大小显示，不放大", view.Whole && view.Zoom.ScaleX == 1 && view.Picture.Source is BitmapSource));
            ShowNotebookImage(null);
            assert("没有图片时不打开窗口", !app.Windows.Cast<Window>().Any(w => w.Title.StartsWith("记事本图片", StringComparison.Ordinal)));

            // The history's quick view is the same window.
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); list.SelectedItem = entries.First(e => e.Kind == "Image"); await Task.Delay(60);
            PreviewImage();
            for (int attempt = 0; attempt < 40 && !app.Windows.Cast<Window>().Any(w => w.Title.StartsWith("快速查看", StringComparison.Ordinal) && w.IsLoaded); attempt++) await Task.Delay(50);
            var quick = new PictureView(app.Windows.Cast<Window>().First(w => w.Title.StartsWith("快速查看", StringComparison.Ordinal)));
            assert("历史的快速查看最大化时整图可见，仍可拖出保存", quick.Dialog.WindowState == WindowState.Maximized && quick.Whole && quick.Picture.Cursor == Cursors.Hand && quick.Picture.ToolTip != null);
            quick.Dialog.WindowState = WindowState.Normal; await Task.Delay(80); quick.Dialog.UpdateLayout();
            assert("历史的快速查看还原后整图可见，四边可拖动（" + quick.Edges + "）", quick.Whole && quick.Edges == ResizableEdges);
            quick.Dialog.Close(); await Task.Delay(60);
            TestNoticeDialog("固定弹窗", dialog => assert("普通弹窗仍不可调整大小，也没有最大化按钮", new PictureViewEdges(dialog).Edges == FixedEdges && dialog.ResizeMode == ResizeMode.NoResize && !((FrameworkElement)dialog.Template.FindName("DialogMaximizeButton", dialog)).IsVisible),
                () => ShowNotice(window, "用于检查普通弹窗。", "固定弹窗"));
        }
        // Edge codes of a dialog without a picture.
        private sealed class PictureViewEdges
        {
            internal readonly string Edges;
            internal PictureViewEdges(Window dialog)
            {
                var handle = new WindowInteropHelper(dialog).Handle; Native.Rect r; Native.GetWindowRect(handle, out r); int x = (r.Left + r.Right) / 2, y = (r.Top + r.Bottom) / 2;
                Edges = string.Join(",", new[] { new[] { r.Left + 2, y }, new[] { r.Right - 3, y }, new[] { x, r.Top + 2 }, new[] { x, r.Bottom - 3 }, new[] { r.Left + 4, r.Top + 12 }, new[] { r.Right - 5, r.Top + 12 }, new[] { r.Left + 4, r.Bottom - 12 }, new[] { r.Right - 5, r.Bottom - 12 }, new[] { r.Right - 14, r.Bottom - 14 }, new[] { x, y } }
                    .Select(p => SendTestMessage(handle, 0x84, IntPtr.Zero, new IntPtr(unchecked((p[1] << 16) | (p[0] & 0xFFFF)))).ToInt32()));
            }
        }
    }
}
