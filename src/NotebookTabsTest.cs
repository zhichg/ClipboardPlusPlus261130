using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private void TestNotebookNameDialog(Action<Window> action, Action open, string title = "重命名记事本")
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            timer.Tick += delegate
            {
                var dialog = app.Windows.Cast<Window>().FirstOrDefault(w => w.Title == title); if (dialog == null) return;
                timer.Stop(); try { action(dialog); } finally { if (dialog.IsVisible) dialog.Close(); }
            };
            timer.Start(); try { open(); } finally { timer.Stop(); }
        }

        private void CreateTestNotebook(string name)
        {
            TestNotebookNameDialog(dialog =>
            {
                ((TextBox)dialog.FindName("NotebookNameEditor")).Text = name;
                ((Button)dialog.FindName("NotebookNameSaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, () => Get<Button>("NewNotebookButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), "新建记事本");
        }

        private async Task VerifyNotebookTabs(string output, Action<string, bool> assert)
        {
            var originals = state.Notebooks.Select(n => n.Clone()).ToArray(); string originalId = state.ActiveNotebookId;
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var editor = Get<NotebookEditor>("NotebookEditor"); var tabs = Get<ListBox>("NotebookList"); var searchBox = Get<TextBox>("NotebookSearch");
            CreateTestNotebook("原文标题"); var first = ActiveNotebook;
            editor.Text = "原文标题\r\n保留正文，名称可以单独修改。"; string body = editor.Text;
            TestNotebookNameDialog(dialog =>
            {
                var name = (TextBox)dialog.FindName("NotebookNameEditor"); var save = (Button)dialog.FindName("NotebookNameSaveButton");
                name.Text = "   "; save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                assert("重命名拒绝空白且不修改正文", dialog.IsVisible && first.Name == "原文标题" && first.Text == body);
                name.Text = new string('长', 81); save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                assert("重命名限制80字并保持对话框", dialog.IsVisible && ((TextBlock)dialog.FindName("NotebookNameError")).Text.Contains("80"));
                name.Text = "  工作计划  "; ScreenshotWindow(dialog, Path.Combine(output, "重命名记事本.png"));
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, () => { ShowNotebookMore(); notebookFeatureMenu.Items.OfType<MenuItem>().Single(item => item.Header as string == "重命名").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); notebookFeatureMenu.IsOpen = false; });
            assert("自定义名称去除首尾空格且不改正文", first.Name == "工作计划" && first.Title == "工作计划" && first.Text == body && Get<TextBlock>("NotebookDocumentTitle").Text == "工作计划");
            editor.Text = "改变后的正文第一行\r\n名称保持不变。"; body = editor.Text;
            assert("更改正文不会覆盖自定义标签名", first.Title == "工作计划" && first.Text == body);
            TestNotebookNameDialog(dialog =>
            {
                ((TextBox)dialog.FindName("NotebookNameEditor")).Text = "取消的名称";
                ((Button)dialog.FindName("NotebookNameCancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, () => { ShowNotebookMore(); notebookFeatureMenu.Items.OfType<MenuItem>().Single(item => item.Header as string == "重命名").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); notebookFeatureMenu.IsOpen = false; });
            assert("取消重命名保持原名称", first.Name == "工作计划");
            CreateTestNotebook("生活清单"); var second = ActiveNotebook; editor.Text = "生活清单\r\n整理周末的计划。";
            tabs.SelectedItem = first; await Task.Delay(80); window.UpdateLayout();
            assert("记事本切换区位于编辑区左侧且正文保持宽度",
                Get<ScrollViewer>("NavigationScroll").IsAncestorOf(tabs) &&
                tabs.TranslatePoint(new Point(tabs.ActualWidth, 0), window).X < editor.TranslatePoint(new Point(), window).X &&
                editor.ActualWidth > 700 && ActiveNotebook == first);
            assert("页脚记事本总数随新建实时更新", Get<TextBlock>("NotebookTotal").Text.Contains(state.Notebooks.Count + " 篇记事本"));
            searchBox.Text = "工作计划";
            assert("可按自定义名称搜索标签", tabs.Items.Count == 1 && tabs.Items[0] == first);
            searchBox.Clear();
            var before = tabs.Items.Cast<NotebookEntry>().Select(n => n.Id).ToArray(); editor.AppendText("\r\n补充一行"); body = editor.Text;
            assert("正文编辑不改变浏览器式标签顺序", before.SequenceEqual(tabs.Items.Cast<NotebookEntry>().Select(n => n.Id)));
            CycleNotebook(1); assert("标签循环切换到下一篇", ActiveNotebook == second);
            CycleNotebook(-1); assert("标签循环可返回上一篇", ActiveNotebook == first && editor.Text == body);
            Func<UIElement, int, bool> wheel = (target, delta) =>
            {
                var args = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
                    { RoutedEvent = Mouse.PreviewMouseWheelEvent };
                target.RaiseEvent(args);
                return args.Handled;
            };
            var navigation = Get<Border>("NotebookNavigation");
            searchBox.Focus();
            assert("列表内向下滚轮切换下一篇并同步顶部名称，保留搜索焦点",
                wheel(tabs, -120) && ActiveNotebook == second && editor.Text == second.Text &&
                Get<TextBlock>("NotebookDocumentTitle").Text == second.Title && searchBox.IsKeyboardFocused);
            assert("列表留白区域向上滚轮返回上一篇且正文完整",
                wheel(navigation, 120) && ActiveNotebook == first && editor.Text == body);
            searchBox.Text = "工作计划";
            assert("滚轮遵循当前搜索结果", wheel(tabs, -120) && tabs.Items.Count == 1 && ActiveNotebook == first);
            searchBox.Text = "没有匹配的滚轮测试";
            wheel(navigation, -120);
            assert("空搜索结果滚轮保留当前正文", tabs.Items.Count == 0 && ActiveNotebook == first && editor.Text == body);
            searchBox.Clear();
            wheel(editor, -120);
            assert("正文区域滚轮沿用正文滚动", ActiveNotebook == first && editor.Text == body);
            PrepareNotebookTabMenu(second);
            TestNotebookNameDialog(dialog =>
            {
                ((TextBox)dialog.FindName("NotebookNameEditor")).Text = "生活安排";
                ((Button)dialog.FindName("NotebookNameSaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, () => notebookTabMenu.Items.OfType<MenuItem>().Single(i => (string)i.Tag == "Rename").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
            assert("标签右键重命名绑定正确记事本", second.Name == "生活安排" && first.Name == "工作计划" && ActiveNotebook == second);
            tabs.SelectedItem = first; await WaitForNotebookAutosave();
            var saved = store.Load(); LoadNotebooks(saved.Notebooks, saved.ActiveNotebookId);
            first = state.Notebooks.Single(n => n.Id == first.Id); second = state.Notebooks.Single(n => n.Id == second.Id);
            assert("名称正文及上次打开项重载后保留", first.Name == "工作计划" && first.Text == body && second.Name == "生活安排" && ActiveNotebook == first);
            toastTimer.Stop(); Get<Border>("ToastBorder").Visibility = Visibility.Collapsed; window.UpdateLayout();
            Screenshot(Path.Combine(output, "左侧记事本列表.png"));
            for (int i = 0; i < 28; i++) { var extra = NotebookState.Create("内容 " + i); extra.Name = "标签 " + i; extra.Order = state.Notebooks.Count; state.Notebooks.Add(extra); }
            RefreshNotebookList(); var last = state.Notebooks.Last(); SelectNotebook(last); tabs.ScrollIntoView(last);
            await Task.Delay(100); window.UpdateLayout();
            var scroll = Get<ScrollViewer>("NavigationScroll");
            window.Width = 980; window.Height = 660; window.UpdateLayout();
            tabs.ScrollIntoView(last); await Task.Delay(80); window.UpdateLayout();
            var lastRow = (ListBoxItem)tabs.ItemContainerGenerator.ContainerFromItem(last);
            var rowPosition = lastRow.TranslatePoint(new Point(), scroll);
            assert("最小窗口可纵向滚动至末篇，编辑区仍完整", scroll.ScrollableHeight > 0 && scroll.VerticalOffset > 0 &&
                rowPosition.Y >= 0 && rowPosition.Y + lastRow.ActualHeight <= scroll.ViewportHeight + 1 && editor.ActualWidth > 650 && editor.ActualHeight > 300);
            scroll.ScrollToTop(); window.UpdateLayout();
            var add = Get<Button>("NewNotebookButton");
            assert("回到侧栏顶部后可操作新建按钮", add.IsVisible && add.TranslatePoint(new Point(0, add.ActualHeight), scroll).Y <= scroll.ViewportHeight);
            Screenshot(Path.Combine(output, "多篇记事本-侧栏最小窗口.png")); window.Width = 1120; window.Height = 760;
            LoadNotebooks(originals, originalId); QueueSave(true); Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }
}
