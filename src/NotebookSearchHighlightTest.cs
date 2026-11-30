using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private static string SearchHighlightDocumentMarkup(NotebookEditor editor)
        {
            using (var stream = new MemoryStream())
            {
                new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd).Save(stream, DataFormats.Xaml);
                stream.Position = 0; using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
            }
        }

        private async Task VerifyNotebookSearchHighlights(string output, Action<string, bool> assert)
        {
            var originals = state.Notebooks.Select(n => n.Clone()).ToArray(); string originalId = state.ActiveNotebookId;
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (notebookFeatureMenu != null) notebookFeatureMenu.IsOpen = false;
            var editor = RichEditor; var query = Get<TextBox>("NotebookSearch");
            var first = NotebookState.Create("关键词：第一处关键词，第二处关键词。\n🙂前缀 NeEdLe\nneedle\n末尾。"); first.Name = "高亮演示";
            var second = NotebookState.Create("另一篇也有关键词。关键词都应显示高亮。"); second.Name = "另一篇";
            LoadNotebooks(new[] { first, second }, first.Id);
            editor.Select(0, 3); editor.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, Brushes.LightGreen);
            editor.Select(0, 0);
            string markup = SearchHighlightDocumentMarkup(editor); long revision = notebookRevision;
            DateTime edited = ActiveNotebook.UpdatedAt;
            query.Focus(); query.Text = "关键词";
            await Task.Delay(100); window.UpdateLayout(); notebookSearchHighlight.Refresh();
            assert("正文所有重复命中均有独立搜索标记", notebookSearchHighlight.MatchCount == 3 && notebookSearchHighlight.VisibleRectangles.Length == 3);
            assert("搜索高亮不修改富文本、编辑时间和保存版本", markup == SearchHighlightDocumentMarkup(editor) && edited == ActiveNotebook.UpdatedAt && revision == notebookRevision);
            editor.Focus(); editor.Select(editor.Text.Length, 0); await Task.Delay(80); window.UpdateLayout();
            assert("光标移开及输入框失焦后命中仍持续高亮", notebookSearchHighlight.VisibleRectangles.Length == 3 && editor.SelectionLength == 0);
            Screenshot(Path.Combine(output, "正文全部命中高亮.png"));
            query.Focus(); query.Text = "needle";
            await Task.Delay(80); window.UpdateLayout(); notebookSearchHighlight.Refresh();
            assert("大小写不敏感且换行与emoji后高亮位置准确", notebookSearchHighlight.MatchCount == 2 && notebookSearchHighlight.VisibleRectangles.Length == 2 &&
                notebookSearchHighlight.VisibleRectangles.All(r => r.Width > 5 && r.Top >= 0 && r.Bottom <= editor.ActualHeight));
            query.Clear();
            assert("清空搜索立即移除正文高亮并保留原有底色", notebookSearchHighlight.MatchCount == 0 && notebookSearchHighlight.VisibleRectangles.Length == 0 && markup == SearchHighlightDocumentMarkup(editor));
            query.Text = "关键词"; Get<Button>("NextNotebookResult").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(80); window.UpdateLayout(); notebookSearchHighlight.Refresh();
            assert("切换结果后仅显示新记事本的命中高亮", ActiveNotebook.Id == second.Id && notebookSearchHighlight.MatchCount == 2 && notebookSearchHighlight.VisibleRectangles.Length == 2);
            query.Text = "没有对应文字"; await Task.Delay(80); window.UpdateLayout(); notebookSearchHighlight.Refresh();
            assert("无匹配时移除旧记事本搜索标记", notebookSearchHighlight.MatchCount == 0 && notebookSearchHighlight.VisibleRectangles.Length == 0);
            query.Clear(); SelectNotebook(state.Notebooks.Single(n => n.Id == first.Id));
            query.Text = "needle\nneedle"; await Task.Delay(80); window.UpdateLayout(); notebookSearchHighlight.Refresh();
            assert("跨段落关键词分别标记两行且没有整行色块", notebookSearchHighlight.MatchCount == 1 && notebookSearchHighlight.VisibleRectangles.Length == 2 && notebookSearchHighlight.VisibleRectangles.All(r => r.Width < 150));
            query.Text = "关键词"; notebookReading = true; RefreshNotebookReading();
            await Task.Delay(80); window.UpdateLayout();
            var readingBox = VisualChild<RichTextBox>(Get<StackPanel>("NotebookReadingSections"));
            var readingMarks = readingBox == null ? null : AdornerLayer.GetAdornerLayer(readingBox).GetAdorners(readingBox).OfType<NotebookSearchHighlight>().FirstOrDefault();
            if (readingMarks != null) readingMarks.Refresh();
            assert("折叠阅读中的正文同样显示所有命中高亮", readingMarks != null && readingMarks.MatchCount == 3 && readingMarks.VisibleRectangles.Length == 3);
            query.Clear();
            assert("折叠阅读中清空查询立即清除高亮", readingMarks != null && readingMarks.VisibleRectangles.Length == 0 && readingMarks.MatchCount == 0);
            notebookReading = false; RefreshNotebookReading();
            query.Clear();
            var longNote = NotebookState.Create(string.Join("\n", Enumerable.Range(0, 160).Select(i => "第 " + i + " 行有关键词，滚动后仍应正确标记。"))); longNote.Name = "长文高亮";
            LoadNotebooks(new[] { longNote }, longNote.Id); query.Focus(); query.Text = "关键词";
            await Task.Delay(80); window.UpdateLayout(); notebookSearchHighlight.Refresh();
            assert("长文只绘制可见区域并保留全部匹配计数", notebookSearchHighlight.MatchCount == 160 && notebookSearchHighlight.VisibleRectangles.Length > 0 && notebookSearchHighlight.VisibleRectangles.Length < 50);
            editor.ScrollToEnd(); await Task.Delay(80); window.UpdateLayout(); notebookSearchHighlight.Refresh();
            assert("滚动到底部后搜索高亮跟随正文更新", editor.VerticalOffset > 0 && notebookSearchHighlight.VisibleRectangles.Length > 0 && notebookSearchHighlight.VisibleRectangles.All(r => r.Top >= 0 && r.Bottom <= editor.ActualHeight));
            Screenshot(Path.Combine(output, "长文滚动高亮.png"));
            query.Clear(); LoadNotebooks(originals, originalId); QueueSave(true);
        }
    }
}
