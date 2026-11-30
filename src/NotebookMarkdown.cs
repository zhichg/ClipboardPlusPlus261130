using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        // More → 复制为 Markdown: the selection, or the whole note, as Markdown text on the clipboard. Pictures become "[图片]".
        private void CopyNotebookAsMarkdown()
        {
            var editor = RichEditor;
            var range = editor.Selection.IsEmpty ? new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd) : new TextRange(editor.Selection.Start, editor.Selection.End);
            var document = new FlowDocument();
            using (var stream = new MemoryStream(NotebookChecklist.Save(range, DataFormats.XamlPackage)))
                new TextRange(document.ContentStart, document.ContentEnd).Load(stream, DataFormats.XamlPackage);
            NotebookChecklist.Restore(document);
            string markdown = NotebookMarkdown.Write(document, null, editor.BodyFontSize, null);
            var source = PresentationSource.FromVisual(window) as System.Windows.Interop.HwndSource;
            bool written;
            try { written = source != null && ClipboardWriter.WriteText(source.Handle, markdown, System.Threading.CancellationToken.None); }
            catch (Exception) { written = false; }
            Toast(written ? "已复制为 Markdown，可以粘贴了" : NotebookEditor.ClipboardBusy);
        }
    }

    // What a Markdown export could only approximate, for the notice after it.
    internal sealed class MarkdownExportNotes
    {
        internal int Html, Indents, Images;
        internal double Size = 14;
        internal string Summary(string done)
        {
            var parts = new List<string>();
            if (Html > 0) parts.Add(Html + " 处颜色、彩色高亮或下划线写成 HTML 标记");
            if (Indents > 0) parts.Add("首行缩进写成全角空格");
            if (Math.Abs(Size - 14) > .01) parts.Add("字号 " + Size.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " 未写入");
            return parts.Count == 0 ? done : done + " · " + string.Join("，", parts);
        }
    }

    // Rich notes as Markdown: headings, lists, checklist rows, quotes, code, tables and pictures in standard syntax;
    // the orange highlight as ==text==; colours, other highlights and underline as HTML tags the smart conversion reads back.
    internal static class NotebookMarkdown
    {
        // path: the .md file being written, whose pictures go to "<name>_assets" beside it; null writes "[图片]" instead.
        internal static string Write(FlowDocument document, string path, double body, MarkdownExportNotes notes)
        {
            var writer = new MarkdownWriter(path, body, notes ?? new MarkdownExportNotes());
            writer.Blocks(document.Blocks);
            return writer.Result;
        }
    }

    internal sealed class MarkdownWriter
    {
        private const string Punctuation = "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~";
        private static readonly string[] DefaultInks = { "#FF382C23", "#FF242F35", "#FF000000", "#FF2B241E" };
        private static readonly Regex HeadingStart = new Regex(@"^(#{1,6})(?=[ \t]|$)"), ListStart = new Regex(@"^[-+](?=[ \t])"), NumberStart = new Regex(@"^(\d{1,9})([.)])(?=[ \t]|$)"),
            RuleLine = new Regex(@"^(?:-{3,}|_{3,}|~{3,})[ \t]*$");
        private readonly List<KeyValuePair<string, string>> parts = new List<KeyValuePair<string, string>>();
        private readonly string path; private readonly double body; private readonly MarkdownExportNotes notes;
        private int images;

        private sealed class Piece
        {
            internal string Text = "", Color, Back, Url;
            internal bool Bold, Italic, Under, Strike, Code, Break;
            internal BitmapSource Image;
            internal bool Same(Piece other)
            {
                return !Break && !other.Break && Image == null && other.Image == null && Bold == other.Bold && Italic == other.Italic && Under == other.Under && Strike == other.Strike &&
                    Code == other.Code && Color == other.Color && Back == other.Back && Url == other.Url;
            }
        }

        internal MarkdownWriter(string path, double body, MarkdownExportNotes notes) { this.path = path; this.body = body; this.notes = notes; notes.Size = body; }

        // Blocks are separated by a blank line; checklist rows follow each other directly and quote lines by a ">" line.
        internal string Result
        {
            get
            {
                var text = new StringBuilder(); string previous = null;
                foreach (var part in parts)
                {
                    if (previous != null) text.Append(previous == "row" && part.Key == "row" ? "\n" : previous == "quote" && part.Key == "quote" ? "\n>\n" : "\n\n");
                    text.Append(part.Value); previous = part.Key;
                }
                return text.Length == 0 ? "" : text.Append('\n').ToString();
            }
        }

        internal void Blocks(IEnumerable<Block> blocks)
        {
            foreach (var block in blocks)
            {
                var section = block as Section; if (section != null) { Blocks(section.Blocks); continue; }
                string kind; string text = BlockText(block, true, out kind);
                if (text != null) parts.Add(new KeyValuePair<string, string>(kind, text));
            }
        }

        private string BlockText(Block block, bool top, out string kind)
        {
            kind = "para";
            var row = NotebookChecklist.ItemOf(block);
            if (row != null) { kind = "row"; return (row.IsDone ? "- [x] " : "- [ ] ") + Escape(row.Text ?? ""); }
            var paragraph = block as Paragraph;
            if (paragraph != null) return ParagraphText(paragraph, top, out kind);
            var list = block as List; if (list != null) return ListText(list, 0);
            var table = block as Table; if (table != null) return TableText(table);
            return null;
        }

        private string ParagraphText(Paragraph paragraph, bool top, out string kind)
        {
            kind = "para";
            if (NotebookBlocks.IsCode(paragraph))
            {
                string code = new ParagraphChars(paragraph).Text.Replace(ParagraphChars.Object.ToString(), "");
                string fence = "```"; while (code.Contains(fence)) fence += "`";
                return fence + "\n" + code + "\n" + fence;
            }
            int level = top ? NotebookBlocks.HeadingLevel(paragraph, body) : 0;
            string text = Inlines(paragraph, level > 0);
            if (level > 0) return text.Trim().Length == 0 ? null : (level == 1 ? "# " : "## ") + text.Replace("\\\n", " ");
            // Empty lines were spacing; the blank line between blocks stands for them.
            if (text.Trim().Length == 0) return null;
            if (NotebookBlocks.IsQuote(paragraph)) { kind = "quote"; return "> " + text.Replace("\n", "\n> "); }
            if (paragraph.TextIndent > 0)
            {
                notes.Indents++;
                return new string('　', Math.Max(1, (int)Math.Round(paragraph.TextIndent / 20))) + text;
            }
            return EscapeLineStart(text);
        }

        private static bool Ordered(TextMarkerStyle style)
        {
            return style == TextMarkerStyle.Decimal || style == TextMarkerStyle.LowerLatin || style == TextMarkerStyle.UpperLatin || style == TextMarkerStyle.LowerRoman || style == TextMarkerStyle.UpperRoman;
        }

        // Items are "- text" or "1. text" with their real numbers; nested lists are indented four spaces a level, and
        // further paragraphs of an item continue under its text without a second marker.
        private string ListText(List list, int depth)
        {
            var lines = new List<string>(); int number = Math.Max(1, list.StartIndex);
            string pad = new string(' ', depth * 4);
            foreach (var item in list.ListItems)
            {
                string marker = Ordered(list.MarkerStyle) ? (number++) + ". " : "- ";
                string hang = pad + new string(' ', marker.Length); bool first = true;
                foreach (var block in item.Blocks)
                {
                    var nested = block as List;
                    if (nested != null) { lines.Add(ListText(nested, depth + 1)); continue; }
                    string kind; string text = BlockText(block, false, out kind) ?? "";
                    lines.Add((first ? pad + marker : hang) + text.Replace("\n", "\n" + hang)); first = false;
                }
                if (first) lines.Add(pad + marker.TrimEnd());
            }
            return string.Join("\n", lines);
        }

        private string TableText(Table table)
        {
            var lines = new List<string>(); bool header = true;
            foreach (var group in table.RowGroups)
                foreach (var row in group.Rows)
                {
                    var cells = row.Cells.Select(c => CellText(c, header)).ToList();
                    if (cells.Count == 0) continue;
                    lines.Add("| " + string.Join(" | ", cells) + " |");
                    if (header) { lines.Add("| " + string.Join(" | ", cells.Select(c => "---")) + " |"); header = false; }
                }
            return lines.Count == 0 ? null : string.Join("\n", lines);
        }

        // A cell's lines are joined by <br>; a row inside a cell reads as its "○ text" line.
        private string CellText(TableCell cell, bool header)
        {
            var lines = new List<string>();
            foreach (var block in cell.Blocks)
            {
                var row = NotebookChecklist.ItemOf(block);
                if (row != null) { lines.Add(NotebookChecklist.Line(row.IsDone, Escape(row.Text ?? ""))); continue; }
                var paragraph = block as Paragraph;
                if (paragraph != null) { string text = Inlines(paragraph, header); if (text.Length > 0) lines.Add(text.Replace("\\\n", "<br>")); }
            }
            return string.Join("<br>", lines).Replace("|", "\\|");
        }

        // The paragraph's text with its formatting written as marks. Neighbouring text with the same formatting is
        // written once ("**ab**", not "**a****b**"); a heading's own weight is not repeated as bold.
        private string Inlines(Paragraph paragraph, bool heading)
        {
            var pieces = new List<Piece>();
            var ink = paragraph.Foreground as SolidColorBrush;
            Collect(paragraph.Inlines, pieces, null, null, false, false, ink == null ? null : ink.Color.ToString(), heading);
            var merged = new List<Piece>();
            foreach (var piece in pieces)
            {
                if (merged.Count > 0 && merged[merged.Count - 1].Same(piece)) merged[merged.Count - 1].Text += piece.Text;
                else merged.Add(piece);
            }
            var text = new StringBuilder(); string url = null; var label = new StringBuilder();
            foreach (var piece in merged)
            {
                if (piece.Url != url)
                {
                    if (url != null) text.Append('[').Append(label.ToString().Replace("]", "\\]")).Append("](").Append(url.Replace(" ", "%20")).Append(')');
                    label.Clear(); url = piece.Url;
                }
                (url != null ? label : text).Append(Write(piece));
            }
            if (url != null) text.Append('[').Append(label.ToString().Replace("]", "\\]")).Append("](").Append(url.Replace(" ", "%20")).Append(')');
            return text.ToString();
        }

        private void Collect(InlineCollection inlines, List<Piece> pieces, string url, Brush back, bool under, bool strike, string ink, bool heading)
        {
            foreach (var inline in inlines)
            {
                bool u = under, s = strike;
                var link = inline as Hyperlink;
                // A link's own blue and underline are how links look, not formatting of their text.
                if (inline.TextDecorations != null && link == null)
                    foreach (var decoration in inline.TextDecorations) { if (decoration.Location == TextDecorationLocation.Underline) u = true; if (decoration.Location == TextDecorationLocation.Strikethrough) s = true; }
                var fill = inline.Background ?? back;
                string target = link != null && link.NavigateUri != null ? link.NavigateUri.OriginalString : url;
                var linkInk = link == null ? null : link.Foreground as SolidColorBrush;
                var span = inline as Span;
                if (span != null) { Collect(span.Inlines, pieces, target, fill, u, s, linkInk != null ? linkInk.Color.ToString() : ink, heading); continue; }
                if (inline is LineBreak) { pieces.Add(new Piece { Break = true, Url = url }); continue; }
                var container = inline as InlineUIContainer; var picture = container == null ? null : container.Child as System.Windows.Controls.Image;
                if (picture != null) { if (picture.Source is BitmapSource) pieces.Add(new Piece { Image = (BitmapSource)picture.Source, Url = url }); continue; }
                var run = inline as Run; if (run == null || string.IsNullOrEmpty(run.Text)) continue;
                var piece = new Piece { Text = run.Text, Url = target, Under = u, Strike = s, Italic = run.FontStyle != FontStyles.Normal,
                    Bold = !heading && run.FontWeight.ToOpenTypeWeight() >= 600 };
                var brush = fill as SolidColorBrush;
                piece.Code = brush != null && brush.Color == NotebookBlocks.CodeColor && run.FontFamily.Source == NotebookBlocks.CodeFont.Source;
                if (!piece.Code && brush != null && brush.Color.A > 0) piece.Back = Hex(brush.Color);
                var color = run.Foreground as SolidColorBrush;
                if (color != null && color.Color.ToString() != ink && !DefaultInks.Contains(color.Color.ToString())) piece.Color = Hex(color.Color);
                pieces.Add(piece);
            }
        }
        private static string Hex(Color color) { return "#" + color.R.ToString("X2") + color.G.ToString("X2") + color.B.ToString("X2"); }

        private string Write(Piece piece)
        {
            if (piece.Break) return "\\\n";
            if (piece.Image != null) return Picture(piece.Image);
            if (piece.Code)
            {
                string fence = "`"; while (piece.Text.Contains(fence)) fence += "`";
                bool pad = piece.Text.StartsWith("`", StringComparison.Ordinal) || piece.Text.EndsWith("`", StringComparison.Ordinal);
                return fence + (pad ? " " : "") + piece.Text + (pad ? " " : "") + fence;
            }
            string text = Escape(piece.Text);
            if (piece.Under) { text = Tag(text, "<u>", "</u>"); notes.Html++; }
            if (piece.Strike) text = Mark(text, "~~", "<s>", "</s>");
            if (piece.Italic) text = Mark(text, "*", "<i>", "</i>");
            if (piece.Bold) text = Mark(text, "**", "<b>", "</b>");
            string highlight = Hex(NotebookBlocks.HighlightColor);
            if (piece.Back == highlight)
            {
                if (piece.Color != null) { text = "<span style=\"color:" + piece.Color + "\">" + text + "</span>"; notes.Html++; }
                return Mark(text, "==", "<mark>", "</mark>");
            }
            if (piece.Back != null) { notes.Html++; return Tag(text, "<mark style=\"background:" + piece.Back + (piece.Color != null ? ";color:" + piece.Color : "") + "\">", "</mark>"); }
            if (piece.Color != null) { notes.Html++; return Tag(text, "<span style=\"color:" + piece.Color + "\">", "</span>"); }
            return text;
        }

        // Spaces stay outside the marks; text that starts or ends with punctuation gets the HTML form, which needs no
        // word boundary (marks next to Chinese punctuation would not be read as formatting).
        private static string Mark(string text, string mark, string open, string close)
        {
            string trimmed = text.Trim(); if (trimmed.Length == 0) return text;
            int lead = text.IndexOf(trimmed, StringComparison.Ordinal);
            string before = text.Substring(0, lead), after = text.Substring(lead + trimmed.Length);
            bool html = char.IsPunctuation(trimmed[0]) || char.IsSymbol(trimmed[0]) || char.IsPunctuation(trimmed[trimmed.Length - 1]) || char.IsSymbol(trimmed[trimmed.Length - 1]);
            return before + (html ? open + trimmed + close : mark + trimmed + mark) + after;
        }
        private static string Tag(string text, string open, string close)
        {
            string trimmed = text.Trim(); if (trimmed.Length == 0) return text;
            int lead = text.IndexOf(trimmed, StringComparison.Ordinal);
            return text.Substring(0, lead) + open + trimmed + close + text.Substring(lead + trimmed.Length);
        }

        private string Picture(BitmapSource image)
        {
            notes.Images++;
            if (path == null) return "[图片]";
            string folder = Path.GetFileNameWithoutExtension(path) + "_assets";
            string directory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), folder); Directory.CreateDirectory(directory);
            string name = "image-" + (++images) + ".png";
            using (var stream = File.Create(Path.Combine(directory, name))) { var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image)); encoder.Save(stream); }
            return "![图片](" + Uri.EscapeDataString(folder) + "/" + name + ")";
        }

        // Backslashes go only where a character would otherwise be read as a mark.
        private static string Escape(string text)
        {
            var value = new StringBuilder(text.Length + 8);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i], next = i + 1 < text.Length ? text[i + 1] : '\0', previous = i > 0 ? text[i - 1] : '\0';
                if (c == '\\' && next != '\0' && Punctuation.IndexOf(next) >= 0) value.Append("\\\\");
                else if (c == '*' || c == '`') value.Append('\\').Append(c);
                else if (c == '_' && (previous == '\0' || !char.IsLetterOrDigit(previous) || next == '\0' || !char.IsLetterOrDigit(next))) value.Append("\\_");
                else if ((c == '=' || c == '~') && next == c) { value.Append('\\').Append(c).Append('\\').Append(next); i++; }
                else if (c == '[' && text.IndexOf("](", i, StringComparison.Ordinal) > i) value.Append("\\[");
                else if (c == '<' && (char.IsLetter(next) || next == '/' || next == '!')) value.Append("\\<");
                else value.Append(c);
            }
            return value.ToString();
        }
        private static string EscapeLineStart(string text)
        {
            if (HeadingStart.IsMatch(text) || ListStart.IsMatch(text) || text.StartsWith(">", StringComparison.Ordinal) || text.StartsWith("|", StringComparison.Ordinal) || RuleLine.IsMatch(text.Split('\n')[0])) return "\\" + text;
            var number = NumberStart.Match(text);
            if (number.Success) return number.Groups[1].Value + "\\" + text.Substring(number.Groups[1].Length);
            return text;
        }
    }
}
