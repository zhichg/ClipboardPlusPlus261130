using System;
using System.Linq;
using System.IO;
using System.Windows.Controls;
using System.Windows;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private void VerifyNotebookFolders(Action<string, bool> assert)
        {
            var originals = state.Notebooks.Select(n => n.Clone()).ToList();
            string originalId = state.ActiveNotebookId, originalScope = state.NotebookScope;
            var originalFolders = state.NotebookFolders.Select(f => f.Clone()).ToList();
            EnterNotebookWorkspace();
            var menuFolder = new Func<string, MenuItem>(name =>
            {
                Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return notebookFeatureMenu.Items.OfType<MenuItem>().Single(i => i.Header as string == name);
            });
            Action<string, string> nameDialog = (title, value) =>
            {
                TestNotebookNameDialog(dialog =>
                {
                    VisualDescendants<TextBox>(dialog).Single().Text = value;
                    VisualDescendants<Button>(dialog).First(b => b.Content as string == "确定").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }, () => menuFolder(title + "…").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)), title);
            };

            try
            {
                nameDialog("新建文件夹", "归档验证");
                var folder = state.NotebookFolders.Single(f => f.Name == "归档验证");
                nameDialog("重命名文件夹", "分类文件夹");
                assert("空文件夹的侧栏和编辑器没有选中笔记", Get<TextBlock>("NotebookListEmpty").Visibility == Visibility.Visible && state.NotebookScope == folder.Id && ActiveNotebook == null && RichEditor.IsReadOnly);
                CreateTestNotebook("文件夹内的笔记");

                var note = ActiveNotebook;
                RichEditor.Text = "正文应保留\r\n清单未改变";
                assert("新篇使用当前文件夹", note.FolderId == folder.Id && Get<TextBlock>("NotebookFolderLabel").Text == "分类文件夹" && notebookView.Contains(note));
                PrepareNotebookTabMenu(note);
                var archive = NotebookTabAction("Archive");
                archive.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                assert("文件夹中移除已归档笔记并正常结束文件夹中的最后一篇", note.Archived && !notebookView.Contains(note) && note.FolderId == folder.Id && NotebookState.InScope(note, NotebookState.Archive));

                menuFolder("已归档").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var archived = RichEditor.Text;
                assert("归档列表中可查看原笔记并保留其保存格式", state.NotebookScope == NotebookState.Archive && ActiveNotebook == note && archived == note.Text &&
                    File.Exists(Store.Resolve(note.RichFile)));

                var snapshot = Snapshot(); var copy = snapshot.Notebooks.FirstOrDefault(n => n.Id == note.Id);
                assert("文件夹及归档标记随记事本快照保存", copy != null && copy.FolderId == folder.Id && copy.Archived && snapshot.NotebookFolders.Any(f => f.Id == folder.Id) && snapshot.NotebookScope == NotebookState.Archive);
                PrepareNotebookTabMenu(note); NotebookTabAction("Archive").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                assert("取消归档后笔记保留文件夹且可以再次打开", !note.Archived && note.FolderId == folder.Id && !notebookView.Contains(note));
                menuFolder(folder.Name).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                assert("取消归档后原文件夹仍保留工作区中的原始正文", ActiveNotebook == note && RichEditor.Text == note.Text && note.FolderId == folder.Id);
                PrepareNotebookTabMenu(note);
                var move = notebookTabMenu.Items.OfType<MenuItem>().First(i => i.Header as string == "移至文件夹");
                var moveUnfiled = move.Items.OfType<MenuItem>().First(i => (string)i.Header == "未分类");
                moveUnfiled.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                assert("从文件夹移出时未分类结果可见", !note.Archived && note.FolderId == null && NotebookState.InScope(note, null) && !notebookView.Contains(note));
            }
            finally
            {
                state.NotebookFolders = originalFolders; state.NotebookScope = originalScope;

                LoadNotebooks(originals, originalId);
                Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
        }
    }
}
