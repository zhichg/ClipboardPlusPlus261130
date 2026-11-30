using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Xml;

namespace ClipboardPlusPlus
{
    internal enum NotebookChecklistAction { Toggle, Select, Commit, Cancel }

    internal sealed class NotebookChecklistEventArgs : RoutedEventArgs
    {
        internal NotebookChecklistEventArgs(NotebookChecklistAction action, string text = null, bool addNext = false, bool keepTyping = false) : base(NotebookChecklistItem.ActionEvent)
        { Action = action; Text = text; AddNext = addNext; KeepTyping = keepTyping; }
        internal NotebookChecklistAction Action { get; private set; }
        internal string Text { get; private set; }
        internal bool AddNext { get; private set; }
        // The edit box still had the keyboard (Enter or Esc, not a click elsewhere): typing goes on in the note.
        internal bool KeepTyping { get; private set; }
        protected override void InvokeEventHandler(Delegate handler, object target) { ((EventHandler<NotebookChecklistEventArgs>)handler)(target, this); }
    }

    // One checklist row of a rich notebook, hosted by a BlockUIContainer. It keeps only Text and IsDone: WPF's undo
    // copies a removed row with XamlWriter, and the editor replaces the row for every change instead of changing it
    // in place. Gestures are reported to the editor as routed events; the row itself only draws its state.
    public sealed class NotebookChecklistItem : FrameworkElement
    {
        internal static readonly RoutedEvent ActionEvent = EventManager.RegisterRoutedEvent("ChecklistAction", RoutingStrategy.Bubble, typeof(EventHandler<NotebookChecklistEventArgs>), typeof(NotebookChecklistItem));
        internal static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(typeof(NotebookChecklistItem),
            new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure, (d, e) => ((NotebookChecklistItem)d).Restyle()));
        internal static readonly Brush Ink = Theme.Brush("#382C23"), DoneInk = Theme.Brush("#74685C"), HintInk = Theme.Brush("#74685C");
        private static readonly Brush HoverBand = Freeze(new SolidColorBrush(Color.FromArgb(15, 70, 48, 24))), SelectedBand = Freeze(new SolidColorBrush(Color.FromArgb(204, 247, 230, 218))),
            LocatedBand = Freeze(new SolidColorBrush(Color.FromArgb(104, 239, 205, 184))), SelectedLine = Theme.Brush(Theme.AccentLine), Accent = Theme.Brush(Theme.Accent),
            SearchMark = Freeze(new SolidColorBrush(Color.FromArgb(120, 250, 200, 65)));
        private static readonly TextDecorationCollection Strike = FreezeDecorations();
        private readonly Grid root = new Grid();
        private readonly Border band = new Border { BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 2) };
        private readonly Rectangle bar = new Rectangle { Width = 3, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 2), Fill = Accent, Visibility = Visibility.Collapsed };
        private readonly NotebookCheckMark check = new NotebookCheckMark { VerticalAlignment = VerticalAlignment.Top };
        private readonly TextBlock text = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Top };
        private readonly TextBlock hint = new TextBlock { Text = "双击编辑 · 右键更多", Foreground = HintInk, FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"), FontSize = 11.5, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
        private readonly TextBox editor = new TextBox { AcceptsReturn = false, TextWrapping = TextWrapping.Wrap, MaxLength = 5000, BorderThickness = new Thickness(1), BorderBrush = Accent, Background = Theme.Brush(Theme.Sheet), Padding = new Thickness(5, 1, 5, 1), Visibility = Visibility.Collapsed };
        private readonly TextBlock editHint = new TextBlock { Text = "Enter 保存并在下方新增 · Esc 取消 · 点别处自动保存", Foreground = HintInk, FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"), FontSize = 11.5, Margin = new Thickness(0, 5, 0, 1), Visibility = Visibility.Collapsed };
        private bool hovered, selected, located, editing, startEditing;
        private SearchPattern pattern;

        static NotebookChecklistItem()
        {
            FocusableProperty.OverrideMetadata(typeof(NotebookChecklistItem), new FrameworkPropertyMetadata(false));
        }

        public NotebookChecklistItem()
        {
            var content = new Grid();
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.ColumnDefinitions.Add(new ColumnDefinition());
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(text, 1); Grid.SetColumn(editor, 1); Grid.SetColumn(hint, 2); Grid.SetRow(editHint, 1); Grid.SetColumn(editHint, 1);
            content.Children.Add(check); content.Children.Add(text); content.Children.Add(editor); content.Children.Add(hint); content.Children.Add(editHint);
            band.Child = content;
            // The row's own language keeps Chinese glyph fallback; its container carries the save marker.
            root.Language = XmlLanguage.GetLanguage("zh-CN"); root.Background = Brushes.Transparent;
            root.Children.Add(band); root.Children.Add(bar);
            AddVisualChild(root);
            editor.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                // IME composition keys arrive as ImeProcessed, so Enter here always means the finished text.
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; Finish(true, true); }
                else if (e.Key == Key.Escape) { e.Handled = true; Finish(false, false); }
            };
            editor.LostKeyboardFocus += delegate { Finish(true, false); };
            // Formatting shortcuts would otherwise bubble to the notebook and format its selection.
            foreach (var command in new ICommand[] { EditingCommands.ToggleBold, EditingCommands.ToggleItalic, EditingCommands.ToggleUnderline })
                editor.CommandBindings.Add(new CommandBinding(command, (s, e) => e.Handled = true, (s, e) => { e.CanExecute = false; e.Handled = true; }));
            Loaded += delegate
            {
                var host = Host; pattern = host == null ? null : host.ChecklistPattern;
                Restyle(); RefreshText(); UpdateVisual();
                if (startEditing) { startEditing = false; BeginEdit(); }
            };
            Restyle(); RefreshText(); UpdateVisual();
        }

        private string itemText;
        private bool done;
        // Set once by whoever creates the row (the editor, or XAML reading an undo record); the row then draws itself.
        public string Text { get { return itemText; } set { itemText = value; RefreshText(); } }
        public bool IsDone { get { return done; } set { done = value; RefreshText(); UpdateVisual(); } }
        internal bool IsEditing { get { return editing; } }
        // Set on a new row that took an empty line's place, so discarding it gives the line back. Not saved.
        internal bool ReplacedEmptyParagraph { get; set; }
        internal bool IsSelectedRow { get { return selected; } }
        internal bool IsLocatedRow { get { return located; } }
        internal string Line { get { return NotebookChecklist.Line(IsDone, Text); } }
        internal Border Band { get { return band; } }
        internal TextBox EditBox { get { return editor; } }
        internal double CheckSize { get { return check.Width; } }
        internal Brush TextBrush { get { return text.Foreground; } }
        internal bool Struck { get { return text.TextDecorations != null && text.TextDecorations.Count > 0; } }
        internal bool HintShown { get { return hint.Visibility == Visibility.Visible; } }
        internal int HighlightCount { get { return text.Inlines.OfType<Run>().Count(r => r.Background != null); } }

        private NotebookEditor Host
        {
            get
            {
                DependencyObject node = this;
                while (node != null && !(node is NotebookEditor)) node = node is Visual ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
                return node as NotebookEditor;
            }
        }
        // Rows in read-only views (previews, folded reading, other windows) only display their state.
        internal bool Interactive { get { var host = Host; return host != null && !host.IsReadOnly; } }

        internal void SetSelected(bool value) { if (selected == value) return; selected = value; UpdateVisual(); }
        internal void SetLocated(bool value) { if (located == value) return; located = value; UpdateVisual(); }
        internal void Highlight(SearchPattern value) { if (ReferenceEquals(pattern, value)) return; pattern = value; RefreshText(); }
        internal void StartEditing() { if (IsLoaded) BeginEdit(); else startEditing = true; }
        // Saves what the edit box holds, as leaving it would; used before the note is saved and replaced.
        internal void FinishEdit() { startEditing = false; Finish(true, false); }

        protected override int VisualChildrenCount { get { return 1; } }
        protected override Visual GetVisualChild(int index) { return root; }
        protected override Size MeasureOverride(Size available) { root.Measure(available); return root.DesiredSize; }
        protected override Size ArrangeOverride(Size final) { root.Arrange(new Rect(final)); return final; }

        protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); hovered = true; UpdateVisual(); }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); hovered = false; UpdateVisual(); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (editing || !Interactive) return;
            e.Handled = true;
            // The whole gutter around the circle toggles, so a slightly missed click still lands.
            if (e.GetPosition(this).X <= check.TranslatePoint(new Point(check.ActualWidth, 0), this).X + 4) { Raise(new NotebookChecklistEventArgs(NotebookChecklistAction.Toggle)); return; }
            if (e.ClickCount >= 2) { BeginEdit(); return; }
            Raise(new NotebookChecklistEventArgs(NotebookChecklistAction.Select));
        }
        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonDown(e);
            // Select the row so the menu that opens next acts on it; the notebook's context menu handler shows it.
            if (!editing && Interactive) Raise(new NotebookChecklistEventArgs(NotebookChecklistAction.Select));
        }

        private void Raise(NotebookChecklistEventArgs args) { RaiseEvent(args); }

        private void BeginEdit()
        {
            if (editing || !Interactive) return;
            editing = true; editor.Text = Text ?? ""; UpdateVisual();
            BringIntoView();
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (!editing) return;
                editor.Focus(); Keyboard.Focus(editor); editor.CaretIndex = editor.Text.Length;
            }), DispatcherPriority.Input);
        }

        private void Finish(bool commit, bool addNext)
        {
            if (!editing) return;
            // Read before the box is hidden: hiding it can already move the keyboard away.
            bool typing = editor.IsKeyboardFocusWithin;
            editing = false; string value = editor.Text; UpdateVisual();
            Raise(new NotebookChecklistEventArgs(commit ? NotebookChecklistAction.Commit : NotebookChecklistAction.Cancel, value, addNext, typing));
        }

        // Sizes follow the notebook's font size so a whole-note size change scales the circle with the text.
        private void Restyle()
        {
            double size = (double)GetValue(FontSizeProperty), circle = Math.Max(10, Math.Round(size * 16 / 14));
            double line = Math.Ceiling(size * Math.Max(1, text.FontFamily.LineSpacing));
            check.Width = check.Height = circle;
            check.Margin = new Thickness(0, Math.Max(0, Math.Round((line - circle) / 2)), Math.Round(size * 9 / 14), 0);
            band.Padding = new Thickness(3, Math.Round(size * 3 / 14), 8, Math.Round(size * 3 / 14));
            editor.MinHeight = line + 4; editor.Margin = new Thickness(0, -3, 0, -2);
            hint.Margin = new Thickness(14, Math.Max(0, (line - 16) / 2), 0, 0);
        }

        private void RefreshText()
        {
            string value = Text ?? ""; text.Inlines.Clear();
            var hits = pattern == null || pattern.IsEmpty || pattern.Error != null ? new List<SearchHit>() : pattern.FindAll(value);
            int at = 0;
            foreach (var hit in hits)
            {
                if (hit.Index < at || hit.Length <= 0) continue;
                if (hit.Index > at) text.Inlines.Add(new Run(value.Substring(at, hit.Index - at)));
                text.Inlines.Add(new Run(value.Substring(hit.Index, hit.Length)) { Background = SearchMark });
                at = hit.Index + hit.Length;
            }
            if (at < value.Length || value.Length == 0) text.Inlines.Add(new Run(value.Substring(Math.Min(at, value.Length))));
            // Named on the inner grid: anything set on the row itself would be copied into undo records.
            System.Windows.Automation.AutomationProperties.SetName(root, (IsDone ? "已完成：" : "未完成：") + value);
        }

        private void UpdateVisual()
        {
            bool interactive = Interactive, hover = hovered && interactive && !editing;
            text.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
            editor.Visibility = editHint.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
            hint.Visibility = hover && !located ? Visibility.Visible : Visibility.Collapsed;
            band.Background = located ? LocatedBand : selected && !editing ? SelectedBand : hover ? HoverBand : Brushes.Transparent;
            band.BorderBrush = selected && !located && !editing ? SelectedLine : Brushes.Transparent;
            band.CornerRadius = new CornerRadius(located ? 0 : 5);
            bar.Visibility = located ? Visibility.Visible : Visibility.Collapsed;
            check.Done = IsDone; check.Hover = hover; check.Cursor = interactive ? Cursors.Hand : null; check.InvalidateVisual();
            text.Foreground = IsDone ? DoneInk : Ink; text.TextDecorations = IsDone ? Strike : null;
        }

        private static Brush Freeze(SolidColorBrush brush) { brush.Freeze(); return brush; }
        private static TextDecorationCollection FreezeDecorations()
        {
            var pen = new Pen(Theme.Brush("#A89C8D"), 1); pen.Freeze();
            var decorations = new TextDecorationCollection { new TextDecoration(TextDecorationLocation.Strikethrough, pen, 0, TextDecorationUnit.FontRecommended, TextDecorationUnit.FontRecommended) };
            decorations.Freeze(); return decorations;
        }
    }

    // The circle: an open ring, or a filled accent disc with a white check once done.
    internal sealed class NotebookCheckMark : FrameworkElement
    {
        private static readonly Brush Ring = Theme.Brush(Theme.Glyph), Accent = Theme.Brush(Theme.Accent), RingFill = Theme.Brush("#F7E6DA");
        internal bool Done, Hover;
        protected override void OnRender(DrawingContext drawing)
        {
            double size = Math.Min(ActualWidth, ActualHeight); if (size <= 0) return;
            var center = new Point(ActualWidth / 2, ActualHeight / 2); double radius = size / 2;
            drawing.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
            if (Done)
            {
                drawing.DrawEllipse(Accent, null, center, radius, radius);
                double unit = size / 16, x = center.X - 5 * unit, y = center.Y - 5 * unit;
                var geometry = new StreamGeometry();
                using (var context = geometry.Open())
                {
                    context.BeginFigure(new Point(x + 2.2 * unit, y + 5.2 * unit), false, false);
                    context.LineTo(new Point(x + 4.1 * unit, y + 7.1 * unit), true, true);
                    context.LineTo(new Point(x + 7.9 * unit, y + 3.1 * unit), true, true);
                }
                var pen = new Pen(Brushes.White, Math.Max(1.2, 1.6 * unit)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                drawing.DrawGeometry(null, pen, geometry);
                return;
            }
            double stroke = Math.Max(1, 1.5 * size / 16);
            drawing.DrawEllipse(Hover ? RingFill : null, new Pen(Hover ? Accent : Ring, stroke), center, radius - stroke / 2, radius - stroke / 2);
        }
    }

    // Rows live in the document as BlockUIContainers. Files and the clipboard keep them as paragraphs of their plain
    // line ("○ text" / "◉ text") marked with a private language tag, and loading turns those back into rows.
    internal static class NotebookChecklist
    {
        internal const string MarkerTag = "x-cbpp-todo";
        internal static readonly XmlLanguage Marker = XmlLanguage.GetLanguage(MarkerTag);
        private const string XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml/presentation", XmlNamespace = "http://www.w3.org/XML/1998/namespace";

        internal static string Line(bool done, string text) { return (done ? "◉ " : "○ ") + (text ?? ""); }
        internal static string Line(BlockUIContainer block) { var item = ItemOf(block); return item == null ? " " : item.Line; }
        internal static NotebookChecklistItem ItemOf(Block block) { var container = block as BlockUIContainer; return container == null ? null : container.Child as NotebookChecklistItem; }
        internal static string Clean(string text) { return (text ?? "").Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Trim(); }

        // A row takes the face and size the body text beside it sets, so it matches a note written in another font or
        // after a whole-note size change; headings are skipped so a row under a title is not title-sized. Only values
        // set on that text are copied: the rest follows the notebook's defaults, like the text itself.
        internal static BlockUIContainer Create(string text, bool done, Block like = null)
        {
            var block = new BlockUIContainer(new NotebookChecklistItem { Text = Clean(text), IsDone = done }) { Language = Marker, Margin = new Thickness(0) };
            CopyLocal(BodyBlock(like), block, TextElement.FontFamilyProperty, TextElement.FontSizeProperty);
            return block;
        }
        private static void CopyLocal(DependencyObject from, DependencyObject to, params DependencyProperty[] properties)
        {
            if (from == null) return;
            foreach (var property in properties) { var value = from.ReadLocalValue(property); if (value != DependencyProperty.UnsetValue) to.SetValue(property, value); }
        }

        // An ordinary line opened beside rows (ending a list, typing next to a row, a row turned back into text) is
        // formatted like the body text around it, as pressing Enter at the end of that text would: same face, size,
        // colour, first-line indent, alignment and line height.
        private static readonly DependencyProperty[] LineFormat = { TextElement.FontFamilyProperty, TextElement.FontSizeProperty, TextElement.ForegroundProperty,
            Paragraph.TextIndentProperty, Block.TextAlignmentProperty, Block.LineHeightProperty };
        internal static Paragraph BodyParagraph(Block near, Inline content = null)
        {
            var paragraph = content == null ? new Paragraph() : new Paragraph(content);
            CopyLocal(BodyText(near), paragraph, LineFormat);
            return paragraph;
        }
        // The nearest body paragraph before the block, then after it; with none, a row, which carries its body's face and size.
        // Headings and code blocks are not body text.
        private static Block BodyText(Block near)
        {
            if (near == null) return null;
            for (var block = near.PreviousBlock; block != null; block = block.PreviousBlock) if (IsBody(block)) return block;
            for (var block = near.NextBlock; block != null; block = block.NextBlock) if (IsBody(block)) return block;
            return IsHeading(near) || NotebookBlocks.IsCode(near) || near is Table || near is List ? null : near;
        }
        private static bool IsBody(Block block) { return block is Paragraph && !IsHeading(block) && !NotebookBlocks.IsCode(block); }
        private static bool IsHeading(Block block) { return NotebookBlocks.IsHeading(block); }
        private static Block BodyBlock(Block near)
        {
            if (near == null || !IsHeading(near)) return near;
            for (var block = near.NextBlock; block != null; block = block.NextBlock) if (!IsHeading(block)) return block;
            for (var block = near.PreviousBlock; block != null; block = block.PreviousBlock) if (!IsHeading(block)) return block;
            return null;
        }

        // Rows in document order, nested ones included.
        internal static int Scans;
        internal static List<BlockUIContainer> Blocks(FlowDocument document)
        {
            Scans++;
            var found = new List<BlockUIContainer>(); Walk(document.Blocks, found, null); return found;
        }
        private static void Walk(BlockCollection blocks, List<BlockUIContainer> rows, List<Paragraph> paragraphs)
        {
            foreach (var block in blocks)
            {
                var container = block as BlockUIContainer;
                if (container != null) { if (rows != null && container.Child is NotebookChecklistItem) rows.Add(container); continue; }
                var paragraph = block as Paragraph;
                if (paragraph != null) { if (paragraphs != null) paragraphs.Add(paragraph); continue; }
                var section = block as Section; if (section != null) { Walk(section.Blocks, rows, paragraphs); continue; }
                var list = block as List; if (list != null) { foreach (var item in list.ListItems) Walk(item.Blocks, rows, paragraphs); continue; }
                var table = block as Table;
                if (table != null) foreach (var group in table.RowGroups) foreach (var row in group.Rows) foreach (var cell in row.Cells) Walk(cell.Blocks, rows, paragraphs);
            }
        }
        // Rows whose element lies inside the range; a range edge inside a row leaves that row out.
        internal static List<BlockUIContainer> Blocks(TextPointer start, TextPointer end)
        {
            var document = start.DocumentStart.Parent as FlowDocument;
            return document == null ? new List<BlockUIContainer>() : Blocks(document).Where(b => start.CompareTo(b.ContentStart) <= 0 && b.ContentEnd.CompareTo(end) <= 0).ToList();
        }

        // Plain text with each row's placeholder space replaced by its line: the text search, the unfinished-item list,
        // titles and TXT export read. Splitting at the row boundaries keeps WPF's own line breaks exactly.
        internal static string RangeText(TextPointer start, TextPointer end, List<BlockUIContainer> rows)
        {
            if (rows.Count == 0) return new TextRange(start, end).Text;
            var text = new StringBuilder(); var from = start;
            foreach (var block in rows)
            {
                text.Append(new TextRange(from, block.ContentStart).Text).Append(Line(block));
                from = block.ContentEnd;
            }
            return text.Append(new TextRange(from, end).Text).ToString();
        }

        internal static bool IsMarker(Block block) { return block.Language != null && string.Equals(block.Language.IetfLanguageTag, MarkerTag, StringComparison.OrdinalIgnoreCase); }
        internal static List<Paragraph> Paragraphs(FlowDocument document) { var found = new List<Paragraph>(); Walk(document.Blocks, null, found); return found; }

        // Turns saved row paragraphs back into rows. Runs on loaded documents before they are shown.
        internal static int Restore(FlowDocument document)
        {
            int restored = 0;
            foreach (var paragraph in Paragraphs(document).Where(IsMarker))
            {
                string line = new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text;
                bool done = line.StartsWith("◉ ", StringComparison.Ordinal);
                string value = done || line.StartsWith("○ ", StringComparison.Ordinal) ? line.Substring(2) : line;
                var block = Create(value, done, paragraph);
                paragraph.SiblingBlocks.InsertAfter(paragraph, block); paragraph.SiblingBlocks.Remove(paragraph);
                restored++;
            }
            return restored;
        }

        // Saves a range in a file or clipboard format with each row written as its marked paragraph.
        internal static byte[] Save(TextRange range, string format)
        {
            var lines = Blocks(range.Start, range.End).Select(Line).ToList();
            if (lines.Count == 0) return Raw(range, format);
            if (format == DataFormats.XamlPackage) return FillPackage(Raw(range, format), lines);
            if (format == DataFormats.Xaml) return FillXaml(Raw(range, format), lines);
            if (format == DataFormats.Rtf)
            {
                // RTF has no rows: go through the filled package so they arrive as their text lines.
                var document = new FlowDocument();
                using (var stream = new MemoryStream(FillPackage(Raw(range, DataFormats.XamlPackage), lines)))
                    new TextRange(document.ContentStart, document.ContentEnd).Load(stream, DataFormats.XamlPackage);
                return Raw(new TextRange(document.ContentStart, document.ContentEnd), DataFormats.Rtf);
            }
            return Raw(range, format);
        }
        private static byte[] Raw(TextRange range, string format) { using (var stream = new MemoryStream()) { range.Save(stream, format); return stream.ToArray(); } }

        private static byte[] FillPackage(byte[] bytes, IList<string> lines)
        {
            using (var stream = new MemoryStream())
            {
                stream.Write(bytes, 0, bytes.Length); stream.Position = 0;
                bool filled;
                using (var package = Package.Open(stream, FileMode.Open, FileAccess.ReadWrite))
                {
                    var part = package.GetParts().FirstOrDefault(p => p.ContentType.IndexOf("xaml+xml", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (part == null) return bytes;
                    var xml = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
                    using (var source = part.GetStream(FileMode.Open, FileAccess.Read)) xml.Load(source);
                    filled = Fill(xml, lines);
                    if (filled) using (var target = part.GetStream(FileMode.Create, FileAccess.Write)) xml.Save(target);
                }
                return filled ? stream.ToArray() : bytes;
            }
        }

        private static byte[] FillXaml(byte[] bytes, IList<string> lines)
        {
            var xml = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
            using (var source = new MemoryStream(bytes)) xml.Load(source);
            if (!Fill(xml, lines)) return bytes;
            using (var target = new MemoryStream())
            {
                using (var writer = XmlWriter.Create(target, new XmlWriterSettings { OmitXmlDeclaration = true, Encoding = new UTF8Encoding(false) })) xml.Save(writer);
                return target.ToArray();
            }
        }

        // The k-th marked placeholder paragraph receives the k-th row's line.
        private static bool Fill(XmlDocument xml, IList<string> lines)
        {
            var placeholders = xml.GetElementsByTagName("Paragraph", XamlNamespace).Cast<XmlElement>()
                .Where(e => string.Equals(e.GetAttribute("lang", XmlNamespace), MarkerTag, StringComparison.OrdinalIgnoreCase)).ToList();
            int count = Math.Min(placeholders.Count, lines.Count);
            for (int i = 0; i < count; i++)
            {
                var paragraph = placeholders[i];
                while (paragraph.HasChildNodes) paragraph.RemoveChild(paragraph.FirstChild);
                var run = xml.CreateElement("Run", XamlNamespace); run.InnerText = lines[i]; paragraph.AppendChild(run);
            }
            return count > 0;
        }

        // Whether a clipboard package was copied from rows (marked paragraphs present).
        internal static bool HasMarkers(FlowDocument document) { return Paragraphs(document).Any(IsMarker); }
    }
}
