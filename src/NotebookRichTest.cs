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
        private async Task VerifyRichNotebooks(string output, Action<string, bool> assert)
        {
            var originals = state.Notebooks.Select(n => n.Clone()).ToArray(); string originalId = state.ActiveNotebookId;
            var originalDeleted = state.DeletedNotebooks.Select(n => n.Clone()).ToList();
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var note = NotebookState.Create("项目笔记\r\n有颜色的重要文字\r\n待办事项\r\n补充记录"); note.Name = "格式与恢复测试";
            var other = NotebookState.Create("链接目标"); other.Name = "项目索引";
            LoadNotebooks(new[] { note, other }, note.Id); note = ActiveNotebook; other = state.Notebooks.Single(n => n.Id == other.Id);
            var editor = RichEditor;
            int index = editor.Text.IndexOf("重要文字", StringComparison.Ordinal); editor.Select(index, 4);
            ApplyNotebookColor("#C43838", false); ApplyNotebookColor("#FFF0BC", true);
            assert("文字颜色和高亮应用于所选文字", ((SolidColorBrush)editor.Selection.GetPropertyValue(TextElement.ForegroundProperty)).Color.ToString() == "#FFC43838" && ((SolidColorBrush)editor.Selection.GetPropertyValue(TextElement.BackgroundProperty)).Color.ToString() == "#FFFFF0BC");
            EditingCommands.ToggleBold.Execute(null, editor);
            string plain = editor.Text; FlushNotebook(); string formatted = note.RichFile;
            assert("富文本保存为独立内容文件且正文可搜索", File.Exists(Store.Resolve(formatted)) && note.Text == plain && note.Text.Contains("重要文字"));
            SelectNotebook(other); SelectNotebook(note); editor.Select(index, 4);
            assert("切换记事本后颜色高亮和粗体完整恢复", ((SolidColorBrush)editor.Selection.GetPropertyValue(TextElement.ForegroundProperty)).Color.ToString() == "#FFC43838" && (FontWeight)editor.Selection.GetPropertyValue(TextElement.FontWeightProperty) == FontWeights.Bold);
            editor.Select(0, 0); editor.SetHeadingLevel(1);
            assert("标题改变当前段落并保留其他文字", editor.Document.Blocks.OfType<Paragraph>().First().FontSize == 24 && editor.Text == plain);
            int todo = editor.Text.IndexOf("待办事项", StringComparison.Ordinal); editor.Select(todo, 4); editor.AddChecklist();
            assert("清单把所选段落变为独立组件", editor.Text.Contains("○ 待办事项") && NotebookChecklist.ItemOf(editor.ChecklistBlocks.Single()).Text == "待办事项");
            editor.ToggleChecklist(editor.ChecklistBlocks.Single());
            assert("清单点击可完成并保留正文", editor.Text.Contains("◉ 待办事项"));
            ApplicationCommands.Undo.Execute(null, editor);
            assert("清单勾选可一次撤销", editor.Text.Contains("○ 待办事项") && !NotebookChecklist.ItemOf(editor.ChecklistBlocks.Single()).IsDone);
            editor.ToggleChecklist(editor.ChecklistBlocks.Single());
            MoveCompletedChecklist(); assert("已完成事项可移到底部", editor.Text.TrimEnd().EndsWith("◉ 待办事项", StringComparison.Ordinal));
            editor.InsertChecklistAfter(editor.Document.Blocks.LastBlock);
            var adding = NotebookChecklist.ItemOf(editor.ChecklistBlocks.Last()); await FinishChecklistEdit(adding, "第二项", Key.Enter);
            var continued = NotebookChecklist.ItemOf(editor.ChecklistBlocks.Last());
            assert("清单回车保存并自动继续下一项", editor.Text.Contains("○ 第二项") && continued != adding && continued.IsEditing);
            await FinishChecklistEdit(continued, "第三项", Key.Enter);
            await FinishChecklistEdit(NotebookChecklist.ItemOf(editor.ChecklistBlocks.Last()), "", Key.Escape);
            assert("空白新项按Esc取消后不留空行", editor.ChecklistBlocks.Count == 3 && editor.Text.EndsWith("○ 第三项", StringComparison.Ordinal));
            SetNotebookFilter("未完成事项", ""); assert("智能分类筛选未完成事项", notebookView.Contains(note) && !notebookView.Contains(other)); SetNotebookFilter("全部", "");
            note.Tags = "工作 项目A"; other.Tags = "生活"; SetNotebookFilter("全部", "项目A");
            assert("内容标签可筛选且不改变正文", notebookView.Cast<NotebookEntry>().SequenceEqual(new[] { note })); SetNotebookFilter("全部", "");
            ToggleNotebookPin(other); assert("固定记事本排到左侧", state.Notebooks[0] == other && other.Pinned);
            MoveNotebook(note, 0); assert("拖动普通标签不会越过固定区", state.Notebooks[0] == other);
            editor.CaretPosition = editor.Document.ContentEnd;
            var linked = new Hyperlink(new Run("打开项目索引"), editor.CaretPosition) { NavigateUri = new Uri("note://" + other.Id) };
            FlushNotebook(); OpenLinkedNotebook(other.Id); assert("内部链接按稳定标识打开目标", ActiveNotebook == other);
            SelectNotebook(note); assert("内部链接随内容持久化", FindNotebookLinks(editor.Document).Any(l => l.NavigateUri != null && l.NavigateUri.Host == other.Id));
            editor.CaretPosition = editor.Document.ContentEnd; InsertNotebookTable(3, 3);
            var table = editor.Document.Blocks.OfType<Table>().Single();
            EditNotebookTable("row"); EditNotebookTable("column");
            assert("表格可插入并增加行列", table.RowGroups[0].Rows.Count == 4 && table.RowGroups[0].Rows[0].Cells.Count == 4);
            editor.CaretPosition = table.RowGroups[0].Rows[0].Cells[0].ContentStart; editor.Selection.Text = "表格内容";
            EditNotebookTable("delete-row");
            editor.CaretPosition = table.RowGroups[0].Rows[0].Cells[0].ContentStart; EditNotebookTable("delete-column");
            assert("表格可删除行列", table.RowGroups[0].Rows.Count == 3 && table.RowGroups[0].Rows[0].Cells.Count == 3);
            var imageEntry = entries.First(e => e.Kind == "Image"); var bitmap = ClipEntry.ReadBitmap(Store.Resolve(imageEntry.ImageFile), 0);
            editor.CaretPosition = editor.Document.ContentEnd; editor.InsertImage(bitmap); FlushNotebook();
            string textWithImage = editor.Text; string packageWithImage = note.RichFile;
            SelectNotebook(other); SelectNotebook(note);
            assert("图片与表格可以同时保存并恢复", FindNotebookImages(editor.Document).Any() && editor.Document.Blocks.OfType<Table>().Count() == 1 && editor.Text == textWithImage);
            editor.Select(index, 4); assert("插入图片表格后原有文字颜色仍保留", ((SolidColorBrush)editor.Selection.GetPropertyValue(TextElement.ForegroundProperty)).Color.ToString() == "#FFC43838");
            notebookReading = true; RefreshNotebookReading();
            var expander = Get<StackPanel>("NotebookReadingSections").Children.OfType<Expander>().FirstOrDefault();
            assert("长笔记生成可折叠阅读章节", expander != null && Get<ScrollViewer>("NotebookReading").Visibility == Visibility.Visible);
            expander.IsExpanded = false; FlushNotebook();
            assert("折叠阅读不会删去正文或改写保存文件", editor.Text == textWithImage && note.RichFile == packageWithImage);
            notebookReading = false; RefreshNotebookReading();
            FlushNotebook(); CaptureNotebookVersion(note, true); var version = note.Versions[0];
            editor.Text = "覆盖后的内容"; FlushNotebook(); RestoreNotebookVersion(note, version);
            assert("恢复历史版本同时还原文字颜色表格图片", editor.Text == textWithImage && FindNotebookImages(editor.Document).Any() && editor.Document.Blocks.OfType<Table>().Any());
            assert("恢复前的当前正文也保留为历史版本", note.Versions.Any(v => v.Text == "覆盖后的内容"));
            uint clipboard = Native.GetClipboardSequenceNumber();
            var append = new ClipEntry { Id = "append-test", Kind = "Text", Text = "合并追加的文字", CopiedAt = DateTime.Now };
            AppendNotebookEntries(note, new[] { append, imageEntry }, true);
            assert("批量追加文字图片及时间且不触碰剪贴板", editor.Text.Contains("合并追加的文字") && editor.Text.Contains(append.CopiedAt.ToString("yyyy-MM-dd HH:mm:ss")) && FindNotebookImages(editor.Document).Count() >= 2 && Native.GetClipboardSequenceNumber() == clipboard);
            string appendText = editor.Text; string appendFile = note.RichFile;
            try { AppendNotebookEntries(note, new[] { new ClipEntry { Kind = "Image", ImageFile = "images/missing.png" } }, false); } catch (IOException) { }
            assert("追加缺失附件失败时原文和格式文件保持完整", note.Text == appendText && note.RichFile == appendFile);
            string export = Path.Combine(output, "富文本导出"); Directory.CreateDirectory(export);
            ExportNotebookTo(Path.Combine(export, "记事本.txt"), 1); ExportNotebookTo(Path.Combine(export, "记事本.md"), 2); ExportNotebookTo(Path.Combine(export, "记事本.rtf"), 3);
            assert("TXT导出完整文字且Markdown导出独立图片", File.ReadAllText(Path.Combine(export, "记事本.txt")) == editor.Text && Directory.GetFiles(Path.Combine(export, "记事本_assets"), "*.png").Length >= 2 && File.ReadAllText(Path.Combine(export, "记事本.md")).Contains("color:#C43838"));
            var imported = new FlowDocument(); using (var stream = File.OpenRead(Path.Combine(export, "记事本.rtf"))) new TextRange(imported.ContentStart, imported.ContentEnd).Load(stream, DataFormats.Rtf);
            assert("富文本导出可重新读取文字及表格", new TextRange(imported.ContentStart, imported.ContentEnd).Text.Contains("合并追加的文字") && imported.Blocks.OfType<Table>().Any());
            saveTimer.Stop(); SaveNow(); await saveTail; await Task.Delay(40);
            var loaded = store.Load(); var loadedNote = loaded.Notebooks.Single(n => n.Id == note.Id);
            assert("实际磁盘重载保留格式版本固定状态和标签", loadedNote.RichFile == note.RichFile && loadedNote.Tags == "工作 项目A" && loadedNote.Versions.Count > 0 && loaded.Notebooks.Single(n => n.Id == other.Id).Pinned);
            TestNoticeDialog("删除记事本", dialog => ((Button)dialog.FindName("NoticeAcceptButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), DeleteNotebook);
            saveTimer.Stop(); SaveNow(); await saveTail;
            var deleted = store.Load().DeletedNotebooks.Single(n => n.Id == note.Id);
            assert("删除后保留完整富文本和历史版本以供恢复", deleted.RichFile == appendFile && deleted.Versions.Count > 0 && deleted.DeletedAt.HasValue && File.Exists(Store.Resolve(deleted.RichFile)));
            state.DeletedNotebooks.RemoveAll(n => n.Id == note.Id); deleted.DeletedAt = null; deleted.Order = state.Notebooks.Count; state.Notebooks.Add(deleted); SelectNotebook(deleted);
            assert("从最近删除恢复后正文和图片完整", editor.Text == appendText && FindNotebookImages(editor.Document).Count() >= 2);
            var expired = NotebookState.Create("过期记录"); expired.DeletedAt = DateTime.Now.AddDays(-31);
            var isolated = new AppState(); isolated.DeletedNotebooks.Add(expired); NotebookState.Normalize(isolated);
            assert("最近删除仅清理到期内容", isolated.DeletedNotebooks.Count == 0);
            var expiredFile = deleted.RichFile;
            state.Notebooks.Remove(deleted); SelectNotebook(other); QueueSave(true); saveTimer.Stop(); SaveNow(); await saveTail;
            assert("彻底删除后清理无引用的格式与图片包", !File.Exists(Store.Resolve(expiredFile)));
            // A compact real document is also used for layout inspection at the minimum window size.
            var demo = NotebookState.Create("本周工作与灵感\r\n让重要信息，一眼就能找到。\r\n今日清单\r\n整理项目资料\r\n回顾本周进展\r\n参考资料\r\n文字、截图和项目链接，放在同一篇记事本里。"); demo.Name = "本周计划";
            LoadNotebooks(new[] { demo, other }, demo.Id); editor.Select(0, 0); editor.SetHeadingLevel(1);
            int key = editor.Text.IndexOf("重要信息", StringComparison.Ordinal); editor.Select(key, 4); ApplyNotebookColor("#C43838", false); ApplyNotebookColor("#FFF0BC", true);
            editor.Select(editor.Text.IndexOf("今日清单", StringComparison.Ordinal), 0); editor.SetHeadingLevel(2);
            editor.Select(editor.Text.IndexOf("整理项目资料", StringComparison.Ordinal), "整理项目资料".Length); editor.AddChecklist();
            editor.Select(editor.Text.IndexOf("回顾本周进展", StringComparison.Ordinal), "回顾本周进展".Length); editor.AddChecklist(); editor.ToggleChecklist(editor.ChecklistBlocks.Last());
            editor.Select(editor.Text.IndexOf("参考资料", StringComparison.Ordinal), 0); editor.SetHeadingLevel(2);
            editor.CaretPosition = editor.Document.ContentEnd; editor.InsertImage(bitmap); editor.Select(0, 0); editor.ScrollToHome();
            saveTimer.Stop(); SaveNow(); await saveTail; await Task.Delay(40);
            toastTimer.Stop(); Get<Border>("ToastBorder").Visibility = Visibility.Collapsed;
            window.Width = 980; window.Height = 660; window.UpdateLayout();
            assert("最小窗口工具栏与编辑区完整可用", editor.ActualHeight > 300 && Get<WrapPanel>("NotebookToolbar").Children.OfType<Button>().Where(b => b.Visibility == Visibility.Visible).All(b => b.ActualWidth > 24 && b.TranslatePoint(new Point(), window).X + b.ActualWidth < window.ActualWidth));
            Screenshot(Path.Combine(output, "富文本记事本-最小窗口.png"));
            window.Width = 1120; window.Height = 760; window.UpdateLayout(); Screenshot(Path.Combine(output, "富文本记事本.png"));
            editor.Select(key, 4); ShowNotebookColors(false); await Task.Delay(80);
            ScreenshotElement(notebookFeatureMenu, Path.Combine(output, "文字颜色菜单.png"));
            notebookFeatureMenu.Items.OfType<MenuItem>().First(i => (string)i.Header == "蓝色").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("通过实际菜单更改所选文字颜色", ((SolidColorBrush)editor.Selection.GetPropertyValue(TextElement.ForegroundProperty)).Color.ToString() == "#FF245FC5");
            ApplyNotebookColor("#C43838", false);
            var richDemo = ActiveNotebook; string richDemoText = editor.Text;
            for (int repeat = 0; repeat < 12; repeat++) { SelectNotebook(other, true); await Task.Delay(20); SelectNotebook(richDemo, true); editor.Select(key, 4); await Task.Delay(20); }
            assert("菜单操作后反复切换图片文档保持输入与选区稳定", editor.Text == richDemoText && editor.SelectedText == "重要信息" && FindNotebookImages(editor.Document).Any());
            var missing = NotebookState.Create("格式丢失时保留的正文"); missing.RichFile = "notebooks/missing.xamlpack"; state.Notebooks.Add(missing); SelectNotebook(missing);
            assert("格式文件丢失只读显示对应正文且不误显上一篇", editor.IsReadOnly && editor.Text == missing.Text && missing.RichFile == "notebooks/missing.xamlpack");
            SelectNotebook(richDemo); state.Notebooks.Remove(missing); NotebookState.Reindex(state.Notebooks); RefreshNotebookList();
            FlushNotebook();
            // Save an isolated fixture for manual checks without touching the user's real notes.
            var fixture = new AppState { Notebooks = state.Notebooks.Select(n => n.Clone()).ToList(), ActiveNotebookId = state.ActiveNotebookId };
            string fixtureRoot = Path.Combine(output, "manual-data"); Directory.CreateDirectory(Path.Combine(fixtureRoot, "notebooks"));
            foreach (var file in Directory.GetFiles(Path.Combine(Store.Root, "notebooks"), "*.xamlpack")) File.Copy(file, Path.Combine(fixtureRoot, "notebooks", Path.GetFileName(file)), true);
            using (var stream = File.Create(Path.Combine(fixtureRoot, "history.json"))) new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(AppState)).WriteObject(stream, fixture);
            state.DeletedNotebooks = originalDeleted; notebookFilter = "全部"; notebookTagFilter = ""; notebookReading = false;
            LoadNotebooks(originals, originalId); QueueSave(true); Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        private static System.Collections.Generic.IEnumerable<Hyperlink> FindNotebookLinks(FlowDocument document)
        {
            for (var p = document.ContentStart; p != null && p.CompareTo(document.ContentEnd) < 0; p = p.GetNextContextPosition(LogicalDirection.Forward))
                if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.ElementStart && p.GetAdjacentElement(LogicalDirection.Forward) is Hyperlink) yield return (Hyperlink)p.GetAdjacentElement(LogicalDirection.Forward);
        }
        private static System.Collections.Generic.IEnumerable<Image> FindNotebookImages(FlowDocument document)
        {
            for (var p = document.ContentStart; p != null && p.CompareTo(document.ContentEnd) < 0; p = p.GetNextContextPosition(LogicalDirection.Forward))
                if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.EmbeddedElement && p.GetAdjacentElement(LogicalDirection.Forward) is Image) yield return (Image)p.GetAdjacentElement(LogicalDirection.Forward);
        }
    }
}
