using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private void TestGroupDialog(Action<Window> action, Action open)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            timer.Tick += delegate
            {
                var dialog = app.Windows.Cast<Window>().FirstOrDefault(w => w.Title == "添加分组" || w.Title == "重命名分组");
                if (dialog == null) return;
                timer.Stop();
                try { action(dialog); }
                finally { if (dialog.IsVisible) dialog.Close(); }
            };
            timer.Start(); try { open(); } finally { timer.Stop(); }
        }

        private async Task VerifyGroups(string output, Action<string, bool> assert)
        {
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); search.Clear();
            await Task.Delay(180);
            int originalCount = entries.Count;
            TestGroupDialog(dialog =>
            {
                var editor = (TextBox)dialog.FindName("GroupNameEditor");
                var save = (Button)dialog.FindName("GroupSaveButton");
                dialog.UpdateLayout(); var savePosition = save.TranslatePoint(new Point(), dialog);
                assert("分组弹窗按钮完整显示", savePosition.Y + save.ActualHeight <= dialog.ActualHeight - 16);
                assert("分组弹窗四角透明且无黑色边块", HasCleanPopupCorners(dialog));
                editor.Text = "   "; save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                assert("分组拒绝空白名称并保留对话框", dialog.IsVisible && ((TextBlock)dialog.FindName("GroupNameError")).Text == "请输入分组名称。");
                editor.Text = new string('长', 41); save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                assert("分组拒绝超过40字的名称", dialog.IsVisible && state.Groups.Count == 0);
                editor.Text = "  工作资料  "; ScreenshotWindow(dialog, Path.Combine(output, "添加分组.png"));
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, () => Get<Button>("AddGroupButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            var work = state.Groups.Single();
            assert("添加分组去除首尾空格并自动选中空分组", work.Name == "工作资料" && selectedGroupId == work.Id && list.Items.Count == 0 && Get<TextBlock>("SectionTitle").Text == work.Name && Get<TextBlock>("EmptySubtitle").Text.Contains("移入分组"));
            TestGroupDialog(dialog =>
            {
                ((TextBox)dialog.FindName("GroupNameEditor")).Text = "工作资料";
                ((Button)dialog.FindName("GroupSaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                assert("分组拒绝重复名称", dialog.IsVisible && state.Groups.Count == 1 && ((TextBlock)dialog.FindName("GroupNameError")).Text.Contains("同名"));
                ((Button)dialog.FindName("GroupCancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, () => Get<Button>("AddGroupButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            assert("取消添加不新增分组", state.Groups.Count == 1);
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var text = entries.First(e => e.Kind == "Text"); var image = entries.First(e => e.Kind == "Image");
            PrepareEntryContextMenu(text);
            var submenu = EntryAction("Groups");
            submenu.Items.OfType<MenuItem>().First(i => (string)i.Tag == work.Id).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            AssignGroup(image, work.Id);
            assert("右键移入分组支持文本与图片且保留全部记录", text.GroupId == work.Id && image.GroupId == work.Id && entries.Count == originalCount && list.Items.Count == originalCount);
            Navigate(groupNavigation[0], new RoutedEventArgs());
            assert("分组筛选和计数同步", list.Items.Count == 2 && ((TextBlock)((Grid)groupNavigation[0].Content).Children[2]).Text == "2");
            search.Text = "不存在的分组搜索关键词"; await Task.Delay(220);
            assert("分组内搜索可显示无匹配态", list.Items.Count == 0 && Get<TextBlock>("EmptyTitle").Text.StartsWith("没有找到", StringComparison.Ordinal));
            search.Clear(); await Task.Delay(200); list.SelectedItem = text;
            Get<Button>("MoveGroupButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("详情分组按钮打开菜单并勾选当前分组", groupPicker != null && groupPicker.IsOpen && groupPicker.Items.OfType<MenuItem>().Single(i => (string)i.Tag == work.Id).IsChecked);
            groupPicker.Items.OfType<MenuItem>().Single(i => (string)i.Tag == "RemoveGroup").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            groupPicker.IsOpen = false;
            assert("详情菜单可移出分组", text.GroupId == null && list.Items.Count == 1);
            AssignGroup(text, work.Id); list.SelectedItem = text;
            window.UpdateLayout(); Screenshot(Path.Combine(output, "自定义分组.png"));
            saveTimer.Stop(); SaveNow(); await saveTail;
            var loaded = store.Load();
            assert("分组及不同类型记录归属落盘后可重新读取", LastSaveError == null && loaded.Groups.Single().Id == work.Id && loaded.Groups.Single().Name == work.Name && loaded.Entries.Count(e => e.GroupId == work.Id) == 2);
            TestGroupDialog(dialog =>
            {
                ((TextBox)dialog.FindName("GroupNameEditor")).Text = "项目资料";
                ((Button)dialog.FindName("GroupSaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, () => ((MenuItem)groupNavigation[0].ContextMenu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
            assert("重命名同步标题详情并保持归属", work.Name == "项目资料" && Get<TextBlock>("SectionTitle").Text == work.Name && Get<TextBlock>("GroupActionLabel").Text.Contains(work.Name) && text.GroupId == work.Id);
            PrepareEntryContextMenu(text);
            TestGroupDialog(dialog =>
            {
                ((TextBox)dialog.FindName("GroupNameEditor")).Text = "个人资料";
                ((Button)dialog.FindName("GroupSaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, () => EntryAction("Groups").Items.OfType<MenuItem>().Single(i => (string)i.Tag == "CreateGroup").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
            var second = state.Groups.Single(g => g.Name == "个人资料");
            assert("右键菜单新建分组自动归入原目标记录", text.GroupId == second.Id && selectedGroupId == second.Id && list.Items.Count == 1 && list.Items[0] == text);
            Navigate(groupNavigation.First(b => (string)b.Tag == "Group:" + work.Id), new RoutedEventArgs());
            assert("移动至另一组会从当前组移除并更新计数", list.Items.Count == 1 && list.Items[0] == image && text.GroupId == second.Id);
            AssignGroup(image, null);
            assert("移出分组不删除原始记录", list.Items.Count == 0 && entries.Contains(image) && image.GroupId == null);
            AssignGroup(image, work.Id); list.SelectedItem = image;
            var time = image.CopiedAt; RecordSuccessfulCopy(image);
            assert("重新复制保留分组归属", image.GroupId == work.Id && list.Items.Count == 1);
            image.CopiedAt = time;
            RemoveGroup(work);
            assert("删除当前分组返回全部记录并保留记录", selectedGroupId == null && filter == "All" && entries.Count == originalCount && image.GroupId == null && !state.Groups.Contains(work) && list.Items.Count == originalCount);
            RemoveGroup(second);
            for (int i = 0; i < 18; i++) SaveGroup("布局验证分组 " + i, null);
            window.Width = 980; window.Height = 660; await Task.Delay(100); window.UpdateLayout();
            var scroll = Get<ScrollViewer>("NavigationScroll"); scroll.ScrollToBottom(); window.UpdateLayout();
            var add = Get<Button>("NavNotebook"); var settings = Get<Button>("SettingsButton");
            var addPosition = add.TranslatePoint(new Point(), window); var settingsPosition = settings.TranslatePoint(new Point(), window);
            assert("多分组在最小窗口滚动可达且设置入口不被挤出", scroll.ScrollableHeight > 0 && addPosition.Y > 0 && addPosition.Y + add.ActualHeight <= settingsPosition.Y && settingsPosition.Y + settings.ActualHeight <= window.ActualHeight && Get<Button>("AddGroupButton").IsVisible);
            Screenshot(Path.Combine(output, "多分组最小窗口.png"));
            foreach (var group in state.Groups.ToArray()) RemoveGroup(group);
            scroll.ScrollToTop(); window.Width = 1120; window.Height = 760;
            saveTimer.Stop(); SaveNow(); await saveTail;
            assert("删除分组清理持久化归属并刷新备份", store.Load().Groups.Count == 0 && store.Load().Entries.All(e => e.GroupId == null) && File.ReadAllText(Path.Combine(Store.Root, "history.json.bak")).Contains("\"Groups\":[]"));
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }
}
