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
        private async Task VerifyNotebookTodos(string output, Action<string, bool> assert)
        {
            var originals = state.Notebooks.Select(n => n.Clone()).ToArray(); string originalId = state.ActiveNotebookId, originalScope = state.NotebookScope;
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (notebookFeatureMenu != null) notebookFeatureMenu.IsOpen = false;
            var editor = RichEditor; var panel = Get<Border>("NotebookTodoPanel"); var list = Get<ListBox>("NotebookTodoList");
            var searchBox = Get<TextBox>("NotebookSearch"); var summary = Get<TextBlock>("NotebookTodoSummary");
            var next = Get<Button>("NextNotebookTodo"); var previous = Get<Button>("PreviousNotebookTodo");
            Action<Button> click = button => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Func<NotebookTodoItem[]> rows = () => list.Items.Cast<NotebookTodoItem>().ToArray();
            Func<string, bool> caretAfter = value => editor.Text.Substring(0, editor.CaretIndex).EndsWith(value, StringComparison.Ordinal);
            // Checklist rows show the jump themselves; Markdown lines get the band adorner.
            Func<bool> marked = () =>
            {
                var checklist = editor.CaretChecklist;
                return checklist != null ? NotebookChecklist.ItemOf(checklist).IsLocatedRow && notebookTodoHighlight.Target == null :
                    notebookTodoHighlight.Target != null && notebookTodoHighlight.Target == editor.CaretPosition.Paragraph;
            };
            Func<bool> unmarked = () => notebookTodoHighlight.Target == null && editor.ChecklistBlocks.All(b => !NotebookChecklist.ItemOf(b).IsLocatedRow);

            var rich = NotebookTodo.Find("○ 111\r\n○ 1232\r\n○ \r\n◉ 已完成\r\n说明 ○ 不是清单\r\n☐ 旧版方框");
            assert("富文本只识别行首未完成清单并忽略空白项", rich.Select(l => l.Text).SequenceEqual(new[] { "111", "1232", "旧版方框" }) &&
                rich.Select(l => l.Line).SequenceEqual(new[] { 0, 1, 5 }) && rich[1].Index == 7 && rich[1].Length == 6);
            var written = NotebookTodo.Find("- [ ] 还没转换的写法\n○ 粘贴的圆圈项");
            assert("只认圆圈清单行，还没按 Ctrl+M 转换的 - [ ] 文字不算未完成事项", written.Select(l => l.Text).SequenceEqual(new[] { "粘贴的圆圈项" }) && written[0].Line == 1);

            var filler = Enumerable.Range(1, 70).Select(i => "第 " + i + " 行普通记录").ToArray();
            var draft = ChecklistNote("草稿", new[] { "○ 111", "○ 1232", "" }.Concat(filler).Concat(new[] { "○ 长文中间的待办" }).Concat(filler).Concat(new[] { "◉ 已完成的事项" }).ToArray()); draft.Order = 0;
            // Circle lines kept as text (pasted, not rows): located through the band on their paragraph.
            var plan = NotebookState.Create("本周\r\n\r\n○ 写周报\r\n◉ 已完成\r\n\r\n说明\r\n示例里的 ○ 不算\r\n\r\n\r\n○ 整理照片"); plan.Name = "计划"; plan.Order = 1;
            var plain = NotebookState.Create("没有待办的普通笔记\r\n说明 ○ 不是清单"); plain.Name = "普通"; plain.Order = 2;
            var archived = ChecklistNote("旧归档", "○ 归档里的待办"); archived.Archived = true; archived.Order = 3;
            state.NotebookScope = null; LoadNotebooks(new[] { draft, plan, plain, archived }, plain.Id); SetNotebookFilter("全部", "");
            draft = state.Notebooks.Single(n => n.Id == draft.Id); plan = state.Notebooks.Single(n => n.Id == plan.Id); plain = state.Notebooks.Single(n => n.Id == plain.Id);
            window.UpdateLayout();
            assert("未选择筛选时不显示未完成事项列表", panel.Visibility == Visibility.Collapsed && notebookTodoHighlight.Target == null);
            DateTime draftTime = draft.UpdatedAt;

            ShowNotebookOrganize();
            notebookFeatureMenu.Items.OfType<MenuItem>().Single(i => i.Header as string == "未完成事项").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Task.Delay(80); window.UpdateLayout();
            var all = rows();
            assert("整理菜单选择未完成事项后列出每一项且不含归档", panel.IsVisible && all.Select(r => r.Text).SequenceEqual(new[] { "111", "1232", "长文中间的待办", "写周报", "整理照片" }));
            assert("摘要显示篇数与项数，每项注明记事本和行号", summary.Text == "默认文件夹 · 2 篇记事本中有 5 项未完成" &&
                all[0].Location == "草稿 · 第 1 行" && all[2].Location == "草稿 · 第 74 行" && all[3].Location == "计划 · 第 3 行" && all[4].Location == "计划 · 第 10 行");
            assert("侧栏筛选与列表使用同一规则", notebookView.Cast<NotebookEntry>().SequenceEqual(new[] { draft, plan }) && !notebookView.Contains(plain));
            assert("自动打开第一篇并把光标停在第一项清单上", ActiveNotebook == draft && list.SelectedItem == all[0] && editor.CaretIndex == "○ 111".Length && marked());
            Screenshot(Path.Combine(output, "未完成事项列表.png"));

            list.SelectedItem = all[2]; await Task.Delay(80); window.UpdateLayout();
            int longLine = editor.Text.IndexOf("○ 长文中间的待办", StringComparison.Ordinal);
            var rect = editor.GetRectFromCharacterIndex(longLine);
            assert("点击长文中的事项滚动到对应清单并把光标停在该项", ActiveNotebook == draft && editor.CaretIndex == longLine + "○ 长文中间的待办".Length &&
                editor.VerticalOffset > 0 && rect.Top >= -1 && rect.Bottom <= editor.ViewportHeight + 1);
            var located = NotebookChecklist.ItemOf(editor.CaretChecklist); double top = located.TranslatePoint(new Point(), editor).Y;
            assert("定位的清单显示浅色底与左侧色条并完整可见", marked() && located.Band.Background != System.Windows.Media.Brushes.Transparent && top >= -1 && top + located.ActualHeight <= editor.ViewportHeight + 1);
            assert("定位不修改正文、编辑时间或撤销记录", editor.Text == draft.Text && draft.UpdatedAt == draftTime && !editor.CanUndo);
            Screenshot(Path.Combine(output, "未完成事项定位.png"));
            editor.ScrollToHome(); window.UpdateLayout();
            var container = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(all[2]);
            // A real click tunnels PreviewMouseUp; WPF re-raises it as the direct left-button event on each element.
            container.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseUpEvent });
            await Task.Delay(50); window.UpdateLayout(); rect = editor.GetRectFromCharacterIndex(longLine);
            assert("滚走后再次单击同一项回到该行", editor.VerticalOffset > 0 && rect.Top >= -1 && rect.Bottom <= editor.ViewportHeight + 1 && marked());

            click(next);
            assert("下一项跨记事本打开并定位到文字清单行", ActiveNotebook == plan && list.SelectedItem == all[3] && caretAfter("○ 写周报") && marked());
            click(next);
            assert("同一篇中继续跳到下一项", ActiveNotebook == plan && list.SelectedItem == all[4] && caretAfter("○ 整理照片") && marked());
            click(next);
            assert("最后一项之后回到第一项", ActiveNotebook == draft && list.SelectedItem == all[0] && caretAfter("○ 111") && marked());
            click(previous);
            assert("上一项从第一项回到最后一项", ActiveNotebook == plan && list.SelectedItem == all[4] && caretAfter("○ 整理照片"));
            assert("跳转保留同一组列表行", rows().SequenceEqual(all));

            SelectNotebook(draft);
            assert("打开另一篇时定位到该篇第一项", list.SelectedItem == all[0] && caretAfter("○ 111") && marked());
            editor.CaretIndex = editor.Text.IndexOf("第 5 行普通记录", StringComparison.Ordinal);
            assert("光标移到其他行后取消定位标记和列表选中", unmarked() && list.SelectedItem == null && panel.IsVisible);
            click(next);
            assert("没有定位项时下一项从光标处往下找", ActiveNotebook == draft && list.SelectedItem == all[2] && caretAfter("○ 长文中间的待办"));
            editor.CaretIndex = editor.Text.IndexOf("第 5 行普通记录", StringComparison.Ordinal); click(previous);
            assert("没有定位项时上一项从光标处往上找", list.SelectedItem == all[1] && caretAfter("○ 1232"));

            string original = editor.Text; var source = list.ItemsSource;
            editor.CaretIndex = editor.Text.IndexOf("第 3 行普通记录", StringComparison.Ordinal); editor.Selection.Text = "补充";
            assert("编辑普通行时列表原位保留", ReferenceEquals(source, list.ItemsSource) && rows().SequenceEqual(all) && unmarked());
            var firstRow = NotebookChecklist.ItemOf(editor.ChecklistBlocks.First()); firstRow.StartEditing(); await FinishChecklistEdit(firstRow, "1111", null);
            assert("修改事项文字后列表同步更新而不重建", ReferenceEquals(source, list.ItemsSource) && all[0].Text == "1111" && rows()[0] == all[0]);
            ApplicationCommands.Undo.Execute(null, editor); ApplicationCommands.Undo.Execute(null, editor);
            assert("撤销后正文与列表恢复", editor.Text == original && all[0].Text == "111");
            editor.InsertChecklistAfter(editor.Document.Blocks.LastBlock);
            await FinishChecklistEdit(NotebookChecklist.ItemOf(editor.ChecklistBlocks.Last()), "新增事项", null);
            assert("新增清单项后立即出现在列表中", rows().Any(r => r.Text == "新增事项" && r.Note == draft) && summary.Text.EndsWith("6 项未完成"));
            ApplicationCommands.Undo.Execute(null, editor); ApplicationCommands.Undo.Execute(null, editor);
            assert("撤销新增后列表恢复", editor.Text == original && rows().Length == 5);

            list.SelectedItem = rows().Single(r => r.Text == "1232");
            editor.ToggleChecklist(editor.CaretChecklist);
            assert("勾选完成定位的事项后从列表移除并取消标记", editor.Text.Contains("◉ 1232") && rows().Length == 4 && !rows().Any(r => r.Text == "1232") &&
                unmarked() && list.SelectedItem == null && summary.Text.EndsWith("4 项未完成"));
            ApplicationCommands.Undo.Execute(null, editor);
            assert("撤销勾选后事项重新出现", editor.Text == original && rows().Any(r => r.Text == "1232") && summary.Text.EndsWith("5 项未完成"));

            SelectNotebook(plan); notebookReading = true; RefreshNotebookReading(); SelectNotebook(draft); SelectNotebook(plan);
            assert("打开处于折叠阅读的记事本时自动定位不切换显示模式", notebookReading && plan.PreviewMode && list.SelectedItem == null);
            list.SelectedItem = rows().Single(r => r.Text == "整理照片");
            assert("折叠阅读中选择事项切回编辑并定位到对应行", !notebookReading && !plan.PreviewMode && editor.IsVisible && caretAfter("○ 整理照片") && marked());

            searchBox.Text = "周报";
            assert("搜索时显示搜索结果并暂时收起事项列表", Get<Border>("NotebookSearchResultsPanel").IsVisible && !panel.IsVisible && unmarked());
            searchBox.Clear(); window.UpdateLayout();
            assert("清空搜索后恢复事项列表", panel.IsVisible && rows().Length == 5 && !Get<Border>("NotebookSearchResultsPanel").IsVisible);
            double width = window.Width, height = window.Height;
            window.Width = 980; window.Height = 660; list.SelectedItem = rows()[2]; await Task.Delay(80); window.UpdateLayout();
            assert("最小窗口中列表限高且正文仍可编辑", panel.ActualHeight <= 190 && list.ActualHeight <= 140 && editor.ViewportHeight > 100 && marked() &&
                next.TranslatePoint(new Point(next.ActualWidth, 0), window).X <= window.ActualWidth);
            Screenshot(Path.Combine(output, "未完成事项-最小窗口.png"));
            window.Width = width; window.Height = height; window.UpdateLayout();

            state.NotebookScope = NotebookState.Archive; SetNotebookFilter("未完成事项", "");
            assert("已归档范围只列出归档记事本中的事项", rows().Select(r => r.Text).SequenceEqual(new[] { "归档里的待办" }) &&
                summary.Text == "已归档 · 1 篇记事本中有 1 项未完成" && ActiveNotebook.Name == "旧归档" && caretAfter("○ 归档里的待办"));
            state.NotebookScope = null; SetNotebookFilter("全部", "");
            assert("切回全部后收起列表并清除定位标记", panel.Visibility == Visibility.Collapsed && list.Items.Count == 0 && unmarked() && notebookTodoHighlight.Band.IsEmpty);
            LoadNotebooks(new[] { plain }, plain.Id); SetNotebookFilter("未完成事项", "");
            assert("没有未完成事项时显示提示并禁用切换", panel.IsVisible && list.Items.Count == 0 && summary.Text == "默认文件夹 · 没有未完成事项" && !next.IsEnabled && !previous.IsEnabled);

            SetNotebookFilter("全部", ""); toastTimer.Stop(); Get<Border>("ToastBorder").Visibility = Visibility.Collapsed;
            state.NotebookScope = originalScope; LoadNotebooks(originals, originalId); QueueSave(true);
        }
    }
}
