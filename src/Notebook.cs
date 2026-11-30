using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private bool notebookActive, loadingNotebook;
        private long notebookEpoch, notebookRevision, notebookSavedRevision;
        private ICollectionView notebookView;
        private ContextMenu notebookMenu;
        private ContextMenu notebookTabMenu;
        private NotebookEntry pointerNotebook;
        private DispatcherTimer notebookCountTimer;
        private readonly Stopwatch notebookEditIdle = Stopwatch.StartNew();
        private NotebookEntry ActiveNotebook { get { return state.Notebooks.FirstOrDefault(n => n.Id == state.ActiveNotebookId); } }

        private void InitializeNotebook()
        {
            var editor = Get<NotebookEditor>("NotebookEditor");
            editor.MaxLength = ClipboardService.MaxTextLength;
            notebookCountTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
            notebookCountTimer.Tick += delegate
            {
                if (NotebookPointerSelecting) return;
                notebookCountTimer.Stop(); RefreshNotebookCount();
            };
            editor.PreviewMouseLeftButtonUp += delegate { ScheduleNotebookCount(); };
            notebookMenu = new ContextMenu
            {
                MinWidth = 190, Padding = new Thickness(4), Background = Brushes.White,
                BorderBrush = Color("#DCD2C2"), BorderThickness = new Thickness(1),
                FontFamily = window.FontFamily, FontSize = 12, Foreground = Color("#2B241E")
            };
            editor.ContextMenu = notebookMenu;
            editor.ContextMenuOpening += delegate(object sender, ContextMenuEventArgs e)
            {
                if (!notebookActive || !editor.IsVisible) { e.Handled = true; notebookMenu.IsOpen = false; return; }
                // A checklist row, right-clicked or holding the caret for the menu key, opens its own menu.
                var item = NotebookEditor.ChecklistItemFrom(e.OriginalSource);
                if (item != null && item.IsEditing) { e.Handled = true; return; }
                var row = editor.ChecklistBlockOf(item) ?? (e.CursorLeft < 0 && e.CursorTop < 0 ? editor.CaretChecklist : null);
                if (row != null) { e.Handled = true; notebookMenu.IsOpen = false; ShowChecklistMenu(row, e.CursorLeft < 0 && e.CursorTop < 0); return; }
                PrepareNotebookMenu();
            };
            editor.TextChanged += delegate
            {
                // A located unfinished item is a "you are here" mark; any edit, including ticking it off, ends it.
                ForgetNotebookTodoLocation();
                if (loadingNotebook || loadingHistory || historyLoadFailed) return;
                var note = ActiveNotebook; if (note == null) return;
                notebookEditIdle.Restart();
                CaptureNotebookVersion(note, false); notebookRichDirty = true;
                string title = note.Title;
                note.Text = editor.Text; note.UpdatedAt = DateTime.Now; note.Refresh();
                state.NotebookText = note.Text; notebookRevision++;
                // Refresh() above updates the tab's bindings. Re-filtering regenerates every tab, so only do it
                // when the body text can change which tabs are shown.
                if (note.Title != title || NotebookListDependsOnText()) RefreshNotebookList();
                RefreshNotebookStatus(); QueueSave();
            };
            editor.SelectionChanged += delegate
            {
                if (!selectingNotebookMatch) notebookHasSearchSelection = false;
                // Comparing blocks is cheap enough for every caret move; leaving the located line drops its mark.
                if (!locatingNotebookTodo && notebookTodoBlock != null && NotebookTodoBlockAt(editor.CaretPosition) != notebookTodoBlock) ForgetNotebookTodoLocation();
                // Selection.Text copies the entire selection. Never do that, or invalidate the status bar's
                // layout, inside WPF's synchronous selection notification on every mouse move.
                ScheduleNotebookCount();
            };
            Get<ListBox>("NotebookList").SelectionChanged += delegate
            {
                if (loadingNotebook) return;
                var note = Get<ListBox>("NotebookList").SelectedItem as NotebookEntry;
                if (note != null) { EnterNotebookWorkspace(); SelectNotebook(note, false, true); }
            };
            Get<TextBox>("NotebookSearch").TextChanged += delegate { if (!loadingNotebook) SearchNotebooks(); };
            Get<Button>("ClearNotebookSearch").Click += delegate { Get<TextBox>("NotebookSearch").Clear(); Get<TextBox>("NotebookSearch").Focus(); };
            InitializeNotebookSearchResults();
            InitializeNotebookTodos();
            Get<Button>("NewNotebookButton").Click += delegate { EnterNotebookWorkspace(); NewNotebook(); };
            InitializeNotebookFolderButton();
            InitializeNotebookTabs();
            InitializeNotebookFeatures();
            LoadNotebooks(state.Notebooks, state.ActiveNotebookId);
        }

        private void LoadNotebooks(IEnumerable<NotebookEntry> notes, string activeId)
        {
            CloseNotebookSelectionTools();
            ClearNotebookSearchSelection();
            loadingNotebook = true;
            notebookMenu.IsOpen = false;
            notebookTabMenu.IsOpen = false;
            ResetNotebookDragFeedback(); notebookDragCandidate = null;
            state.Notebooks = (notes ?? new NotebookEntry[0]).Select(n => n.Clone()).ToList();
            state.ActiveNotebookId = activeId; NotebookState.Normalize(state);
            notebookEpoch++; notebookRevision = notebookSavedRevision = 0;
            Get<TextBox>("NotebookSearch").Clear();
            notebookView = System.Windows.Data.CollectionViewSource.GetDefaultView(state.Notebooks);
            using (notebookView.DeferRefresh())
            {
                notebookView.SortDescriptions.Clear();
                notebookView.SortDescriptions.Add(new SortDescription("Order", ListSortDirection.Ascending));
                notebookView.Filter = o =>
                {
                    var pattern = NotebookSearchPattern; var note = (NotebookEntry)o;
                    return MatchesNotebookFilter(note) && (pattern.IsEmpty || pattern.IsMatch(note.Title) || pattern.IsMatch(note.Text) || pattern.IsMatch(note.Tags));
                };
            }
            Get<ListBox>("NotebookList").ItemsSource = notebookView;
            LoadNotebookEditor(ActiveNotebook);
            loadingNotebook = false; RefreshNotebookList(); RefreshNotebookStatus();
        }

        private void LoadNotebookEditor(NotebookEntry note)
        {
            var editor = Get<NotebookEditor>("NotebookEditor");
            ForgetNotebookTodoLocation();
            state.NotebookText = note == null ? "" : note.Text;
            notebookRichDirty = false; notebookLoadError = false;
            if (note == null) { editor.Clear(); notebookReading = false; }
            else try { editor.LoadNote(note); } catch (Exception ex) { editor.Text = note.Text; notebookLoadError = true; Toast(ex.Message); }
            notebookReading = note != null && note.PreviewMode;
            notebookVersionBaseline = note == null ? null : note.Clone();
            RefreshNotebookReading();
        }

        private void RefreshNotebookList()
        {
            if (notebookView == null) return;
            bool wasLoading = loadingNotebook; loadingNotebook = true;
            notebookView.Refresh();
            var noteList = Get<ListBox>("NotebookList");
            noteList.SelectedItem = notebookActive && ActiveNotebook != null && notebookView.Contains(ActiveNotebook) ? ActiveNotebook : null;
            loadingNotebook = wasLoading;
            int count = noteList.Items.Count;

            Get<TextBlock>("NotebookFolderLabel").Text = NotebookScopeName(state.NotebookScope);
            bool searching = Get<TextBox>("NotebookSearch").Text.Length > 0;
            int scopeCount = state.Notebooks.Count(n => NotebookState.InScope(n, state.NotebookScope));
            Get<TextBlock>("NotebookTotal").Text = (searching || count != scopeCount ? count + " / " : "") + scopeCount + " 篇记事本";
            Get<TextBlock>("NotebookSearchPlaceholder").Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
            Get<Button>("ClearNotebookSearch").Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("NotebookListEmpty").Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("NotebookListEmpty").Text = scopeCount > 0 ? "没有匹配的记事本" :
                state.NotebookScope == NotebookState.Archive ? "暂无归档" : "暂无记事本";
            RefreshNotebookSearchResults();
            RefreshNotebookTodos();
        }

        private void SelectNotebook(NotebookEntry note, bool focusEditor = false, bool locateMatch = false)
        {
            if (loadingHistory || historyLoadFailed || note != null && !state.Notebooks.Contains(note)) return;
            string id = note == null ? null : note.Id;
            bool changed = state.ActiveNotebookId != id;
            if (changed)
            {
                CloseNotebookSelectionTools();
                try { FlushNotebook(); } catch (Exception ex) { Toast("保存当前篇失败：" + ex.Message); return; }
                notebookMenu.IsOpen = false; notebookTabMenu.IsOpen = false; loadingNotebook = true;
                state.ActiveNotebookId = id; LoadNotebookEditor(note);
                loadingNotebook = false; notebookRevision++; QueueSave();
            }
            RefreshNotebookList(); RefreshNotebookStatus();
            var tabs = Get<ListBox>("NotebookList"); if (tabs.SelectedItem != null) tabs.ScrollIntoView(tabs.SelectedItem);
            var results = Get<ListBox>("NotebookSearchResults"); if (results.SelectedItem != null) results.ScrollIntoView(results.SelectedItem);
            if (changed || locateMatch) LocateNotebookMatch();
            if (changed) LocateFirstNotebookTodo();
            if (focusEditor && note != null) FocusCurrentWorkspace();
        }

        private void OpenLastNotebook()
        {
            Get<TextBox>("NotebookSearch").Clear();
            var note = ActiveNotebook;
            if (note != null) SelectNotebook(note, true);
            var noteList = Get<ListBox>("NotebookList"); if (noteList.SelectedItem != null) noteList.ScrollIntoView(noteList.SelectedItem);
        }

        private void EnterNotebookWorkspace()
        {
            if (!notebookActive) Navigate(Get<Button>("NavNotebook"), new RoutedEventArgs());
        }

        private void NewNotebook()
        {
            if (loadingHistory || historyLoadFailed) return;
            EditNotebookName(null);
        }

        private void DeleteNotebook()
        {
            var note = ActiveNotebook;
            if (loadingHistory || historyLoadFailed || note == null) return;
            if (!ShowNotice(window, "将“" + note.Title + "”移入最近删除？30 天内可以恢复。", "删除记事本", true, "移入最近删除")) return;
            try { FlushNotebook(); } catch (Exception ex) { Toast(ex.Message); return; }
            note.DeletedAt = DateTime.Now; state.DeletedNotebooks.Add(note);
            state.Notebooks.Remove(note);
            if (state.Notebooks.Count == 0)
            {
                if (state.NotebookScope == NotebookState.Archive) state.NotebookScope = null;
                var blank = NotebookState.Create();
                blank.FolderId = state.NotebookScope == NotebookState.Unfiled ? null : state.NotebookScope;
                state.Notebooks.Add(blank);
            }
            NotebookState.Reindex(state.Notebooks);
            ResetNotebookFilters();
            SelectNotebook(state.Notebooks.Where(n => NotebookState.InScope(n, state.NotebookScope)).OrderByDescending(n => n.UpdatedAt).FirstOrDefault(), true);
            QueueSave(true); Toast("记事本已删除");
        }

        private void MarkNotebooksSaved(long epoch, long revision)
        {
            if (epoch == notebookEpoch) notebookSavedRevision = Math.Max(notebookSavedRevision, revision);
            RefreshNotebookStatus();
        }

        private bool NotebookListDependsOnText()
        {
            return !NotebookSearchPattern.IsEmpty || notebookFilter != "全部" || !string.IsNullOrEmpty(notebookTagFilter);
        }

        private void RefreshNotebookCount()
        {
            if (NotebookPointerSelecting) { ScheduleNotebookCount(); return; }
            if (notebookCountTimer != null) notebookCountTimer.Stop();
            var editor = Get<NotebookEditor>("NotebookEditor");
            int selected = editor.Selection.IsEmpty ? 0 : editor.SelectionLength;
            Get<TextBlock>("NotebookCount").Text = editor.CurrentText.Length.ToString("N0") + " 个字符" +
                (selected > 0 ? " · 已选 " + selected.ToString("N0") : "");
        }

        private bool NotebookPointerSelecting
        {
            get { return RichEditor.IsMouseCaptureWithin && Mouse.LeftButton == MouseButtonState.Pressed; }
        }

        private void ScheduleNotebookCount()
        {
            if (notebookCountTimer == null) return;
            notebookCountTimer.Stop(); notebookCountTimer.Start();
        }

        private void SaveWhenIdle()
        {
            // Rich-text packaging must run on the UI thread. Let input/selection settle first, and avoid
            // waiting on Store.DiskGate while the previous background write is still running.
            if (!saveTail.IsCompleted || notebookRichDirty && (NotebookPointerSelecting || notebookEditIdle.ElapsedMilliseconds < 900))
            { saveTimer.Start(); return; }
            SaveNow();
        }

        private void RefreshNotebookStatus()
        {
            var editor = Get<NotebookEditor>("NotebookEditor");
            editor.IsReadOnly = loadingHistory || historyLoadFailed || notebookLoadError || ActiveNotebook == null;
            Get<Button>("NewNotebookButton").IsEnabled = !loadingHistory && !historyLoadFailed;
            Get<Button>("NavNotebook").IsEnabled = !loadingHistory && !historyLoadFailed;
            Get<TextBlock>("NotebookDocumentTitle").Text = ActiveNotebook == null ? "" : ActiveNotebook.Title;
            Get<TextBlock>("NotebookDocumentTime").Text = ActiveNotebook == null ? "" : "编辑于 " + ActiveNotebook.UpdatedAt.ToString("yyyy-MM-dd HH:mm");
            Get<TextBlock>("NotebookPlaceholder").Visibility = !editor.HasContent && !notebookReading ? Visibility.Visible : Visibility.Collapsed;
            SetNotebookPlaceholder(ActiveNotebook != null ? null : state.NotebookScope == NotebookState.Archive ? "归档的记事本会显示在这里" : "点击左侧「＋」新建记事本");
            var status = Get<TextBlock>("NotebookSaveStatus");
            status.Text = loadingHistory ? "正在载入…" : historyLoadFailed ? "读取失败，暂时无法编辑" :
                LastSaveError != null ? "保存失败 · Ctrl+S 重试" : notebookRevision == notebookSavedRevision ? "已自动保存" : "正在保存…";
            status.Foreground = Color(LastSaveError != null || historyLoadFailed ? "#B83A2E" : "#968A7C");
            RefreshNotebookCount(); RefreshNotebookFeatureStatus();
        }

        // An empty note shows where to start and how Markdown writing becomes formatting; other states show one line.
        private void SetNotebookPlaceholder(string message)
        {
            var placeholder = Get<TextBlock>("NotebookPlaceholder");
            if (message != null) { placeholder.Text = message; placeholder.Tag = null; return; }
            if (placeholder.Tag as string == "Hint") return;
            placeholder.Inlines.Clear();
            placeholder.Inlines.Add(new Run("在这里记录内容…")); placeholder.Inlines.Add(new LineBreak());
            placeholder.Inlines.Add(new Run(NotebookEditor.SmartConvertHint) { FontSize = 12 });
            placeholder.Tag = "Hint";
        }

        private void PrepareNotebookMenu()
        {
            var editor = Get<NotebookEditor>("NotebookEditor");
            // Bind actions to the exact selection at opening, even if focus moves to a dialog.
            string selection = editor.SelectedText;
            string sourceId = state.ActiveNotebookId;
            bool enabled = !loadingHistory && !historyLoadFailed && !string.IsNullOrWhiteSpace(selection);
            notebookMenu.Items.Clear();
            var favorite = new MenuItem { Header = "收藏", Tag = "Favorite", IsEnabled = enabled, Icon = SidebarMenuIcon("\uE734") };
            favorite.Click += delegate { notebookMenu.IsOpen = false; SaveNotebookSelection(selection, true, null, sourceId); };
            notebookMenu.Items.Add(favorite);
            var groups = new MenuItem { Header = "添加到分组", Tag = "Groups", IsEnabled = enabled, Icon = SidebarMenuIcon("\uE8B7") };
            foreach (var group in state.Groups)
            {
                string id = group.Id;
                var item = new MenuItem { Header = group.Name, Tag = id, Icon = SidebarMenuIcon("\uE8B7") };
                item.Click += delegate(object sender, RoutedEventArgs e)
                {
                    e.Handled = true; notebookMenu.IsOpen = false; SaveNotebookSelection(selection, false, id, sourceId);
                };
                groups.Items.Add(item);
            }
            if (state.Groups.Count > 0) groups.Items.Add(new Separator());
            var create = new MenuItem { Header = "新建分组…", Tag = "CreateGroup", Icon = SidebarMenuIcon("\uE710") };
            create.Click += delegate(object sender, RoutedEventArgs e)
            {
                e.Handled = true; notebookMenu.IsOpen = false;
                if (enabled) EditGroup(null, null, group => SaveNotebookSelection(selection, false, group.Id, sourceId));
            };
            groups.Items.Add(create); notebookMenu.Items.Add(groups);
            int caret = editor.CaretIndex;
            long epoch = notebookEpoch, revision = notebookRevision;
            var timestamp = new MenuItem { Header = "添加时间标签", Tag = "AddTimestamp", Icon = SidebarMenuIcon("\uE823"),
                IsEnabled = notebookActive && !loadingHistory && !historyLoadFailed && !editor.IsReadOnly && ActiveNotebook != null && editor.Text.Length <= NotebookTextLimit(editor) - 21 };
            timestamp.Click += delegate
            {
                notebookMenu.IsOpen = false;
                if (timestamp.IsEnabled) InsertNotebookTimestamp(sourceId, epoch, revision, caret);
            };
            notebookMenu.Items.Add(timestamp);
            var convert = new MenuItem { Header = "智能转换", Tag = "SmartConvert", InputGestureText = "Ctrl+M", Icon = SidebarMenuIcon(""),
                IsEnabled = notebookActive && !loadingHistory && !historyLoadFailed && !editor.IsReadOnly && ActiveNotebook != null };
            convert.Click += delegate { notebookMenu.IsOpen = false; if (convert.IsEnabled && state.ActiveNotebookId == sourceId) { editor.Focus(); editor.RunSmartConvert(); } };
            notebookMenu.Items.Add(convert);
            notebookMenu.Items.Add(new Separator());
            foreach (var command in new[] { ApplicationCommands.Undo, ApplicationCommands.Redo, ApplicationCommands.Cut, ApplicationCommands.Copy, ApplicationCommands.Paste, ApplicationCommands.SelectAll })
            {
                string label = command == ApplicationCommands.Undo ? "撤销" : command == ApplicationCommands.Redo ? "重做" :
                    command == ApplicationCommands.Cut ? "剪切" : command == ApplicationCommands.Copy ? "复制" : command == ApplicationCommands.Paste ? "粘贴" : "全选";
                notebookMenu.Items.Add(new MenuItem { Header = label, Command = command, CommandTarget = editor });
            }
        }

        private static int NotebookTextLimit(NotebookEditor editor)
        {
            return editor.MaxLength > 0 ? Math.Min(editor.MaxLength, ClipboardService.MaxTextLength) : ClipboardService.MaxTextLength;
        }

        private void InsertNotebookTimestamp(string sourceId, long epoch, long revision, int caret)
        {
            var editor = Get<NotebookEditor>("NotebookEditor");
            if (!notebookActive || loadingHistory || historyLoadFailed || editor.IsReadOnly || !editor.IsVisible || ActiveNotebook == null ||
                state.ActiveNotebookId != sourceId || notebookEpoch != epoch || notebookRevision != revision || caret < 0 || caret > editor.Text.Length) return;
            string tag = DateTime.Now.ToString("'['yyyy-MM-dd HH:mm:ss']'", CultureInfo.InvariantCulture);
            if (editor.Text.Length > NotebookTextLimit(editor) - tag.Length) return;
            editor.Focus(); editor.BeginChange();
            try
            {
                // Insert at the caret captured when the menu opened; keep any selected text.
                editor.Select(caret, 0); editor.SelectedText = tag; editor.Select(caret + tag.Length, 0);
            }
            finally { editor.EndChange(); }
            int line = editor.GetLineIndexFromCharacterIndex(editor.CaretIndex);
            if (line >= 0) editor.ScrollToLine(line);
        }

        private ClipEntry SaveNotebookSelection(string text, bool favorite, string groupId, string sourceId = null)
        {
            if (!notebookActive || loadingHistory || historyLoadFailed || sourceId != null && state.ActiveNotebookId != sourceId || string.IsNullOrWhiteSpace(text) || text.Length > ClipboardService.MaxTextLength ||
                groupId != null && !state.Groups.Any(g => g.Id == groupId)) return null;
            var payload = ClipboardService.ReadText(text, DateTime.Now);
            var entry = entries.FirstOrDefault(e => e.Kind == payload.Kind && e.Text == text);
            if (entry == null)
            {
                entry = ClipboardService.Materialize(payload);
                entries.Insert(0, entry);
            }
            if (favorite) entry.Favorite = true;
            if (groupId != null) entry.GroupId = groupId;
            entry.Refresh(); TrimEntries(); view.Refresh(); RefreshUi(); RefreshDetails(); QueueSave();
            Toast(favorite ? "所选文字已收藏" : "所选文字已添加到分组");
            return entry;
        }
    }
}
