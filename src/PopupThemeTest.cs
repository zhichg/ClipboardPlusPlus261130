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
using System.Windows.Shell;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private bool HasCleanPopupCorners(Window dialog)
        {
            dialog.UpdateLayout();
            int width = (int)dialog.ActualWidth, height = (int)dialog.ActualHeight;
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(dialog);
            var pixels = new byte[width * height * 4]; bitmap.CopyPixels(pixels, width * 4, 0);
            foreach (var origin in new[] { new Point(0, 0), new Point(width - 1, 0), new Point(0, height - 1), new Point(width - 1, height - 1) })
            {
                if (pixels[((int)origin.Y * width + (int)origin.X) * 4 + 3] != 0) return false;
                for (int y = 0; y < 12; y++) for (int x = 0; x < 12; x++)
                {
                    int px = origin.X == 0 ? x : width - 1 - x, py = origin.Y == 0 ? y : height - 1 - y;
                    int offset = (py * width + px) * 4;
                    if (pixels[offset + 3] > 200 && pixels[offset] < 20 && pixels[offset + 1] < 20 && pixels[offset + 2] < 20) return false;
                }
            }
            return dialog.AllowsTransparency && WindowChrome.GetWindowChrome(dialog) == null;
        }
        private void TestNoticeDialog(string title, Action<Window> action, Action open)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            timer.Tick += delegate
            {
                var dialog = app.Windows.Cast<Window>().FirstOrDefault(w => w.Title == title);
                if (dialog == null) return;
                timer.Stop();
                try { action(dialog); }
                finally { if (dialog.IsVisible) dialog.Close(); }
            };
            timer.Start(); try { open(); } finally { timer.Stop(); }
        }

        private async Task VerifyPopupTheme(string output, Action<string, bool> assert)
        {
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); search.Clear();
            var entry = entries.First(e => e.Id == "demo-task");
            var group = SaveGroup("项目资料", null); AssignGroup(entry, group.Id);
            PrepareEntryContextMenu(entry);
            entryContextMenu.PlacementTarget = list; entryContextMenu.Placement = PlacementMode.Center; entryContextMenu.IsOpen = true;
            await Task.Delay(100); entryContextMenu.UpdateLayout();
            var groups = EntryAction("Groups"); groups.IsSubmenuOpen = true;
            await Task.Delay(120); groups.UpdateLayout();
            var popup = groups.Template.FindName("PART_Popup", groups) as Popup;
            var checkedGroup = groups.Items.OfType<MenuItem>().Single(i => (string)i.Tag == group.Id);
            assert("分组子菜单实际展开并保留当前分组勾选", popup != null && popup.IsOpen && popup.Child != null && popup.Child.IsVisible && checkedGroup.IsChecked);
            if (popup != null && popup.Child != null) ScreenshotElement((FrameworkElement)popup.Child, Path.Combine(output, "分组子菜单.png"));
            ScreenshotEntryMenu(Path.Combine(output, "记录右键菜单.png"));
            var check = checkedGroup.Template.FindName("CheckGlyph", checkedGroup) as TextBlock;
            assert("分组勾选在共享模板中可见", check != null && check.IsVisible);
            groups.IsSubmenuOpen = false; entryContextMenu.IsOpen = false;
            AssignGroup(entry, null); RemoveGroup(group);
            list.SelectedItem = entry; RefreshDetails();
            var detail = Get<TextBox>("DetailText"); detail.Focus(); detail.SelectAll();
            assert("非记事本详情和搜索框没有编辑右键菜单", detail.ContextMenu == null && search.ContextMenu == null);
            assert("只读详情仍支持选中文字后快捷键复制", ApplicationCommands.Copy.CanExecute(null, detail) && !ApplicationCommands.Paste.CanExecute(null, detail));
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PrepareNotebookMenu(); var staleFavorite = NotebookAction("Favorite");
            notebookMenu.PlacementTarget = Get<NotebookEditor>("NotebookEditor"); notebookMenu.IsOpen = true;
            await Task.Delay(50); int beforeStale = entries.Count;
            Get<Button>("NavText").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            staleFavorite.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("离开记事本关闭菜单且过期操作不创建记录", !notebookMenu.IsOpen && entries.Count == beforeStale && SaveNotebookSelection("过期记事本选区", true, null) == null);
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var fixture = new ClipEntry { Id = "popup-delete-fixture", Kind = "Text", Text = "用于检查删除确认的隔离样例", Favorite = true, CopiedAt = DateTime.Now };
            entries.Add(fixture); list.SelectedItem = fixture;
            TestNoticeDialog("删除收藏", dialog =>
            {
                var cancel = (Button)dialog.FindName("NoticeCancelButton"); var accept = (Button)dialog.FindName("NoticeAcceptButton");
                dialog.UpdateLayout(); var buttonPosition = accept.TranslatePoint(new Point(), dialog);
                assert("确认弹窗四角透明且无黑色边块", HasCleanPopupCorners(dialog));
                assert("删除确认默认取消且按钮未被裁切", cancel.IsDefault && !accept.IsDefault && buttonPosition.Y + accept.ActualHeight <= dialog.ActualHeight - 20);
                ScreenshotWindow(dialog, Path.Combine(output, "删除确认.png")); cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, DeleteSelected);
            assert("取消删除保留收藏记录", entries.Contains(fixture));
            TestNoticeDialog("删除收藏", dialog => SystemCommands.CloseWindowCommand.Execute(null, dialog), DeleteSelected);
            assert("关闭确认弹窗保留收藏记录", entries.Contains(fixture));
            TestNoticeDialog("删除收藏", dialog => ((Button)dialog.FindName("NoticeAcceptButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), DeleteSelected);
            assert("明确确认后才删除对应收藏", !entries.Contains(fixture));
            int before = entries.Count;
            TestNoticeDialog("清空历史", dialog => ((Button)dialog.FindName("NoticeCancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), ClearHistory);
            assert("取消清空保留全部历史", entries.Count == before);
            bool accepted = false;
            TestNoticeDialog("检查设置", dialog =>
            {
                assert("提示弹窗四角透明且无黑色边块", HasCleanPopupCorners(dialog));
                ScreenshotWindow(dialog, Path.Combine(output, "提示弹窗.png"));
                ((Button)dialog.FindName("NoticeAcceptButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, () => accepted = ShowNotice(window, "请填写范围内的整数。", "检查设置"));
            assert("提示弹窗确认可正常关闭", accepted);
            list.SelectedItem = entry; RefreshUi(); RefreshDetails();
        }
    }
}
