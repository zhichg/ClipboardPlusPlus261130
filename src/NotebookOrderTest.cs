using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private MenuItem NotebookTabAction(string tag) { return notebookTabMenu.Items.OfType<MenuItem>().Single(i => (string)i.Tag == tag); }
        private DataObject NotebookDragData(NotebookEntry note)
        {
            var data = new DataObject(); data.SetData(notebookDragFormat, note.Id); return data;
        }

        private async Task VerifyNotebookOrder(string output, Action<string, bool> assert)
        {
            var originals = state.Notebooks.Select(n => n.Clone()).ToArray(); string originalId = state.ActiveNotebookId;
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var tabs = Get<ListBox>("NotebookList"); var editor = Get<NotebookEditor>("NotebookEditor"); var searchBox = Get<TextBox>("NotebookSearch");
            int count = state.Notebooks.Count; long revision = notebookRevision; string originalBody = editor.Text;
            searchBox.Text = "没有匹配的命名测试";
            TestNotebookNameDialog(dialog =>
            {
                var name = (TextBox)dialog.FindName("NotebookNameEditor"); var save = (Button)dialog.FindName("NotebookNameSaveButton");
                assert("先显示命名框，确认前不创建记录或切换正文", dialog.IsVisible && name.Text == "" && state.Notebooks.Count == count && state.ActiveNotebookId == originalId && editor.Text == originalBody);
                name.Text = "   "; save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                assert("新建拒绝空白名称且不创建记录", dialog.IsVisible && state.Notebooks.Count == count && ((TextBlock)dialog.FindName("NotebookNameError")).Text.Contains("请输入"));
                name.Text = new string('长', 81); save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                assert("新建拒绝超过80字的名称", dialog.IsVisible && state.Notebooks.Count == count && ((TextBlock)dialog.FindName("NotebookNameError")).Text.Contains("80"));
                name.Text = "取消创建"; ((Button)dialog.FindName("NotebookNameCancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, NewNotebook, "新建记事本");
            assert("取消新建保留筛选、正文、选中项和保存版本", state.Notebooks.Count == count && state.ActiveNotebookId == originalId && searchBox.Text == "没有匹配的命名测试" && editor.Text == originalBody && notebookRevision == revision);
            TestNotebookNameDialog(dialog => { ((TextBox)dialog.FindName("NotebookNameEditor")).Text = "关闭创建"; dialog.Close(); }, NewNotebook, "新建记事本");
            assert("关闭命名框不会留下空白标签", state.Notebooks.Count == count && notebookRevision == revision);
            TestNotebookNameDialog(dialog =>
            {
                ((TextBox)dialog.FindName("NotebookNameEditor")).Text = "  工作资料  "; ScreenshotWindow(dialog, Path.Combine(output, "新建记事本.png"));
                ((Button)dialog.FindName("NotebookNameSaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, () => Get<Button>("NewNotebookButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), "新建记事本");
            var first = ActiveNotebook;
            assert("确认后创建已命名标签并聚焦正文，清除搜索", state.Notebooks.Count == count + 1 && first.Name == "工作资料" && first.Text == "" && first.Order == count && searchBox.Text == "" && editor.IsKeyboardFocused);
            editor.Text = "顺序测试\r\n工作资料正文";
            CreateTestNotebook("学习记录"); var second = ActiveNotebook; editor.Text = "顺序测试\r\n学习记录正文";
            CreateTestNotebook("随手想法"); var third = ActiveNotebook; editor.Text = "顺序测试\r\n随手想法正文";
            editor.CaretIndex = editor.Text.Length; System.Windows.Documents.EditingCommands.Backspace.Execute(null, editor);
            assert("排序前准备真实可撤销的正文编辑", editor.CanUndo);
            var content = state.Notebooks.ToDictionary(n => n.Id, n => n.Clone());
            var initial = state.Notebooks.Select(n => n.Id).ToArray(); editor.Select(1, 2);
            PrepareNotebookTabMenu(third); NotebookTabAction("MoveUp").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("右键向上移动且保留当前正文、选区和撤销记录", state.Notebooks.IndexOf(third) == count + 1 && state.Notebooks.Last() == second && ActiveNotebook == third && editor.Text == third.Text && editor.SelectionStart == 1 && editor.SelectionLength == 2 && editor.CanUndo);
            PrepareNotebookTabMenu(third); NotebookTabAction("MoveDown").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("右键向下移动恢复顺序", initial.SequenceEqual(state.Notebooks.Select(n => n.Id)));
            PrepareNotebookTabMenu(third); NotebookTabAction("MoveFirst").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            PrepareNotebookTabMenu(third); var stale = NotebookTabAction("MoveLast");
            assert("移到最前并禁用越界移动", state.Notebooks[0] == third && !NotebookTabAction("MoveUp").IsEnabled && !NotebookTabAction("MoveFirst").IsEnabled);
            MoveNotebook(third, 2); var beforeStale = state.Notebooks.Select(n => n.Id).ToArray(); stale.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("过期菜单不会按旧位置移动标签", beforeStale.SequenceEqual(state.Notebooks.Select(n => n.Id)));
            PrepareNotebookTabMenu(third); NotebookTabAction("MoveLast").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            PrepareNotebookTabMenu(third);
            assert("移到最后并禁用越界移动", state.Notebooks.Last() == third && !NotebookTabAction("MoveDown").IsEnabled && !NotebookTabAction("MoveLast").IsEnabled);
            revision = notebookRevision;
            assert("重复放在原位置不产生额外保存", !MoveNotebook(third, state.Notebooks.Count) && notebookRevision == revision);
            assert("调整顺序不更改名称、正文或编辑时间", state.Notebooks.All(n => n.Name == content[n.Id].Name && n.Text == content[n.Id].Text && n.UpdatedAt == content[n.Id].UpdatedAt && n.CreatedAt == content[n.Id].CreatedAt));
            notebookTabMenu.IsOpen = false; tabs.ScrollIntoView(first); window.UpdateLayout();
            var target = (ListBoxItem)tabs.ItemContainerGenerator.ContainerFromItem(first); var data = NotebookDragData(third);
            notebookDragSource = third; notebookDragActive = true;
            try
            {
                var beforeDrag = state.Notebooks.Select(n => n.Id).ToArray();
                var over = RaiseGroupDrag(target, DragDrop.PreviewDragOverEvent, data, DragDropEffects.Move, new Point(20, 4));
                var marker = (Border)target.Template.FindName("NotebookDropMarker", target);
                assert("拖到记事本项上半部显示插入线且不提前保存顺序", over.Effects == DragDropEffects.Move && notebookDropMarker == target && marker.Visibility == Visibility.Visible && marker.VerticalAlignment == VerticalAlignment.Top && beforeDrag.SequenceEqual(state.Notebooks.Select(n => n.Id)));
                window.UpdateLayout(); Screenshot(Path.Combine(output, "拖动调整顺序.png")); ResetNotebookDragFeedback();
                assert("取消拖动清除插入线并保持顺序", notebookDropMarker == null && !notebookDragScrollTimer.IsEnabled && beforeDrag.SequenceEqual(state.Notebooks.Select(n => n.Id)));
                var external = new DataObject(); external.SetText("外部文本");
                assert("标签拒绝外部文本拖放", RaiseGroupDrag(target, DragDrop.PreviewDropEvent, external).Effects == DragDropEffects.None);
                assert("标签拒绝只有复制权限的拖放", RaiseGroupDrag(target, DragDrop.PreviewDropEvent, data, DragDropEffects.Copy).Effects == DragDropEffects.None);
                var foreign = NotebookDragData(first);
                assert("标签拒绝来源不匹配的拖放", RaiseGroupDrag(target, DragDrop.PreviewDropEvent, foreign).Effects == DragDropEffects.None);
                assert("标签拒绝越过标签栏边界的拖放", RaiseGroupDrag(target, DragDrop.PreviewDropEvent, data, DragDropEffects.Move, new Point(-1000, 20)).Effects == DragDropEffects.None);
                over = RaiseGroupDrag(target, DragDrop.PreviewDragOverEvent, data, DragDropEffects.Move, new Point(20, target.ActualHeight - 4));
                assert("拖到下半部显示底部插入线", over.Effects == DragDropEffects.Move && marker.VerticalAlignment == VerticalAlignment.Bottom);
                var drop = RaiseGroupDrag(target, DragDrop.PreviewDropEvent, data, DragDropEffects.Move, new Point(20, target.ActualHeight - 4));
                assert("松开后插入目标后方且不切换当前正文", drop.Effects == DragDropEffects.Move && state.Notebooks.IndexOf(third) == state.Notebooks.IndexOf(first) + 1 && ActiveNotebook == third && editor.Text == third.Text && notebookDropMarker == null);
                searchBox.Text = "顺序测试"; window.UpdateLayout(); target = (ListBoxItem)tabs.ItemContainerGenerator.ContainerFromItem(first);
                drop = RaiseGroupDrag(target, DragDrop.PreviewDropEvent, data, DragDropEffects.Move, new Point(20, 4));
                assert("筛选时拖动保留隐藏标签及全局顺序", drop.Effects == DragDropEffects.Move && tabs.Items.Count == 3 && tabs.Items[0] == third && state.Notebooks.IndexOf(third) + 1 == state.Notebooks.IndexOf(first) && originals.All(n => state.Notebooks.Any(item => item.Id == n.Id)) && state.Notebooks.Count == count + 3);
                Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); var stopped = state.Notebooks.Select(n => n.Id).ToArray();
                assert("非记事本界面拒绝残留拖放", RaiseGroupDrag(tabs, DragDrop.PreviewDropEvent, data).Effects == DragDropEffects.None && stopped.SequenceEqual(state.Notebooks.Select(n => n.Id)));
            }
            finally { notebookDragActive = false; notebookDragSource = null; ResetNotebookDragFeedback(); }
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var expected = state.Notebooks.Select(n => n.Id).ToArray();
            await WaitForNotebookAutosave(); var saved = store.Load();
            // DataContract JSON stores DateTime with millisecond precision.
            assert("自定义顺序、名称正文和上次打开项自动保存", expected.SequenceEqual(saved.Notebooks.Select(n => n.Id)) && saved.ActiveNotebookId == third.Id && saved.Notebooks.All(n => n.Name == content[n.Id].Name && n.Text == content[n.Id].Text && (n.UpdatedAt.ToUniversalTime() - content[n.Id].UpdatedAt.ToUniversalTime()).Duration() < TimeSpan.FromMilliseconds(1)));
            string thirdId = third.Id, firstId = first.Id; LoadNotebooks(saved.Notebooks, saved.ActiveNotebookId);
            assert("重载后显示自定义顺序及上次正文", expected.SequenceEqual(tabs.Items.Cast<NotebookEntry>().Select(n => n.Id)) && state.ActiveNotebookId == thirdId && editor.Text == content[thirdId].Text && state.Notebooks.Select(n => n.Order.Value).SequenceEqual(Enumerable.Range(0, count + 3)));
            editor.AppendText("\r\n继续记录");
            assert("排序后编辑正文不重排标签", expected.SequenceEqual(tabs.Items.Cast<NotebookEntry>().Select(n => n.Id)));
            CycleNotebook(1); assert("切换标签遵循自定义顺序", state.ActiveNotebookId == firstId); CycleNotebook(-1);
            Screenshot(Path.Combine(output, "调整顺序后.png"));
            for (int i = 0; i < 24; i++) { var extra = NotebookState.Create(); extra.Name = "滚动标签 " + i; extra.Order = state.Notebooks.Count; state.Notebooks.Add(extra); }
            RefreshNotebookList(); await Task.Delay(80); window.UpdateLayout();
            var scroll = Get<ScrollViewer>("NavigationScroll"); scroll.ScrollToTop(); window.UpdateLayout();
            notebookDragSource = ActiveNotebook; notebookDragActive = true; data = NotebookDragData(ActiveNotebook);
            try
            {
                RaiseGroupDrag(tabs, DragDrop.PreviewDragOverEvent, data, DragDropEffects.Move, scroll.TranslatePoint(new Point(44, scroll.ViewportHeight - 4), tabs));
                await Task.Delay(180); window.UpdateLayout();
                assert("拖到侧栏底部向下滚动", scroll.VerticalOffset > 0 && notebookDragScrollTimer.IsEnabled);
                ResetNotebookDragFeedback(); scroll.ScrollToBottom(); window.UpdateLayout(); double bottom = scroll.VerticalOffset;
                RaiseGroupDrag(tabs, DragDrop.PreviewDragOverEvent, data, DragDropEffects.Move, scroll.TranslatePoint(new Point(44, 4), tabs));
                await Task.Delay(180); window.UpdateLayout();
                assert("拖到侧栏顶部向上滚动", scroll.VerticalOffset < bottom && notebookDragScrollTimer.IsEnabled);
            }
            finally { notebookDragActive = false; notebookDragSource = null; ResetNotebookDragFeedback(); }
            assert("拖放结束停止自动滚动", !notebookDragScrollTimer.IsEnabled && notebookDropMarker == null);
            LoadNotebooks(originals, originalId); QueueSave(true); Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }
}
