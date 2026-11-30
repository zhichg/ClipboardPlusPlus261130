using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ClipboardPlusPlus
{
    // Display-only outlines: images remain ordinary images in the document, RTF and Markdown.
    internal sealed class NotebookImageOutline : Adorner
    {
        private readonly RichTextBox editor;
        private Image[] images = new Image[0];
        private Rect[] rectangles = new Rect[0];
        private bool scan = true;
        private readonly Pen pen = new Pen(new SolidColorBrush(Color.FromRgb(186, 199, 190)), 1);
        private NotebookImageOutline(RichTextBox editor) : base(editor) { this.editor = editor; IsHitTestVisible = false; pen.Freeze(); }
        internal static void Attach(RichTextBox editor)
        {
            NotebookImageOutline adornment = null;
            Action install = delegate
            {
                var layer = AdornerLayer.GetAdornerLayer(editor); if (layer == null || adornment != null) return;
                adornment = new NotebookImageOutline(editor); layer.Add(adornment);
            };
            editor.Loaded += delegate { install(); };
            editor.Unloaded += delegate
            {
                if (adornment == null) return;
                var layer = AdornerLayer.GetAdornerLayer(editor); if (layer != null) layer.Remove(adornment); adornment = null;
            };
            editor.TextChanged += delegate { if (adornment != null) adornment.scan = true; };
            editor.LayoutUpdated += delegate { if (adornment != null && editor.IsVisible) adornment.Refresh(); };
        }
        private void Refresh()
        {
            if (scan)
            {
                var found = new List<Image>();
                for (var pointer = editor.Document.ContentStart; pointer != null && pointer.CompareTo(editor.Document.ContentEnd) < 0; pointer = pointer.GetNextContextPosition(LogicalDirection.Forward))
                    if (pointer.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.EmbeddedElement && pointer.GetAdjacentElement(LogicalDirection.Forward) is Image) found.Add((Image)pointer.GetAdjacentElement(LogicalDirection.Forward));
                images = found.ToArray(); scan = false;
            }
            var positions = new List<Rect>();
            foreach (var image in images)
            {
                if (!image.IsVisible || image.ActualWidth <= 0 || image.ActualHeight <= 0) continue;
                try { var point = image.TranslatePoint(new Point(), editor); positions.Add(new Rect(point.X - .5, point.Y - .5, image.ActualWidth + 1, image.ActualHeight + 1)); }
                catch (InvalidOperationException) { scan = true; }
            }
            var next = positions.ToArray();
            if (!next.SequenceEqual(rectangles)) { rectangles = next; InvalidateVisual(); }
        }
        protected override void OnRender(DrawingContext dc)
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, editor.ActualWidth, editor.ActualHeight)));
            foreach (var rect in rectangles) dc.DrawRectangle(null, pen, rect);
            dc.Pop();
        }
    }
}
