using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ClipboardPlusPlus
{
    // Display-only: quote paragraphs that follow each other read as one quote, so its bar goes on through the space between
    // them. The paragraphs keep their ordinary spacing in the document and its saved form.
    internal sealed class NotebookQuoteBar : Adorner
    {
        private static readonly Rect[] None = new Rect[0];
        private readonly RichTextBox editor;
        private Rect[] gaps = None;
        private Brush brush;
        private bool changed = true;
        private double vertical, horizontal, width, height, extent;
        internal Rect[] Gaps { get { return gaps.ToArray(); } }
        private NotebookQuoteBar(RichTextBox editor) : base(editor) { this.editor = editor; IsHitTestVisible = false; }

        internal static void Attach(RichTextBox editor)
        {
            NotebookQuoteBar bar = null; AdornerLayer layer = null;
            editor.Loaded += delegate
            {
                if (bar != null) return;
                layer = AdornerLayer.GetAdornerLayer(editor); if (layer == null) return;
                bar = new NotebookQuoteBar(editor); layer.Add(bar);
            };
            editor.Unloaded += delegate { if (bar != null) layer.Remove(bar); bar = null; layer = null; };
            editor.TextChanged += delegate { if (bar != null) bar.changed = true; };
            editor.LayoutUpdated += delegate { if (bar != null) bar.Refresh(); };
        }

        private void Refresh()
        {
            if (!editor.IsVisible || editor.ActualWidth <= 0 || editor.ActualHeight <= 0) { changed = true; Show(None); return; }
            // Layout passes elsewhere in the window leave the note where it was.
            if (!changed && vertical == editor.VerticalOffset && horizontal == editor.HorizontalOffset && width == editor.ActualWidth && height == editor.ActualHeight && extent == editor.ExtentHeight) return;
            // Only the blocks in view: it takes no longer in a long note, and asking for a place far below would lay out everything up to it.
            var first = editor.GetPositionFromPoint(new Point(editor.Padding.Left + 1, 0), true);
            var last = editor.GetPositionFromPoint(new Point(Math.Max(1, editor.ActualWidth - editor.Padding.Right - 18), editor.ActualHeight), true);
            if (first == null || last == null) return;
            var found = new List<Rect>(); var block = TopBlock(first);
            if (block != null && block.PreviousBlock != null) block = block.PreviousBlock;
            for (; block != null && block.ContentStart.CompareTo(last) <= 0; block = block.NextBlock)
            {
                if (!NotebookBlocks.IsQuote(block) || !NotebookBlocks.IsQuote(block.NextBlock)) continue;
                Paragraph upper = (Paragraph)block, lower = (Paragraph)block.NextBlock;
                Rect above = upper.ContentEnd.GetCharacterRect(LogicalDirection.Backward), below = lower.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                double left = BarLeft(lower); if (double.IsNaN(left)) left = BarLeft(upper);
                if (above.IsEmpty || below.IsEmpty || double.IsNaN(left) || below.Top < above.Bottom) continue;
                found.Add(new Rect(left, above.Bottom, upper.BorderThickness.Left, below.Top - above.Bottom)); brush = upper.BorderBrush;
            }
            changed = false; vertical = editor.VerticalOffset; horizontal = editor.HorizontalOffset; width = editor.ActualWidth; height = editor.ActualHeight; extent = editor.ExtentHeight;
            Show(found.ToArray());
        }

        private Block TopBlock(TextPointer position)
        {
            for (var node = position.Parent as FrameworkContentElement; node != null; node = node.Parent as FrameworkContentElement)
                if (node.Parent == editor.Document) return node as Block;
            return editor.Document.Blocks.FirstBlock;
        }

        // Where a paragraph's bar starts, told by its first line; centred and right-aligned lines do not tell.
        private static double BarLeft(Paragraph paragraph)
        {
            if (paragraph.TextAlignment == TextAlignment.Center || paragraph.TextAlignment == TextAlignment.Right) return double.NaN;
            var start = paragraph.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            return start.IsEmpty ? double.NaN : start.Left - paragraph.TextIndent - paragraph.Padding.Left - paragraph.BorderThickness.Left;
        }

        private void Show(Rect[] next) { if (next.Length + gaps.Length > 0 && !next.SequenceEqual(gaps)) { gaps = next; InvalidateVisual(); } }

        protected override void OnRender(DrawingContext drawing)
        {
            if (gaps.Length == 0) return;
            var source = PresentationSource.FromVisual(editor);
            double scale = source == null || source.CompositionTarget == null ? 1 : source.CompositionTarget.TransformToDevice.M11;
            drawing.PushClip(new RectangleGeometry(new Rect(0, 0, editor.ActualWidth, editor.ActualHeight)));
            foreach (var gap in gaps)
            {
                drawing.DrawRectangle(brush, null, gap);
                // A bar ends and the gap begins inside one row of pixels, which would leave a faint line between them. Only whole
                // pixels across go over it: drawn twice, the bar's soft edges would darken there.
                double left = Math.Ceiling(gap.Left * scale - .01) / scale, right = Math.Floor(gap.Right * scale + .01) / scale;
                if (right > left) drawing.DrawRectangle(brush, null, new Rect(left, gap.Top - 1, right - left, gap.Height + 2));
            }
            drawing.Pop();
        }
    }
}
