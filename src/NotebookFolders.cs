using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private int? notebookFolderDismissTimestamp;

        private void InitializeNotebookFolderButton()
        {
            var button = Get<Button>("NavNotebook");
            button.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                // WPF dismisses the captured menu before delivering this same mouse-down to its button.
                // Consume only that input, otherwise the ensuing Click immediately reopens the menu.
                if (notebookFolderDismissTimestamp == e.Timestamp) e.Handled = true;
                notebookFolderDismissTimestamp = null;
            };
            button.Click += delegate { EnterNotebookWorkspace(); ShowNotebookFolders(); };
        }

        private string NotebookScopeName(string scope)
        {
            if (scope == NotebookState.Archive) return "已归档";
            if (scope == NotebookState.Unfiled) return "未分类";
            var folder = state.NotebookFolders.FirstOrDefault(f => f.Id == scope);
            return folder == null ? "默认文件夹" : folder.Name;
        }

        private void ResetNotebookFilters()
        {
            notebookFilter = "全部";
            notebookTagFilter = "";
            SetNotebookOrganizeLabel("整理");
            Get<TextBox>("NotebookSearch").Clear();
        }

        private void SelectVisibleNotebook()
        {
            RefreshNotebookList();
            if (ActiveNotebook == null || !notebookView.Contains(ActiveNotebook))
                SelectNotebook(notebookView.Cast<NotebookEntry>().FirstOrDefault());
        }

        private void SetNotebookScope(string scope)
        {
            FlushNotebook();
            state.NotebookScope = scope;
            ResetNotebookFilters();
            SelectVisibleNotebook();
            NotebookMetadataChanged();
        }

        private void ShowNotebookFolders()
        {
            var button = Get<Button>("NavNotebook");
            if (button.ContextMenu != null && button.ContextMenu.IsOpen)
            {
                button.ContextMenu.IsOpen = false;
                return;
            }
            if (notebookFeatureMenu != null) notebookFeatureMenu.IsOpen = false;
            var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
            menu.AddHandler(Mouse.PreviewMouseDownOutsideCapturedElementEvent, new MouseButtonEventHandler(delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.ChangedButton == MouseButton.Left && new Rect(button.RenderSize).Contains(e.GetPosition(button)))
                    notebookFolderDismissTimestamp = e.Timestamp;
            }), true);
            button.ContextMenu = menu;
            notebookFeatureMenu = menu;
            AddNotebookScopeItem(menu, null);
            AddNotebookScopeItem(menu, NotebookState.Unfiled);
            foreach (var folder in state.NotebookFolders) AddNotebookScopeItem(menu, folder.Id);
            menu.Items.Add(new Separator());
            AddNotebookScopeItem(menu, NotebookState.Archive);
            menu.Items.Add(new Separator());
            FeatureAction(menu, "新建文件夹…", () => EditNotebookFolder(null));
            var selected = state.NotebookFolders.FirstOrDefault(f => f.Id == state.NotebookScope);
            if (selected != null)
            {
                FeatureAction(menu, "重命名文件夹…", () => EditNotebookFolder(selected));
                FeatureAction(menu, "删除文件夹…", () =>
                {
                    if (ShowNotice(window, "删除“" + selected.Name + "”？其中的记事本将回到未分类，已归档的仍保留在归档中。", "删除文件夹", true, "删除文件夹"))
                        RemoveNotebookFolder(selected);
                });
            }
            menu.IsOpen = true;
        }

        private void AddNotebookScopeItem(ContextMenu menu, string scope)
        {
            var item = FeatureItem(menu, NotebookScopeName(scope), () => SetNotebookScope(scope));
            item.IsChecked = state.NotebookScope == scope;
            menu.Items.Add(item);
        }

        private void EditNotebookFolder(NotebookFolder folder, NotebookEntry moveNote = null)
        {
            PromptNotebookValue(folder == null ? "新建文件夹" : "重命名文件夹", "文件夹名称（最多 80 字）", folder == null ? "" : folder.Name, name =>
            {
                if (name.Length == 0 || name.Length > 80) return "请输入 1 至 80 字的文件夹名称";
                if (new[] { "默认文件夹", "未分类", "已归档" }.Contains(name) ||
                    state.NotebookFolders.Any(f => f != folder && string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))) return "该名称已被使用";
                FlushNotebook();
                if (folder == null)
                {
                    var added = new NotebookFolder { Id = Guid.NewGuid().ToString("N"), Name = name };
                    state.NotebookFolders.Add(added);
                    if (moveNote != null) moveNote.FolderId = added.Id;
                    SetNotebookScope(moveNote != null && moveNote.Archived ? NotebookState.Archive : added.Id);
                }
                else { folder.Name = name; NotebookMetadataChanged(); }
                return null;
            });
        }

        private void RemoveNotebookFolder(NotebookFolder folder)
        {
            FlushNotebook();
            foreach (var note in state.Notebooks.Concat(state.DeletedNotebooks).Where(n => n.FolderId == folder.Id))
                note.FolderId = null;
            state.NotebookFolders.Remove(folder);
            SetNotebookScope(NotebookState.Unfiled);
        }

        private void AddNotebookFilingActions(ContextMenu menu, NotebookEntry note)
        {
            var move = new MenuItem { Header = "移至文件夹", Icon = SidebarMenuIcon("\uE8B7") };
            AddNotebookDestination(menu, move, note, null, "未分类");
            foreach (var folder in state.NotebookFolders) AddNotebookDestination(menu, move, note, folder.Id, folder.Name);
            move.Items.Add(new Separator());
            move.Items.Add(FeatureItem(menu, "新建文件夹…", () => { if (ActiveNotebook == note) EditNotebookFolder(null, note); }));
            menu.Items.Add(move);
            var archive = FeatureItem(menu, note.Archived ? "取消归档" : "归档", () =>
            {
                if (ActiveNotebook != note) return;
                FlushNotebook();
                note.Archived = !note.Archived;
                SelectVisibleNotebook();
                NotebookMetadataChanged();
                Toast(note.Archived ? "已归档" : "已还原到“" + NotebookScopeName(note.FolderId ?? NotebookState.Unfiled) + "”");
            });
            archive.Tag = "Archive";
            menu.Items.Add(archive);
        }

        private void AddNotebookDestination(ContextMenu menu, MenuItem move, NotebookEntry note, string folderId, string label)
        {
            var item = FeatureItem(menu, label, () =>
            {
                if (ActiveNotebook != note) return;
                FlushNotebook();
                note.FolderId = folderId;
                SelectVisibleNotebook();
                NotebookMetadataChanged();
                Toast("已移至“" + label + "”");
            }, note.FolderId != folderId);
            item.IsChecked = note.FolderId == folderId;
            move.Items.Add(item);
        }
    }
}
