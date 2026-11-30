using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    // One open checklist line in a notebook's plain text. Index and Length cover the line without its line break;
    // Line counts '\n' before it, as NotebookEditor.GetLineIndexFromCharacterIndex does.
    internal struct NotebookTodoLine
    {
        internal readonly int Index, Length, Line;
        internal readonly string Text;
        internal NotebookTodoLine(int index, int length, int line, string text) { Index = index; Length = length; Line = line; Text = text; }
    }

    internal static class NotebookTodo
    {
        // A line that starts with an open circle (or a legacy square), as checklist rows read in the note's text. Items
        // without any text, such as the empty item left after pressing Enter, are not things to do and are not counted.
        internal static List<NotebookTodoLine> Find(string text)
        {
            var found = new List<NotebookTodoLine>();
            if (string.IsNullOrEmpty(text) || text.IndexOf("○ ", StringComparison.Ordinal) < 0 && text.IndexOf("☐ ", StringComparison.Ordinal) < 0) return found;
            for (int start = 0, line = 0; ; line++)
            {
                int end = text.IndexOf('\n', start); if (end < 0) end = text.Length;
                int length = end - start; if (length > 0 && text[start + length - 1] == '\r') length--;
                string item = OpenItem(text, start, length);
                if (item != null) found.Add(new NotebookTodoLine(start, length, line, Shorten(item)));
                if (end >= text.Length) break;
                start = end + 1;
            }
            return found;
        }

        // The item's text, or null when the line is not an open item with some text.
        private static string OpenItem(string text, int start, int length)
        {
            if (length <= 2 || text[start] != '○' && text[start] != '☐' || text[start + 1] != ' ') return null;
            string body = text.Substring(start + 2, length - 2).Trim();
            return body.Length > 0 ? body : null;
        }

        private static string Shorten(string value)
        {
            if (value.Length <= 200) return value;
            int cut = char.IsHighSurrogate(value[199]) ? 199 : 200;
            return value.Substring(0, cut) + "…";
        }
    }

    // The line a jump landed on gets a soft band and an accent bar. Like the search marks this is display only:
    // nothing is written to the document, its undo history or the clipboard.
    internal sealed class NotebookLineHighlight : Adorner
    {
        private readonly RichTextBox editor;
        private readonly Brush fill = new SolidColorBrush(Color.FromArgb(104, 239, 205, 184));
        private readonly Brush bar = new SolidColorBrush(Color.FromRgb(200, 96, 47));
        private Paragraph target;
        private Rect band = Rect.Empty;
        internal Rect Band { get { return band; } }
        internal Paragraph Target
        {
            get { return target; }
            set { if (target == value) return; target = value; Refresh(); }
        }
        private NotebookLineHighlight(RichTextBox editor) : base(editor) { this.editor = editor; IsHitTestVisible = false; fill.Freeze(); bar.Freeze(); }

        internal static NotebookLineHighlight Attach(RichTextBox editor)
        {
            var highlight = new NotebookLineHighlight(editor);
            AdornerLayer attached = null;
            editor.Loaded += delegate
            {
                if (attached != null) return;
                attached = AdornerLayer.GetAdornerLayer(editor);
                if (attached != null) attached.Add(highlight);
                highlight.Refresh();
            };
            editor.Unloaded += delegate { if (attached != null) attached.Remove(highlight); attached = null; };
            // Scrolling, wrapping and font changes move the line; idle editors pay nothing.
            editor.LayoutUpdated += delegate { if (highlight.target != null || !highlight.band.IsEmpty) highlight.Refresh(); };
            return highlight;
        }

        internal void Refresh()
        {
            var next = Rect.Empty;
            if (target != null && editor.IsVisible && editor.ActualWidth > 0 && target.ContentStart.IsInSameDocument(editor.Document.ContentStart))
            {
                Rect first = target.ContentStart.GetCharacterRect(LogicalDirection.Forward), last = target.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
                if (!first.IsEmpty && !last.IsEmpty)
                {
                    double top = Math.Min(first.Top, last.Top), bottom = Math.Max(first.Bottom, last.Bottom);
                    next = new Rect(0, top - 1, Math.Max(0, editor.ActualWidth - 16), Math.Max(0, bottom - top) + 2);
                }
            }
            if (next == band) return;
            band = next; InvalidateVisual();
        }

        protected override void OnRender(DrawingContext drawing)
        {
            if (band.IsEmpty) return;
            drawing.PushClip(new RectangleGeometry(new Rect(0, 0, editor.ActualWidth, editor.ActualHeight)));
            drawing.DrawRectangle(fill, null, band);
            drawing.DrawRectangle(bar, null, new Rect(band.Left, band.Top, 3, band.Height));
            drawing.Pop();
        }
    }

    public sealed partial class MainController
    {
        private const string UnfinishedFilter = "未完成事项";
        private ObservableCollection<NotebookTodoItem> notebookTodos = new ObservableCollection<NotebookTodoItem>();
        private readonly Dictionary<NotebookEntry, NotebookTodoScan> notebookTodoScans = new Dictionary<NotebookEntry, NotebookTodoScan>();
        private NotebookLineHighlight notebookTodoHighlight;
        private ListBox notebookTodoList;
        private NotebookTodoItem notebookTodoLocated;
        private Block notebookTodoBlock;
        private bool refreshingNotebookTodos, locatingNotebookTodo, openingNotebookTodo;

        private sealed class NotebookTodoScan { public string Text; public List<NotebookTodoLine> Lines; }

        // A row of the unfinished-items list. Rows are updated in place while their notebooks stay the same, so typing
        // keeps the list's scroll position and selection.
        private sealed class NotebookTodoItem : INotifyPropertyChanged
        {
            public NotebookEntry Note { get; private set; }
            public string Text { get; private set; }
            public string Location { get; private set; }
            public int Line { get; private set; }
            internal NotebookTodoItem(NotebookEntry note, NotebookTodoLine line) { Note = note; Update(line); }
            internal void Update(NotebookTodoLine line)
            {
                string location = Note.Title + " · 第 " + (line.Line + 1) + " 行";
                if (Text == line.Text && Line == line.Line && Location == location) return;
                Text = line.Text; Line = line.Line; Location = location;
                if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(null));
            }
            public event PropertyChangedEventHandler PropertyChanged;
        }

        // The list replaces the search results while the filter applies; a search takes the space back until cleared.
        private bool NotebookTodoMode
        {
            get { return notebookFilter == UnfinishedFilter && string.IsNullOrEmpty(notebookTagFilter) && NotebookSearchPattern.IsEmpty; }
        }

        private void InitializeNotebookTodos()
        {
            notebookTodoHighlight = NotebookLineHighlight.Attach(RichEditor);
            notebookTodoList = Get<ListBox>("NotebookTodoList"); notebookTodoList.ItemsSource = notebookTodos;
            notebookTodoList.SelectionChanged += delegate
            {
                if (refreshingNotebookTodos || locatingNotebookTodo) return;
                var item = notebookTodoList.SelectedItem as NotebookTodoItem;
                if (item != null) LocateNotebookTodo(item, true);
            };
            // Clicking the row that is already selected brings its line back, e.g. after scrolling the page away.
            notebookTodoList.PreviewMouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                var row = ItemsControl.ContainerFromElement(notebookTodoList, e.OriginalSource as DependencyObject) as ListBoxItem;
                var item = row == null ? null : row.DataContext as NotebookTodoItem;
                if (item == null || item != notebookTodoList.SelectedItem) return;
                if (item == notebookTodoLocated && notebookTodoBlock != null) RevealNotebookTodo(); else LocateNotebookTodo(item, true);
            };
            Get<Button>("PreviousNotebookTodo").Click += delegate { CycleNotebookTodo(-1); };
            Get<Button>("NextNotebookTodo").Click += delegate { CycleNotebookTodo(1); };
        }

        // Scans are cached by text instance: only the notebook being edited is read again after a keystroke.
        private List<NotebookTodoLine> NotebookTodosOf(NotebookEntry note)
        {
            NotebookTodoScan scan;
            if (notebookTodoScans.TryGetValue(note, out scan) && ReferenceEquals(scan.Text, note.Text)) return scan.Lines;
            if (notebookTodoScans.Count > state.Notebooks.Count + 16)
                foreach (var stale in notebookTodoScans.Keys.Where(n => !state.Notebooks.Contains(n)).ToArray()) notebookTodoScans.Remove(stale);
            scan = new NotebookTodoScan { Text = note.Text, Lines = NotebookTodo.Find(note.Text) };
            notebookTodoScans[note] = scan;
            return scan.Lines;
        }

        private void RefreshNotebookTodos()
        {
            var panel = Get<Border>("NotebookTodoPanel");
            if (panel == null || notebookTodoList == null || notebookView == null) return;
            bool active = NotebookTodoMode;
            panel.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            var rows = new List<KeyValuePair<NotebookEntry, NotebookTodoLine>>();
            if (active)
                foreach (NotebookEntry note in notebookView)
                    foreach (var line in NotebookTodosOf(note)) rows.Add(new KeyValuePair<NotebookEntry, NotebookTodoLine>(note, line));
            refreshingNotebookTodos = true;
            try
            {
                if (!active) ForgetNotebookTodoLocation();
                bool same = rows.Count == notebookTodos.Count;
                for (int i = 0; same && i < rows.Count; i++) same = notebookTodos[i].Note == rows[i].Key;
                if (same) for (int i = 0; i < rows.Count; i++) notebookTodos[i].Update(rows[i].Value);
                else
                {
                    var located = notebookTodoLocated;
                    notebookTodos = new ObservableCollection<NotebookTodoItem>(rows.Select(r => new NotebookTodoItem(r.Key, r.Value)));
                    notebookTodoList.ItemsSource = notebookTodos;
                    var kept = located == null ? null : notebookTodos.FirstOrDefault(r => r.Note == located.Note && r.Line == located.Line && r.Text == located.Text);
                    if (kept != null) { notebookTodoLocated = kept; notebookTodoList.SelectedItem = kept; }
                    else if (located != null) ForgetNotebookTodoLocation();
                }
            }
            finally { refreshingNotebookTodos = false; }
            if (!active) return;
            int notes = notebookTodos.Select(r => r.Note).Distinct().Count();
            Get<TextBlock>("NotebookTodoSummary").Text = NotebookScopeName(state.NotebookScope) + " · " +
                (notebookTodos.Count == 0 ? "没有未完成事项" : notes + " 篇记事本中有 " + notebookTodos.Count + " 项未完成");
            Get<Button>("PreviousNotebookTodo").IsEnabled = Get<Button>("NextNotebookTodo").IsEnabled = notebookTodos.Count > 0;
        }

        // Called whenever the caret leaves the located line, the text changes or another document opens.
        private void ForgetNotebookTodoLocation()
        {
            notebookTodoLocated = null; notebookTodoBlock = null;
            if (notebookTodoHighlight != null && notebookTodoHighlight.Target != null) notebookTodoHighlight.Target = null;
            RichEditor.LocateChecklist(null);
            if (notebookTodoList == null || notebookTodoList.SelectedItem == null) return;
            bool previous = locatingNotebookTodo; locatingNotebookTodo = true;
            try { notebookTodoList.SelectedItem = null; }
            finally { locatingNotebookTodo = previous; }
        }

        // Opening a notebook or turning the filter on lands on its first unfinished line. A preview stays a preview:
        // only an explicit choice of an item switches it back to the source.
        private void LocateFirstNotebookTodo()
        {
            if (openingNotebookTodo || !notebookActive || notebookReading || !NotebookTodoMode) return;
            var note = ActiveNotebook;
            if (note == null || notebookTodoLocated != null && notebookTodoLocated.Note == note) return;
            var first = notebookTodos.FirstOrDefault(r => r.Note == note);
            if (first != null) LocateNotebookTodo(first, false);
        }

        private void LocateNotebookTodo(NotebookTodoItem item, bool userRequest)
        {
            if (!notebookActive || loadingHistory || historyLoadFailed || item == null || !state.Notebooks.Contains(item.Note)) return;
            if (ActiveNotebook != item.Note)
            {
                openingNotebookTodo = true;
                try { SelectNotebook(item.Note); }
                finally { openingNotebookTodo = false; }
                if (ActiveNotebook != item.Note) return;
            }
            if (notebookReading)
            {
                if (!userRequest) return;
                notebookReading = false; RefreshNotebookReading(); RefreshNotebookFeatureStatus();
            }
            var editor = RichEditor;
            // Rows follow every edit, but take the position from the editor itself in case one is out of date.
            var lines = NotebookTodo.Find(editor.Text);
            int found = lines.FindIndex(l => l.Line == item.Line && l.Text == item.Text);
            if (found < 0) found = lines.FindIndex(l => l.Text == item.Text);
            if (found < 0) { RefreshNotebookList(); return; }
            var line = lines[found];
            var start = editor.PositionAt(line.Index);
            // The line is a checklist row (marked by the row itself) or a text paragraph (marked by the band adorner).
            Block block = NotebookTodoBlockAt(start);
            var paragraph = block as Paragraph; var checklist = NotebookChecklist.ItemOf(block) != null ? (BlockUIContainer)block : null;
            var end = checklist != null ? checklist.ContentEnd : paragraph != null ? paragraph.ContentEnd.GetInsertionPosition(LogicalDirection.Backward) : editor.PositionAt(line.Index + line.Length);
            var row = notebookTodos.Contains(item) ? item : notebookTodos.FirstOrDefault(r => r.Note == item.Note && r.Line == line.Line && r.Text == line.Text) ?? item;
            // Measure before moving the caret: the editor scrolls a caret just inside the edge of the view, after which
            // the line would look visible although it hugs the bottom without context.
            bool settled = block != null && NotebookTodoLineVisible(block);
            locatingNotebookTodo = true;
            try
            {
                // The caret goes to the end of the item: after a text line typing continues it; on a row, Space ticks it.
                editor.CaretPosition = end;
                notebookTodoLocated = row; notebookTodoBlock = block;
                notebookTodoHighlight.Target = paragraph;
                editor.LocateChecklist(checklist);
                notebookTodoList.SelectedItem = row;
            }
            finally { locatingNotebookTodo = false; }
            if (notebookTodoList.SelectedItem != null) notebookTodoList.ScrollIntoView(notebookTodoList.SelectedItem);
            if (settled || block == null) return;
            ScrollNotebookTodoLine(block);
            // A document that has just opened is laid out later; place the line again once it is.
            editor.Dispatcher.BeginInvoke(new Action(delegate { if (notebookTodoBlock == block) ScrollNotebookTodoLine(block); }), DispatcherPriority.Loaded);
        }

        // The block a position belongs to: its paragraph, or the checklist row it rests on.
        private static Block NotebookTodoBlockAt(TextPointer position)
        {
            return position == null ? null : (Block)position.Paragraph ?? position.Parent as BlockUIContainer;
        }

        // Brings the located line back when it is not fully visible, e.g. after the page was scrolled away.
        private void RevealNotebookTodo()
        {
            var block = notebookTodoBlock;
            if (block != null && !NotebookTodoLineVisible(block)) ScrollNotebookTodoLine(block);
        }

        private bool NotebookTodoLineBounds(Block block, out double top, out double bottom)
        {
            top = bottom = 0; var editor = RichEditor;
            if (!notebookActive || notebookReading || !editor.IsVisible || !block.ContentStart.IsInSameDocument(editor.Document.ContentStart)) return false;
            editor.UpdateLayout();
            if (editor.ViewportHeight <= 0) return false;
            // A row measures itself once it is on screen; off screen, the text positions around it still place it.
            var row = NotebookChecklist.ItemOf(block);
            if (row != null && row.IsVisible && row.ActualHeight > 0 && editor.IsAncestorOf(row))
            {
                top = row.TranslatePoint(new Point(), editor).Y; bottom = top + row.ActualHeight;
                return true;
            }
            Rect first = block.ContentStart.GetCharacterRect(LogicalDirection.Forward), last = block.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            if (first.IsEmpty || last.IsEmpty) return false;
            top = Math.Min(first.Top, last.Top); bottom = Math.Max(first.Bottom, last.Bottom);
            return true;
        }

        private bool NotebookTodoLineVisible(Block block)
        {
            double top, bottom;
            return NotebookTodoLineBounds(block, out top, out bottom) && top >= 0 && bottom <= RichEditor.ViewportHeight;
        }

        // Puts the line a quarter down the view (at most 72 px), leaving a few lines of context above it.
        private void ScrollNotebookTodoLine(Block block)
        {
            double top, bottom; var editor = RichEditor;
            if (!NotebookTodoLineBounds(block, out top, out bottom)) return;
            editor.ScrollToVerticalOffset(Math.Max(0, editor.VerticalOffset + top - Math.Min(72, editor.ViewportHeight / 4)));
        }

        // Steps from the located item; without one, from the caret: the next item below it, else in the following
        // notebooks, wrapping around at the end of the list.
        private void CycleNotebookTodo(int direction)
        {
            if (!notebookActive || loadingHistory || historyLoadFailed || notebookTodos.Count == 0) return;
            var rows = notebookTodos.ToList(); int count = rows.Count;
            int current = notebookTodoLocated == null ? -1 : rows.IndexOf(notebookTodoLocated), target;
            if (current >= 0) target = (current + direction + count) % count;
            else
            {
                var note = ActiveNotebook; int rank = NotebookTodoRank(note);
                int caret = direction > 0 ? -1 : int.MaxValue;
                if (note != null && !notebookReading) caret = RichEditor.GetLineIndexFromCharacterIndex(RichEditor.CaretIndex);
                if (direction > 0) { target = rows.FindIndex(r => r.Note == note ? r.Line > caret : NotebookTodoRank(r.Note) > rank); if (target < 0) target = 0; }
                else { target = rows.FindLastIndex(r => r.Note == note ? r.Line < caret : NotebookTodoRank(r.Note) < rank); if (target < 0) target = count - 1; }
            }
            LocateNotebookTodo(rows[target], true);
        }

        private int NotebookTodoRank(NotebookEntry note) { return note == null ? -1 : note.Order ?? state.Notebooks.IndexOf(note); }
    }
}
