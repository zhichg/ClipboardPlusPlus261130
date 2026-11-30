using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private static string Quotes(NotebookEditor editor)
        {
            // Each block as its text, quotes in brackets.
            return string.Join("|", editor.Document.Blocks.Select(b => NotebookBlocks.IsQuote(b) ? "[" + BlockText(b) + "]" : BlockText(b)));
        }
        private static string ConvertedQuotes(NotebookEditor editor, string text)
        {
            editor.Text = text; editor.SelectAll(); editor.SmartConvert(); return Quotes(editor);
        }
        private static Paragraph Line(NotebookEditor editor, int index) { return (Paragraph)editor.Document.Blocks.ElementAt(index); }
        private static void SelectLines(NotebookEditor editor, int first, int last) { editor.Selection.Select(Line(editor, first).ContentStart, Line(editor, last).ContentEnd); }

        // The longest unbroken stretch of the quote bar in a rendering of the element, and how far its weakest pixel is from the bar's colour.
        private static int WholeBar(FrameworkElement element, out int weakest)
        {
            double scale = PresentationSource.FromVisual(element).CompositionTarget.TransformToDevice.M11;
            int width = (int)Math.Ceiling(element.ActualWidth * scale), height = (int)Math.Ceiling(element.ActualHeight * scale);
            var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            var back = new DrawingVisual(); using (var drawing = back.RenderOpen()) drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, element.ActualWidth, element.ActualHeight));
            bitmap.Render(back); bitmap.Render(element);
            var pixels = new byte[width * height * 4]; bitmap.CopyPixels(pixels, width * 4, 0);
            Func<int, int, int> distance = (x, y) => { int i = (y * width + x) * 4; return Math.Max(Math.Abs(pixels[i] - 0x2F), Math.Max(Math.Abs(pixels[i + 1] - 0x60), Math.Abs(pixels[i + 2] - 0xC8))); };
            int best = 0; weakest = 255;
            for (int x = 0; x < Math.Min(width, 40 * scale); x++)
                for (int y = 0; y < height;)
                {
                    int from = y, worst = 0; while (y < height && distance(x, y) <= 120) { if (y > from && y + 1 < height && distance(x, y + 1) <= 120) worst = Math.Max(worst, distance(x, y)); y++; }
                    if (y - from > best || y - from == best && best > 0 && worst < weakest) { best = y - from; weakest = worst; }
                    if (y == from) y++;
                }
            return (int)Math.Round(best / scale);
        }
        private static NotebookQuoteBar QuoteBar(RichTextBox box)
        {
            var adorners = AdornerLayer.GetAdornerLayer(box).GetAdorners(box); return adorners == null ? null : adorners.OfType<NotebookQuoteBar>().FirstOrDefault();
        }

        private async Task VerifyNotebookQuotes(string output, Action<string, bool> assert)
        {
            var originals = state.Notebooks.Select(n => n.Clone()).ToArray(); string originalId = state.ActiveNotebookId;
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var created = NotebookState.Create(""); created.Name = "引用验证"; LoadNotebooks(new[] { created }, created.Id); var note = ActiveNotebook;
            var editor = RichEditor; window.UpdateLayout();

            string source = "# 标题\r\n\r\n> 第一段。\r\n>\r\n> 第二段比较长，用来看换行之后竖线是不是一整条：后面接着写一些没有特别含义的示例文字，长到在默认窗口宽度下必定折成两行，才看得出换行处有没有断开。\r\n\r\n## 小标题\r\n\r\n正文";
            editor.Text = source; editor.SelectAll(); var result = editor.SmartConvert();
            var blocks = editor.Document.Blocks.ToArray();
            assert("引用中间单独一行的 > 成为空引用行，不再显示符号", Quotes(editor).StartsWith("标题||[第一段。]|[]|[第二段", StringComparison.Ordinal) && !editor.Text.Contains(">") && result.Quotes == 3);
            string exported = NotebookMarkdown.Write(editor.Document, null, editor.BodyFontSize, null).Replace("\n", "\r\n");
            assert("带空行的引用导出后与原文一字不差", exported == source + "\r\n");
            ApplicationCommands.Undo.Execute(null, editor);
            assert("一次撤销还原含空行的引用", editor.Text == source && !editor.Document.Blocks.Any(NotebookBlocks.IsQuote));
            ApplicationCommands.Redo.Execute(null, editor);
            assert("重做后空引用行仍在", editor.Document.Blocks.Count(NotebookBlocks.IsQuote) == 3 && !editor.Text.Contains(">"));

            editor.CaretPosition = editor.Document.ContentEnd; await Task.Delay(60); window.UpdateLayout(); FlushDispatcher();
            var bar = QuoteBar(editor); double top = Line(editor, 2).ContentStart.GetCharacterRect(LogicalDirection.Forward).Top, bottom = Line(editor, 4).ContentEnd.GetCharacterRect(LogicalDirection.Backward).Bottom;
            var decorator = FindAncestor<AdornerDecorator>(editor); int weakest, whole = WholeBar(decorator, out weakest);
            assert("相邻引用段之间补上竖线，文档里的段距不变", bar != null && bar.Gaps.Length == 2 && bar.Gaps.All(g => g.Width == 3 && g.Height > 3 && g.Height < 12) && Line(editor, 2).Margin == new Thickness(0, 0, 0, 6));
            assert("竖线从第一段到最后一段是不断的一整条（" + whole + " / " + Math.Round(bottom - top) + "，最弱处相差 " + weakest + "）", Math.Abs(whole - (bottom - top)) <= 1 && weakest <= 4);
            ScreenshotElement(decorator, Path.Combine(output, "引用.png"));
            SetNotebookFontSize(18); await Task.Delay(60); window.UpdateLayout(); FlushDispatcher();
            top = Line(editor, 2).ContentStart.GetCharacterRect(LogicalDirection.Forward).Top; bottom = Line(editor, 4).ContentEnd.GetCharacterRect(LogicalDirection.Backward).Bottom;
            whole = WholeBar(decorator, out weakest);
            assert("改字号后竖线仍是一整条", Math.Abs(whole - (bottom - top)) <= 1 && weakest <= 4);
            Line(editor, 2).TextIndent = 20; Line(editor, 3).TextIndent = 20; Line(editor, 4).TextIndent = 20; await Task.Delay(60); window.UpdateLayout(); FlushDispatcher();
            whole = WholeBar(decorator, out weakest); assert("首行缩进的引用补线位置不偏", Math.Abs(whole - (bottom - top)) <= 1 && weakest <= 4);
            Line(editor, 4).TextAlignment = TextAlignment.Center; await Task.Delay(60); window.UpdateLayout(); FlushDispatcher();
            whole = WholeBar(decorator, out weakest); assert("居中的引用补线位置不偏", Math.Abs(whole - (bottom - top)) <= 1 && weakest <= 4);
            editor.CaretPosition = Line(editor, 3).ContentStart; editor.ToggleQuote(); await Task.Delay(60); window.UpdateLayout(); FlushDispatcher();
            assert("取消中间一行的引用后不再补线", bar.Gaps.Length == 0);
            ApplicationCommands.Undo.Execute(null, editor); await Task.Delay(60); window.UpdateLayout(); FlushDispatcher();
            assert("撤销后补线恢复", bar.Gaps.Length == 2);
            FlushNotebook(); loadingNotebook = true; try { LoadNotebookEditor(note); } finally { loadingNotebook = false; }
            await Task.Delay(60); window.UpdateLayout(); FlushDispatcher();
            assert("空引用行保存后原样恢复，重新打开即有补线", Quotes(editor).Contains("[第一段。]|[]|[第二段") && QuoteBar(editor).Gaps.Length == 2);
            notebookReading = true; RefreshNotebookReading(); await Task.Delay(60); window.UpdateLayout(); FlushDispatcher();
            var reading = VisualDescendants<RichTextBox>(Get<StackPanel>("NotebookReadingSections")).First(b => b.Document.Blocks.Any(NotebookBlocks.IsQuote));
            assert("折叠阅读里的引用同样连成一条", QuoteBar(reading) != null && QuoteBar(reading).Gaps.Length == 2 && QuoteBar(editor).Gaps.Length == 0);
            notebookReading = false; RefreshNotebookReading(); await Task.Delay(60); window.UpdateLayout(); FlushDispatcher();
            string filler = string.Concat(Enumerable.Repeat("填充一行\r\n", 120));
            editor.Text = filler + "> 甲\r\n>\r\n> 乙\r\n" + filler; editor.SelectAll(); editor.SmartConvert(); editor.ScrollToHome(); await Task.Delay(60); window.UpdateLayout(); FlushDispatcher();
            assert("看不见的引用不补线", editor.Document.Blocks.Count(NotebookBlocks.IsQuote) == 3 && QuoteBar(editor).Gaps.Length == 0);
            Func<double> firstBottom = () => editor.Document.Blocks.First(NotebookBlocks.IsQuote).ContentEnd.GetCharacterRect(LogicalDirection.Backward).Bottom;
            editor.ScrollToVerticalOffset(editor.VerticalOffset + firstBottom() - 200); await Task.Delay(60); window.UpdateLayout(); FlushDispatcher();
            bool arrived = QuoteBar(editor).Gaps.Length == 2 && Math.Abs(QuoteBar(editor).Gaps[0].Top - firstBottom()) < 1;
            editor.ScrollToVerticalOffset(editor.VerticalOffset + 60); await Task.Delay(60); window.UpdateLayout(); FlushDispatcher();
            assert("滚动到引用时补线跟上位置", arrived && QuoteBar(editor).Gaps.Length == 2 && Math.Abs(QuoteBar(editor).Gaps[0].Top - firstBottom()) < 1 && Math.Abs(firstBottom() - 140) < 2);
            editor.ScrollToVerticalOffset(editor.VerticalOffset + firstBottom() + 2); await Task.Delay(60); window.UpdateLayout(); FlushDispatcher();
            assert("上一段刚滚出顶端时，露出的空隙仍有补线", firstBottom() < 0 && QuoteBar(editor).Gaps.Length == 2 && QuoteBar(editor).Gaps[0].Bottom > 0);
            editor.ScrollToEnd(); await Task.Delay(60); window.UpdateLayout(); FlushDispatcher();
            assert("滚过引用之后不再补线", QuoteBar(editor).Gaps.Length == 0);
            editor.Text = "| 名称 | 状态 |\r\n| --- | --- |\r\n| 甲 | 乙 |\r\n- 项目\r\n> 甲\r\n> 乙\r\n\r\n> 丙\r\n>\r\n> 丁\r\n正文"; editor.SelectAll(); editor.SmartConvert(); await Task.Delay(60); window.UpdateLayout(); FlushDispatcher();
            assert("表格、列表下面的几段引用各自连成一条", QuoteBar(editor).Gaps.Length == 3 && Quotes(editor).EndsWith("[甲]|[乙]||[丙]|[]|[丁]|正文", StringComparison.Ordinal));

            assert("> 后带空格或制表符的空行同样并入", ConvertedQuotes(editor, "> 甲\r\n> \r\n>  \r\n>\t\r\n> 乙") == "[甲]|[]|[]|[]|[乙]");
            assert("引用开头与结尾的空行同样并入", ConvertedQuotes(editor, ">\r\n> 甲\r\n>\r\n正文") == "[]|[甲]|[]|正文");
            assert("全角 ＞ 与 》 的空行同样并入", ConvertedQuotes(editor, "＞ 甲\r\n＞\r\n＞ 乙") == "[甲]|[]|[乙]" && ConvertedQuotes(editor, "》 甲\r\n》\r\n》 乙") == "[甲]|[]|[乙]");
            assert("行首缩进三格以内的 > 同样并入", ConvertedQuotes(editor, "   > 甲\r\n   >\r\n   > 乙") == "[甲]|[]|[乙]");
            assert("空引用行不带走其他写法：空行隔开的是两段引用", ConvertedQuotes(editor, "> 甲\r\n\r\n> 乙") == "[甲]||[乙]");
            assert("旁边没有引用时，单独的 > 原样保留", ConvertedQuotes(editor, "正文\r\n>\r\n正文") == "正文|>|正文" && ConvertedQuotes(editor, ">") == ">" && ConvertedQuotes(editor, ">\r\n>") == ">|>");
            assert("转义的 \\> 与 >> 不当作空引用行", ConvertedQuotes(editor, "> 甲\r\n\\>\r\n> 乙") == "[甲]|>|[乙]" && ConvertedQuotes(editor, "> 甲\r\n>>\r\n> 乙") == "[甲]|>>|[乙]");
            string fenced = ConvertedQuotes(editor, "> 甲\r\n```\r\n>\r\n```\r\n正文");
            assert("代码块里的 > 原样保留", fenced == "[甲]|>|正文" && NotebookBlocks.IsCode(Line(editor, 1)));
            assert("引用后面接列表或标题时，空行只归引用", ConvertedQuotes(editor, "> 甲\r\n>\r\n# 标题") == "[甲]|[]|标题");

            // A note converted before this worked: quotes on both sides, the mark between them still a character.
            editor.Text = "> 甲\r\n>\r\n> 乙\r\n正文"; SelectLines(editor, 0, 0); editor.SmartConvert(); SelectLines(editor, 2, 2); editor.SmartConvert();
            assert("只选引用行时不动没选的 >", Quotes(editor) == "[甲]|>|[乙]|正文");
            FlushNotebook(); loadingNotebook = true; try { LoadNotebookEditor(note); } finally { loadingNotebook = false; }
            editor.CaretPosition = Line(editor, 1).ContentStart; var repaired = editor.SmartConvert();
            assert("旧笔记把光标放到残留的 > 上按 Ctrl+M 即可补好", Quotes(editor) == "[甲]|[]|[乙]|正文" && repaired.Quotes == 1 && repaired.Message.StartsWith("已转换 1 处：引用 1", StringComparison.Ordinal));
            editor.Text = "> 甲\r\n>\r\n> 乙"; SelectLines(editor, 1, 1); editor.SmartConvert();
            assert("两边都还没转换时，只选 > 不转换", Quotes(editor) == "> 甲|>|> 乙");
            editor.Text = "> 甲\r\n>\r\n> 乙"; SelectLines(editor, 1, 2); editor.SmartConvert();
            assert("选区里有相邻的引用行时，> 一并转换", Quotes(editor) == "> 甲|[]|[乙]");

            ConvertedQuotes(editor, "> 甲\r\n>\r\n> 乙"); editor.CaretPosition = Line(editor, 1).ContentStart; editor.Focus(); EditingCommands.EnterParagraphBreak.Execute(null, editor);
            assert("空引用行按回车回到正文", Quotes(editor) == "[甲]||[乙]");
            ConvertedQuotes(editor, "> 甲\r\n>\r\n> 乙"); editor.CaretPosition = Line(editor, 1).ContentStart; editor.InsertCodeBlock();
            assert("空引用行可以变成代码块，不留竖线", NotebookBlocks.IsCode(Line(editor, 1)) && !NotebookBlocks.IsQuote(Line(editor, 1)) && Line(editor, 1).BorderThickness.Left == 0);

            toastTimer.Stop(); Get<Border>("ToastBorder").Visibility = Visibility.Collapsed;
            LoadNotebooks(originals, originalId); QueueSave(true);
        }
    }
}
