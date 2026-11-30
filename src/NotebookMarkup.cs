using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace ClipboardPlusPlus
{
    // Styles of rich notes beyond plain paragraphs: two heading levels sized from the note's body text, quotes, code
    // blocks and inline code. The style itself marks the kind, so saved notes need nothing else.
    internal static class NotebookBlocks
    {
        internal const double Heading1 = 1.7, Heading2 = 1.4;
        internal static readonly FontFamily CodeFont = new FontFamily("Consolas, SimSun");
        internal static readonly Color CodeColor = (Color)ColorConverter.ConvertFromString("#EFE9DE");
        internal static readonly Color HighlightColor = (Color)ColorConverter.ConvertFromString("#FFF0BC");
        internal static readonly Color QuoteColor = (Color)ColorConverter.ConvertFromString("#C8602F");
        private static readonly Thickness QuoteBar = new Thickness(3, 0, 0, 0), QuoteInset = new Thickness(14, 0, 0, 0), CodeInset = new Thickness(12, 8, 12, 8);

        internal static Brush Fill(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }

        internal static bool IsHeading(Block block) { var paragraph = block as Paragraph; return paragraph != null && paragraph.FontWeight == FontWeights.SemiBold; }
        // 1 or 2 for a heading, 0 for other blocks. A first-level heading is set at 1.7 times the body text, a second-level one at 1.4.
        internal static int HeadingLevel(Block block, double body) { return !IsHeading(block) ? 0 : block.FontSize >= body * 1.55 ? 1 : 2; }
        internal static double HeadingSize(int level, double body) { return Math.Round(body * (level == 1 ? Heading1 : Heading2)); }
        internal static bool IsQuote(Block block) { var paragraph = block as Paragraph; return paragraph != null && paragraph.BorderThickness.Left >= 2 && !IsCode(paragraph); }
        internal static bool IsCode(Block block)
        {
            var paragraph = block as Paragraph;
            return paragraph != null && paragraph.FontFamily.Source == CodeFont.Source && paragraph.Padding.Left >= 8 && paragraph.BorderThickness.Left < 2;
        }
        internal static bool IsCodeText(TextElement element)
        {
            var brush = element.Background as SolidColorBrush;
            return brush != null && brush.Color == CodeColor && element.FontFamily.Source == CodeFont.Source;
        }

        // A heading's size and weight go on its text too: a whole-note size change leaves its own size on every run.
        internal static void SetHeading(Paragraph paragraph, int level, double body)
        {
            var content = new TextRange(paragraph.ContentStart, paragraph.ContentEnd);
            if (level == 0)
            {
                paragraph.FontSize = body; content.ApplyPropertyValue(TextElement.FontSizeProperty, body);
                paragraph.ClearValue(TextElement.FontWeightProperty); paragraph.ClearValue(Block.MarginProperty);
                foreach (var inline in Inlines(paragraph.Inlines)) if (inline.FontWeight == FontWeights.SemiBold) inline.ClearValue(TextElement.FontWeightProperty);
                return;
            }
            double size = HeadingSize(level, body);
            paragraph.FontSize = size; paragraph.FontWeight = FontWeights.SemiBold; paragraph.Margin = new Thickness(0, 12, 0, 8);
            content.ApplyPropertyValue(TextElement.FontSizeProperty, size);
            content.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.SemiBold);
        }
        internal static void SetQuote(Paragraph paragraph, bool on)
        {
            if (!on) { paragraph.ClearValue(Block.BorderBrushProperty); paragraph.ClearValue(Block.BorderThicknessProperty); paragraph.ClearValue(Block.PaddingProperty); return; }
            paragraph.BorderBrush = Fill(QuoteColor); paragraph.BorderThickness = QuoteBar; paragraph.Padding = QuoteInset;
        }
        internal static void SetCode(Paragraph paragraph, double body)
        {
            // An empty quote line can become the code block; the quote's bar would keep it from reading as one.
            paragraph.ClearValue(Block.BorderBrushProperty); paragraph.ClearValue(Block.BorderThicknessProperty);
            paragraph.FontFamily = CodeFont; paragraph.Background = Fill(CodeColor); paragraph.Padding = CodeInset;
            paragraph.Margin = new Thickness(0, 4, 0, 10); paragraph.TextIndent = 0; paragraph.FontSize = body;
            var content = new TextRange(paragraph.ContentStart, paragraph.ContentEnd);
            content.ApplyPropertyValue(TextElement.FontFamilyProperty, CodeFont);
            content.ApplyPropertyValue(TextElement.FontSizeProperty, body);
        }
        // Saved packages may drop a paragraph's own background; loading paints code blocks again.
        internal static void Repaint(FlowDocument document)
        {
            foreach (var block in document.Blocks) if (IsCode(block) && block.Background == null) block.Background = Fill(CodeColor);
        }
        internal static IEnumerable<Inline> Inlines(InlineCollection inlines)
        {
            foreach (var inline in inlines)
            {
                yield return inline;
                var span = inline as Span;
                if (span != null) foreach (var child in Inlines(span.Inlines)) yield return child;
            }
        }
        // Formatting a checklist row could not keep: links, pictures, line breaks, colours, highlights and type styles.
        internal static bool HasFormatting(Paragraph paragraph)
        {
            foreach (var inline in Inlines(paragraph.Inlines))
            {
                if (inline is Hyperlink || inline is InlineUIContainer || inline is LineBreak) return true;
                if (inline.FontWeight.ToOpenTypeWeight() >= 600 || inline.FontStyle != FontStyles.Normal) return true;
                if (inline.TextDecorations != null && inline.TextDecorations.Count > 0) return true;
                var back = inline.Background as SolidColorBrush; if (back != null && back.Color.A > 0) return true;
                var ink = inline.Foreground as SolidColorBrush; var body = paragraph.Foreground as SolidColorBrush;
                if (ink != null && body != null && ink.Color != body.Color) return true;
            }
            return false;
        }
        // GitHub-style anchor of a heading, as the links of a converted table of contents name them.
        internal static string Slug(string text)
        {
            var slug = new StringBuilder();
            foreach (char c in (text ?? "").Trim().ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_') slug.Append(c);
                else if (c == ' ') slug.Append('-');
            }
            return slug.ToString();
        }
    }

    // What one smart conversion changed, for the notice after it.
    internal sealed class NotebookConversion
    {
        internal int Headings, ListItems, Checklists, Quotes, CodeBlocks, Tables, Bold, Highlights, Strikes, InlineCode, Links, Images, Styles, FormattedTasks;
        internal int Total { get { return Headings + ListItems + Checklists + Quotes + CodeBlocks + Tables + Bold + Highlights + Strikes + InlineCode + Links + Images + Styles; } }
        internal string Message
        {
            get
            {
                string skipped = FormattedTasks > 0 ? FormattedTasks + " 段带格式，未转为清单" : "";
                if (Total == 0) return (skipped.Length > 0 ? skipped : "没有找到可转换的写法") + "。可以写 # 标题、- 列表、【】清单、> 引用、**加粗**、==高亮==，再按 Ctrl+M";
                var parts = new List<string>();
                Add(parts, "标题", Headings); Add(parts, "列表", ListItems); Add(parts, "清单", Checklists); Add(parts, "引用", Quotes); Add(parts, "代码块", CodeBlocks);
                Add(parts, "表格", Tables); Add(parts, "加粗", Bold); Add(parts, "高亮", Highlights); Add(parts, "删除线", Strikes); Add(parts, "行内代码", InlineCode);
                Add(parts, "链接", Links); Add(parts, "图片", Images); Add(parts, "颜色或下划线", Styles);
                return "已转换 " + Total + " 处：" + string.Join("、", parts) + (skipped.Length > 0 ? "；" + skipped : "") + " · Ctrl+Z 还原";
            }
        }
        private static void Add(List<string> parts, string name, int count) { if (count > 0) parts.Add(name + " " + count); }
    }

    internal enum MarkupKind { Escape, Code, Image, Link, Html, Bold, Highlight, Strike }

    // One piece of written formatting inside a line: [Start, End) is all of it, Open and Close the marks around its content.
    internal sealed class MarkupSpan
    {
        internal MarkupKind Kind;
        internal int Start, End, Open, Close;
        internal string Url, Tag, Style;
        internal int ContentStart { get { return Start + Open; } }
        internal int ContentEnd { get { return End - Close; } }
    }

    // The characters of one paragraph with the document position of each: pictures count as one character and line
    // breaks as "\n", so offsets found in the text lead straight back to the document.
    internal sealed class ParagraphChars
    {
        internal const char Object = '￼';
        private readonly StringBuilder text = new StringBuilder();
        private readonly List<int> offsets = new List<int>();
        private readonly List<TextPointer> starts = new List<TextPointer>();
        private readonly List<bool> plain = new List<bool>();
        private readonly TextPointer end;
        internal ParagraphChars(Paragraph paragraph)
        {
            end = paragraph.ContentEnd;
            for (var position = paragraph.ContentStart; position != null && position.CompareTo(end) < 0;)
            {
                var context = position.GetPointerContext(LogicalDirection.Forward);
                if (context == TextPointerContext.Text)
                {
                    string run = position.GetTextInRun(LogicalDirection.Forward);
                    if (run.Length == 0) { position = position.GetNextContextPosition(LogicalDirection.Forward); continue; }
                    Add(position, true, run); position = position.GetPositionAtOffset(run.Length, LogicalDirection.Forward);
                }
                else if (context == TextPointerContext.EmbeddedElement) { Add(position, false, Object.ToString()); position = position.GetNextContextPosition(LogicalDirection.Forward); }
                else if (context == TextPointerContext.ElementStart && position.GetAdjacentElement(LogicalDirection.Forward) is LineBreak)
                { Add(position, false, "\n"); position = ((LineBreak)position.GetAdjacentElement(LogicalDirection.Forward)).ElementEnd; }
                else position = position.GetNextContextPosition(LogicalDirection.Forward);
            }
        }
        private void Add(TextPointer start, bool isText, string value) { offsets.Add(text.Length); starts.Add(start); plain.Add(isText); text.Append(value); }
        internal string Text { get { return text.ToString(); } }
        internal int Length { get { return text.Length; } }
        internal bool HasObjects { get { return plain.Any(p => !p); } }
        // The position just before character index (the paragraph's end at Length).
        internal TextPointer At(int index)
        {
            if (index >= text.Length || offsets.Count == 0) return end;
            int low = 0, high = offsets.Count - 1;
            while (low < high) { int mid = (low + high + 1) / 2; if (offsets[mid] <= index) low = mid; else high = mid - 1; }
            if (!plain[low]) return starts[low];
            return starts[low].GetPositionAtOffset(index - offsets[low], LogicalDirection.Forward);
        }
        // The first index at or after a position, or the last at or before it.
        internal int After(TextPointer position)
        {
            int low = 0, high = text.Length;
            while (low < high) { int mid = (low + high) / 2; if (At(mid).CompareTo(position) >= 0) high = mid; else low = mid + 1; }
            return low;
        }
        internal int Before(TextPointer position)
        {
            int low = 0, high = text.Length;
            while (low < high) { int mid = (low + high + 1) / 2; if (At(mid).CompareTo(position) <= 0) low = mid; else high = mid - 1; }
            return low;
        }
    }

    // Markdown written in rich notes: the marks the smart conversion turns into formatting. Patterns run on a masked copy
    // of the text in which escaped characters ("\*") and code are hidden, so they never start or end a mark.
    internal static class NotebookMarkup
    {
        private const string Punctuation = "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~";
        private const char Hidden = '\u0001';
        internal static readonly Regex HeadingMark = new Regex(@"^ {0,3}(?<h>[#＃]{1,6})[ 　]+(?=\S)", RegexOptions.CultureInvariant);
        internal static readonly Regex TaskMark = new Regex(@"^[ \t]*(?:[-*+－][ 　]+)?(?:\[(?<x>[ xX]?)\]|【(?<x>[ 　xX]?)】|［(?<x>[ xX]?)］)(?:[ 　]+(?=\S)|[ 　]*$)", RegexOptions.CultureInvariant);
        internal static readonly Regex BulletMark = new Regex(@"^[ \t]*[-*+－][ 　]+(?=\S)", RegexOptions.CultureInvariant);
        internal static readonly Regex NumberMark = new Regex(@"^[ \t]*(?<n>\d{1,9})[.)][ 　]+(?=\S)", RegexOptions.CultureInvariant);
        internal static readonly Regex QuoteMark = new Regex(@"^ {0,3}(?:>(?![>＞》])[ 　]?|[＞》](?![>＞》])[ 　]+)(?=\S)", RegexOptions.CultureInvariant);
        // The mark alone: an empty line of the quote above or below it. On its own it is just a character.
        internal static readonly Regex QuoteBlank = new Regex(@"^ {0,3}[>＞》][^\S\n]*$", RegexOptions.CultureInvariant);
        internal static readonly Regex FenceMark = new Regex(@"^ {0,3}(?<f>`{3,}|~{3,})[ \t]*(?<info>[^`\s]*)[ \t]*$", RegexOptions.CultureInvariant);
        internal static readonly Regex TableRow = new Regex(@"^[ \t]*\|.*\|[ \t]*$", RegexOptions.CultureInvariant);
        internal static readonly Regex TableRule = new Regex(@"^[ \t]*\|?[ \t]*:?-{3,}:?[ \t]*(?:\|[ \t]*:?-{3,}:?[ \t]*)*\|?[ \t]*$", RegexOptions.CultureInvariant);
        private static readonly Regex CodeSpan = new Regex(@"(?<m>`+)(?!`)(?<c>.+?)(?<!`)\k<m>(?!`)", RegexOptions.CultureInvariant);
        private static readonly Regex ImageMark = new Regex(@"!\[(?<c>[^\]\n]*)\]\((?<u>[^)\s]+)(?:[ \t]+""[^""\n]*"")?\)", RegexOptions.CultureInvariant);
        private static readonly Regex LinkMark = new Regex(@"\[(?<c>[^\]\n]+)\]\((?<u>[^)\s]+)(?:[ \t]+""[^""\n]*"")?\)", RegexOptions.CultureInvariant);
        private static readonly Regex WideLink = new Regex(@"【(?<c>[^】\n]+)】（(?<u>(?:https?://|mailto:)[^）\s]+)）", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex HtmlMark = new Regex(@"<(?<t>span|mark|u|b|strong|i|em|s|del)(?:\s+style\s*=\s*""(?<s>[^""]*)"")?\s*>(?<c>.*?)</\k<t>\s*>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex BoldMark = new Regex(@"(?:\*\*|＊＊)(?![\s*＊])(?<c>.+?)(?<![\s*＊])(?:\*\*|＊＊)", RegexOptions.CultureInvariant);
        private static readonly Regex HighlightMark = new Regex(@"(?:==|＝＝)(?![\s=＝])(?<c>.+?)(?<![\s=＝])(?:==|＝＝)", RegexOptions.CultureInvariant);
        private static readonly Regex StrikeMark = new Regex(@"~~(?![\s~])(?<c>.+?)(?<![\s~])~~", RegexOptions.CultureInvariant);
        private static readonly Regex StyleColor = new Regex(@"(?:^|;)\s*color\s*:\s*(?<v>#[0-9a-fA-F]{6})", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex StyleBack = new Regex(@"background(?:-color)?\s*:\s*(?<v>#[0-9a-fA-F]{6})", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        // The text with escapes hidden; the escapes themselves come back as spans whose backslash is removed.
        internal static string Mask(string text, List<MarkupSpan> escapes)
        {
            var chars = text.ToCharArray();
            for (int i = 0; i + 1 < chars.Length; i++)
            {
                if (chars[i] != '\\' || Punctuation.IndexOf(chars[i + 1]) < 0) continue;
                if (escapes != null) escapes.Add(new MarkupSpan { Kind = MarkupKind.Escape, Start = i, End = i + 2, Open = 1 });
                chars[i] = Hidden; chars[i + 1] = Hidden; i++;
            }
            return new string(chars);
        }

        // Every piece of written formatting in a line, nested ones included and crossing ones left out.
        internal static List<MarkupSpan> Parse(string text)
        {
            var escapes = new List<MarkupSpan>();
            var masked = Mask(text, escapes).ToCharArray();
            var found = new List<MarkupSpan>();
            foreach (Match m in CodeSpan.Matches(new string(masked)))
            {
                int marks = m.Groups["m"].Length;
                found.Add(new MarkupSpan { Kind = MarkupKind.Code, Start = m.Index, End = m.Index + m.Length, Open = marks, Close = marks });
                for (int i = m.Index; i < m.Index + m.Length; i++) masked[i] = Hidden;
            }
            // Text in code stays as written, backslashes included.
            escapes.RemoveAll(e => found.Any(c => e.Start >= c.Start && e.Start < c.End));
            string value = new string(masked);
            foreach (Match m in ImageMark.Matches(value))
                found.Add(new MarkupSpan { Kind = MarkupKind.Image, Start = m.Index, End = m.Index + m.Length, Open = 2, Close = m.Length - 2 - m.Groups["c"].Length, Url = text.Substring(m.Groups["u"].Index, m.Groups["u"].Length) });
            foreach (Match m in LinkMark.Matches(value))
            {
                if (m.Index > 0 && value[m.Index - 1] == '!') continue;
                string url = text.Substring(m.Groups["u"].Index, m.Groups["u"].Length);
                if (LinkTarget(url) == null) continue;
                found.Add(new MarkupSpan { Kind = MarkupKind.Link, Start = m.Index, End = m.Index + m.Length, Open = 1, Close = m.Length - 1 - m.Groups["c"].Length, Url = url });
            }
            foreach (Match m in WideLink.Matches(value))
                found.Add(new MarkupSpan { Kind = MarkupKind.Link, Start = m.Index, End = m.Index + m.Length, Open = 1, Close = m.Length - 1 - m.Groups["c"].Length, Url = m.Groups["u"].Value });
            foreach (Match m in HtmlMark.Matches(value))
            {
                var content = m.Groups["c"];
                found.Add(new MarkupSpan { Kind = MarkupKind.Html, Start = m.Index, End = m.Index + m.Length, Open = content.Index - m.Index, Close = m.Index + m.Length - content.Index - content.Length,
                    Tag = m.Groups["t"].Value.ToLowerInvariant(), Style = m.Groups["s"].Success ? text.Substring(m.Groups["s"].Index, m.Groups["s"].Length) : "" });
            }
            AddPairs(found, BoldMark, value, MarkupKind.Bold);
            AddPairs(found, HighlightMark, value, MarkupKind.Highlight);
            AddPairs(found, StrikeMark, value, MarkupKind.Strike);
            var accepted = new List<MarkupSpan>();
            foreach (var span in found.OrderBy(s => s.Start).ThenByDescending(s => s.End - s.Start))
                if (span.End > span.Start && !accepted.Any(a => Crosses(a, span))) accepted.Add(span);
            accepted.AddRange(escapes.Where(e => !accepted.Any(a => a.Kind == MarkupKind.Code && e.Start >= a.Start && e.Start < a.End)));
            return accepted;
        }
        private static void AddPairs(List<MarkupSpan> found, Regex pattern, string value, MarkupKind kind)
        {
            foreach (Match m in pattern.Matches(value))
            {
                var content = m.Groups["c"];
                found.Add(new MarkupSpan { Kind = kind, Start = m.Index, End = m.Index + m.Length, Open = content.Index - m.Index, Close = m.Index + m.Length - content.Index - content.Length });
            }
        }
        // Two spans cross when each holds only part of the other; nesting and separate spans are fine.
        private static bool Crosses(MarkupSpan a, MarkupSpan b)
        {
            bool overlap = a.Start < b.End && b.Start < a.End;
            bool nested = a.Start <= b.Start && b.End <= a.End || b.Start <= a.Start && a.End <= b.End;
            return overlap && !nested || a.Start == b.Start && a.End == b.End;
        }

        // Web, mail and notebook links, and anchors of a table of contents ("#标题"). Other addresses stay as text.
        internal static Uri LinkTarget(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            if (url[0] == '#') return new Uri(url, UriKind.Relative);
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return null;
            return uri.Scheme == "http" || uri.Scheme == "https" || uri.Scheme == "mailto" || uri.Scheme == "note" ? uri : null;
        }
        internal static Color? StyleValue(string style, bool background)
        {
            var match = (background ? StyleBack : StyleColor).Match(style ?? "");
            if (!match.Success) return null;
            return (Color)ColorConverter.ConvertFromString(match.Groups["v"].Value);
        }

        // The text a line reads as once its marks are gone: what a checklist row keeps.
        internal static string Plain(string text)
        {
            // Each mark is cut on its own, from the end of the line backwards, so nested marks keep their places.
            var cuts = new List<KeyValuePair<int, int>>();
            foreach (var span in Parse(text))
            {
                if (span.Kind == MarkupKind.Image) continue;
                cuts.Add(new KeyValuePair<int, int>(span.ContentEnd, span.Close)); cuts.Add(new KeyValuePair<int, int>(span.Start, span.Open));
            }
            var value = new StringBuilder(text);
            foreach (var cut in cuts.Where(c => c.Value > 0).OrderByDescending(c => c.Key)) value.Remove(cut.Key, cut.Value);
            return value.ToString();
        }

        // Plain text that reads like Markdown: two or more marked lines, or one with paired marks, as AI answers are written.
        internal static bool LooksLikeMarkdown(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 200000) return false;
            int blocks = 0;
            foreach (var raw in text.Split('\n').Take(400))
            {
                string line = Mask(raw.TrimEnd('\r'), null);
                if (HeadingMark.IsMatch(line) || TaskMark.IsMatch(line) || BulletMark.IsMatch(line) || NumberMark.IsMatch(line) || QuoteMark.IsMatch(line) || FenceMark.IsMatch(line) || TableRow.IsMatch(line)) blocks++;
                if (blocks >= 2) return true;
            }
            string masked = Mask(text.Length > 20000 ? text.Substring(0, 20000) : text, null);
            int inline = BoldMark.Matches(masked).Count + HighlightMark.Matches(masked).Count + CodeSpan.Matches(masked).Count + LinkMark.Matches(masked).Count;
            return blocks >= 1 && inline >= 1 || inline >= 2;
        }

        // Cells of a table line, split at unescaped bars; the outer bars are optional.
        internal static List<string> Cells(string line)
        {
            string masked = Mask(line, null); var cells = new List<string>(); int start = 0;
            for (int i = 0; i <= masked.Length; i++)
                if (i == masked.Length || masked[i] == '|') { cells.Add(line.Substring(start, i - start).Trim()); start = i + 1; }
            if (cells.Count > 0 && cells[0].Length == 0 && masked.TrimStart().StartsWith("|", StringComparison.Ordinal)) cells.RemoveAt(0);
            if (cells.Count > 0 && cells[cells.Count - 1].Length == 0 && masked.TrimEnd().EndsWith("|", StringComparison.Ordinal)) cells.RemoveAt(cells.Count - 1);
            return cells;
        }

        // A local picture a Markdown line names: an absolute file path or one relative to the notebooks folder.
        internal static string ResolveImage(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            try
            {
                Uri uri; string path;
                if (Uri.TryCreate(url, UriKind.Absolute, out uri)) { if (!uri.IsFile) return null; path = uri.LocalPath; }
                else path = Path.GetFullPath(Path.Combine(Store.Root, "notebooks", Uri.UnescapeDataString(url)));
                return File.Exists(path) && new FileInfo(path).Length <= 25 * 1024 * 1024 ? path : null;
            }
            catch (Exception) { return null; }
        }
    }
}
