using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private static bool IsNotebookTimestamp(string text, out DateTime value)
        {
            return DateTime.TryParseExact(text, "'['yyyy-MM-dd HH:mm:ss']'", CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
        }

        private async Task VerifyNotebookTimestamp(string output, Action<string, bool> assert)
        {
            var originals = state.Notebooks.Select(n => n.Clone()).ToArray(); string originalId = state.ActiveNotebookId;
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var first = NotebookState.Create("开头🙂\r\n中间文字\r\n结尾"); first.Name = "时间记录"; first.UpdatedAt = DateTime.Now.AddDays(-1);
            var other = NotebookState.Create("另一篇的原文"); other.Name = "其他记事本";
            LoadNotebooks(new[] { first, other }, first.Id); first = ActiveNotebook;
            other = state.Notebooks.Single(n => n.Id == other.Id);
            var editor = Get<NotebookEditor>("NotebookEditor"); string body = editor.Text; DateTime originalTime = first.UpdatedAt;
            var entryIds = entries.Select(e => e.Id).ToArray(); uint clipboardSequence = Native.GetClipboardSequenceNumber();
            int caret = body.IndexOf("文字", StringComparison.Ordinal); editor.CaretIndex = caret; PrepareNotebookMenu();
            assert("无选区也可添加时间标签且保留原编辑菜单", NotebookAction("AddTimestamp").IsEnabled && !NotebookAction("Favorite").IsEnabled && notebookMenu.Items.OfType<MenuItem>().Count(i => i.Command != null) == 6);
            notebookMenu.PlacementTarget = editor; notebookMenu.Placement = PlacementMode.Bottom; notebookMenu.IsOpen = true;
            await Task.Delay(80); ScreenshotElement(notebookMenu, Path.Combine(output, "时间标签右键菜单.png"));
            DateTime clickTime = DateTime.Now;
            NotebookAction("AddTimestamp").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            string tag = editor.Text.Substring(caret, 21); DateTime parsed;
            assert("光标中间插入当前日期时间且保留换行和emoji", IsNotebookTimestamp(tag, out parsed) && parsed >= new DateTime(clickTime.Ticks - clickTime.Ticks % TimeSpan.TicksPerSecond) && parsed <= DateTime.Now && editor.Text == body.Insert(caret, tag));
            string inserted = editor.Text;
            assert("插入后光标位于标签后方并返回编辑区", editor.CaretIndex == caret + tag.Length && editor.SelectionLength == 0 && editor.IsKeyboardFocused && !notebookMenu.IsOpen);
            assert("时间标签作为正文修改同步当前篇及编辑时间", first.Text == inserted && state.NotebookText == inserted && first.UpdatedAt > originalTime && first.Name == "时间记录" && other.Text == "另一篇的原文");
            assert("插入时间不新增历史收藏或改写系统剪贴板", entryIds.SequenceEqual(entries.Select(e => e.Id)) && Native.GetClipboardSequenceNumber() == clipboardSequence);
            ApplicationCommands.Undo.Execute(null, editor);
            assert("一次撤销完整移除时间标签并保留原文", editor.Text == body && first.Text == body && editor.CanRedo);
            ApplicationCommands.Redo.Execute(null, editor);
            assert("一次重做恢复原时间标签", editor.Text == inserted && first.Text == inserted);

            editor.Text = "保留选中的原文"; body = editor.Text; editor.Select(2, 4); caret = editor.CaretIndex;
            PrepareNotebookMenu(); NotebookAction("AddTimestamp").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); tag = editor.Text.Substring(caret, 21);
            assert("选中文字时在输入光标插入且不覆盖选区原文", IsNotebookTimestamp(tag, out parsed) && editor.Text == body.Insert(caret, tag));
            ApplicationCommands.Undo.Execute(null, editor); assert("选区插入后撤销仍保留全部原文", editor.Text == body);
            foreach (bool atEnd in new[] { false, true })
            {
                editor.Text = "首尾内容"; body = editor.Text; caret = atEnd ? body.Length : 0; editor.CaretIndex = caret;
                PrepareNotebookMenu(); NotebookAction("AddTimestamp").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); tag = editor.Text.Substring(caret, 21);
                assert(atEnd ? "正文末尾可以插入时间标签" : "正文开头可以插入时间标签", IsNotebookTimestamp(tag, out parsed) && editor.Text == body.Insert(caret, tag));
            }
            editor.Clear(); PrepareNotebookMenu(); NotebookAction("AddTimestamp").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("空白记事本也可添加完整时间标签", editor.Text.Length == 21 && IsNotebookTimestamp(editor.Text, out parsed) && Get<TextBlock>("NotebookPlaceholder").Visibility == Visibility.Collapsed);
            editor.Text = "点击时刻"; editor.CaretIndex = 2; PrepareNotebookMenu();
            await Task.Delay(1100); clickTime = DateTime.Now;
            NotebookAction("AddTimestamp").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); tag = editor.Text.Substring(2, 21);
            assert("时间取点击时刻而非菜单打开时刻", IsNotebookTimestamp(tag, out parsed) && parsed >= new DateTime(clickTime.Ticks - clickTime.Ticks % TimeSpan.TicksPerSecond) && parsed <= DateTime.Now);
            int originalLimit = editor.MaxLength;
            try
            {
                editor.MaxLength = 21; editor.Text = "限"; PrepareNotebookMenu(); var limited = NotebookAction("AddTimestamp"); limited.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                assert("剩余容量不足时禁用插入并保留原文", !limited.IsEnabled && editor.Text == "限");
                editor.Clear(); PrepareNotebookMenu(); NotebookAction("AddTimestamp").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                assert("容量恰好足够时插入完整标签", editor.Text.Length == 21 && IsNotebookTimestamp(editor.Text, out parsed));
            }
            finally { editor.MaxLength = originalLimit; }
            editor.IsReadOnly = true; body = editor.Text; PrepareNotebookMenu(); var blocked = NotebookAction("AddTimestamp"); blocked.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("只读编辑区禁用时间标签", !blocked.IsEnabled && editor.Text == body); editor.IsReadOnly = false;
            loadingHistory = true; PrepareNotebookMenu(); blocked = NotebookAction("AddTimestamp"); blocked.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); loadingHistory = false;
            assert("历史加载期间禁止插入时间标签", !blocked.IsEnabled && editor.Text == body);
            historyLoadFailed = true; PrepareNotebookMenu(); blocked = NotebookAction("AddTimestamp"); blocked.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); historyLoadFailed = false;
            assert("历史读取失败时禁止插入时间标签", !blocked.IsEnabled && editor.Text == body);

            editor.Text = "原文"; editor.CaretIndex = 1; PrepareNotebookMenu(); var stale = NotebookAction("AddTimestamp");
            SelectNotebook(other); stale.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("切换记事本后旧菜单不修改任一篇", first.Text == "原文" && editor.Text == "另一篇的原文" && other.Text == "另一篇的原文");
            SelectNotebook(first); editor.CaretIndex = 1; PrepareNotebookMenu(); stale = NotebookAction("AddTimestamp"); editor.AppendText("继续编辑"); body = editor.Text;
            stale.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("正文已变化时旧菜单不会在过期位置插入", editor.Text == body);
            PrepareNotebookMenu(); stale = NotebookAction("AddTimestamp"); LoadNotebooks(state.Notebooks, state.ActiveNotebookId); stale.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("重新加载后旧菜单不能修改同标识的记事本", editor.Text == body);
            PrepareNotebookMenu(); stale = NotebookAction("AddTimestamp"); Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); stale.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("非记事本界面不提供或执行时间标签操作", !notebookMenu.IsOpen && editor.Text == body && Get<TextBox>("DetailText").ContextMenu == null && search.ContextMenu == null);

            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); editor.Text = "已完成记录\r\n"; editor.CaretIndex = editor.Text.Length;
            PrepareNotebookMenu(); NotebookAction("AddTimestamp").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); inserted = editor.Text;
            await WaitForNotebookAutosave(); var saved = store.Load();
            assert("时间标签自动保存且其他记事本内容保留", saved.ActiveNotebookId == first.Id && saved.Notebooks.Single(n => n.Id == first.Id).Text == inserted && saved.Notebooks.Single(n => n.Id == other.Id).Text == "另一篇的原文");
            LoadNotebooks(saved.Notebooks, saved.ActiveNotebookId);
            assert("重载后时间标签作为正文完整恢复", editor.Text == inserted && ActiveNotebook.Name == "时间记录");
            Screenshot(Path.Combine(output, "添加时间标签.png"));
            LoadNotebooks(originals, originalId); QueueSave(true); Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }
}
