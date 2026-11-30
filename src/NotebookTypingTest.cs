using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        // A keystroke in a long notebook should extract the document's plain text once, not once per status update.
        private async Task VerifyNotebookTypingCost(string output, Action<string, bool> assert)
        {
            var originals = state.Notebooks.Select(n => n.Clone()).ToArray(); string id = state.ActiveNotebookId;
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var body = new StringBuilder();
            for (int i = 0; i < 3000; i++) body.Append("第 ").Append(i).Append(" 段：用于测量记事本按键开销的正文内容，包含中文与 English words。\r\n");
            var note = NotebookState.Create(body.ToString()); note.Name = "按键开销";
            var unnamed = NotebookState.Create("旧标题\r\n正文");
            LoadNotebooks(new[] { note, unnamed }, note.Id); note = ActiveNotebook; unnamed = state.Notebooks.Single(n => n.Id == unnamed.Id);
            var editor = RichEditor; editor.Focus(); editor.CaretPosition = editor.Document.ContentEnd;
            await Task.Delay(100); window.UpdateLayout();
            var watch = Stopwatch.StartNew(); int length = editor.Text.Length; double extraction = watch.Elapsed.TotalMilliseconds;
            int extractions = NotebookEditor.TextExtractions, scans = NotebookChecklist.Scans; watch.Restart();
            // Typed text is processed by the dispatcher, so each keystroke is timed through the layout that follows.
            for (int i = 0; i < 20; i++) { TypeText(editor, "字"); FlushDispatcher(); }
            double perKey = watch.Elapsed.TotalMilliseconds / 20; extractions = NotebookEditor.TextExtractions - extractions; scans = NotebookChecklist.Scans - scans;
            assert("没有清单的长记事本按键时不扫描清单（实际 " + scans + " 次 / 20 键）", scans == 0);
            // A trailing line break is normalized away once the text is edited, as before this change.
            bool written = note.Text.EndsWith(new string('字', 20), StringComparison.Ordinal) && note.Text.Count(c => c == '字') == 20;
            assert("长记事本模拟输入 20 个字全部写入正文", written);
            assert("每次按键只提取一次全文（实际 " + extractions + " 次 / 20 键）", extractions <= 20);
            editor.Selection.Select(editor.Document.ContentStart, editor.Document.ContentStart);
            await Task.Delay(150);
            var count = Get<TextBlock>("NotebookCount"); string beforeCount = count.Text;
            var start = editor.Document.ContentStart.GetInsertionPosition(System.Windows.Documents.LogicalDirection.Forward);
            for (int i = 0; i < 120; i++)
                editor.Selection.Select(start, editor.Document.ContentEnd.GetPositionAtOffset(-2 - i * 20, System.Windows.Documents.LogicalDirection.Backward));
            assert("连续改变长选区时不逐次同步刷新字数栏", count.Text == beforeCount);
            await Task.Delay(250);
            assert("选区停稳后显示最后一次选中的准确字数", count.Text.EndsWith("已选 " + editor.SelectionLength.ToString("N0"), StringComparison.Ordinal));
            editor.Selection.Select(editor.Document.ContentEnd, editor.Document.ContentEnd);
            editor.Selection.Text = "保存时机";
            await Task.Delay(350);
            assert("短暂停笔350毫秒不立即打包整篇富文本", notebookRichDirty);
            await WaitForNotebookAutosave();
            assert("停笔后自动保存最新正文和富文本", !notebookRichDirty && store.Load().Notebooks.Single(n => n.Id == note.Id).Text == editor.Text && note.RichFile != null);
            SelectNotebook(unnamed, true); editor.Select(0, 0); TypeText(editor, "新"); FlushDispatcher();
            var tabs = Get<ListBox>("NotebookList"); var container = tabs.ItemContainerGenerator.ContainerFromItem(unnamed);
            assert("未命名记事本首行输入后标签标题同步更新", unnamed.Title == "新旧标题" && VisualDescendants<TextBlock>(container).Any(t => t.Text == "新旧标题"));
            reportNotebookTyping = "约 " + (length / 10000.0).ToString("0") + " 万字记事本：单次全文提取约 " + extraction.ToString("0.0") + " ms；每键平均提取 "
                + (extractions / 20.0).ToString("0.0") + " 次；按键到处理及布局完成约 " + perKey.ToString("0.0") + " ms";
            LoadNotebooks(originals, id); QueueSave(true); Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        private string reportNotebookTyping;
        private static void TypeText(UIElement target, string text)
        {
            var composition = new TextComposition(InputManager.Current, target, text);
            var preview = new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition) { RoutedEvent = TextCompositionManager.PreviewTextInputEvent };
            target.RaiseEvent(preview);
            if (!preview.Handled) target.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition) { RoutedEvent = TextCompositionManager.TextInputEvent });
        }
        // Runs queued input, layout and render work before returning.
        private void FlushDispatcher() { window.Dispatcher.Invoke(new Action(delegate { }), DispatcherPriority.ContextIdle); }
        private static IEnumerable<T> VisualDescendants<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null) yield break;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T) yield return (T)child;
                foreach (var descendant in VisualDescendants<T>(child)) yield return descendant;
            }
        }
    }
}
