using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private async Task VerifyRegexSearch(string output, Action<string, bool> assert)
        {
            var originalNotes = state.Notebooks.Select(note => note.Clone()).ToArray(); string originalId = state.ActiveNotebookId;
            var originalEntries = entries.ToArray(); string page = CollectionTag(), kind = typeFilter; bool originalMode = state.RegexSearch;
            if (state.RegexSearch) ToggleRegexSearch();
            search.Clear(); var query = Get<TextBox>("NotebookSearch"); query.Clear();
            var first = NotebookState.Create("订单 #123\n电话 13800138000\n代码 AB12\n订单 #4567"); first.Name = "订单 A";
            var second = NotebookState.Create("订单 #9\n代码 AC333\n测试 foo foo"); second.Name = "客户B2026";
            var tagged = NotebookState.Create("普通内容"); tagged.Name = "正则[示例]"; tagged.Tags = "项目2026";
            var slow = NotebookState.Create(new string('a', 60000) + "!"); slow.Name = "复杂匹配测试";
            LoadNotebooks(new[] { first, second, tagged, slow }, first.Id);
            first = ActiveNotebook; second = state.Notebooks.Single(note => note.Id == second.Id);
            Navigate(Get<Button>("NavNotebook"), new RoutedEventArgs());
            Get<Button>("NotebookRegexToggle").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("记事本和历史搜索共用可见的正则开关", state.RegexSearch && System.Windows.Automation.AutomationProperties.GetItemStatus(Get<Button>("HistoryRegexToggle")) == "已开启");
            query.Text = @"订单 #\d+"; await Task.Delay(80); window.UpdateLayout(); notebookSearchHighlight.Refresh();
            assert("正则搜索列出不同记事本并选中实际变长命中", Get<ListBox>("NotebookSearchResults").Items.Count == 2 && RichEditor.SelectedText == "订单 #123" && notebookSearchHighlight.MatchCount == 2);
            Get<Button>("NextNotebookResult").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("切换其他结果按其实际匹配长度定位", ActiveNotebook.Id == second.Id && RichEditor.SelectedText == "订单 #9");
            query.Text = @"AB\d+|AC\d+";
            assert("或条件与数字规则同时匹配多篇", Get<ListBox>("NotebookList").Items.Count == 2 && RichEditor.SelectedText == "AC333");
            query.Text = @"^客户B2026$";
            assert("正则可只匹配笔记名称并清除正文旧选区", ActiveNotebook.Id == second.Id && RichEditor.SelectionLength == 0 && Get<ListBox>("NotebookList").Items.Count == 1);
            query.Text = @"项目20\d\d";
            assert("正则可匹配标签并显示标签摘要", Get<ListBox>("NotebookSearchResults").Items.Count == 1 && ((NotebookSearchResult)Get<ListBox>("NotebookSearchResults").Items[0]).Preview == "标签：项目2026");
            Get<Button>("NotebookRegexToggle").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); query.Text = "[";
            assert("关闭正则后特殊符号按原文搜索", !state.RegexSearch && NotebookSearchPattern.Error == null && Get<ListBox>("NotebookList").Items.Count == 1);
            Get<Button>("NotebookRegexToggle").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("无效表达式保留输入正文并显示错误", query.Text == "[" && NotebookSearchPattern.Error != null && Get<TextBlock>("NotebookSearchSummary").Text.Contains("无效") && Get<ListBox>("NotebookList").Items.Count == 0 && RichEditor.Text == tagged.Text);
            query.Text = @"(?m)^代码 \w+\d+$";
            assert("多行行首行尾规则正确定位正文", Get<ListBox>("NotebookList").Items.Count == 2 && RichEditor.SelectedText.StartsWith("代码 "));
            query.Text = @"(?<word>foo)\s+\k<word>";
            assert("分组与反向引用可匹配实际文本", ActiveNotebook.Id == second.Id && RichEditor.SelectedText == "foo foo");
            query.Text = @"(?=订单)"; await Task.Delay(60); window.UpdateLayout(); notebookSearchHighlight.Refresh();
            assert("零长度匹配可筛选且不生成虚假的高亮色块", Get<ListBox>("NotebookList").Items.Count == 2 && RichEditor.SelectionLength == 0 && notebookSearchHighlight.MatchCount == 0);
            var timer = Stopwatch.StartNew(); var zeroHits = new SearchPattern("(?=)", true).FindAll(new string('x', 1000000)); timer.Stop();
            assert("长文大量零宽命中也能在限定时间内结束", zeroHits.Count == 0 && timer.ElapsedMilliseconds < 1500);
            query.Text = @"(?-i:ab)\d+";
            assert("内联选项可以启用大小写敏感规则", Get<ListBox>("NotebookList").Items.Count == 0);
            query.Text = @"ab\d+"; await Task.Delay(60); window.UpdateLayout(); notebookSearchHighlight.Refresh();
            assert("默认忽略大小写并高亮实际命中", RichEditor.SelectedText == "AB12" && notebookSearchHighlight.MatchCount == 1 && notebookSearchHighlight.VisibleRectangles.Length == 1);
            Screenshot(Path.Combine(output, "正则搜索记事本.png"));
            var crlf = new SearchPattern(@"(?m)^代码 \d+$", true).Find("头\r\n代码 33\r\n末");
            assert("CRLF正文统一换行匹配后还原原文索引", crlf.HasValue && crlf.Value.Index == 3 && crlf.Value.Length == 5);
            query.Text = @"(a+)+$"; await Task.Delay(120); window.UpdateLayout();
            assert("复杂规则超时后停止匹配并显示提示", NotebookSearchPattern.Error != null && NotebookSearchPattern.Error.Contains("超时") && Get<ListBox>("NotebookList").Items.Count == 0 && query.Text == @"(a+)+$");
            query.Text = @"#\d+";
            assert("修改表达式后可从超时状态继续搜索", NotebookSearchPattern.Error == null && Get<ListBox>("NotebookList").Items.Count == 2);

            var folded = NotebookState.Create("正则测试\r\n\r\n订单 123 和 4567"); folded.Name = "折叠阅读正则";
            query.Clear(); LoadNotebooks(new[] { folded }, folded.Id); notebookReading = true; RefreshNotebookReading(); query.Text = @"\d+";
            await Task.Delay(100); window.UpdateLayout();
            var reader = VisualChild<RichTextBox>(Get<StackPanel>("NotebookReadingSections"));
            var mark = AdornerLayer.GetAdornerLayer(reader).GetAdorners(reader).OfType<NotebookSearchHighlight>().Single(); mark.Refresh();
            assert("折叠阅读正文按正则显示全部数字高亮", notebookReading && mark.MatchCount == 2 && mark.VisibleRectangles.Length == 2);
            query.Clear(); assert("清空正则搜索会立即移除阅读中的高亮", mark.MatchCount == 0 && mark.VisibleRectangles.Length == 0);
            notebookReading = false; RefreshNotebookReading();

            Navigate(Get<Button>("NavAll"), new RoutedEventArgs()); entries.Clear();
            var text = new ClipEntry { Id = "regex-text", Kind = "Text", Text = "订单123", Note = "电话 13800138000", CopiedAt = DateTime.Now, Bytes = 10 };
            var file = new ClipEntry { Id = "regex-file", Kind = "File", Paths = new[] { @"D:\reports\report-2026.pdf" }, CopiedAt = DateTime.Now, Bytes = 10 };
            entries.Add(text); entries.Add(file); RefreshUi();
            search.Text = @"订单\d+"; ApplyHistorySearch(); window.UpdateLayout();
            assert("历史正则筛选内容与数量同步", list.Items.Count == 1 && list.Items[0] == text && Get<TextBlock>("CountTypeAll").Text == "1");
            var row = RowPart(text, "RowTitle");
            assert("历史结果按实际匹配文字高亮", row != null && row.Inlines.OfType<Run>().Any(run => run.Background != null && run.Text == "订单123"));
            search.Text = @"report-\d{4}\.pdf$"; ApplyHistorySearch();
            assert("历史正则匹配文件名和路径", list.Items.Count == 1 && list.Items[0] == file && Get<TextBlock>("CountFile").Text == "1");
            Navigate(Get<Button>("NavNotes"), new RoutedEventArgs()); search.Text = @"138\d{8}"; ApplyHistorySearch();
            assert("备注范围中的正则匹配备注内容", list.Items.Count == 1 && list.Items[0] == text);
            search.Text = "["; ApplyHistorySearch();
            assert("历史无效正则有明确错误并保留可编辑输入", search.Text == "[" && list.Items.Count == 0 && Get<TextBlock>("EmptySubtitle").Text.Contains("无效"));
            Screenshot(Path.Combine(output, "无效正则提示.png"));
            search.Clear(); ApplyHistorySearch(); saveTimer.Stop(); SaveNow(); await saveTail;
            assert("正则开关偏好可保存到本地", store.Load().RegexSearch);
            await VerifyWorkspaceRestart(output, "重启正则搜索偏好", CollectionTag(), typeFilter, null, false, assert);

            entries.Clear(); foreach (var entry in originalEntries) entries.Add(entry);
            if (state.RegexSearch != originalMode) ToggleRegexSearch();
            query.Clear(); search.Clear(); LoadNotebooks(originalNotes, originalId);
            state.LastView = page; state.LastHistoryType = kind; RestoreWorkspaceState(); ApplyHistorySearch(); QueueSave(true);
        }
    }
}
