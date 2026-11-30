using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    // Headings, quotes and code in rich notes, and the smart conversion (Ctrl+M) that turns Markdown written in the
    // note into them. Typing never converts by itself: the marks stay as typed until the user asks.
    public sealed partial class NotebookEditor
    {
        internal const string SmartConvertHint = "写好 # 标题、- 列表、【】清单、==重点== 后，按 Ctrl+M 一键转换";
        private static readonly Brush TableLine = NotebookBlocks.Fill((Color)ColorConverter.ConvertFromString("#DCD2C2"));
        // Paragraphs typed or pasted into since the last conversion: what Ctrl+M converts when nothing is selected.
        private readonly HashSet<Paragraph> recentParagraphs = new HashSet<Paragraph>();
        private bool pasting, converting;

        private sealed class InlineEdit { internal MarkupSpan Span; internal TextPointer A, B, C, D; }

        private void ForgetRecentEdits() { recentParagraphs.Clear(); pasting = false; }

        // After each change: the caret's paragraph, and every paragraph a paste just brought in.
        private void TrackRecentEdit(TextChangedEventArgs e)
        {
            if (settingText || converting) return;
            if (pasting)
            {
                pasting = false;
                foreach (var change in e.Changes)
                {
                    var from = Document.ContentStart.GetPositionAtOffset(change.Offset, LogicalDirection.Forward); if (from == null) continue;
                    var to = from.GetPositionAtOffset(change.AddedLength, LogicalDirection.Forward) ?? Document.ContentEnd;
                    for (var p = from; p != null && p.CompareTo(to) <= 0; p = p.GetNextContextPosition(LogicalDirection.Forward))
                        if (p.Paragraph != null) recentParagraphs.Add(p.Paragraph);
                }
            }
            var paragraph = CaretPosition.Paragraph; if (paragraph != null) recentParagraphs.Add(paragraph);
        }

        // Called as plain text is about to be pasted: remember where it lands, and point out Ctrl+M for Markdown.
        private void NoteTextPaste(string value)
        {
            pasting = true;
            if (NotebookMarkup.LooksLikeMarkdown(value))
                Dispatcher.BeginInvoke(new Action(delegate { Notice("看起来是 Markdown，按 Ctrl+M 转换格式"); }), DispatcherPriority.Background);
        }

        // The note's body text size: that of the last plain paragraph (or row), past headings and code.
        internal double BodyFontSize
        {
            get
            {
                for (var block = Document.Blocks.LastBlock; block != null; block = block.PreviousBlock)
                {
                    var paragraph = block as Paragraph;
                    if (paragraph != null) { if (NotebookBlocks.IsHeading(paragraph) || NotebookBlocks.IsCode(paragraph)) continue; return paragraph.FontSize; }
                    if (block is BlockUIContainer) return block.FontSize;
                    var list = block as List;
                    if (list != null && list.ListItems.LastListItem != null && list.ListItems.LastListItem.Blocks.LastBlock != null) return list.ListItems.LastListItem.Blocks.LastBlock.FontSize;
                }
                return Document.FontSize;
            }
        }

        // The whole note's size: body text, rows and tables take it, headings keep their level at its proportion.
        internal void ApplyBodyFontSize(double size)
        {
            double old = BodyFontSize;
            var headings = Document.Blocks.OfType<Paragraph>().Select(p => new KeyValuePair<Paragraph, int>(p, NotebookBlocks.HeadingLevel(p, old))).Where(h => h.Value > 0).ToList();
            BeginChange();
            try
            {
                new TextRange(Document.ContentStart, Document.ContentEnd).ApplyPropertyValue(TextElement.FontSizeProperty, size);
                foreach (var paragraph in NotebookParagraphs.All(Document)) paragraph.FontSize = size;
                // Rows scale their circle and text with their block's size.
                foreach (var row in ChecklistBlocks.ToArray()) row.FontSize = size;
                foreach (var heading in headings) NotebookBlocks.SetHeading(heading.Key, heading.Value, size);
            }
            finally { EndChange(); }
        }

        // Top-level paragraphs the selection touches, or the caret's.
        private List<Paragraph> SelectedParagraphs()
        {
            if (Selection.IsEmpty)
            {
                var paragraph = CaretPosition.Paragraph;
                return paragraph != null && paragraph.Parent == Document ? new List<Paragraph> { paragraph } : new List<Paragraph>();
            }
            var start = Selection.Start; var end = Selection.End;
            return Document.Blocks.OfType<Paragraph>().Where(p => p.ContentEnd.CompareTo(start) > 0 && p.ContentStart.CompareTo(end) < 0).ToList();
        }

        // 1 and 2 make headings, 0 body text: Ctrl+1 / Ctrl+2 / Ctrl+0 and the format menu, for the caret's line anywhere in it.
        internal void SetHeadingLevel(int level)
        {
            if (IsReadOnly) return;
            var targets = SelectedParagraphs().Where(p => !NotebookBlocks.IsCode(p)).ToList(); if (targets.Count == 0) return;
            double body = BodyFontSize;
            BeginChange();
            try { foreach (var paragraph in targets) NotebookBlocks.SetHeading(paragraph, level, body); }
            finally { EndChange(); }
        }

        internal void ToggleQuote()
        {
            if (IsReadOnly) return;
            var targets = SelectedParagraphs().Where(p => !NotebookBlocks.IsCode(p)).ToList(); if (targets.Count == 0) return;
            bool on = !targets.All(NotebookBlocks.IsQuote);
            BeginChange();
            try { foreach (var paragraph in targets) NotebookBlocks.SetQuote(paragraph, on); }
            finally { EndChange(); }
        }

        internal void ToggleStrikethrough()
        {
            if (IsReadOnly || Selection.IsEmpty) return;
            var current = Selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
            bool on = current == null || !current.Any(d => d.Location == TextDecorationLocation.Strikethrough);
            Selection.ApplyPropertyValue(Inline.TextDecorationsProperty, on ? TextDecorations.Strikethrough : new TextDecorationCollection());
        }

        internal void ToggleInlineCode()
        {
            if (IsReadOnly || Selection.IsEmpty) return;
            var family = Selection.GetPropertyValue(TextElement.FontFamilyProperty) as FontFamily;
            var back = Selection.GetPropertyValue(TextElement.BackgroundProperty) as SolidColorBrush;
            bool on = !(family != null && family.Source == NotebookBlocks.CodeFont.Source && back != null && back.Color == NotebookBlocks.CodeColor);
            BeginChange();
            try
            {
                Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, on ? NotebookBlocks.CodeFont : Document.FontFamily);
                Selection.ApplyPropertyValue(TextElement.BackgroundProperty, on ? NotebookBlocks.Fill(NotebookBlocks.CodeColor) : Brushes.Transparent);
            }
            finally { EndChange(); }
        }

        // Insert → code block: the selected lines become one block; with nothing selected, an empty line becomes one or a
        // new block opens below the caret's line.
        internal void InsertCodeBlock()
        {
            if (IsReadOnly) return;
            double body = BodyFontSize;
            var targets = Selection.IsEmpty ? new List<Paragraph>() : SelectedParagraphs().Where(p => !NotebookBlocks.IsCode(p)).ToList();
            BeginChange();
            try
            {
                Paragraph code;
                if (targets.Count > 0)
                {
                    code = new Paragraph();
                    for (int k = 0; k < targets.Count; k++)
                    {
                        if (k > 0) code.Inlines.Add(new LineBreak());
                        string text = new TextRange(targets[k].ContentStart, targets[k].ContentEnd).Text;
                        if (text.Length > 0) code.Inlines.Add(new Run(text));
                    }
                    Document.Blocks.InsertBefore(targets[0], code);
                    foreach (var paragraph in targets) Document.Blocks.Remove(paragraph);
                }
                else
                {
                    var current = CaretPosition.Paragraph;
                    if (current != null && current.Parent == Document && new TextRange(current.ContentStart, current.ContentEnd).Text.Length == 0) code = current;
                    else
                    {
                        code = new Paragraph();
                        var anchor = TopBlock(CaretPosition.Parent);
                        if (anchor != null) Document.Blocks.InsertAfter(anchor, code); else Document.Blocks.Add(code);
                    }
                }
                NotebookBlocks.SetCode(code, body);
                if (code.NextBlock == null) Document.Blocks.Add(NotebookChecklist.BodyParagraph(code));
                CaretPosition = code.ContentEnd.GetInsertionPosition(LogicalDirection.Backward) ?? code.ContentEnd;
            }
            finally { EndChange(); }
        }

        // The block directly in the note that holds a position (a list or table for text inside them).
        private Block TopBlock(DependencyObject node)
        {
            while (node != null)
            {
                var block = node as Block;
                if (block != null && block.Parent == Document) return block;
                var element = node as FrameworkContentElement; node = element == null ? null : element.Parent;
            }
            return null;
        }

        // Enter at the end of a heading opens a body line; Enter on an empty quote line ends the quote; inside a code block
        // Enter only breaks the line (Ctrl+Enter leaves the block).
        private void OnBlockLineBreak(object sender, ExecutedRoutedEventArgs e)
        {
            if (e.Command != EditingCommands.EnterParagraphBreak || IsReadOnly || !Selection.IsEmpty || ChecklistItemFrom(e.OriginalSource) != null) return;
            var paragraph = CaretPosition.Paragraph; if (paragraph == null || paragraph.Parent != Document) return;
            if (NotebookBlocks.IsCode(paragraph)) { e.Handled = true; EditingCommands.EnterLineBreak.Execute(null, this); return; }
            if (NotebookBlocks.IsHeading(paragraph) && new TextRange(CaretPosition, paragraph.ContentEnd).Text.Length == 0) { e.Handled = true; OpenLineAfter(paragraph); return; }
            if (NotebookBlocks.IsQuote(paragraph) && new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text.Length == 0)
            {
                e.Handled = true;
                BeginChange(); try { NotebookBlocks.SetQuote(paragraph, false); } finally { EndChange(); }
            }
        }
        private void OpenLineAfter(Block block)
        {
            var line = NotebookChecklist.BodyParagraph(block);
            BeginChange();
            try { Document.Blocks.InsertAfter(block, line); CaretPosition = line.ContentStart; }
            finally { EndChange(); }
        }

        // Ctrl+M converts, Ctrl+1 / Ctrl+2 / Ctrl+0 set the line's level, Ctrl+Enter leaves a code block.
        private bool HandleBlockKey(KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return false;
            var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
            if (key == Key.M) { e.Handled = true; RunSmartConvert(); return true; }
            int level = key == Key.D1 || key == Key.NumPad1 ? 1 : key == Key.D2 || key == Key.NumPad2 ? 2 : key == Key.D0 || key == Key.NumPad0 ? 0 : -1;
            if (level >= 0) { e.Handled = true; SetHeadingLevel(level); return true; }
            if (key == Key.Enter)
            {
                var paragraph = CaretPosition.Paragraph;
                if (paragraph != null && paragraph.Parent == Document && NotebookBlocks.IsCode(paragraph)) { e.Handled = true; OpenLineAfter(paragraph); return true; }
            }
            return false;
        }

        internal void RunSmartConvert()
        {
            if (IsReadOnly) return;
            NotebookConversion result;
            try { result = SmartConvert(); }
            catch (Exception ex) { Notice("转换未完成：" + ex.Message); return; }
            Notice(result.Message);
        }

        // Ctrl+M: Markdown written in the selection, or in the paragraphs edited since the last conversion and the
        // caret's own, becomes formatting in one undo step. Formatting already there is kept.
        internal NotebookConversion SmartConvert()
        {
            var result = new NotebookConversion();
            if (IsReadOnly) return result;
            TextPointer from = null, to = null;
            List<Paragraph> scope;
            var caret = CaretPosition.Paragraph;
            if (!Selection.IsEmpty)
            {
                from = Selection.Start; to = Selection.End;
                var start = from; var end = to;
                scope = NotebookChecklist.Paragraphs(Document).Where(p => p.ContentEnd.CompareTo(start) > 0 && p.ContentStart.CompareTo(end) < 0).ToList();
            }
            else
            {
                if (caret != null) recentParagraphs.Add(caret);
                scope = recentParagraphs.Where(p => p.Parent != null && p.ContentStart.IsInSameDocument(Document.ContentStart)).ToList();
                scope.Sort((a, b) => a.ContentStart.CompareTo(b.ContentStart));
            }
            if (scope.Count > 0)
            {
                double body = BodyFontSize;
                converting = true;
                BeginChange();
                try { ConvertParagraphs(scope, from, to, body, result); }
                finally { EndChange(); converting = false; }
                if (to != null) Selection.Select(to, to);
                else if (caret != null && caret.Parent != null && caret.ContentStart.IsInSameDocument(Document.ContentStart) && result.Total > 0)
                    CaretPosition = caret.ContentEnd.GetInsertionPosition(LogicalDirection.Backward) ?? caret.ContentEnd;
            }
            ForgetRecentEdits();
            return result;
        }

        private void ConvertParagraphs(List<Paragraph> scope, TextPointer from, TextPointer to, double body, NotebookConversion result)
        {
            // Where the selection starts and ends inside each paragraph it only partly covers, as character indices taken
            // before anything changes: block edits move paragraphs, after which the selection's positions no longer tell.
            var limits = new Dictionary<Paragraph, int[]>();
            var inline = new List<Paragraph>(); var top = new List<Paragraph>();
            foreach (var paragraph in scope)
            {
                if (NotebookBlocks.IsCode(paragraph) || NotebookChecklist.IsMarker(paragraph)) continue;
                if (from != null)
                {
                    var chars = new ParagraphChars(paragraph);
                    int first = chars.After(from), last = chars.Before(to);
                    if (first > 0 || last < chars.Length) limits[paragraph] = new[] { first, last };
                }
                if (paragraph.Parent == Document) top.Add(paragraph); else inline.Add(paragraph);
            }
            // Consecutive paragraphs form runs: code fences, tables and lists take several lines.
            for (int i = 0; i < top.Count;)
            {
                int j = i + 1;
                while (j < top.Count && top[j - 1].NextBlock == top[j]) j++;
                ConvertRun(top.GetRange(i, j - i), limits, body, result, inline);
                i = j;
            }
            foreach (var paragraph in inline)
            {
                if (paragraph.Parent == null) continue;
                int[] limit; limits.TryGetValue(paragraph, out limit);
                ApplyInline(paragraph, limit, result);
            }
        }
        // A cut start mark moves the selection's place in that paragraph back with the text.
        private static void Shift(Dictionary<Paragraph, int[]> limits, Paragraph paragraph, int cut)
        {
            int[] limit; if (!limits.TryGetValue(paragraph, out limit)) return;
            limit[0] = Math.Max(0, limit[0] - cut); limit[1] = Math.Max(0, limit[1] - cut);
        }

        private void ConvertRun(List<Paragraph> run, Dictionary<Paragraph, int[]> limits, double body, NotebookConversion result, List<Paragraph> inline)
        {
            var chars = run.Select(p => new ParagraphChars(p)).ToList();
            var texts = chars.Select(c => c.Text).ToList();
            var masked = texts.Select(t => NotebookMarkup.Mask(t, null)).ToList();
            // A line's start mark counts only when the selection reaches the line's start; a whole line must be inside it.
            Func<int, int, bool> marks = (k, length) => { int[] limit; return !limits.TryGetValue(run[k], out limit) || limit[0] == 0 && limit[1] >= length; };
            Func<int, bool> whole = k => !limits.ContainsKey(run[k]);
            // A line of ">" alone belongs to a quote when one is next to it, past other such lines: above it, where lines are
            // already converted, or below it, about to be converted or a quote before.
            Func<int, bool> blank = k => NotebookMarkup.QuoteBlank.IsMatch(masked[k]) && marks(k, masked[k].Length);
            Func<int, bool> quoted = delegate(int k)
            {
                if (NotebookBlocks.IsQuote(run[k].PreviousBlock)) return true;
                while (k + 1 < run.Count && blank(k + 1)) k++;
                if (NotebookBlocks.IsQuote(run[k].NextBlock)) return true;
                return k + 1 < run.Count && NotebookMarkup.QuoteMark.IsMatch(masked[k + 1]) && marks(k + 1, NotebookMarkup.QuoteMark.Match(masked[k + 1]).Length);
            };
            for (int i = 0; i < run.Count;)
            {
                var paragraph = run[i]; string line = masked[i];
                var fence = NotebookMarkup.FenceMark.Match(line);
                if (fence.Success && whole(i))
                {
                    int close = -1;
                    for (int k = i + 1; k < run.Count && close < 0; k++)
                    {
                        var end = NotebookMarkup.FenceMark.Match(masked[k]);
                        if (end.Success && end.Groups["info"].Length == 0 && end.Groups["f"].Value[0] == fence.Groups["f"].Value[0] && end.Groups["f"].Length >= fence.Groups["f"].Length) close = k;
                    }
                    if (close > 0 && whole(close))
                    {
                        var code = new Paragraph();
                        for (int k = i + 1; k < close; k++)
                        {
                            if (k > i + 1) code.Inlines.Add(new LineBreak());
                            var parts = texts[k].Replace(ParagraphChars.Object.ToString(), "").Split('\n');
                            for (int n = 0; n < parts.Length; n++) { if (n > 0) code.Inlines.Add(new LineBreak()); if (parts[n].Length > 0) code.Inlines.Add(new Run(parts[n])); }
                        }
                        Document.Blocks.InsertBefore(paragraph, code); NotebookBlocks.SetCode(code, body);
                        for (int k = i; k <= close; k++) Document.Blocks.Remove(run[k]);
                        if (code.NextBlock == null) Document.Blocks.Add(NotebookChecklist.BodyParagraph(code));
                        result.CodeBlocks++; i = close + 1; continue;
                    }
                }
                if (NotebookMarkup.TableRow.IsMatch(line) && i + 1 < run.Count && masked[i + 1].IndexOf('|') >= 0 && NotebookMarkup.TableRule.IsMatch(masked[i + 1]))
                {
                    int last = i + 1;
                    while (last + 1 < run.Count && NotebookMarkup.TableRow.IsMatch(masked[last + 1]) && !NotebookMarkup.TableRule.IsMatch(masked[last + 1])) last++;
                    if (whole(i) && whole(last))
                    {
                        var table = BuildTable(texts, i, last, body, inline);
                        Document.Blocks.InsertBefore(paragraph, table);
                        for (int k = i; k <= last; k++) Document.Blocks.Remove(run[k]);
                        if (table.NextBlock == null) Document.Blocks.Add(NotebookChecklist.BodyParagraph(table));
                        result.Tables++; i = last + 1; continue;
                    }
                }
                var task = NotebookMarkup.TaskMark.Match(line);
                if (task.Success && whole(i))
                {
                    string value = NotebookChecklist.Clean(NotebookMarkup.Plain(texts[i].Substring(task.Length)));
                    if (value.Length > 0)
                    {
                        // A row keeps only text: a line with colours, links or pictures stays a line.
                        if (NotebookBlocks.HasFormatting(paragraph)) { result.FormattedTasks++; inline.Add(paragraph); i++; continue; }
                        var row = NotebookChecklist.Create(value, task.Groups["x"].Value.Trim().Length > 0, paragraph);
                        ExpectChecklist(); Document.Blocks.InsertAfter(paragraph, row); Document.Blocks.Remove(paragraph);
                        result.Checklists++; i++; continue;
                    }
                }
                var heading = NotebookMarkup.HeadingMark.Match(line);
                if (heading.Success && marks(i, heading.Length))
                {
                    Cut(chars[i].At(0), chars[i].At(heading.Length)); Shift(limits, paragraph, heading.Length);
                    NotebookBlocks.SetHeading(paragraph, heading.Groups["h"].Length == 1 ? 1 : 2, body);
                    result.Headings++; inline.Add(paragraph); i++; continue;
                }
                var bullet = NotebookMarkup.BulletMark.Match(line); var number = NotebookMarkup.NumberMark.Match(line);
                var item = bullet.Success ? bullet : number;
                if (item.Success && marks(i, item.Length))
                {
                    var style = bullet.Success ? TextMarkerStyle.Disc : TextMarkerStyle.Decimal;
                    var list = paragraph.PreviousBlock as List;
                    if (list == null || list.MarkerStyle != style)
                    {
                        list = new List { MarkerStyle = style }; int start;
                        if (!bullet.Success && int.TryParse(number.Groups["n"].Value, out start) && start > 1) list.StartIndex = start;
                        Document.Blocks.InsertBefore(paragraph, list);
                    }
                    Cut(chars[i].At(0), chars[i].At(item.Length)); Shift(limits, paragraph, item.Length);
                    Document.Blocks.Remove(paragraph); list.ListItems.Add(new ListItem(paragraph));
                    if (list.NextBlock == null) Document.Blocks.Add(NotebookChecklist.BodyParagraph(list));
                    result.ListItems++; inline.Add(paragraph); i++; continue;
                }
                var quote = NotebookMarkup.QuoteMark.Match(line);
                int mark = quote.Success && marks(i, quote.Length) ? quote.Length : blank(i) && quoted(i) ? line.Length : 0;
                if (mark > 0)
                {
                    Cut(chars[i].At(0), chars[i].At(mark)); Shift(limits, paragraph, mark);
                    NotebookBlocks.SetQuote(paragraph, true);
                    result.Quotes++; inline.Add(paragraph); i++; continue;
                }
                inline.Add(paragraph); i++;
            }
        }

        private Table BuildTable(List<string> texts, int first, int last, double body, List<Paragraph> inline)
        {
            var header = NotebookMarkup.Cells(texts[first]); int columns = Math.Max(1, header.Count);
            var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 10, 0, 12) };
            var group = new TableRowGroup(); table.RowGroups.Add(group);
            for (int k = first; k <= last; k++)
            {
                if (k == first + 1) continue; // the rule under the header
                var cells = k == first ? header : NotebookMarkup.Cells(texts[k]);
                var row = new TableRow();
                for (int c = 0; c < columns; c++)
                {
                    var paragraph = new Paragraph { Margin = new Thickness(0), FontSize = body };
                    var parts = Regex.Split(c < cells.Count ? cells[c] : "", @"<br\s*/?>", RegexOptions.IgnoreCase);
                    for (int n = 0; n < parts.Length; n++) { if (n > 0) paragraph.Inlines.Add(new LineBreak()); if (parts[n].Length > 0) paragraph.Inlines.Add(new Run(parts[n])); }
                    if (k == first) paragraph.FontWeight = FontWeights.Bold;
                    row.Cells.Add(new TableCell(paragraph) { BorderBrush = TableLine, BorderThickness = new Thickness(.5), Padding = new Thickness(8) });
                    inline.Add(paragraph);
                }
                group.Rows.Add(row);
            }
            return table;
        }

        private static void Cut(TextPointer start, TextPointer end) { if (start.CompareTo(end) < 0) new TextRange(start, end).Text = ""; }
        private static bool InsideLink(TextPointer position)
        {
            for (var element = position.Parent as TextElement; element != null; element = element.Parent as TextElement) if (element is Hyperlink) return true;
            return false;
        }

        // Marks inside one paragraph (within the selection, when there is one), applied from the end backwards so the
        // positions taken first stay right.
        private void ApplyInline(Paragraph paragraph, int[] limit, NotebookConversion result)
        {
            var chars = new ParagraphChars(paragraph);
            if (chars.Length == 0) return;
            var spans = NotebookMarkup.Parse(chars.Text);
            if (spans.Count == 0) return;
            int first = limit == null ? 0 : limit[0], last = limit == null ? chars.Length : Math.Min(limit[1], chars.Length);
            var edits = spans.Where(s => s.Start >= first && s.End <= last)
                .Select(s => new InlineEdit { Span = s, A = chars.At(s.Start), B = chars.At(s.ContentStart), C = chars.At(s.ContentEnd), D = chars.At(s.End) }).ToList();
            foreach (var edit in edits.OrderByDescending(e => e.Span.Start).ThenBy(e => e.Span.End)) ApplyEdit(edit, result);
        }

        private void ApplyEdit(InlineEdit edit, NotebookConversion result)
        {
            var span = edit.Span;
            if (span.Kind == MarkupKind.Escape) { Cut(edit.A, edit.B); return; }
            if (span.Kind == MarkupKind.Image)
            {
                string path = NotebookMarkup.ResolveImage(span.Url);
                var bitmap = path == null ? null : ClipEntry.ReadBitmap(path, 0);
                if (bitmap == null || InsideLink(edit.A)) return;
                Cut(edit.A, edit.D); new InlineUIContainer(CreateImage(bitmap), edit.A); result.Images++; return;
            }
            if (span.Kind == MarkupKind.Link)
            {
                var uri = NotebookMarkup.LinkTarget(span.Url);
                if (uri == null || InsideLink(edit.B) || InsideLink(edit.C)) return;
                Cut(edit.C, edit.D); Cut(edit.A, edit.B);
                string tip = !uri.IsAbsoluteUri ? "Ctrl+单击跳到对应标题" : uri.Scheme == "note" ? "Ctrl+单击打开记事本" : "Ctrl+单击打开：" + uri.OriginalString;
                // WPF's wrapping constructor stops the process when its start position faces forward.
                new Hyperlink(edit.B.GetPositionAtOffset(0, LogicalDirection.Backward), edit.C.GetPositionAtOffset(0, LogicalDirection.Forward)) { NavigateUri = uri, ToolTip = tip };
                result.Links++; return;
            }
            Cut(edit.C, edit.D); Cut(edit.A, edit.B);
            var range = new TextRange(edit.B, edit.C);
            if (span.Kind == MarkupKind.Bold) { range.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Bold); result.Bold++; }
            else if (span.Kind == MarkupKind.Highlight) { range.ApplyPropertyValue(TextElement.BackgroundProperty, NotebookBlocks.Fill(NotebookBlocks.HighlightColor)); result.Highlights++; }
            else if (span.Kind == MarkupKind.Strike) { range.ApplyPropertyValue(Inline.TextDecorationsProperty, TextDecorations.Strikethrough); result.Strikes++; }
            else if (span.Kind == MarkupKind.Code)
            {
                range.ApplyPropertyValue(TextElement.FontFamilyProperty, NotebookBlocks.CodeFont);
                range.ApplyPropertyValue(TextElement.BackgroundProperty, NotebookBlocks.Fill(NotebookBlocks.CodeColor)); result.InlineCode++;
            }
            else ApplyHtml(range, span, result);
        }

        // Tags written by this program's Markdown export (and their usual spellings) give back their formatting.
        private static void ApplyHtml(TextRange range, MarkupSpan span, NotebookConversion result)
        {
            switch (span.Tag)
            {
                case "b": case "strong": range.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Bold); result.Bold++; return;
                case "i": case "em": range.ApplyPropertyValue(TextElement.FontStyleProperty, FontStyles.Italic); result.Styles++; return;
                case "u": range.ApplyPropertyValue(Inline.TextDecorationsProperty, TextDecorations.Underline); result.Styles++; return;
                case "s": case "del": range.ApplyPropertyValue(Inline.TextDecorationsProperty, TextDecorations.Strikethrough); result.Strikes++; return;
            }
            var color = NotebookMarkup.StyleValue(span.Style, false); var back = NotebookMarkup.StyleValue(span.Style, true);
            if (span.Tag == "mark" && back == null) back = NotebookBlocks.HighlightColor;
            if (color != null) range.ApplyPropertyValue(TextElement.ForegroundProperty, NotebookBlocks.Fill(color.Value));
            if (back != null) range.ApplyPropertyValue(TextElement.BackgroundProperty, NotebookBlocks.Fill(back.Value));
            if (span.Tag == "mark" && back == NotebookBlocks.HighlightColor && color == null) result.Highlights++; else result.Styles++;
        }

        // Ctrl+click on a converted table of contents: the heading with that GitHub-style anchor (or that text).
        internal bool JumpToAnchor(string fragment)
        {
            string id;
            try { id = Uri.UnescapeDataString((fragment ?? "").TrimStart('#')); }
            catch (UriFormatException) { return false; }
            if (id.Length == 0) { CaretPosition = Document.ContentStart; ScrollToHome(); return true; }
            var seen = new Dictionary<string, int>(); string wanted = NotebookBlocks.Slug(id);
            foreach (var heading in Document.Blocks.OfType<Paragraph>().Where(NotebookBlocks.IsHeading))
            {
                string slug = NotebookBlocks.Slug(new TextRange(heading.ContentStart, heading.ContentEnd).Text); int count;
                seen.TryGetValue(slug, out count); seen[slug] = count + 1;
                string name = count == 0 ? slug : slug + "-" + count;
                if (string.Equals(name, id, StringComparison.OrdinalIgnoreCase) || count == 0 && slug == wanted)
                {
                    CaretPosition = heading.ContentStart; heading.BringIntoView(); Focus(); return true;
                }
            }
            return false;
        }

        private void OpenLink(Uri uri)
        {
            if (!uri.IsAbsoluteUri) { if (uri.OriginalString.StartsWith("#", StringComparison.Ordinal) && !JumpToAnchor(uri.OriginalString)) Notice("没有找到目录对应的标题"); return; }
            if (uri.Scheme == "note") { if (OpenNotebookLink != null) OpenNotebookLink(uri.Host); return; }
            if (uri.Scheme != "http" && uri.Scheme != "https" && uri.Scheme != "mailto") return;
            try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception ex) { Notice("无法打开链接：" + ex.Message); }
        }
    }
}
