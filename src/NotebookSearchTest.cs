using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private async Task VerifyNotebookSearch(string output, Action<string, bool> assert)
        {
            var originals = state.Notebooks.Select(n => n.Clone()).ToArray(); string originalId = state.ActiveNotebookId;
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var editor = Get<NotebookEditor>("NotebookEditor"); var tabs = Get<ListBox>("NotebookList"); var searchBox = Get<TextBox>("NotebookSearch");
            var results = Get<ListBox>("NotebookSearchResults"); var resultPanel = Get<Border>("NotebookSearchResultsPanel");
            assert("历史和记事本搜索框及占位文字统一字号与垂直对齐", search.FontSize == searchBox.FontSize && search.FontSize == 12 &&
                Get<TextBlock>("SearchPlaceholder").FontSize == Get<TextBlock>("NotebookSearchPlaceholder").FontSize &&
                searchBox.FontSize == Get<TextBlock>("NotebookSearchPlaceholder").FontSize && search.VerticalContentAlignment == searchBox.VerticalContentAlignment);
            var plain = NotebookState.Create("大家"); plain.Name = "测试"; plain.Order = 2;
            var found = NotebookState.Create(string.Concat(Enumerable.Repeat("这里是搜索前的日常记录。\r\n", 160)) + "目标位置：26\r\n大小写：CaseSensitiveNeedle\r\n最后一行"); found.Name = "faf"; found.Order = 0;
            var other = NotebookState.Create("另一篇也有26，点击标签可以查看。"); other.Name = "另一篇"; other.Order = 1;
            LoadNotebooks(new[] { plain, other, found }, plain.Id);
            plain = state.Notebooks.Single(n => n.Id == plain.Id); found = state.Notebooks.Single(n => n.Id == found.Id); other = state.Notebooks.Single(n => n.Id == other.Id);
            var before = state.Notebooks.Select(n => n.Clone()).ToArray();
            searchBox.Focus(); searchBox.Text = "26";
            assert("搜索自动打开匹配记事本并同步标签、标题和正文", ActiveNotebook == found && tabs.SelectedItem == found && Get<TextBlock>("NotebookDocumentTitle").Text == "faf" && editor.Text == found.Text && tabs.Items.Count == 2);
            assert("搜索命中正文且输入框保持焦点", editor.SelectedText == "26" && editor.SelectionStart == editor.Text.IndexOf("26", StringComparison.Ordinal) && searchBox.IsKeyboardFocused && editor.IsInactiveSelectionHighlightEnabled);
            assert("结果区同时列出不同记事本的名称与命中摘要", resultPanel.IsVisible && results.Items.Count == 2 &&
                results.Items.Cast<NotebookSearchResult>().Select(r => r.Note.Id).SequenceEqual(new[] { found.Id, other.Id }) &&
                results.Items.Cast<NotebookSearchResult>().All(r => r.Preview.Contains("26")) && Get<TextBlock>("NotebookSearchSummary").Text.Contains("2 篇"));
            await Task.Delay(80); window.UpdateLayout(); var rect = editor.GetRectFromCharacterIndex(editor.SelectionStart);
            assert("长文自动滚动到命中文字并保持可见", editor.VerticalOffset > 0 && rect.Top >= -1 && rect.Bottom <= editor.ViewportHeight + 1);
            Screenshot(Path.Combine(output, "搜索自动定位.png"));
            results.SelectedIndex = 1;
            assert("点击搜索结果可打开第二篇并同步侧栏与高亮", ActiveNotebook == other && tabs.SelectedItem == other && editor.SelectedText == "26" && ((NotebookSearchResult)results.SelectedItem).Note == other);
            var sameRows = results.ItemsSource;
            Get<Button>("NextNotebookResult").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("下一篇循环打开其他结果且保留结果列表", ActiveNotebook == found && results.Items.Count == 2 && ReferenceEquals(sameRows, results.ItemsSource));
            searchBox.Focus(); HandleNotebookSearchKey(Key.Enter, ModifierKeys.Shift);
            assert("ShiftEnter返回上一篇并保留搜索焦点", ActiveNotebook == other && searchBox.IsKeyboardFocused);
            HandleNotebookSearchKey(Key.Enter, ModifierKeys.None);
            assert("Enter继续浏览其他命中记事本", ActiveNotebook == found && searchBox.IsKeyboardFocused);
            tabs.SelectedItem = other;
            assert("点击其他匹配标签同步定位其正文", ActiveNotebook == other && editor.Text == other.Text && editor.SelectedText == "26");
            searchBox.Focus(); searchBox.Text = "2"; searchBox.Text = "26";
            assert("当前记事本仍匹配时连续输入不跳到其他结果", ActiveNotebook == other && editor.SelectedText == "26" && searchBox.IsKeyboardFocused);
            searchBox.Text = "  casesensitiveNEEDLE  ";
            assert("忽略大小写和首尾空格并定位完整关键词", ActiveNotebook == found && editor.SelectedText == "CaseSensitiveNeedle" && searchBox.IsKeyboardFocused);
            searchBox.Text = "faf";
            assert("仅名称匹配也打开对应正文并清除旧高亮", ActiveNotebook == found && tabs.SelectedItem == found && editor.Text == found.Text && editor.SelectionLength == 0);
            assert("名称命中结果显示来源且单篇时禁用切换", results.Items.Count == 1 && ((NotebookSearchResult)results.Items[0]).Preview.StartsWith("名称匹配") && !Get<Button>("NextNotebookResult").IsEnabled);
            searchBox.Text = "测试";
            assert("搜索名称自动切换到匹配记事本", ActiveNotebook == plain && editor.Text == "大家" && editor.SelectionLength == 0);
            searchBox.Text = "26"; searchBox.Text = "大家";
            await Task.Delay(80); window.UpdateLayout();
            assert("快速更换关键词不执行过期文档的延迟定位", ActiveNotebook == plain && editor.SelectedText == "大家" && editor.VerticalOffset == 0 && searchBox.IsKeyboardFocused);
            searchBox.Text = "26"; searchBox.Clear(); editor.ScrollToHome();
            await Task.Delay(80); window.UpdateLayout();
            assert("清空搜索恢复全部标签并取消待执行的定位", ActiveNotebook == found && tabs.Items.Count == 3 && editor.SelectionLength == 0 && editor.VerticalOffset == 0);
            assert("清空搜索收起结果区并移除旧结果", resultPanel.Visibility == Visibility.Collapsed && results.Items.Count == 0);
            searchBox.Text = "26"; editor.Select(0, 0); editor.ScrollToHome();
            await Task.Delay(80); window.UpdateLayout();
            assert("手动移动光标后不被延迟搜索抢回位置", ActiveNotebook == found && editor.SelectionStart == 0 && editor.SelectionLength == 0 && editor.VerticalOffset == 0);
            searchBox.Text = "26没有这个结果";
            await Task.Delay(80); window.UpdateLayout();
            assert("无结果保留当前正文并清除过期搜索高亮", ActiveNotebook == found && tabs.Items.Count == 0 && Get<TextBlock>("NotebookListEmpty").IsVisible && editor.Text == found.Text && editor.SelectionLength == 0);
            assert("无结果明确显示提示并禁用切换", resultPanel.IsVisible && results.Items.Count == 0 && Get<TextBlock>("NotebookSearchSummary").Text.Contains("没有匹配") && !Get<Button>("PreviousNotebookResult").IsEnabled);
            searchBox.Text = "   ";
            assert("纯空格查询不自动切换或选中文本", tabs.Items.Count == 3 && ActiveNotebook == found && editor.SelectionLength == 0);
            assert("纯空格查询不展示结果区", resultPanel.Visibility == Visibility.Collapsed);
            assert("搜索不修改内容、名称、顺序或编辑时间", before.Select(n => n.Id).SequenceEqual(state.Notebooks.Select(n => n.Id)) && before.All(n => { var current = state.Notebooks.Single(item => item.Id == n.Id); return n.Name == current.Name && n.Text == current.Text && n.Order == current.Order && n.UpdatedAt == current.UpdatedAt; }));
            searchBox.Clear(); editor.Focus(); editor.CaretIndex = editor.Text.Length;
            System.Windows.Documents.EditingCommands.Backspace.Execute(null, editor); string edited = editor.Text;
            searchBox.Focus(); searchBox.Text = "26";
            assert("同篇搜索不清空已有撤销记录或修改正文", editor.CanUndo && editor.Text == edited && editor.SelectedText == "26");
            ApplicationCommands.Undo.Execute(null, editor);
            assert("搜索后撤销仍恢复真实编辑内容", editor.Text == before.Single(n => n.Id == found.Id).Text);
            searchBox.Clear(); SelectNotebook(plain); searchBox.Focus(); searchBox.Text = "26";
            await WaitForNotebookAutosave(); var saved = store.Load();
            assert("自动定位后的当前记事本保存为上次打开项", saved.ActiveNotebookId == found.Id && before.Select(n => n.Id).SequenceEqual(saved.Notebooks.Select(n => n.Id)) && before.All(n => saved.Notebooks.Single(item => item.Id == n.Id).Text == n.Text));
            LoadNotebooks(saved.Notebooks, saved.ActiveNotebookId);
            assert("重载恢复搜索打开的正文且不保留旧高亮", state.ActiveNotebookId == found.Id && Get<TextBlock>("NotebookDocumentTitle").Text == "faf" && searchBox.Text == "" && editor.SelectionLength == 0);

            var wrapped = NotebookState.Create(new string('长', 6500) + "折行定位关键词" + new string('尾', 300)); wrapped.Name = "折行记事本";
            LoadNotebooks(new[] { plain, wrapped }, plain.Id); searchBox.Focus(); searchBox.Text = "折行定位关键词";
            await Task.Delay(80); window.UpdateLayout(); rect = editor.GetRectFromCharacterIndex(editor.SelectionStart);
            assert("自动折行长段落同样滚动到实际命中行", state.ActiveNotebookId == wrapped.Id && editor.SelectedText == "折行定位关键词" && editor.VerticalOffset > 0 && rect.Top >= -1 && rect.Bottom <= editor.ViewportHeight + 1 && searchBox.IsKeyboardFocused);
            Screenshot(Path.Combine(output, "折行长文搜索定位.png"));
            var unicode = NotebookState.Create("第一行\n🙂前缀\n命中文字26\n结尾"); unicode.Name = "换行与Unicode";
            LoadNotebooks(new[] { plain, unicode }, plain.Id); searchBox.Focus(); searchBox.Text = "26";
            assert("LF换行和emoji前缀不偏移命中位置", state.ActiveNotebookId == unicode.Id && editor.SelectedText == "26" && editor.SelectionStart == editor.Text.IndexOf("26", StringComparison.Ordinal));
            searchBox.Text = "🙂前缀";
            assert("包含emoji的关键词按完整文本选中", editor.SelectedText == "🙂前缀" && searchBox.IsKeyboardFocused);
            assert("摘要保留Unicode关键词", ((NotebookSearchResult)results.Items[0]).Preview.Contains("🙂前缀"));
            searchBox.Focus(); assert("搜索框Esc清空关键词并保留窗口", HandleNotebookSearchKey(Key.Escape, ModifierKeys.None) && window.IsVisible && searchBox.Text == "" && resultPanel.Visibility == Visibility.Collapsed);

            var tagged = NotebookState.Create("只通过标签匹配的正文"); tagged.Name = "标签笔记"; tagged.Tags = "CaseTag";
            var archived = NotebookState.Create("CaseTag"); archived.Archived = true;
            LoadNotebooks(new[] { plain, tagged, archived }, plain.Id); searchBox.Focus(); searchBox.Text = "casetag";
            assert("标签匹配显示标签摘要且全部范围排除归档", results.Items.Count == 1 && ((NotebookSearchResult)results.Items[0]).Note.Id == tagged.Id && ((NotebookSearchResult)results.Items[0]).Preview == "标签：CaseTag");
            state.NotebookScope = NotebookState.Archive; SearchNotebooks();
            assert("结果遵循当前文件夹或归档范围", results.Items.Count == 1 && ((NotebookSearchResult)results.Items[0]).Note.Id == archived.Id && Get<TextBlock>("NotebookSearchSummary").Text.StartsWith("已归档"));
            state.NotebookScope = null;
            var many = Enumerable.Range(0, 12).Select(i => { var n = NotebookState.Create("共同关键词，来自第 " + (i + 1) + " 篇。"); n.Name = "搜索结果 " + (i + 1); n.Order = i; return n; }).ToArray();
            LoadNotebooks(many, many[0].Id); searchBox.Focus(); searchBox.Text = "共同关键词"; window.UpdateLayout();
            assert("多篇结果全部保留且列表限高不挤占正文", results.Items.Count == 12 && results.ActualHeight <= 140 && editor.ViewportHeight > 100);
            results.SelectedIndex = 11; window.UpdateLayout();
            assert("滚动列表中最后一篇同样可以打开", ActiveNotebook.Id == many[11].Id && editor.SelectedText == "共同关键词");
            Screenshot(Path.Combine(output, "多篇搜索结果.png"));
            LoadNotebooks(new[] { plain, unicode }, unicode.Id);
            searchBox.Clear(); Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); searchBox.Text = "大家";
            assert("隐藏记事本时不因程序更新搜索而切换正文", state.ActiveNotebookId == unicode.Id);
            LoadNotebooks(originals, originalId); QueueSave(true);
            await VerifyNotebookSearchHighlights(output, assert);
        }
    }
}
