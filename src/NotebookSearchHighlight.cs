using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ClipboardPlusPlus
{
    // Search marks belong to the view, never to the FlowDocument or its undo/clipboard data.
    internal sealed class NotebookSearchHighlight : Adorner
    {
        private readonly RichTextBox editor;
        private readonly Brush mark = new SolidColorBrush(Color.FromArgb(120, 250, 200, 65));
        private string query = "", text = "";
        private SearchPattern pattern = new SearchPattern("", false);
        private List<SearchHit> regexHits = new List<SearchHit>();
        private bool textDirty = true, geometryDirty = true;
        private Rect[] rectangles = new Rect[0];
        private double vertical = -1, horizontal = -1, width = -1, height = -1, extent = -1;
        internal int MatchCount { get; private set; }
        internal Rect[] VisibleRectangles { get { return rectangles.ToArray(); } }
        internal string Query
        {
            get { return query; }
            set
            {
                Pattern = new SearchPattern(value, false);
            }
        }
        internal SearchPattern Pattern
        {
            get { return pattern; }
            set
            {
                if (value == null) value = new SearchPattern("", false);
                string next = value.IsRegex ? value.Query : value.Query.Replace("\r\n", "\n").Replace("\n", "\r\n");
                if (pattern.IsRegex == value.IsRegex && query == next && pattern.Error == value.Error) { pattern = value; return; }
                pattern = value;
                query = next; textDirty = geometryDirty = true;
                if (query.Length == 0) { MatchCount = 0; rectangles = new Rect[0]; InvalidateVisual(); }
            }
        }
        private NotebookSearchHighlight(RichTextBox editor) : base(editor)
        { this.editor = editor; IsHitTestVisible = false; mark.Freeze(); }

        internal static NotebookSearchHighlight Attach(RichTextBox editor, TextBox search = null)
        {
            var highlight = new NotebookSearchHighlight(editor);
            AdornerLayer attached = null;
            Action update = delegate { highlight.Pattern = HighlightedText.GetPattern(search) ?? new SearchPattern(search.Text, false); };
            TextChangedEventHandler changed = delegate { update(); };
            RoutedEventHandler modeChanged = delegate { update(); };
            editor.Loaded += delegate
            {
                if (attached != null) return;
                if (search != null) { update(); search.TextChanged += changed; search.AddHandler(HighlightedText.PatternChangedEvent, modeChanged); }
                attached = AdornerLayer.GetAdornerLayer(editor);
                if (attached != null) attached.Add(highlight);
                highlight.geometryDirty = true;
            };
            editor.Unloaded += delegate { if (attached != null) attached.Remove(highlight); attached = null; if (search != null) { search.TextChanged -= changed; search.RemoveHandler(HighlightedText.PatternChangedEvent, modeChanged); } };
            editor.TextChanged += delegate { highlight.textDirty = highlight.geometryDirty = true; };
            editor.LayoutUpdated += delegate { if (attached != null && editor.IsVisible) highlight.Refresh(); };
            return highlight;
        }

        internal void Refresh()
        {
            if (pattern.Error != null)
            {
                MatchCount = 0;
                if (rectangles.Length > 0) { rectangles = new Rect[0]; InvalidateVisual(); }
                return;
            }
            if (query.Length == 0) return;
            if (textDirty)
            {
                text = new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd).Text;
                MatchCount = 0;
                if (pattern.IsRegex) { regexHits = pattern.FindAll(text); MatchCount = regexHits.Count; }
                else for (int i = text.IndexOf(query, StringComparison.OrdinalIgnoreCase); i >= 0;
                    i = text.IndexOf(query, i + query.Length, StringComparison.OrdinalIgnoreCase)) MatchCount++;
                textDirty = false; geometryDirty = true;
            }
            if (vertical != editor.VerticalOffset || horizontal != editor.HorizontalOffset || width != editor.ActualWidth ||
                height != editor.ActualHeight || extent != editor.ExtentHeight) geometryDirty = true;
            if (!geometryDirty || !editor.IsVisible || editor.ActualHeight <= 0 || editor.ActualWidth <= 0) return;
            var first = editor.GetPositionFromPoint(new Point(editor.Padding.Left + 1, 0), true);
            var last = editor.GetPositionFromPoint(new Point(Math.Max(1, editor.ActualWidth - editor.Padding.Right - 18), editor.ActualHeight), true);
            if (first == null || last == null) return;
            first = first.GetLineStartPosition(0) ?? first;
            last = last.GetLineStartPosition(1) ?? editor.Document.ContentEnd;
            if (first.CompareTo(last) > 0) return;
            int firstIndex = new TextRange(editor.Document.ContentStart, first).Text.Length;
            int lastIndex = new TextRange(editor.Document.ContentStart, last).Text.Length;
            var next = new List<Rect>();
            if (MatchCount > 0)
            {
                if (pattern.IsRegex)
                {
                    foreach (var hit in regexHits)
                    {
                        if (hit.Index >= lastIndex) break;
                        if (hit.Index + hit.Length <= firstIndex) continue;
                        var start = hit.Index < firstIndex ? first : PositionAt(hit.Index, first, firstIndex, last, lastIndex);
                        var end = hit.Index + hit.Length > lastIndex ? last : PositionAt(hit.Index + hit.Length, first, firstIndex, last, lastIndex);
                        AddRectangles(next, start, end);
                    }
                }
                else for (int index = text.IndexOf(query, Math.Max(0, firstIndex - query.Length + 1), StringComparison.OrdinalIgnoreCase);
                    index >= 0 && index < lastIndex; index = text.IndexOf(query, index + query.Length, StringComparison.OrdinalIgnoreCase))
                {
                    // A long query can begin above the viewport and continue far below it.
                    // Only walk glyphs that can actually be drawn.
                    var start = index < firstIndex ? first : PositionAt(index, first, firstIndex, last, lastIndex);
                    var end = index + query.Length > lastIndex ? last : PositionAt(index + query.Length, first, firstIndex, last, lastIndex);
                    AddRectangles(next, start, end);
                }
            }
            rectangles = next.ToArray(); geometryDirty = false;
            vertical = editor.VerticalOffset; horizontal = editor.HorizontalOffset;
            width = editor.ActualWidth; height = editor.ActualHeight; extent = editor.ExtentHeight;
            InvalidateVisual();
        }

        private TextPointer PositionAt(int index, TextPointer first, int firstIndex, TextPointer last, int lastIndex)
        {
            // Map only the visible slice. Repeated full-document prefix scans per hit make common
            // one-letter queries expensive in long notes.
            var origin = index < firstIndex ? editor.Document.ContentStart : first;
            int originIndex = index < firstIndex ? 0 : firstIndex;
            var limit = index > lastIndex ? editor.Document.ContentEnd : last;
            int low = 0, high = origin.GetOffsetToPosition(limit);
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                var pointer = origin.GetPositionAtOffset(mid, LogicalDirection.Forward);
                if (originIndex + new TextRange(origin, pointer).Text.Length < index) low = mid + 1;
                else high = mid;
            }
            return origin.GetPositionAtOffset(low, LogicalDirection.Forward).GetInsertionPosition(LogicalDirection.Forward) ?? limit;
        }

        private void AddRectangles(List<Rect> found, TextPointer start, TextPointer end)
        {
            var clip = new Rect(0, 0, Math.Max(0, editor.ActualWidth - 16), editor.ActualHeight);
            for (var p = start; p != null && p.CompareTo(end) < 0; )
            {
                var next = p.GetNextInsertionPosition(LogicalDirection.Forward);
                if (next == null) break;
                if (next.CompareTo(end) > 0) next = end;
                Rect left = p.GetCharacterRect(LogicalDirection.Forward), right = next.GetCharacterRect(LogicalDirection.Backward);
                if (!left.IsEmpty && !right.IsEmpty && Math.Abs(left.Top - right.Top) < Math.Max(left.Height, right.Height) / 2)
                {
                    var rect = new Rect(Math.Min(left.X, right.X), Math.Min(left.Y, right.Y), Math.Abs(right.X - left.X), Math.Max(left.Bottom, right.Bottom) - Math.Min(left.Y, right.Y));
                    rect.Intersect(clip);
                    if (!rect.IsEmpty && rect.Width > 0 && rect.Height > 0)
                    {
                        int previous = found.Count - 1;
                        if (previous >= 0 && Math.Abs(found[previous].Top - rect.Top) < .5 && Math.Abs(found[previous].Height - rect.Height) < .5 && Math.Abs(found[previous].Right - rect.Left) < 1)
                        { var joined = found[previous]; joined.Union(rect); found[previous] = joined; }
                        else found.Add(rect);
                    }
                }
                p = next;
            }
        }

        protected override void OnRender(DrawingContext drawing)
        {
            foreach (var rect in rectangles) drawing.DrawRectangle(mark, null, rect);
        }
    }
}
