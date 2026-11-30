using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private bool selectingNotebookMatch, notebookHasSearchSelection;
        private bool refreshingNotebookSearchResults;
        private NotebookSearchHighlight notebookSearchHighlight;

        private sealed class NotebookSearchResult
        {
            public NotebookEntry Note { get; set; }
            public string Title { get; set; }
            public string Preview { get; set; }
        }

        private void InitializeNotebookSearchResults()
        {
            notebookSearchHighlight = NotebookSearchHighlight.Attach(Get<NotebookEditor>("NotebookEditor"));
            var results = Get<ListBox>("NotebookSearchResults");
            results.SelectionChanged += delegate
            {
                if (refreshingNotebookSearchResults) return;
                var result = results.SelectedItem as NotebookSearchResult;
                if (result != null && notebookActive) SelectNotebook(result.Note, false, true);
            };
            Get<Button>("PreviousNotebookResult").Click += delegate { CycleNotebook(-1, false); };
            Get<Button>("NextNotebookResult").Click += delegate { CycleNotebook(1, false); };
        }

        private static string NotebookMatchPreview(NotebookEntry note, SearchPattern pattern)
        {
            string text = note.Text ?? "";
            var hit = pattern.Find(text); int index = hit.HasValue ? hit.Value.Index : -1;
            if (index < 0 && pattern.IsMatch(note.Tags))
                return "标签：" + note.Tags;
            int start = Math.Max(0, index - 24);
            // Keep UTF-16 surrogate pairs intact at the excerpt boundaries.
            if (start > 0 && char.IsLowSurrogate(text[start])) start--;
            int end = Math.Min(text.Length, start + Math.Max(120, (hit.HasValue ? hit.Value.Length : 0) + 48));
            if (end < text.Length && char.IsLowSurrogate(text[end])) end++;
            string excerpt = text.Substring(start, end - start).Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
            return (index < 0 ? "名称匹配 · " : "") + (start > 0 ? "…" : "") + excerpt + (end < text.Length ? "…" : "");
        }

        private void RefreshNotebookSearchResults()
        {
            var pattern = NotebookSearchPattern; string query = pattern.Input;
            notebookSearchHighlight.Pattern = pattern;
            // Checklist rows draw their own marks; the adorner only sees ordinary document text.
            RichEditor.ChecklistPattern = pattern.IsEmpty || pattern.Error != null ? null : pattern;
            HighlightedText.SetPattern(Get<TextBox>("NotebookSearch"), pattern);
            var results = Get<ListBox>("NotebookSearchResults");
            refreshingNotebookSearchResults = true;
            try
            {
                Get<Border>("NotebookSearchResultsPanel").Visibility = !pattern.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
                var matches = pattern.IsEmpty || pattern.Error != null ? new NotebookSearchResult[0] : notebookView.Cast<NotebookEntry>()
                    .Select(n => new NotebookSearchResult { Note = n, Title = n.Title, Preview = NotebookMatchPreview(n, pattern) }).ToArray();
                var previous = results.ItemsSource as NotebookSearchResult[];
                HighlightedText.SetPattern(results, pattern); HighlightedText.SetQuery(results, query);
                // Selecting a result also refreshes the sidebar. Keep the existing rows, focus and scroll
                // position when their contents have not changed.
                if (previous != null && previous.Length == matches.Length && previous.Zip(matches,
                    (a, b) => a.Note == b.Note && a.Title == b.Title && a.Preview == b.Preview).All(equal => equal)) matches = previous;
                else results.ItemsSource = matches;
                results.SelectedItem = matches.FirstOrDefault(r => r.Note == ActiveNotebook);
                Get<TextBlock>("NotebookSearchSummary").Text = NotebookScopeName(state.NotebookScope) + " · " +
                    (matches.Length == 0 ? "没有匹配的记事本" : "找到 " + matches.Length + " 篇记事本");
                if (pattern.Error != null) Get<TextBlock>("NotebookSearchSummary").Text = pattern.Error;
                Get<TextBlock>("NotebookSearchSummary").ToolTip = pattern.Error;
                Get<Button>("PreviousNotebookResult").IsEnabled = matches.Length > 1;
                Get<Button>("NextNotebookResult").IsEnabled = matches.Length > 1;
            }
            finally { refreshingNotebookSearchResults = false; }
            RefreshRegexControls();
        }

        private bool HandleNotebookSearchKey(Key key, ModifierKeys modifiers)
        {
            if (!Get<TextBox>("NotebookSearch").IsKeyboardFocused) return false;
            if (key == Key.Escape && Get<TextBox>("NotebookSearch").Text.Length > 0)
            { Get<TextBox>("NotebookSearch").Clear(); return true; }
            if (NotebookSearchPattern.IsEmpty || NotebookSearchPattern.Error != null) return false;
            if (key == Key.Enter && (modifiers == ModifierKeys.None || modifiers == ModifierKeys.Shift))
            { CycleNotebook(modifiers == ModifierKeys.Shift ? -1 : 1, false); return true; }
            return false;
        }

        private void SearchNotebooks()
        {
            ClearNotebookSearchSelection();
            RefreshNotebookList();
            if (!notebookActive || loadingHistory || historyLoadFailed) return;
            if (ActiveNotebook != null && NotebookSearchPattern.IsEmpty) return;
            var note = ActiveNotebook != null && notebookView.Contains(ActiveNotebook) ? ActiveNotebook : notebookView.Cast<NotebookEntry>().FirstOrDefault();
            if (note != null) SelectNotebook(note, false, true);
        }

        private void ClearNotebookSearchSelection()
        {
            if (!notebookHasSearchSelection) return;
            notebookHasSearchSelection = false;
            var editor = Get<NotebookEditor>("NotebookEditor"); editor.Select(editor.CaretIndex, 0);
        }

        private void LocateNotebookMatch()
        {
            ClearNotebookSearchSelection();
            var pattern = NotebookSearchPattern; var note = ActiveNotebook;
            if (!notebookActive || loadingHistory || historyLoadFailed || note == null || pattern.IsEmpty || pattern.Error != null) return;
            var editor = Get<NotebookEditor>("NotebookEditor"); string text = editor.Text;
            var match = pattern.Find(text);
            if (!match.HasValue) return; // A name-only match still opens the correct document.
            int index = match.Value.Index, length = match.Value.Length;
            // A hit inside a checklist row selects the whole row; the row marks the words itself.
            var row = editor.ChecklistAt(index);
            selectingNotebookMatch = true;
            try { if (row != null) editor.Selection.Select(row.ContentStart, row.ContentEnd); else editor.Select(index, length); }
            finally { selectingNotebookMatch = false; }
            notebookHasSearchSelection = true;
            int selectionStart = editor.SelectionStart, selectionLength = editor.SelectionLength;
            Action scroll = delegate
            {
                // Layout is deferred after switching documents; discard stale searches or manual caret changes.
                if (!notebookActive || ActiveNotebook != note || !notebookHasSearchSelection || editor.Text != text ||
                    NotebookSearchPattern != pattern || pattern.Error != null || editor.SelectionStart != selectionStart || editor.SelectionLength != selectionLength) return;
                editor.ScrollToCharacter(index);
            };
            scroll();
            editor.Dispatcher.BeginInvoke(scroll, DispatcherPriority.Loaded);
        }
    }
}
