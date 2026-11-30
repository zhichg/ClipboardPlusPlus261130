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
        private async Task VerifyNotebookFontSize(string output, Action<string, bool> assert)
        {
            var originals = state.Notebooks.Select(n => n.Clone()).ToArray(); string id = state.ActiveNotebookId;
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var note = NotebookState.Create("剪辑 SC_SHOW\r\n发布视频与整理素材"); note.Name = "待办";
            var other = NotebookState.Create("其他篇字号保持原样");
            LoadNotebooks(new[] { note, other }, note.Id); note = ActiveNotebook; other = state.Notebooks.Single(n => n.Id == other.Id);
            var editor = RichEditor; editor.Select(0, "剪辑 SC_SHOW".Length); editor.AddChecklist();
            Func<NotebookChecklistItem> row = () => NotebookChecklist.ItemOf(editor.ChecklistBlocks.Single());
            window.UpdateLayout();
            assert("清单圆圈直径随14号文字为16", row().CheckSize == 16);
            editor.ToggleChecklist(editor.ChecklistBlocks.Single()); window.UpdateLayout();
            assert("完成状态圆圈保持同等直径", row().IsDone && row().CheckSize == 16);
            editor.Select(editor.Text.IndexOf("发布", StringComparison.Ordinal), 2); ApplyNotebookColor("#C43838", false); EditingCommands.ToggleBold.Execute(null, editor);
            string text = editor.Text; double ui = notebookButtons["More"].FontSize;
            ShowNotebookFontSize(); notebookFeatureMenu.Items.OfType<MenuItem>().First(m => (string)m.Header == "全文字号 24").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            window.UpdateLayout();
            assert("全文字号菜单一次应用到所有段落和清单并保留原文", NotebookParagraphs.All(editor.Document).All(p => p.FontSize == 24) && editor.ChecklistBlocks.Single().FontSize == 24 && editor.Text == text);
            assert("全文字号不改变界面及其他篇内容", notebookButtons["More"].FontSize == ui && Get<TextBlock>("NotebookSaveStatus").FontSize == 11 && other.Text == "其他篇字号保持原样");
            assert("全文放大后清单圆圈同步放大", row().CheckSize == Math.Round(24 * 16 / 14.0));
            assert("增大全文字号不将正文误判为标题", !editor.Document.Blocks.OfType<Paragraph>().Any(IsNotebookHeading));
            editor.Select(editor.Text.IndexOf("发布", StringComparison.Ordinal), 2);
            assert("调字号保留原有颜色和粗体", ((SolidColorBrush)editor.Selection.GetPropertyValue(TextElement.ForegroundProperty)).Color.ToString() == "#FFC43838" && (FontWeight)editor.Selection.GetPropertyValue(TextElement.FontWeightProperty) == FontWeights.Bold);
            ApplicationCommands.Undo.Execute(null, editor); window.UpdateLayout();
            assert("一次撤销全文调字号并恢复圆圈大小", NotebookParagraphs.All(editor.Document).All(p => p.FontSize == 14) && row().CheckSize == 16);
            ApplicationCommands.Redo.Execute(null, editor); FlushNotebook(); SelectNotebook(other); SelectNotebook(note); window.UpdateLayout();
            var first = editor.Document.Blocks.OfType<Paragraph>().First();
            assert("重载保留全文字号和圆圈直径", first.FontSize == 24 && editor.ChecklistBlocks.Single().FontSize == 24 && row().CheckSize == Math.Round(24 * 16 / 14.0));
            ChangeNotebookFontSize(2); window.UpdateLayout();
            assert("重载后一键放大基于已保存字号", first.FontSize == 26 && row().CheckSize == Math.Round(26 * 16 / 14.0));
            ChangeNotebookFontSize(-2); assert("一键缩小全文同步恢复24", first.FontSize == 24 && editor.ChecklistBlocks.Single().FontSize == 24);
            editor.SelectChecklist(editor.ChecklistBlocks.Single());
            var delete = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(editor), Environment.TickCount, Key.Delete) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            editor.RaiseEvent(delete);
            assert("光标停在清单上时按Delete整项删除", delete.Handled && !editor.ChecklistBlocks.Any() && editor.Text == "发布视频与整理素材");
            ApplicationCommands.Undo.Execute(null, editor);
            assert("撤销整项删除恢复已完成状态", row().IsDone && editor.Text.StartsWith("◉ 剪辑 SC_SHOW", StringComparison.Ordinal));
            saveTimer.Stop(); SaveNow(); await saveTail; await Task.Delay(50); var saved = store.Load(); LoadNotebooks(saved.Notebooks, saved.ActiveNotebookId);
            assert("磁盘读取保留全文字号", editor.Document.Blocks.OfType<Paragraph>().All(p => p.FontSize == 24) && editor.ChecklistBlocks.Single().FontSize == 24);
            window.Width = 980; window.Height = 660; editor.Select(0, 0); editor.ScrollToHome(); CloseNotebookSelectionTools(); toastTimer.Stop(); Get<Border>("ToastBorder").Visibility = Visibility.Collapsed;
            window.UpdateLayout(); Screenshot(Path.Combine(output, "全文字号与清单组件.png"));
            window.Width = 1120; window.Height = 760; LoadNotebooks(originals, id); QueueSave(true); Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }
}
