using System;
using System.IO;
using System.Linq;
using System.Text;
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
        // A rich note whose lines starting with "○ " or "◉ " are stored as checklist rows, as the program saves them.
        // The editor builds it, so the note has the notebook's own font and spacing.
        private static NotebookEntry ChecklistNote(string name, params string[] lines)
        {
            var note = NotebookState.Create(string.Join("\r\n", lines)); note.Name = name;
            var editor = new NotebookEditor(); editor.LoadNote(note);
            foreach (var paragraph in NotebookChecklist.Paragraphs(editor.Document))
            {
                string line = new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text;
                if (line.StartsWith("○ ", StringComparison.Ordinal) || line.StartsWith("◉ ", StringComparison.Ordinal)) paragraph.Language = NotebookChecklist.Marker;
            }
            note.RichFile = Store.SaveNotebookPackage(editor.Package());
            return note;
        }

        // Types into a row's edit box once it has focus, then presses a key, or with no key moves focus away (the
        // edit box saves when it loses focus).
        private async Task FinishChecklistEdit(NotebookChecklistItem item, string text, Key? key)
        {
            for (int attempt = 0; attempt < 80 && !(item.IsEditing && item.EditBox.IsKeyboardFocused); attempt++) { await Task.Delay(25); window.UpdateLayout(); }
            item.EditBox.Text = text;
            if (key == null) { Keyboard.Focus(RichEditor); await Task.Delay(20); return; }
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(item.EditBox), Environment.TickCount, key.Value) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            item.EditBox.RaiseEvent(args);
            await Task.Delay(20);
        }

        private async Task VerifyNotebookChecklist(string output, Action<string, bool> assert)
        {
            var originals = state.Notebooks.Select(n => n.Clone()).ToArray(); string originalId = state.ActiveNotebookId, originalScope = state.NotebookScope;
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (notebookFeatureMenu != null) notebookFeatureMenu.IsOpen = false;
            var editor = RichEditor; var ink = ((SolidColorBrush)NotebookChecklistItem.Ink).Color; var doneInk = ((SolidColorBrush)NotebookChecklistItem.DoneInk).Color;
            Func<int, NotebookChecklistItem> row = index => NotebookChecklist.ItemOf(editor.ChecklistBlocks[index]);
            Func<NotebookChecklistItem, Color> color = item => ((SolidColorBrush)item.TextBrush).Color;
            Func<Key, KeyEventArgs> key = value => new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(editor), Environment.TickCount, value) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            Func<string, MenuItem> menuItem = tag => checklistMenu.Items.OfType<MenuItem>().Single(i => (string)i.Tag == tag);
            var note = NotebookState.Create("周末安排\r\n"); note.Name = "清单组件";
            var other = NotebookState.Create("另一篇正文"); other.Name = "另一篇";
            state.NotebookScope = null; LoadNotebooks(new[] { note, other }, note.Id); SetNotebookFilter("全部", "");
            note = ActiveNotebook; other = state.Notebooks.Single(n => n.Id == other.Id); window.UpdateLayout();

            editor.Focus(); editor.CaretPosition = editor.Document.ContentEnd;
            notebookButtons["Checklist"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var first = row(0);
            await FinishChecklistEdit(first, "买牛奶", Key.Enter);
            assert("工具栏清单在空行处新建一项，回车保存后在下方继续", editor.ChecklistBlocks.Count == 2 && row(0).Text == "买牛奶" && row(1).IsEditing && editor.Document.Blocks.Count == 3);
            await FinishChecklistEdit(row(1), "取快递", Key.Enter);
            await FinishChecklistEdit(row(2), "", Key.Enter);
            assert("空白项按回车结束清单并回到普通段落", editor.ChecklistBlocks.Count == 2 && editor.Document.Blocks.LastBlock is Paragraph && editor.CaretPosition.Paragraph == editor.Document.Blocks.LastBlock && editor.IsKeyboardFocused);
            assert("清单项在正文中按“○ 文字”计行", editor.Text == "周末安排\r\n○ 买牛奶\r\n○ 取快递\r\n" && note.Text == editor.Text);
            editor.Selection.Text = "备注：周六上午";

            assert("未完成项文字始终为正文颜色且无删除线", color(row(0)) == ink && !row(0).Struck && row(0).Interactive);
            row(0).RaiseEvent(new NotebookChecklistEventArgs(NotebookChecklistAction.Toggle));
            assert("单击圆圈完成：文字变浅并划线", row(0).IsDone && row(0).Struck && color(row(0)) == doneInk && editor.Text.Contains("◉ 买牛奶"));
            ApplicationCommands.Undo.Execute(null, editor);
            assert("撤销完成后恢复为正文颜色", !row(0).IsDone && !row(0).Struck && color(row(0)) == ink);
            ApplicationCommands.Redo.Execute(null, editor); assert("重做再次完成", row(0).IsDone);
            editor.ToggleChecklist(editor.ChecklistBlocks[0]);
            assert("完成后再取消，文字不会保持浅色", !row(0).IsDone && color(row(0)) == ink && !row(0).Struck);

            row(0).RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseEnterEvent });
            assert("悬停整行显示操作提示", row(0).HintShown && row(0).Band.Background != Brushes.Transparent);
            row(0).RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseLeaveEvent });
            assert("移开后提示收起", !row(0).HintShown);

            var milk = editor.ChecklistBlocks[0];
            row(0).RaiseEvent(new NotebookChecklistEventArgs(NotebookChecklistAction.Select)); await Task.Delay(40);
            assert("单击文字选中整项并显示选中样式", editor.CaretChecklist == milk && row(0).IsSelectedRow && editor.IsKeyboardFocused);
            var space = key(Key.Space); editor.RaiseEvent(space);
            assert("选中项按空格切换完成", space.Handled && row(0).IsDone && editor.CaretChecklist == editor.ChecklistBlocks[0]);
            editor.RaiseEvent(key(Key.Space));
            var back = key(Key.Back); editor.RaiseEvent(back);
            assert("选中项按退格整项删除", back.Handled && editor.ChecklistBlocks.Count == 1 && !editor.Text.Contains("买牛奶"));
            ApplicationCommands.Undo.Execute(null, editor);
            assert("撤销删除恢复该项的文字和状态", editor.ChecklistBlocks.Count == 2 && editor.Text.Contains("○ 买牛奶"));

            editor.SelectChecklist(editor.ChecklistBlocks[1]); EditingCommands.EnterParagraphBreak.Execute(null, editor);
            assert("光标停在清单项末尾时回车在其下方新起普通段落", editor.ChecklistBlocks.Count == 2 && editor.CaretPosition.Paragraph != null &&
                editor.CaretPosition.Paragraph.PreviousBlock == editor.ChecklistBlocks[1]);
            ApplicationCommands.Undo.Execute(null, editor);
            editor.SelectChecklist(editor.ChecklistBlocks[0]); editor.CaretPosition = editor.ChecklistBlocks[0].ContentStart; editor.Selection.Text = "提醒";
            assert("在清单项开头输入会在其上方新建段落", editor.ChecklistBlocks.Count == 2 && editor.Text.Contains("周末安排\r\n提醒\r\n○ 买牛奶"));
            ApplicationCommands.Undo.Execute(null, editor);

            ShowChecklistMenu(editor.ChecklistBlocks[0], true); await Task.Delay(60);
            assert("右键菜单提供编辑、勾选、添加、转换与删除", checklistMenu.IsOpen &&
                checklistMenu.Items.OfType<MenuItem>().Select(i => (string)i.Tag).SequenceEqual(new[] { "Edit", "Toggle", "AddBelow", "ToParagraph", "Delete" }) &&
                (string)menuItem("Toggle").Header == "标记为已完成" && menuItem("Edit").InputGestureText == "双击" && menuItem("Delete").InputGestureText == "Delete");
            ScreenshotElement(checklistMenu, Path.Combine(output, "清单右键菜单.png"));
            var editing = row(0);
            menuItem("Edit").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await FinishChecklistEdit(editing, "买两盒牛奶", Key.Escape);
            assert("Esc取消编辑保留原文且不隐藏窗口", window.IsVisible && row(0).Text == "买牛奶" && !editing.IsEditing && editor.CaretChecklist == editor.ChecklistBlocks[0]);
            row(0).StartEditing(); await FinishChecklistEdit(row(0), "买两盒牛奶", null);
            assert("双击编辑后点别处自动保存", editor.Text.Contains("○ 买两盒牛奶\r\n○ 取快递"));

            ShowChecklistMenu(editor.ChecklistBlocks[1], false); menuItem("ToParagraph").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("转为普通段落保留文字且不再是清单", editor.ChecklistBlocks.Count == 1 && editor.Text.Contains("○ 买两盒牛奶\r\n取快递\r\n"));
            ApplicationCommands.Undo.Execute(null, editor);
            ShowChecklistMenu(editor.ChecklistBlocks[1], false); menuItem("AddBelow").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("在下方添加事项立即进入编辑", editor.ChecklistBlocks.Count == 3 && row(2).Text == "");
            await FinishChecklistEdit(row(2), "", Key.Escape);
            assert("新添加的空白项取消后不留空行", editor.ChecklistBlocks.Count == 2 && editor.Text == "周末安排\r\n○ 买两盒牛奶\r\n○ 取快递\r\n备注：周六上午");
            ShowChecklistMenu(editor.ChecklistBlocks[1], false); menuItem("Delete").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("菜单删除事项", editor.ChecklistBlocks.Count == 1 && !editor.Text.Contains("取快递"));
            ApplicationCommands.Undo.Execute(null, editor);

            var wash = new Paragraph(new Run("洗车")); var cook = new Paragraph(new Run("做饭"));
            editor.Document.Blocks.Add(wash); editor.Document.Blocks.Add(cook);
            editor.Selection.Select(wash.ContentStart, cook.ContentEnd); notebookButtons["Checklist"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("选中多段后点清单逐段转为清单项", editor.ChecklistBlocks.Count == 4 && row(2).Text == "洗车" && row(3).Text == "做饭" && editor.Text.EndsWith("○ 洗车\r\n○ 做饭", StringComparison.Ordinal));
            editor.ToggleChecklist(editor.ChecklistBlocks[1]);
            var image = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, Enumerable.Repeat((byte)200, 16).ToArray(), 8); image.Freeze();
            editor.SelectChecklist(editor.ChecklistBlocks[3]); editor.InsertImage(image);
            assert("光标在清单项上插入图片时放到其下方的新段落", editor.ChecklistBlocks.Count == 4 && editor.Document.Blocks.Any(b => b is Paragraph && b.PreviousBlock == editor.ChecklistBlocks[3]));
            ApplicationCommands.Undo.Execute(null, editor);

            FlushNotebook(); string saved = editor.Text, package = note.RichFile;
            SelectNotebook(other); SelectNotebook(note); window.UpdateLayout();
            assert("清单随格式文件保存并原样恢复为组件", editor.Text == saved && editor.ChecklistBlocks.Count == 4 && row(1).IsDone && !row(0).IsDone && row(0).Text == "买两盒牛奶");
            var preview = new NotebookEditor { IsReadOnly = true }; preview.LoadNote(note);
            assert("只读预览同样显示为组件但不可操作", preview.ChecklistBlocks.Count == 4 && preview.Text == saved && !NotebookChecklist.ItemOf(preview.ChecklistBlocks[0]).Interactive);
            saveTimer.Stop(); SaveNow(); await saveTail; await Task.Delay(40);
            var disk = store.Load().Notebooks.Single(n => n.Id == note.Id);
            assert("磁盘保存的正文含清单行", disk.Text == saved && File.Exists(Store.Resolve(disk.RichFile)));

            var range = new TextRange(editor.ChecklistBlocks[0].ContentStart, editor.ChecklistBlocks[1].ContentEnd);
            var rtf = new FlowDocument(); using (var stream = new MemoryStream(NotebookChecklist.Save(range, DataFormats.Rtf))) new TextRange(rtf.ContentStart, rtf.ContentEnd).Load(stream, DataFormats.Rtf);
            assert("复制格式中的文字和RTF保留清单行", NotebookChecklist.RangeText(range.Start, range.End, NotebookChecklist.Blocks(range.Start, range.End)) == "○ 买两盒牛奶\r\n◉ 取快递" &&
                new TextRange(rtf.ContentStart, rtf.ContentEnd).Text.Contains("◉ 取快递"));
            var data = new DataObject(); data.SetData(DataFormats.XamlPackage, new MemoryStream(NotebookChecklist.Save(range, DataFormats.XamlPackage))); data.SetData(DataFormats.UnicodeText, "○ 买两盒牛奶\r\n◉ 取快递");
            editor.Focus(); editor.CaretPosition = editor.Document.ContentEnd;
            var paste = new DataObjectPastingEventArgs(data, false, DataFormats.XamlPackage); editor.RaiseEvent(paste);
            assert("粘贴本程序复制的清单得到新的组件", paste.CommandCancelled && editor.ChecklistBlocks.Count == 6 && row(4).Text == "买两盒牛奶" && row(5).IsDone && editor.Text.EndsWith("○ 买两盒牛奶\r\n◉ 取快递", StringComparison.Ordinal));
            ApplicationCommands.Undo.Execute(null, editor);
            assert("粘贴清单一步撤销", editor.ChecklistBlocks.Count == 4 && editor.Text == saved);

            var searchBox = Get<TextBox>("NotebookSearch"); searchBox.Text = "快递"; await Task.Delay(60); window.UpdateLayout();
            var hit = editor.ChecklistBlocks[1];
            assert("搜索命中清单项时选中整项并在项内标出关键词", NotebookChecklist.ItemOf(hit).HighlightCount == 1 &&
                editor.Selection.Start.CompareTo(hit.ContentStart) <= 0 && editor.Selection.End.CompareTo(hit.ContentEnd) >= 0);
            searchBox.Clear(); window.UpdateLayout();
            assert("清空搜索后清单项不再标记", NotebookChecklist.ItemOf(hit).HighlightCount == 0);

            string export = Path.Combine(output, "清单导出"); Directory.CreateDirectory(export);
            ExportNotebookTo(Path.Combine(export, "清单.txt"), 1); ExportNotebookTo(Path.Combine(export, "清单.md"), 2); ExportNotebookTo(Path.Combine(export, "清单.rtf"), 3);
            string markdown = File.ReadAllText(Path.Combine(export, "清单.md"));
            var exported = new FlowDocument(); using (var stream = File.OpenRead(Path.Combine(export, "清单.rtf"))) new TextRange(exported.ContentStart, exported.ContentEnd).Load(stream, DataFormats.Rtf);
            assert("导出TXT、Markdown任务列表与RTF均保留清单", File.ReadAllText(Path.Combine(export, "清单.txt")) == editor.Text &&
                markdown.Contains("- [ ] 买两盒牛奶") && markdown.Contains("- [x] 取快递") && new TextRange(exported.ContentStart, exported.ContentEnd).Text.Contains("○ 买两盒牛奶"));

            notebookReading = true; RefreshNotebookReading(); window.UpdateLayout();
            var reading = VisualDescendants<NotebookChecklistItem>(Get<StackPanel>("NotebookReadingSections")).ToArray();
            assert("折叠阅读中清单显示为组件且不可操作", reading.Length == 4 && reading.All(r => !r.Interactive) && reading.Any(r => r.IsDone));
            notebookReading = false; RefreshNotebookReading();

            SetNotebookFilter("未完成事项", "");
            assert("未完成事项列出清单组件", notebookView.Contains(note) && notebookTodos.Select(r => r.Text).SequenceEqual(new[] { "买两盒牛奶", "洗车", "做饭" }));
            SetNotebookFilter("全部", "");

            editor.SelectChecklist(editor.ChecklistBlocks[2]); row(3).StartEditing();
            for (int attempt = 0; attempt < 40 && !row(3).IsEditing; attempt++) { await Task.Delay(25); window.UpdateLayout(); }
            row(0).RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseEnterEvent });
            editor.ScrollToHome(); toastTimer.Stop(); Get<Border>("ToastBorder").Visibility = Visibility.Collapsed; window.UpdateLayout(); await Task.Delay(60);
            Screenshot(Path.Combine(output, "清单组件.png"));
            row(0).RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseLeaveEvent });
            await FinishChecklistEdit(row(3), "做饭", Key.Escape);

            string copied = NotebookMarkdown.Write(editor.Document, null, editor.BodyFontSize, null);
            assert("复制为Markdown时清单成为任务列表且相邻两项之间不空行", copied.Contains("- [ ] 买两盒牛奶\n- [x] 取快递") && editor.ChecklistBlocks.Count == 4 && editor.Text == saved);

            if (checklistMenu != null) checklistMenu.IsOpen = false;
            state.NotebookScope = originalScope; LoadNotebooks(originals, originalId); QueueSave(true);
        }
    }
}
