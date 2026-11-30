using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        [DllImport("user32.dll")] private static extern bool GetKeyboardState(byte[] state);
        [DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] state);

        // Feeds WPF a raw mouse report as the window's input provider does for real mouse input.
        private static void RawMouse(HwndSource source, string actions, Point device)
        {
            var core = typeof(Mouse).Assembly; const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            var report = Activator.CreateInstance(core.GetType("System.Windows.Input.RawMouseInputReport"), any, null,
                new object[] { InputMode.Foreground, Environment.TickCount, source, Enum.Parse(core.GetType("System.Windows.Input.RawMouseActions"), actions), (int)device.X, (int)device.Y, 0, IntPtr.Zero }, null);
            var args = (InputEventArgs)Activator.CreateInstance(core.GetType("System.Windows.Input.InputReportEventArgs"), any, null, new object[] { Mouse.PrimaryDevice, report }, null);
            args.RoutedEvent = (RoutedEvent)typeof(InputManager).GetField("PreviewInputReportEvent", any).GetValue(null);
            InputManager.Current.ProcessInput(args);
        }
        private static MouseButtonEventArgs ClickArgs(RoutedEvent routed)
        {
            var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = routed };
            typeof(MouseButtonEventArgs).GetProperty("ClickCount").SetValue(args, 1);
            return args;
        }
        // A left click at a point of an element, through WPF's own mouse handling (focus moves inside the editor's mouse-down
        // handler, as for a real click). The raw report makes the mouse active over the window so WPF reads the button,
        // pressed through the thread's key state; an isolated window station reports no window under the point, so the
        // button events go to the element under the point directly. Returns what the click threw, if anything.
        private Exception ClickAt(UIElement element, Point point)
        {
            var source = (HwndSource)PresentationSource.FromVisual(window);
            var device = source.CompositionTarget.TransformToDevice.Transform(element.TranslatePoint(point, window));
            var saved = new byte[256]; GetKeyboardState(saved);
            var pressed = (byte[])saved.Clone(); pressed[1] = 0x80;
            try
            {
                RawMouse(source, "Activate, AbsoluteMove", device);
                var target = element.InputHitTest(point) ?? element;
                SetKeyboardState(pressed);
                var preview = ClickArgs(Mouse.PreviewMouseDownEvent); target.RaiseEvent(preview);
                var down = ClickArgs(Mouse.MouseDownEvent); down.Handled = preview.Handled; target.RaiseEvent(down);
                SetKeyboardState(saved);
                var previewUp = ClickArgs(Mouse.PreviewMouseUpEvent); target.RaiseEvent(previewUp);
                var up = ClickArgs(Mouse.MouseUpEvent); up.Handled = previewUp.Handled; target.RaiseEvent(up);
                return null;
            }
            catch (Exception ex) { return ex; }
            finally
            {
                SetKeyboardState(saved);
                try { RawMouse(source, "Deactivate", device); } catch (Exception) { }
                Mouse.Capture(null);
            }
        }

        private async Task<NotebookChecklistItem> AddChecklistRow(NotebookEditor editor)
        {
            editor.Focus(); editor.CaretPosition = editor.Document.ContentEnd;
            notebookButtons["Checklist"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var item = NotebookChecklist.ItemOf(editor.ChecklistBlocks.Last());
            for (int attempt = 0; attempt < 80 && !(item.IsEditing && item.EditBox.IsKeyboardFocused); attempt++) { await Task.Delay(25); window.UpdateLayout(); }
            return item;
        }

        // A new row is still being edited when the user clicks somewhere else: in the note's empty area, or in another box.
        private async Task VerifyChecklistClickAway(string output, Action<string, bool> assert)
        {
            var originals = state.Notebooks.Select(n => n.Clone()).ToArray(); string originalId = state.ActiveNotebookId, originalScope = state.NotebookScope;
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (notebookFeatureMenu != null) notebookFeatureMenu.IsOpen = false;
            var editor = RichEditor; var log = new System.Text.StringBuilder();
            var blank = NotebookState.Create(""); blank.Name = "空白清单";
            var other = NotebookState.Create("另一篇正文"); other.Name = "另一篇";
            state.NotebookScope = null; LoadNotebooks(new[] { blank, other }, blank.Id); SetNotebookFilter("全部", "");
            blank = ActiveNotebook; other = state.Notebooks.Single(n => n.Id == other.Id); window.UpdateLayout();
            Func<string, Exception, bool> clean = delegate(string step, Exception thrown) { if (thrown != null) log.AppendLine(step + "：" + thrown); return thrown == null; };
            Func<Task<Exception>> clickBelow = async delegate
            {
                var thrown = ClickAt(editor, new Point(editor.ActualWidth / 2, Math.Max(10, editor.ActualHeight - 24)));
                await Task.Delay(60); window.UpdateLayout(); return thrown;
            };
            Func<UIElement, Key, Task<Exception>> press = async delegate(UIElement target, Key value)
            {
                try
                {
                    target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), Environment.TickCount, value) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                    await Task.Delay(30); window.UpdateLayout(); return null;
                }
                catch (Exception ex) { return ex; }
            };
            Func<bool> backToLine = () => !editor.ChecklistBlocks.Any() && editor.Document.Blocks.Count == 1 && editor.Document.Blocks.FirstBlock is Paragraph &&
                editor.IsKeyboardFocused && editor.CaretPosition.Paragraph == editor.Document.Blocks.FirstBlock && editor.Text == "";

            // A note emptied by hand keeps one empty line, which the new row takes over.
            editor.Document.Blocks.Add(new Paragraph());
            var first = await AddChecklistRow(editor);
            assert("空行处新建清单项进入编辑", first.IsEditing && first.EditBox.IsKeyboardFocused && editor.Document.Blocks.Count == 1);
            assert("空行处新建后直接点正文空白处不出错，空白项还原为空行", clean("空行处点空白处", await clickBelow()) && backToLine());

            // A note that never had text has no line at all: the row is its only block (the reported crash).
            editor.Document.Blocks.Clear();
            await AddChecklistRow(editor);
            assert("从未写过字的记事本新建清单后直接点别处不闪退，并留下空行", editor.Document.Blocks.Count == 1 && clean("无段落时点空白处", await clickBelow()) && backToLine());
            editor.Document.Blocks.Clear();
            var only = await AddChecklistRow(editor);
            assert("唯一一项按 Esc 取消不出错，留下空行且可以接着打字", clean("唯一一项 Esc", await press(only.EditBox, Key.Escape)) && backToLine());

            var typed = await AddChecklistRow(editor); typed.EditBox.Text = "买菜";
            assert("输入文字后点正文空白处保存该项", clean("输入后点空白处", await clickBelow()) && editor.ChecklistBlocks.Count == 1 &&
                NotebookChecklist.ItemOf(editor.ChecklistBlocks[0]).Text == "买菜" && !NotebookChecklist.ItemOf(editor.ChecklistBlocks[0]).IsEditing && editor.Text == "○ 买菜");
            foreach (var line in editor.Document.Blocks.OfType<Paragraph>().ToList()) editor.Document.Blocks.Remove(line);
            editor.SelectChecklist(editor.ChecklistBlocks[0]);
            assert("删除笔记里唯一的清单项不出错并留下空行", editor.Document.Blocks.Count == 1 && clean("删除唯一项", await press(editor, Key.Delete)) && backToLine());
            ApplicationCommands.Undo.Execute(null, editor);
            assert("撤销后唯一的清单项回来", editor.ChecklistBlocks.Count == 1 && editor.Text == "○ 买菜");
            ShowChecklistMenu(editor.ChecklistBlocks[0], false);
            checklistMenu.Items.OfType<MenuItem>().Single(i => (string)i.Tag == "Delete").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("右键删除唯一的清单项不出错并留下空行", !editor.ChecklistBlocks.Any() && editor.Document.Blocks.Count == 1 && editor.Text == "");
            ApplicationCommands.Undo.Execute(null, editor);

            var next = await AddChecklistRow(editor);
            var search = Get<TextBox>("NotebookSearch");
            assert("新建项后点搜索框不出错并去掉空白项", clean("点搜索框", ClickAt(search, new Point(search.ActualWidth / 2, search.ActualHeight / 2))) &&
                editor.ChecklistBlocks.Count == 1 && editor.Text == "○ 买菜" && !next.IsEditing && search.IsKeyboardFocused);

            var pending = await AddChecklistRow(editor); pending.EditBox.Text = "取快递";
            saveTimer.Stop(); SaveNow(); await saveTail;
            assert("定时保存不会打断正在编辑的清单项", pending.IsEditing && pending.EditBox.Text == "取快递");
            // A note begun empty keeps "\n" line breaks.
            SelectNotebook(other); window.UpdateLayout();
            assert("编辑中切换到别的记事本，已输入的文字随当前篇保存", blank.Text.Replace("\r\n", "\n") == "○ 买菜\n○ 取快递");
            SelectNotebook(blank); window.UpdateLayout();
            assert("切回后清单项完整", editor.ChecklistBlocks.Count == 2 && editor.Text.Replace("\r\n", "\n") == "○ 买菜\n○ 取快递" && !NotebookChecklist.ItemOf(editor.ChecklistBlocks[1]).IsEditing);

            if (log.Length > 0) File.WriteAllText(Path.Combine(output, "清单点别处-异常.txt"), log.ToString());
            state.NotebookScope = originalScope; LoadNotebooks(originals, originalId); QueueSave(true);
        }

        // Lines opened beside rows (ending a list, typing or Enter on a row, turning a row back into text) look like the
        // body text: a note set to 18 with first-line indents gets 18 and the indent, not the notebook's 14.
        private async Task VerifyChecklistBodyLines(string output, Action<string, bool> assert)
        {
            var originals = state.Notebooks.Select(n => n.Clone()).ToArray(); string originalId = state.ActiveNotebookId, originalScope = state.NotebookScope;
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (notebookFeatureMenu != null) notebookFeatureMenu.IsOpen = false;
            var editor = RichEditor;
            var note = NotebookState.Create("课堂负责输出知识\r\n逐步把形象加进去"); note.Name = "正文格式";
            state.NotebookScope = null; LoadNotebooks(new[] { note }, note.Id); SetNotebookFilter("全部", "");
            note = ActiveNotebook; window.UpdateLayout();
            assert("富文本记事本默认字体为宋体", editor.Document.FontFamily.Source == "SimSun, Microsoft YaHei UI");
            SetNotebookFontSize(18);
            foreach (var paragraph in NotebookParagraphs.All(editor.Document)) paragraph.TextIndent = 20;
            Func<Paragraph, bool> body = p => p != null && p.ReadLocalValue(TextElement.FontSizeProperty) is double && p.FontSize == 18 && p.TextIndent == 20 &&
                p.ReadLocalValue(TextElement.FontFamilyProperty) == DependencyProperty.UnsetValue;
            Func<UIElement, Key, KeyEventArgs> key = (target, value) => new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), Environment.TickCount, value) { RoutedEvent = Keyboard.PreviewKeyDownEvent };

            var first = await AddChecklistRow(editor); var row = editor.ChecklistBlocks[0];
            assert("正文后新建的清单项沿用正文字号且不另设字体", row.FontSize == 18 && row.ReadLocalValue(TextElement.FontFamilyProperty) == DependencyProperty.UnsetValue);
            await FinishChecklistEdit(first, "大飞", Key.Enter);
            await FinishChecklistEdit(NotebookChecklist.ItemOf(editor.ChecklistBlocks[1]), "", Key.Enter);
            var ended = editor.CaretPosition.Paragraph; row = editor.ChecklistBlocks[0];
            assert("清单末尾空项回车结束后的新段落沿用正文字号和首行缩进", editor.ChecklistBlocks.Count == 1 && body(ended) && ended.PreviousBlock == row && editor.IsKeyboardFocused);
            editor.Document.Blocks.Remove(ended);

            editor.SelectChecklist(row);
            var letter = key(editor, Key.A); editor.RaiseEvent(letter);
            var opened = editor.CaretPosition.Paragraph;
            assert("光标停在清单项上打字时先在其下方新起正文格式的一行", !letter.Handled && body(opened) && opened.PreviousBlock == row);
            ApplicationCommands.Undo.Execute(null, editor);
            assert("这一行一步撤销", editor.CaretChecklist == row && !(row.NextBlock is Paragraph));

            editor.SelectChecklist(row);
            var ime = key(editor, Key.D); typeof(KeyEventArgs).GetMethod("MarkImeProcessed", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(ime, null);
            editor.RaiseEvent(ime);
            opened = editor.CaretPosition.Paragraph;
            assert("输入法组字前同样先新起正文格式的一行", ime.Key == Key.ImeProcessed && !ime.Handled && body(opened) && opened.PreviousBlock == row);
            ApplicationCommands.Undo.Execute(null, editor);

            editor.SelectChecklist(row); var space = key(editor, Key.Space); editor.RaiseEvent(space);
            assert("清单项上按空格仍是勾选，不新起一行", space.Handled && NotebookChecklist.ItemOf(editor.ChecklistBlocks[0]).IsDone && !(editor.ChecklistBlocks[0].NextBlock is Paragraph));
            ApplicationCommands.Undo.Execute(null, editor); row = editor.ChecklistBlocks[0];

            editor.CaretPosition = row.ContentStart; EditingCommands.EnterParagraphBreak.Execute(null, editor);
            opened = editor.CaretPosition.Paragraph;
            assert("光标在清单项开头回车时在其上方新起正文格式的一行", body(opened) && opened.NextBlock == row);
            ApplicationCommands.Undo.Execute(null, editor);

            editor.SelectChecklist(row);
            var text = new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, editor, "x")) { RoutedEvent = TextCompositionManager.PreviewTextInputEvent };
            editor.RaiseEvent(text); opened = editor.CaretPosition.Paragraph;
            assert("没有按键直接送达的文字也落在正文格式的新行", body(opened) && opened.PreviousBlock == row);
            ApplicationCommands.Undo.Execute(null, editor);

            editor.SelectChecklist(row);
            var data = new DataObject(); data.SetData(DataFormats.UnicodeText, "粘贴的文字");
            editor.RaiseEvent(new DataObjectPastingEventArgs(data, false, DataFormats.UnicodeText)); opened = editor.CaretPosition.Paragraph;
            assert("光标在清单项上粘贴时内容放到正文格式的新行", body(opened) && opened.PreviousBlock == row);
            editor.Document.Blocks.Remove(opened); row = editor.ChecklistBlocks[0];

            editor.ChecklistToParagraph(row); var converted = editor.CaretPosition.Paragraph;
            assert("清单项转为普通段落时沿用正文字号和首行缩进", body(converted) && new TextRange(converted.ContentStart, converted.ContentEnd).Text == "大飞");
            ApplicationCommands.Undo.Execute(null, editor);

            var fresh = new NotebookEditor(); fresh.LoadNote(NotebookState.Create());
            assert("新篇是富文本，正文默认宋体", fresh.Document.FontFamily.Source == "SimSun, Microsoft YaHei UI");

            state.NotebookScope = originalScope; LoadNotebooks(originals, originalId); QueueSave(true);
        }
    }
}
