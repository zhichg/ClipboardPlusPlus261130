using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private static string BlockText(Block block) { return new TextRange(block.ContentStart, block.ContentEnd).Text; }
        private static Run RunWith(FlowDocument document, string text)
        {
            foreach (var paragraph in NotebookChecklist.Paragraphs(document))
                foreach (var inline in NotebookBlocks.Inlines(paragraph.Inlines))
                {
                    var run = inline as Run; if (run != null && run.Text.Contains(text)) return run;
                }
            return null;
        }
        private static Brush BackOf(Run run)
        {
            for (TextElement element = run; element != null && !(element is Paragraph); element = element.Parent as TextElement) if (element.Background != null) return element.Background;
            return null;
        }

        private async Task VerifySmartConvert(string output, Action<string, bool> assert)
        {
            var originals = state.Notebooks.Select(n => n.Clone()).ToArray(); string originalId = state.ActiveNotebookId;
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (notebookFeatureMenu != null) notebookFeatureMenu.IsOpen = false;
            var editor = RichEditor;
            TestNotebookNameDialog(dialog => { ((TextBox)dialog.FindName("NotebookNameEditor")).Text = "转换验证"; ((Button)dialog.FindName("NotebookNameSaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }, NewNotebook, "新建记事本");
            var note = ActiveNotebook; window.UpdateLayout();
            var placeholder = Get<TextBlock>("NotebookPlaceholder");
            string hint = string.Concat(placeholder.Inlines.OfType<Run>().Select(r => r.Text));
            assert("新建记事本就是富文本：工具栏没有预览按钮，空白页提示 Ctrl+M", note != null && !notebookButtons.ContainsKey("Preview") && placeholder.IsVisible && hint.Contains("在这里记录内容") && hint.Contains("Ctrl+M"));
            Screenshot(Path.Combine(output, "新建记事本提示.png"));
            editor.Selection.Text = "随手记"; FlushNotebook();
            assert("新篇保存为富文本格式文件", !string.IsNullOrEmpty(note.RichFile) && note.RichFile.EndsWith(".xamlpack", StringComparison.Ordinal));

            string source = string.Join("\r\n", new[] {
                "# 一级标题", "## 二级标题", "### 三级标题", "- 第一项", "- 第二项", "1. 编号一", "2. 编号二", "- [ ] 待办事项", "- [x] 已完成", "【】 中文清单",
                "> 引用的话", "```python", "var a = 1;", "```", "| 名称 | 状态 |", "| --- | --- |", "| 富文本 | **完成** |",
                "这是 **加粗**、==高亮==、~~删除~~、`代码` 和 [链接](https://example.com)。", "1、中文编号不变", "#标签 不变", "转义 \\*星号\\*" });
            editor.Text = source; editor.SelectAll();
            var result = editor.SmartConvert();
            var blocks = editor.Document.Blocks.ToArray(); var paragraphs = blocks.OfType<Paragraph>().ToArray();
            File.WriteAllText(Path.Combine(output, "转换结构.txt"), string.Join("\r\n", blocks.Select(b => b.GetType().Name + (b is List ? " " + ((List)b).MarkerStyle + " ×" + ((List)b).ListItems.Count : "") + " [" + BlockText(b).Replace("\r\n", "⏎") + "]")));
            var headings = paragraphs.Where(NotebookBlocks.IsHeading).ToArray();
            assert("一级、二级标题按正文比例设置，三级标题并为二级", headings.Length == 3 && headings[0].FontSize == 24 && BlockText(headings[0]) == "一级标题" &&
                headings[1].FontSize == 20 && headings[2].FontSize == 20 && BlockText(headings[2]) == "三级标题");
            var lists = blocks.OfType<List>().ToArray();
            assert("项目符号与编号各成一个列表", lists.Length == 2 && lists[0].MarkerStyle == TextMarkerStyle.Disc && lists[0].ListItems.Count == 2 && lists[1].MarkerStyle == TextMarkerStyle.Decimal && lists[1].ListItems.Count == 2 &&
                BlockText(lists[0].ListItems.FirstListItem.Blocks.FirstBlock).EndsWith("第一项", StringComparison.Ordinal));
            var rows = editor.ChecklistBlocks.Select(NotebookChecklist.ItemOf).ToArray();
            assert("- [ ]、- [x] 和【】都成为清单组件", rows.Length == 3 && rows[0].Text == "待办事项" && !rows[0].IsDone && rows[1].IsDone && rows[2].Text == "中文清单");
            var quote = paragraphs.FirstOrDefault(NotebookBlocks.IsQuote); var code = paragraphs.FirstOrDefault(NotebookBlocks.IsCode);
            assert("引用带左侧竖线，代码块原样保留且不写语言名", quote != null && BlockText(quote) == "引用的话" && code != null && BlockText(code) == "var a = 1;");
            var table = blocks.OfType<Table>().FirstOrDefault();
            assert("表格转成真正的表格，表头加粗", table != null && table.RowGroups[0].Rows.Count == 2 && BlockText(table.RowGroups[0].Rows[0].Cells[0].Blocks.FirstBlock) == "名称" &&
                ((Paragraph)table.RowGroups[0].Rows[0].Cells[0].Blocks.FirstBlock).FontWeight == FontWeights.Bold && RunWith(editor.Document, "完成").FontWeight == FontWeights.Bold);
            var bold = RunWith(editor.Document, "加粗"); var mark = RunWith(editor.Document, "高亮"); var strike = RunWith(editor.Document, "删除"); var inlineCode = RunWith(editor.Document, "代码");
            var link = NotebookChecklist.Paragraphs(editor.Document).SelectMany(p => NotebookBlocks.Inlines(p.Inlines)).OfType<Hyperlink>().FirstOrDefault();
            var highlight = mark == null ? null : BackOf(mark) as SolidColorBrush;
            assert("加粗、橙色高亮、删除线、行内代码和网址链接都成为格式", bold != null && bold.FontWeight == FontWeights.Bold && highlight != null && highlight.Color == NotebookBlocks.HighlightColor &&
                strike != null && strike.TextDecorations.Any(d => d.Location == TextDecorationLocation.Strikethrough) && inlineCode != null && NotebookBlocks.IsCodeText(inlineCode) &&
                link != null && link.NavigateUri.AbsoluteUri == "https://example.com/" && BlockText(paragraphs.First(p => BlockText(p).StartsWith("这是", StringComparison.Ordinal))) == "这是 加粗、高亮、删除、代码 和 链接。");
            assert("1、#标签 保持原样，转义符号去掉反斜杠", paragraphs.Any(p => BlockText(p) == "1、中文编号不变") && paragraphs.Any(p => BlockText(p) == "#标签 不变") && paragraphs.Any(p => BlockText(p) == "转义 *星号*"));
            assert("转换结果按种类计数", result.Headings == 3 && result.ListItems == 4 && result.Checklists == 3 && result.Quotes == 1 && result.CodeBlocks == 1 && result.Tables == 1 &&
                result.Bold == 2 && result.Highlights == 1 && result.Strikes == 1 && result.InlineCode == 1 && result.Links == 1 && result.Message.StartsWith("已转换 ", StringComparison.Ordinal));
            Screenshot(Path.Combine(output, "智能转换后.png"));
            ApplicationCommands.Undo.Execute(null, editor);
            assert("一次 Ctrl+Z 还原整次转换", editor.Text == source && !editor.ChecklistBlocks.Any() && !editor.Document.Blocks.OfType<Table>().Any());
            ApplicationCommands.Redo.Execute(null, editor);
            assert("Ctrl+Y 重新应用转换", editor.ChecklistBlocks.Count == 3 && editor.Document.Blocks.OfType<Table>().Any());

            SetNotebookFontSize(18);
            headings = editor.Document.Blocks.OfType<Paragraph>().Where(NotebookBlocks.IsHeading).ToArray();
            assert("改全文字号时标题按比例一起缩放", headings.Length == 3 && headings[0].FontSize == 31 && headings[1].FontSize == 25 && editor.BodyFontSize == 18 &&
                RunWith(editor.Document, "一级标题").FontSize == 31);
            editor.CaretPosition = headings[1].ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
            EditingCommands.EnterParagraphBreak.Execute(null, editor);
            var opened = editor.CaretPosition.Paragraph;
            assert("标题末尾回车，下一行回到正文格式", opened != null && opened.PreviousBlock == headings[1] && !NotebookBlocks.IsHeading(opened) && opened.FontSize == 18);
            ApplicationCommands.Undo.Execute(null, editor);
            editor.CaretPosition = headings[0].ContentStart.GetInsertionPosition(LogicalDirection.Forward); editor.SetHeadingLevel(0);
            assert("Ctrl+0 把标题改回本篇正文字号", !NotebookBlocks.IsHeading(headings[0]) && headings[0].FontSize == 18 && RunWith(editor.Document, "一级标题").FontWeight != FontWeights.SemiBold);
            editor.SetHeadingLevel(2);
            assert("Ctrl+2 在任意位置把这一行设为二级标题", NotebookBlocks.HeadingLevel(headings[0], 18) == 2 && headings[0].FontSize == 25);
            editor.SetHeadingLevel(1);
            code = editor.Document.Blocks.OfType<Paragraph>().First(NotebookBlocks.IsCode);
            editor.CaretPosition = code.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
            EditingCommands.EnterParagraphBreak.Execute(null, editor);
            assert("代码块里回车只换行", NotebookBlocks.IsCode(code) && code.Inlines.OfType<LineBreak>().Count() == 1 && editor.CaretPosition.Paragraph == code);
            ApplicationCommands.Undo.Execute(null, editor);

            string folder = Path.Combine(output, "转换导出"); Directory.CreateDirectory(folder); string path = Path.Combine(folder, "转换验证.md");
            string notice = ExportNotebookTo(path, 2); string exported = File.ReadAllText(path).Replace("\r\n", "\n");
            assert("导出 Markdown 写出标准写法：标题不带加粗、清单之间不空行、默认颜色不写", exported.StartsWith("# 一级标题\n", StringComparison.Ordinal) && exported.Contains("## 二级标题") && !exported.Contains("**一级标题**") &&
                exported.Contains("- [ ] 待办事项\n- [x] 已完成") && exported.Contains("> 引用的话") && exported.Contains("```\nvar a = 1;\n```") && exported.Contains("| 名称 | 状态 |") &&
                exported.Contains("**加粗**") && exported.Contains("==高亮==") && exported.Contains("~~删除~~") && exported.Contains("`代码`") && exported.Contains("[链接](https://example.com)") &&
                exported.Contains("转义 \\*星号\\*") && !exported.Contains("color:#382C23") && !exported.Contains("<span"));
            assert("导出完成提示写明近似", notice.StartsWith("已导出 Markdown", StringComparison.Ordinal) && notice.Contains("字号 18 未写入"));
            var round = new NotebookEditor(); round.LoadNote(NotebookState.Create(exported.Replace("\n", "\r\n"))); round.SelectAll();
            var again = round.SmartConvert();
            assert("导出的 Markdown 再按 Ctrl+M 能完整转回", again.Headings == 3 && again.ListItems == 4 && again.Checklists == 3 && again.Quotes == 1 && again.CodeBlocks == 1 && again.Tables == 1 &&
                round.Document.Blocks.OfType<Paragraph>().Any(p => BlockText(p) == "转义 *星号*"));

            FlushNotebook(); loadingNotebook = true; try { LoadNotebookEditor(note); } finally { loadingNotebook = false; }
            paragraphs = editor.Document.Blocks.OfType<Paragraph>().ToArray(); code = paragraphs.FirstOrDefault(NotebookBlocks.IsCode); quote = paragraphs.FirstOrDefault(NotebookBlocks.IsQuote);
            assert("引用、代码块、标题、表格和清单保存后原样恢复", code != null && quote != null && quote.BorderThickness.Left == 3 && paragraphs.Count(NotebookBlocks.IsHeading) == 3 &&
                editor.Document.Blocks.OfType<Table>().Any() && editor.ChecklistBlocks.Count == 3 && code.Background is SolidColorBrush && ((SolidColorBrush)code.Background).Color == NotebookBlocks.CodeColor);

            editor.Text = "旧的 **不转换**\r\n第二行";
            editor.CaretPosition = editor.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward); editor.Selection.Text = " ==新高亮==";
            editor.CaretPosition = editor.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
            var recent = editor.SmartConvert();
            assert("没选文字时只转换刚写过的段落", recent.Highlights == 1 && recent.Bold == 0 && editor.Text == "旧的 **不转换**\r\n第二行 新高亮");
            editor.CaretPosition = editor.Document.Blocks.FirstBlock.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
            var caretOnly = editor.SmartConvert();
            assert("光标所在的段落总会转换", caretOnly.Bold == 1 && editor.Text == "旧的 不转换\r\n第二行 新高亮");
            var nothing = editor.SmartConvert();
            assert("没有可转换的写法时提示支持的写法", nothing.Total == 0 && nothing.Message.Contains("没有找到可转换的写法") && nothing.Message.Contains("Ctrl+M"));

            editor.Text = "前 **粗** 后 **也粗**";
            editor.Select(editor.Text.IndexOf("**粗**", StringComparison.Ordinal), "**粗**".Length);
            var exact = editor.SmartConvert();
            assert("框选只转换选中的部分", exact.Bold == 1 && editor.Text == "前 粗 后 **也粗**");
            editor.Text = "【】 周五前定稿"; editor.Select(3, 2); ApplyNotebookColor("#C43838", false);
            editor.SelectAll(); var skipped = editor.SmartConvert();
            assert("带颜色的段落不会被转成清单而丢掉格式", skipped.FormattedTasks == 1 && skipped.Checklists == 0 && !editor.ChecklistBlocks.Any() && skipped.Message.Contains("未转为清单"));

            editor.Text = "开头"; editor.CaretPosition = editor.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
            toastTimer.Stop(); Get<TextBlock>("ToastText").Text = "";
            string pasted = "\r\n## 粘贴的标题\r\n- 粘贴的项目";
            var data = new DataObject(); data.SetData(DataFormats.UnicodeText, pasted);
            var pasting = new DataObjectPastingEventArgs(data, false, DataFormats.UnicodeText); editor.RaiseEvent(pasting);
            editor.Selection.Text = pasted; // what the paste itself then inserts
            await Task.Delay(80);
            assert("粘贴像 Markdown 的文字时提示按 Ctrl+M", Get<TextBlock>("ToastText").Text.Contains("Ctrl+M"));
            editor.CaretPosition = editor.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
            var fromPaste = editor.SmartConvert();
            assert("刚粘贴的几段都会被转换", fromPaste.Headings == 1 && fromPaste.ListItems == 1);

            editor.Text = "- [小标题](#小标题)\r\n正文\r\n## 小标题\r\n内容"; editor.SelectAll(); editor.SmartConvert();
            var anchor = NotebookChecklist.Paragraphs(editor.Document).SelectMany(p => NotebookBlocks.Inlines(p.Inlines)).OfType<Hyperlink>().FirstOrDefault();
            bool jumped = anchor != null && !anchor.NavigateUri.IsAbsoluteUri && editor.JumpToAnchor(anchor.NavigateUri.OriginalString);
            assert("目录链接 Ctrl+单击跳到对应标题", jumped && editor.CaretPosition.Paragraph != null && BlockText(editor.CaretPosition.Paragraph) == "小标题" && NotebookBlocks.IsHeading(editor.CaretPosition.Paragraph));

            editor.Text = "引用这段\r\n加删除线";
            editor.CaretPosition = editor.Document.Blocks.FirstBlock.ContentStart.GetInsertionPosition(LogicalDirection.Forward); editor.ToggleQuote();
            editor.Select(editor.Text.IndexOf("删除线", StringComparison.Ordinal), 3); editor.ToggleStrikethrough();
            assert("格式菜单的引用与删除线直接作用于富文本", NotebookBlocks.IsQuote((Paragraph)editor.Document.Blocks.FirstBlock) &&
                RunWith(editor.Document, "删除线").TextDecorations.Any(d => d.Location == TextDecorationLocation.Strikethrough));
            ShowNotebookFormat(); notebookFeatureMenu.UpdateLayout();
            var items = notebookFeatureMenu.Items.OfType<MenuItem>().ToArray();
            assert("格式菜单补齐删除线、行内代码、引用和智能转换，右列标出快捷键或写法", items.Any(i => (string)i.Header == "一级标题" && i.InputGestureText == "Ctrl+1") &&
                items.Any(i => (string)i.Header == "删除线" && i.InputGestureText == "~~文字~~") && items.Any(i => (string)i.Header == "行内代码") && items.Any(i => (string)i.Header == "引用") &&
                items.Any(i => (string)i.Header == "智能转换" && i.InputGestureText == "Ctrl+M"));
            ScreenshotElement(notebookFeatureMenu, Path.Combine(output, "格式菜单.png")); notebookFeatureMenu.IsOpen = false;
            ShowNotebookMore();
            var more = notebookFeatureMenu.Items.OfType<MenuItem>().Select(i => i.Header as string).ToArray();
            assert("更多菜单以复制为 Markdown 取代转换为 Markdown 源码", more.Contains("复制为 Markdown") && !more.Any(h => h != null && h.Contains("转换为 Markdown")));
            notebookFeatureMenu.IsOpen = false;
            ShowNotebookInsert();
            assert("插入菜单提供代码块", notebookFeatureMenu.Items.OfType<MenuItem>().Any(i => (string)i.Header == "代码块"));
            notebookFeatureMenu.IsOpen = false;

            toastTimer.Stop(); Get<Border>("ToastBorder").Visibility = Visibility.Collapsed;
            LoadNotebooks(originals, originalId); QueueSave(true);
        }
    }
}
