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
        private async Task WaitForNotebookAutosave()
        {
            // Wait for completion rather than relying on the editor's debounce interval.
            for (int attempt = 0; attempt < 80 && (saveTimer.IsEnabled || !saveTail.IsCompleted); attempt++) await Task.Delay(50);
            await saveTail; await Task.Delay(50);
        }

        private MenuItem NotebookAction(string key)
        {
            return notebookMenu.Items.OfType<MenuItem>().Single(i => (string)i.Tag == key);
        }

        private async Task VerifyNotebook(string output, Action<string, bool> assert)
        {
            var originalNotebooks = state.Notebooks.Select(n => n.Clone()).ToArray(); string originalActive = state.ActiveNotebookId;
            var originals = entries.ToArray();
            var editor = Get<NotebookEditor>("NotebookEditor");
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(100); window.UpdateLayout();
            assert("记事本导航显示独立编辑区并隐藏历史详情", notebookActive && editor.IsVisible && editor.IsKeyboardFocused && !Get<Grid>("HistoryWorkspace").IsVisible && !Get<Border>("DetailWorkspace").IsVisible);
            editor.Text = "随手记\r\n\r\n整理本周的想法，保留每一个灵感。\r\n待办：整理项目资料\r\nhttps://example.com/notebook";
            string fullText = editor.Text;
            await WaitForNotebookAutosave();
            assert("多行内容自动落盘并显示真实保存状态", store.Load().NotebookText == fullText && Get<TextBlock>("NotebookSaveStatus").Text == "已自动保存");
            var tempPath = Path.Combine(Store.Root, "history.json.tmp");
            Directory.CreateDirectory(tempPath);
            editor.AppendText("\r\n保存失败时保留正文");
            await WaitForNotebookAutosave();
            assert("磁盘写入失败明确提示且保留编辑内容", LastSaveError != null && Get<TextBlock>("NotebookSaveStatus").Text.Contains("保存失败") && editor.Text.EndsWith("保存失败时保留正文", StringComparison.Ordinal) && store.Load().NotebookText == fullText);
            Directory.Delete(tempPath); saveTimer.Stop(); SaveNow(); await saveTail; await Task.Delay(50);
            assert("保存重试可恢复且保存的是最新正文", LastSaveError == null && store.Load().NotebookText == editor.Text && Get<TextBlock>("NotebookSaveStatus").Text == "已自动保存");
            editor.Text = fullText;
            foreach (var key in new[] { Key.Enter, Key.Delete, Key.Space })
            {
                var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                OnKey(editor, args);
                assert("记事本编辑不触发历史快捷键：" + key, !args.Handled && window.IsVisible && entries.Count == originals.Length);
            }
            int start = fullText.IndexOf("整理本周", StringComparison.Ordinal);
            string selected = "整理本周的想法，保留每一个灵感。";
            editor.Select(start, selected.Length); PrepareNotebookMenu();
            assert("选区菜单提供收藏分组及原生编辑操作", NotebookAction("Favorite").IsEnabled && NotebookAction("Groups").IsEnabled && notebookMenu.Items.OfType<MenuItem>().Count(i => i.Command != null) == 6);
            uint sequence = Native.GetClipboardSequenceNumber();
            NotebookAction("Favorite").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var favorite = entries.Single(e => e.Text == selected);
            assert("收藏仅保存所选原文且保留记事本和系统剪贴板", favorite.Favorite && editor.Text == fullText && state.NotebookText == fullText && Native.GetClipboardSequenceNumber() == sequence && notebookActive);
            favorite.Note = "保留原备注"; favorite.Pinned = true;
            editor.Select(start, selected.Length); PrepareNotebookMenu();
            NotebookAction("Favorite").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("重复收藏去重且保留已有备注和置顶", entries.Count == originals.Length + 1 && favorite.Favorite && favorite.Note == "保留原备注" && favorite.Pinned);
            var work = SaveGroup("记事本资料", null);
            editor.Select(start, selected.Length); PrepareNotebookMenu();
            NotebookAction("Groups").Items.OfType<MenuItem>().Single(i => (string)i.Tag == work.Id).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("选中文字添加到已有分组复用同一记录", favorite.GroupId == work.Id && favorite.Favorite && entries.Count == originals.Length + 1 && notebookActive);
            editor.Select(fullText.IndexOf("https://", StringComparison.Ordinal), "https://example.com/notebook".Length); PrepareNotebookMenu();
            NotebookAction("Groups").Items.OfType<MenuItem>().Single(i => (string)i.Tag == work.Id).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var link = entries.Single(e => e.Text == "https://example.com/notebook");
            assert("分组收录所选链接且不自动收藏", link.Kind == "Link" && link.GroupId == work.Id && !link.Favorite);
            editor.Select(0, 0); PrepareNotebookMenu();
            assert("无选区禁用收藏和分组", !NotebookAction("Favorite").IsEnabled && !NotebookAction("Groups").IsEnabled);
            editor.Select(fullText.IndexOf("\r\n\r\n", StringComparison.Ordinal), 4); PrepareNotebookMenu();
            assert("纯空白选区不新增记录", !NotebookAction("Favorite").IsEnabled && SaveNotebookSelection(" \r\n", true, null) == null);
            string todo = "待办：整理项目资料";
            editor.Select(fullText.IndexOf(todo, StringComparison.Ordinal), todo.Length); PrepareNotebookMenu();
            var create = NotebookAction("Groups").Items.OfType<MenuItem>().Single(i => (string)i.Tag == "CreateGroup");
            TestGroupDialog(dialog => ((Button)dialog.FindName("GroupCancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)),
                () => create.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
            assert("取消新建分组不创建历史记录", entries.All(e => e.Text != todo) && state.Groups.Count == 1 && notebookActive);
            editor.Select(fullText.IndexOf(todo, StringComparison.Ordinal), todo.Length); PrepareNotebookMenu();
            // Changing selection after opening must not change the text captured by the action.
            create = NotebookAction("Groups").Items.OfType<MenuItem>().Single(i => (string)i.Tag == "CreateGroup");
            editor.Select(0, 3);
            TestGroupDialog(dialog =>
            {
                ((TextBox)dialog.FindName("GroupNameEditor")).Text = "待办事项";
                ((Button)dialog.FindName("GroupSaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, () => create.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
            var todoGroup = state.Groups.Single(g => g.Name == "待办事项");
            assert("新建分组使用打开菜单时的选区且留在记事本", notebookActive && entries.Single(e => e.Text == todo).GroupId == todoGroup.Id && editor.Text == fullText);
            Get<Button>("NavFavorites").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("记事本收藏可在收藏页查看", list.Items.Contains(favorite) && Get<Grid>("HistoryWorkspace").IsVisible && !Get<Grid>("NotebookPanel").IsVisible);
            Navigate(groupNavigation.Single(b => (string)b.Tag == "Group:" + work.Id), new RoutedEventArgs());
            assert("记事本摘录可在分组页查看", list.Items.Contains(favorite) && list.Items.Contains(link) && list.Items.Count == 2);
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("切换导航保留记事本正文", editor.Text == fullText);
            saveTimer.Stop(); SaveNow(); await saveTail;
            var loaded = store.Load();
            assert("正文与摘录的收藏分组同时持久化", loaded.NotebookText == fullText && loaded.Entries.Single(e => e.Id == favorite.Id).Favorite && loaded.Entries.Single(e => e.Id == link.Id).GroupId == work.Id);
            LoadNotebooks(loaded.Notebooks, loaded.ActiveNotebookId);
            assert("重新加载恢复记事本全文且无旧撤销记录", editor.Text == fullText && !editor.CanUndo);
            editor.Select(start, selected.Length); PrepareNotebookMenu();
            toastTimer.Stop(); Get<Border>("ToastBorder").Visibility = Visibility.Collapsed;
            window.UpdateLayout(); Screenshot(Path.Combine(output, "记事本.png"));
            notebookMenu.PlacementTarget = editor; notebookMenu.Placement = PlacementMode.Bottom; notebookMenu.IsOpen = true;
            await Task.Delay(120); notebookMenu.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(notebookMenu.ActualWidth), (int)Math.Ceiling(notebookMenu.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bmp.Render(notebookMenu);
            using (var stream = File.Create(Path.Combine(output, "记事本右键菜单.png"))) { var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bmp)); encoder.Save(stream); }
            notebookMenu.IsOpen = false;
            window.Width = 980; window.Height = 660; window.UpdateLayout();
            var position = editor.TranslatePoint(new Point(), window);
            assert("最小窗口记事本列表和编辑区完整可用", editor.ActualWidth > 380 && editor.ActualHeight > 300 && Get<ListBox>("NotebookList").ActualWidth >= 140 && position.X + editor.ActualWidth < window.ActualWidth && position.Y + editor.ActualHeight < window.ActualHeight - 32);
            Screenshot(Path.Combine(output, "记事本最小窗口.png"));
            editor.Clear(); await WaitForNotebookAutosave();
            assert("清空正文可保存并显示占位提示", store.Load().NotebookText == "" && Get<TextBlock>("NotebookPlaceholder").Visibility == Visibility.Visible);
            foreach (var entry in entries.Where(e => !originals.Contains(e)).ToArray()) entries.Remove(entry);
            RemoveGroup(work); RemoveGroup(todoGroup);
            LoadNotebooks(originalNotebooks, originalActive); QueueSave(true);
            window.Width = 1120; window.Height = 760;
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            RefreshUi(); RefreshDetails();
        }
    }
}
