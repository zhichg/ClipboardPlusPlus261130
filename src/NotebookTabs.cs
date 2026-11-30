using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private void InitializeNotebookTabs()
        {
            var tabs = Get<ListBox>("NotebookList");
            notebookTabMenu = new ContextMenu(); tabs.ContextMenu = notebookTabMenu;
            tabs.PreviewMouseRightButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                var item = ItemsControl.ContainerFromElement(tabs, e.OriginalSource as DependencyObject) as ListBoxItem;
                pointerNotebook = item == null ? null : item.DataContext as NotebookEntry;
                if (pointerNotebook != null) { EnterNotebookWorkspace(); SelectNotebook(pointerNotebook); }
            };
            tabs.ContextMenuOpening += delegate(object sender, ContextMenuEventArgs e)
            {
                var note = e.CursorLeft < 0 && e.CursorTop < 0 ? ActiveNotebook : pointerNotebook;
                if (!PrepareNotebookTabMenu(note)) e.Handled = true;
            };
            notebookTabMenu.Closed += delegate { pointerNotebook = null; };
            notebookTabMenu.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.F2) { notebookTabMenu.IsOpen = false; e.Handled = true; RenameNotebook(); }
            };
            tabs.MouseDoubleClick += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.ChangedButton == MouseButton.Left && ItemsControl.ContainerFromElement(tabs, e.OriginalSource as DependencyObject) is ListBoxItem)
                { e.Handled = true; RenameNotebook(); }
            };
            Get<Border>("NotebookNavigation").PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e)
            {
                if (!notebookActive || loadingHistory || historyLoadFailed || notebookDragActive || notebookMenu.IsOpen ||
                    notebookTabMenu.IsOpen || notebookFeatureMenu != null && notebookFeatureMenu.IsOpen || e.Delta == 0 || tabs.Items.Count == 0) return;
                CycleNotebook(e.Delta < 0 ? 1 : -1, false);
                e.Handled = true;
            };
            InitializeNotebookReorder();
        }

        private bool PrepareNotebookTabMenu(NotebookEntry note)
        {
            notebookTabMenu.Items.Clear();
            if (!notebookActive || loadingHistory || historyLoadFailed || note == null || !state.Notebooks.Contains(note)) return false;
            SelectNotebook(note);
            var rename = new MenuItem { Header = "重命名", Tag = "Rename", InputGestureText = "F2", Icon = SidebarMenuIcon("\uE70F") };
            rename.Click += delegate { notebookTabMenu.IsOpen = false; if (ActiveNotebook == note) RenameNotebook(); };
            var delete = new MenuItem { Header = "删除记事本", Tag = "Delete", Icon = SidebarMenuIcon("\uE74D"), Foreground = Color("#B83A2E") };
            delete.Click += delegate { notebookTabMenu.IsOpen = false; if (ActiveNotebook == note) DeleteNotebook(); };
            notebookTabMenu.Items.Add(rename); notebookTabMenu.Items.Add(new Separator());
            var pin = new MenuItem { Header = note.Pinned ? "取消固定" : "固定到顶部", Tag = "Pin", Icon = SidebarMenuIcon("\uE718") };
            pin.Click += delegate { notebookTabMenu.IsOpen = false; ToggleNotebookPin(note); };
            notebookTabMenu.Items.Add(pin);
            AddNotebookFilingActions(notebookTabMenu, note);
            var peers = notebookView.Cast<NotebookEntry>().Where(n => n.Pinned == note.Pinned).ToList();
            int index = peers.IndexOf(note);
            bool up = index > 0, down = index >= 0 && index + 1 < peers.Count;
            AddNotebookMoveAction(note, "向上移动", "MoveUp", "\uE70E", up ? state.Notebooks.IndexOf(peers[index - 1]) : 0, up);
            AddNotebookMoveAction(note, "向下移动", "MoveDown", "\uE70D", down ? state.Notebooks.IndexOf(peers[index + 1]) + 1 : 0, down);
            AddNotebookMoveAction(note, "移到最前", "MoveFirst", "\uE70E", up ? state.Notebooks.IndexOf(peers[0]) : 0, up);
            AddNotebookMoveAction(note, "移到最后", "MoveLast", "\uE70D", down ? state.Notebooks.IndexOf(peers.Last()) + 1 : 0, down);
            notebookTabMenu.Items.Add(new Separator()); notebookTabMenu.Items.Add(delete);
            return true;
        }

        private void AddNotebookMoveAction(NotebookEntry note, string text, string tag, string icon, int insertionIndex, bool enabled)
        {
            long epoch = notebookEpoch, revision = notebookRevision;
            var item = new MenuItem { Header = text, Tag = tag, Icon = SidebarMenuIcon(icon), IsEnabled = enabled };
            item.Click += delegate
            {
                notebookTabMenu.IsOpen = false;
                if (item.IsEnabled && epoch == notebookEpoch && revision == notebookRevision && ActiveNotebook == note) MoveNotebook(note, insertionIndex);
            };
            notebookTabMenu.Items.Add(item);
        }

        private void CycleNotebook(int direction, bool focusEditor = true)
        {
            var visible = notebookView.Cast<NotebookEntry>().ToArray(); if (visible.Length == 0) return;
            int index = Array.IndexOf(visible, ActiveNotebook);
            int next = index < 0 ? (direction > 0 ? 0 : visible.Length - 1) : (index + direction + visible.Length) % visible.Length;
            SelectNotebook(visible[next], focusEditor);
        }

        private void RenameNotebook()
        {
            var note = ActiveNotebook; if (loadingHistory || historyLoadFailed || note == null) return;
            EditNotebookName(note);
        }

        private void EditNotebookName(NotebookEntry note)
        {
            bool creating = note == null;
            var dialog = NewDialog(creating ? "新建记事本" : "重命名记事本", 420, 260);
            NameScope.SetNameScope(dialog, new NameScope());
            var layout = new StackPanel { Margin = new Thickness(24) };
            layout.Children.Add(new TextBlock { Text = "记事本名称", Margin = new Thickness(0, 0, 0, 10) });
            var editor = new TextBox { Text = creating ? "" : note.Title, MaxLength = 80, Padding = new Thickness(10, 8, 10, 8), Background = Brushes.White, BorderBrush = Color("#DCD2C2"), BorderThickness = new Thickness(1) };
            System.Windows.Automation.AutomationProperties.SetName(editor, "记事本名称"); dialog.RegisterName("NotebookNameEditor", editor); layout.Children.Add(editor);
            var hint = new TextBlock { Text = "最多 80 字，名称独立于正文", Foreground = Color("#968A7C"), FontSize = 11, Margin = new Thickness(0, 8, 0, 14) };
            editor.TextChanged += delegate { hint.Text = "最多 80 字，名称独立于正文"; hint.Foreground = Color("#968A7C"); };
            dialog.RegisterName("NotebookNameError", hint); layout.Children.Add(hint);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = "取消", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
            var save = new Button { Content = creating ? "创建" : "保存", IsDefault = true, Background = Color("#C8602F"), Foreground = Brushes.White, Padding = new Thickness(18, 8, 18, 8) };
            dialog.RegisterName("NotebookNameCancelButton", cancel); dialog.RegisterName("NotebookNameSaveButton", save);
            cancel.Click += delegate { dialog.Close(); };
            save.Click += delegate
            {
                string name = editor.Text.Trim();
                if (name.Length == 0 || name.Length > 80) { hint.Text = name.Length == 0 ? "请输入记事本名称。" : "名称最多 80 字。"; hint.Foreground = Color("#B83A2E"); editor.Focus(); return; }
                if (loadingHistory || historyLoadFailed) { dialog.Close(); return; }
                if (creating)
                {
                    try { FlushNotebook(); } catch (Exception ex) { hint.Text = ex.Message; return; }
                    if (state.NotebookScope == NotebookState.Archive) state.NotebookScope = null;
                    ResetNotebookFilters();
                    var added = NotebookState.Create(); added.Name = name; added.Order = state.Notebooks.Count;
                    added.FolderId = state.NotebookScope == NotebookState.Unfiled ? null : state.NotebookScope;
                    state.Notebooks.Add(added); SelectNotebook(added);
                }
                else
                {
                    if (!state.Notebooks.Contains(note)) { dialog.Close(); return; }
                    note.Name = name; note.UpdatedAt = DateTime.Now; note.Refresh(); notebookRevision++;
                    RefreshNotebookList(); RefreshNotebookStatus(); QueueSave();
                }
                dialog.DialogResult = true;
            };
            actions.Children.Add(cancel); actions.Children.Add(save); layout.Children.Add(actions); dialog.Content = layout;
            dialog.Loaded += delegate { editor.Focus(); editor.SelectAll(); };
            if (dialog.ShowDialog() == true && creating) Get<NotebookEditor>("NotebookEditor").Focus();
        }
    }
}
