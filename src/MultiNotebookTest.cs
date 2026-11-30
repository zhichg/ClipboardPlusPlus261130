using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private async Task VerifyMultipleNotebooks(string output, Action<string, bool> assert)
        {
            var originals = state.Notebooks.Select(n => n.Clone()).ToArray(); string originalActive = state.ActiveNotebookId;
            var editor = Get<NotebookEditor>("NotebookEditor"); var noteList = Get<ListBox>("NotebookList"); var noteSearch = Get<TextBox>("NotebookSearch");
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            CreateTestNotebook("项目计划");
            var first = ActiveNotebook; editor.Text = "项目计划\r\n\r\n整理本周资料\r\n把零散的想法变成清晰的计划。";
            string firstText = editor.Text;
            assert("新建已命名记事本并从正文生成摘要", state.Notebooks.Count == originals.Length + 1 && first.Title == "项目计划" && first.Preview == "整理本周资料" && editor.IsKeyboardFocused);
            CreateTestNotebook("随手灵感");
            var second = ActiveNotebook; editor.Text = "随手灵感\r\n一个值得留下的新想法。"; string secondText = editor.Text;
            assert("多篇记事本正文相互独立", first.Id != second.Id && first.Text == firstText && second.Text == secondText && originals.All(n => state.Notebooks.Single(s => s.Id == n.Id).Text == n.Text));
            noteList.SelectedItem = first;
            assert("点击列表切换到对应记事本", ActiveNotebook == first && editor.Text == firstText && state.NotebookText == firstText);
            var tabOrder = noteList.Items.Cast<NotebookEntry>().Select(n => n.Id).ToArray();
            editor.AppendText("\r\n补充：周五前完成。"); firstText = editor.Text;
            // Make the fixture's edit order explicit even when both edits serialize to the same millisecond.
            first.UpdatedAt = second.UpdatedAt.AddSeconds(1);
            assert("编辑后标签顺序稳定且不改动其他篇", tabOrder.SequenceEqual(noteList.Items.Cast<NotebookEntry>().Select(n => n.Id)) && second.Text == secondText);
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("再次点击记事本默认恢复上次打开项", ActiveNotebook == first && noteList.SelectedItem == first && editor.Text == firstText);
            noteList.SelectedItem = second;
            await WaitForNotebookAutosave();
            var saved = store.Load();
            assert("只切换不编辑也保存上次打开项", saved.ActiveNotebookId == second.Id && saved.Notebooks.Single(n => n.Id == first.Id).Text == firstText && saved.Notebooks.Single(n => n.Id == second.Id).Text == secondText);
            LoadNotebooks(saved.Notebooks, saved.ActiveNotebookId);
            first = state.Notebooks.Single(n => n.Id == first.Id); second = state.Notebooks.Single(n => n.Id == second.Id);
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("重新读取后仍打开上次那篇而非最新编辑篇", ActiveNotebook == second && editor.Text == secondText && first.UpdatedAt > second.UpdatedAt);
            editor.AppendText("\r\n留到明天继续。"); secondText = editor.Text;
            noteList.SelectedItem = first;
            assert("切换后撤销历史不串到另一篇", !editor.CanUndo && editor.Text == firstText && second.Text == secondText);
            noteSearch.Text = "项目";
            assert("记事本列表支持全文搜索", noteList.Items.Count == 1 && noteList.Items[0] == first);
            noteSearch.Text = "找不到的记事本";
            assert("搜索无结果保留当前正文并显示空态", noteList.Items.Count == 0 && Get<TextBlock>("NotebookListEmpty").IsVisible && editor.Text == firstText);
            CreateTestNotebook("临时草稿");
            var draft = ActiveNotebook; editor.Text = "临时草稿\r\n仅用于验证切换与删除。";
            assert("搜索时新建会清除筛选并选中新篇", noteSearch.Text == "" && noteList.SelectedItem == draft && noteList.Items.Count == originals.Length + 3);
            editor.SelectAll(); PrepareNotebookMenu(); var staleFavorite = NotebookAction("Favorite"); int entriesBefore = entries.Count;
            noteList.SelectedItem = first; staleFavorite.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("切换记事本后过期选区菜单不收录旧正文", entries.Count == entriesBefore && !notebookMenu.IsOpen);
            noteList.SelectedItem = draft;
            TestNoticeDialog("删除记事本", dialog => ((Button)dialog.FindName("NoticeCancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), DeleteNotebook);
            assert("取消删除保留正文与当前选中项", state.Notebooks.Contains(draft) && ActiveNotebook == draft);
            TestNoticeDialog("删除记事本", dialog => SystemCommands.CloseWindowCommand.Execute(null, dialog), DeleteNotebook);
            assert("关闭删除确认也保留记事本", state.Notebooks.Contains(draft));
            TestNoticeDialog("删除记事本", dialog => ((Button)dialog.FindName("NoticeAcceptButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), DeleteNotebook);
            assert("确认删除仅移除目标并打开保留项", !state.Notebooks.Contains(draft) && ActiveNotebook != null && first.Text == firstText && second.Text == secondText && state.Notebooks.Count == originals.Length + 2);
            saveTimer.Stop(); SaveNow(); await saveTail;
            assert("删除从正常列表移除并持久化到最近删除", store.Load().Notebooks.All(n => n.Id != draft.Id) && store.Load().DeletedNotebooks.Any(n => n.Id == draft.Id && n.DeletedAt.HasValue));
            noteList.SelectedItem = first; noteList.ScrollIntoView(first); toastTimer.Stop(); Get<Border>("ToastBorder").Visibility = Visibility.Collapsed;
            await Task.Delay(100); window.UpdateLayout(); Screenshot(Path.Combine(output, "多篇记事本.png"));
            window.Width = 980; window.Height = 660; window.UpdateLayout();
            assert("最小窗口列表编辑区与操作按钮完整", editor.ActualWidth > 380 && editor.ActualHeight > 300 && new FrameworkElement[] { noteList, Get<Button>("NewNotebookButton"), notebookButtons["More"] }.All(control =>
            {
                var point = control.TranslatePoint(new Point(), window); return point.X >= 0 && point.Y >= 0 && point.X + control.ActualWidth <= window.ActualWidth && point.Y + control.ActualHeight <= window.ActualHeight - 32;
            }));
            Screenshot(Path.Combine(output, "多篇记事本最小窗口.png")); window.Width = 1120; window.Height = 760;
            var last = NotebookState.Create("最后一篇\r\n删除后自动准备空白记事本。"); LoadNotebooks(new[] { last }, last.Id);
            TestNoticeDialog("删除记事本", dialog => ((Button)dialog.FindName("NoticeAcceptButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), DeleteNotebook);
            assert("删除最后一篇后保留可编辑的空白记事本", state.Notebooks.Count == 1 && ActiveNotebook.Id != last.Id && editor.Text == "" && !editor.IsReadOnly);
            LoadNotebooks(originals, originalActive); QueueSave(true);
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }
}
