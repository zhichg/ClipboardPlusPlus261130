using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        // Runs only in the isolated smoke-test instance.
        private void VerifyBookLayout(string output, Action<string, bool> assert)
        {
            window.Width = 1120; window.Height = 747;
            var group = SaveGroup("tmp", null);
            var notes = new[] { "默认", "草稿", "待办", "肥鱼学园", "周末阅读" }
                .Select(name => { var note = NotebookState.Create(); note.Name = name; return note; }).ToArray();
            notes[0].Text = "今天想记住的事\r\n读到喜欢的句子，就先抄下来。\r\n等手头的事告一段落，再慢慢翻看。";
            LoadNotebooks(notes, notes[0].Id);
            var tabs = Get<ListBox>("NotebookList");
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            tabs.SelectedIndex = 1;
            assert("从历史目录直接打开草稿", notebookActive && ActiveNotebook.Name == "草稿");
            tabs.SelectedIndex = 0;
            SetNotebookFontSize(18);
            toastTimer.Stop(); Get<Border>("ToastBorder").Visibility = Visibility.Collapsed;
            window.UpdateLayout();
            assert("双目录卡及两个新增入口均可见", Get<Button>("NavAll").IsVisible && Get<Button>("AddGroupButton").IsVisible &&
                Get<Button>("NewNotebookButton").IsVisible && tabs.Items.Count == 5 && ActiveNotebook.Name == "默认");
            Screenshot(Path.Combine(output, "记事本.png"));
            var folderButton = Get<Button>("NavNotebook");
            assert("图标文字空白和箭头均命中同一个整行按钮", new[] { 12.0, 45.0, folderButton.ActualWidth - 38, folderButton.ActualWidth - 12 }
                .All(x => FindAncestor<Button>(folderButton.InputHitTest(new Point(x, folderButton.ActualHeight / 2)) as DependencyObject) == folderButton));
            folderButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("整行按钮打开文件夹菜单", notebookFeatureMenu.IsOpen && notebookFeatureMenu.PlacementTarget == folderButton && notebookFeatureMenu.Items.OfType<MenuItem>().Any(i => i.Header as string == "已归档"));
            var openedMenu = notebookFeatureMenu;
            folderButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("再次点击整行收起原菜单", !openedMenu.IsOpen && notebookFeatureMenu == openedMenu);
            Get<TextBox>("NotebookSearch").Text = "今天";
            folderButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("展开菜单保留当前记事本和搜索内容", notebookFeatureMenu.IsOpen && ActiveNotebook.Id == notes[0].Id && Get<TextBox>("NotebookSearch").Text == "今天");
            notebookFeatureMenu.IsOpen = false;
            Get<TextBox>("NotebookSearch").Clear();
            window.Width = 980; window.Height = 660; window.UpdateLayout();
            Screenshot(Path.Combine(output, "最小窗口.png"));
            groupNavigation.Single(button => (string)button.Tag == "Group:" + group.Id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("分组仍可直接切换", !notebookActive && selectedGroupId == group.Id && tabs.SelectedIndex == -1);
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout(); Screenshot(Path.Combine(output, "历史.png"));
            TestNotebookNameDialog(dialog =>
            {
                var summary = (TextBlock)dialog.FindName("SettingsRecordSummary");
                var toggle = (Button)dialog.FindName("SettingsRecordButton");
                assert("设置中显示条数和用量", summary.Text.Contains(entries.Count + " 条") && window.FindName("RecordButton") == null);
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                assert("设置中暂停记录", state.Paused && summary.Text.StartsWith("已暂停"));
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                assert("设置中恢复记录", !state.Paused && toggle.Content as string == "暂停记录");
                ScreenshotWindow(dialog, Path.Combine(output, "设置.png"));
            }, ShowSettings, "偏好设置");
            VerifyNotebookFolders(assert);
        }
    }
}
