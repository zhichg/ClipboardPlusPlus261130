using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private MenuItem EntryAction(string key)
        {
            return entryContextMenu.Items.OfType<MenuItem>().FirstOrDefault(item => (string)item.Tag == key);
        }

        private void ScreenshotEntryMenu(string path)
        {
            entryContextMenu.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(entryContextMenu.ActualWidth), (int)Math.Ceiling(entryContextMenu.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(entryContextMenu);
            using (var stream = File.Create(path)) { var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); encoder.Save(stream); }
        }

        private async Task VerifyEntryContextMenu(string output, Action<string, bool> assert)
        {
            var email = entries.First(entry => entry.Id == "demo-email");
            var note = entries.First(entry => entry.Id == "demo-note");
            string originalNote = email.Note;
            toastTimer.Stop(); Get<Border>("ToastBorder").Visibility = Visibility.Collapsed;
            email.Note = "常用回复 · 发送前确认附件"; email.Refresh();
            Get<Button>("NavFavorites").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            list.SelectedItem = note; list.ScrollIntoView(email); await Task.Delay(100); window.UpdateLayout();
            var container = list.ItemContainerGenerator.ContainerFromItem(email) as ListBoxItem;
            var text = VisualChild<TextBlock>(container);
            text.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right) { RoutedEvent = Mouse.PreviewMouseDownEvent });
            assert("右键未选中条目先选中鼠标所在记录", Selected == email && pointerContextEntry == email);
            text.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right) { RoutedEvent = Mouse.PreviewMouseUpEvent });
            await Task.Delay(180);
            assert("右键按下抬起事件打开条目菜单", entryContextMenu.IsOpen && EntryAction("Copy") != null && EntryAction("Note") != null && EntryAction("Pin") != null && EntryAction("Delete") != null);
            if (entryContextMenu.IsOpen) ScreenshotEntryMenu(Path.Combine(output, "收藏右键菜单.png"));
            entryContextMenu.IsOpen = false; window.UpdateLayout();
            Screenshot(Path.Combine(output, "备注选中态.png"));
            list.SelectedItem = note; window.UpdateLayout(); Screenshot(Path.Combine(output, "备注未选中态.png"));
            PrepareEntryContextMenu(email);
            var pin = EntryAction("Pin"); pin.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("右键置顶操作绑定对应记录并同步排序", email.Pinned && list.Items[0] == email && Selected == email);
            PrepareEntryContextMenu(email);
            assert("置顶后右键菜单显示取消置顶", (string)EntryAction("Pin").Header == "取消置顶");
            EntryAction("Pin").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("右键取消置顶同步详情", !email.Pinned && Get<TextBlock>("PinLabel").Text == "置顶");
            PrepareEntryContextMenu(email);
            TestNoteDialog("通过右键菜单修改的备注\n第二行", true, null, () => EntryAction("Note").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
            assert("右键编辑备注可保存并同步详情", email.Note == "通过右键菜单修改的备注\n第二行" && Get<TextBlock>("DetailNote").Text == email.Note);
            PrepareEntryContextMenu(email); EntryAction("Favorite").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("右键取消收藏从收藏列表移除记录", !email.Favorite && !list.Items.Contains(email));
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); PrepareEntryContextMenu(email);
            assert("未收藏记录仍可编辑备注且不显示置顶", (string)EntryAction("Favorite").Header == "加入收藏" && EntryAction("Note") != null && EntryAction("Pin") == null);
            EntryAction("Favorite").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("右键加入收藏保留备注", email.Favorite && email.HasNote);
            SelectPointerContextEntry(list);
            assert("右键列表空白不沿用上一条菜单目标", pointerContextEntry == null && !PrepareEntryContextMenu(pointerContextEntry));
            list.SelectedItem = email; list.ScrollIntoView(email); await Task.Delay(100); window.UpdateLayout();
            container = list.ItemContainerGenerator.ContainerFromItem(email) as ListBoxItem; container.Focus();
            container.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Apps) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); await Task.Delay(180);
            assert("键盘菜单键使用当前选中记录", entryContextMenu.IsOpen && Selected == email && (string)EntryAction("Note").Header == "编辑备注");
            entryContextMenu.IsOpen = false;
            var image = entries.First(entry => entry.Kind == "Image"); PrepareEntryContextMenu(image);
            assert("图片菜单提供查看原图", EntryAction("Preview") != null && EntryAction("OpenLink") == null && EntryAction("Reveal") == null);
            var link = entries.First(entry => entry.Kind == "Link"); PrepareEntryContextMenu(link);
            assert("链接菜单提供浏览器打开", EntryAction("OpenLink") != null && EntryAction("Preview") == null);
            var file = entries.First(entry => entry.Kind == "File"); PrepareEntryContextMenu(file);
            assert("文件菜单可打开已有文件位置", EntryAction("Reveal") != null && EntryAction("Reveal").IsEnabled);
            var originalPaths = file.Paths; file.Paths = new[] { Path.Combine(Store.Root, "missing-menu-test-file") }; PrepareEntryContextMenu(file);
            assert("文件已丢失时禁用打开位置", !EntryAction("Reveal").IsEnabled); file.Paths = originalPaths;
            var fixture = new ClipEntry { Id = "context-delete", Kind = "Text", Text = "右键删除测试", CopiedAt = DateTime.Now };
            entries.Add(fixture); PrepareEntryContextMenu(fixture); var delete = EntryAction("Delete"); list.SelectedItem = email;
            delete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("菜单删除绑定右键目标而非之后的选中项", !entries.Contains(fixture) && entries.Contains(email) && entries.Count == 6);
            entries.Add(fixture); PrepareEntryContextMenu(fixture); var staleCopy = EntryAction("Copy"); entries.Remove(fixture); list.SelectedItem = email;
            uint sequence = Native.GetClipboardSequenceNumber(); staleCopy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("过期菜单目标不执行复制操作", sequence == Native.GetClipboardSequenceNumber() && Selected == email);
            email.Note = originalNote; email.Refresh(); entryContextMenu.IsOpen = false;
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); RefreshUi(); RefreshDetails();
        }
    }
}
