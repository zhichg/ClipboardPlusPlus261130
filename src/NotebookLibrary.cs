using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private void PromptNotebookValue(string title, string prompt, string value, Func<string, string> accept)
        {
            var dialog = NewDialog(title, 460, 285);
            var layout = new StackPanel { Margin = new Thickness(24) };
            layout.Children.Add(new TextBlock { Text = prompt, Margin = new Thickness(0, 0, 0, 12), TextWrapping = TextWrapping.Wrap });
            var input = new TextBox { Text = value, MaxLength = 500, Padding = new Thickness(10, 8, 10, 8), BorderBrush = Color("#DCD2C2"), BorderThickness = new Thickness(1) }; layout.Children.Add(input);
            var error = new TextBlock { Foreground = Color("#B83A2E"), Margin = new Thickness(0, 8, 0, 8) }; layout.Children.Add(error);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = "取消", IsCancel = true }; cancel.Click += delegate { dialog.Close(); };
            var save = new Button { Content = "确定", IsDefault = true, Background = Color("#C8602F"), Foreground = Brushes.White, Margin = new Thickness(8, 0, 0, 0) };
            save.Click += delegate { string message = accept(input.Text.Trim()); if (message == null) dialog.DialogResult = true; else error.Text = message; };
            actions.Children.Add(cancel); actions.Children.Add(save); layout.Children.Add(actions); dialog.Content = layout;
            dialog.Loaded += delegate { input.Focus(); input.SelectAll(); }; dialog.ShowDialog();
        }
        private NotebookEntry PickNotebook(string title, IEnumerable<NotebookEntry> notes)
        {
            NotebookEntry result = null; var candidates = notes.ToArray();
            var dialog = NewDialog(title, 480, 460);
            var layout = new DockPanel { Margin = new Thickness(20) };
            var query = new TextBox { Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 12), ToolTip = "搜索记事本名称" }; DockPanel.SetDock(query, Dock.Top); layout.Children.Add(query);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var cancel = new Button { Content = "取消", IsCancel = true }; cancel.Click += delegate { dialog.Close(); }; actions.Children.Add(cancel);
            var select = new Button { Content = "选择", IsDefault = true, Background = Color("#C8602F"), Foreground = Brushes.White, Margin = new Thickness(8, 0, 0, 0) }; actions.Children.Add(select);
            DockPanel.SetDock(actions, Dock.Bottom); layout.Children.Add(actions);
            var items = new ListBox { DisplayMemberPath = "Title", ItemsSource = candidates, BorderThickness = new Thickness(1), BorderBrush = Color("#DCD2C2") }; layout.Children.Add(items);
            query.TextChanged += delegate { items.ItemsSource = candidates.Where(n => n.Title.IndexOf(query.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0).ToArray(); };
            select.Click += delegate { result = items.SelectedItem as NotebookEntry; if (result != null) dialog.DialogResult = true; };
            items.MouseDoubleClick += delegate { result = items.SelectedItem as NotebookEntry; if (result != null) dialog.DialogResult = true; };
            if (candidates.Length > 0) items.SelectedIndex = 0;
            dialog.Content = layout; dialog.ShowDialog(); return result;
        }
        private void ShowDeletedNotebooks()
        {
            state.DeletedNotebooks.RemoveAll(n => n.DeletedAt.HasValue && n.DeletedAt.Value <= DateTime.Now.AddDays(-30));
            var dialog = NewDialog("最近删除 · 保留 30 天", 760, 540);
            var layout = new DockPanel { Margin = new Thickness(20) };
            var hint = new TextBlock { Text = "选择一篇预览。恢复后会回到记事本；彻底删除无法撤销。", Foreground = Color("#5F554B"), Margin = new Thickness(0, 0, 0, 12) }; DockPanel.SetDock(hint, Dock.Top); layout.Children.Add(hint);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var close = new Button { Content = "关闭", IsCancel = true }; close.Click += delegate { dialog.Close(); }; actions.Children.Add(close);
            var remove = new Button { Content = "彻底删除", Foreground = Color("#B83A2E"), Margin = new Thickness(8, 0, 0, 0) }; actions.Children.Add(remove);
            var restore = new Button { Content = "恢复", Background = Color("#C8602F"), Foreground = Brushes.White, Margin = new Thickness(8, 0, 0, 0) }; actions.Children.Add(restore);
            DockPanel.SetDock(actions, Dock.Bottom); layout.Children.Add(actions);
            var split = new Grid(); split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) }); split.ColumnDefinitions.Add(new ColumnDefinition());
            var items = new ListBox { DisplayMemberPath = "Title", ItemsSource = state.DeletedNotebooks.OrderByDescending(n => n.DeletedAt).ToArray() }; split.Children.Add(items);
            var previewEditor = new NotebookEditor { IsReadOnly = true, Margin = new Thickness(14, 0, 0, 0), BorderThickness = new Thickness(0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; Grid.SetColumn(previewEditor, 1); split.Children.Add(previewEditor); layout.Children.Add(split);
            Action refresh = () => { items.ItemsSource = state.DeletedNotebooks.OrderByDescending(n => n.DeletedAt).ToArray(); if (items.Items.Count > 0) items.SelectedIndex = 0; else { previewEditor.Clear(); hint.Text = "最近删除为空"; } };
            items.SelectionChanged += delegate { var note = items.SelectedItem as NotebookEntry; restore.IsEnabled = remove.IsEnabled = note != null; if (note != null) { try { previewEditor.LoadNote(note); hint.Text = "删除于 " + note.DeletedAt.Value.ToString("yyyy-MM-dd HH:mm") + " · 到期后自动移除"; } catch (Exception ex) { hint.Text = ex.Message; } } };
            restore.Click += delegate { var note = items.SelectedItem as NotebookEntry; if (note == null) return; state.DeletedNotebooks.Remove(note); note.DeletedAt = null; note.Order = state.Notebooks.Count; state.Notebooks.Add(note); TogglePinOrder(); RevealNotebook(note); notebookRevision++; QueueSave(); refresh(); };
            remove.Click += delegate { var note = items.SelectedItem as NotebookEntry; if (note == null) return; if (!ShowNotice(dialog, "彻底删除“" + note.Title + "”及其历史版本？此操作无法撤销。", "彻底删除", true, "彻底删除")) return; state.DeletedNotebooks.Remove(note); QueueSave(true); refresh(); };
            dialog.Content = layout; refresh(); dialog.ShowDialog();
        }
        private void TogglePinOrder()
        {
            var order = state.Notebooks.OrderByDescending(n => n.Pinned).ThenBy(n => n.Order ?? int.MaxValue).ToArray();
            state.Notebooks.Clear(); state.Notebooks.AddRange(order); NotebookState.Reindex(state.Notebooks);
        }
        private void ShowNotebookVersions()
        {
            FlushNotebook(); var note = ActiveNotebook;
            var dialog = NewDialog("历史版本 · " + note.Title, 780, 540);
            var layout = new DockPanel { Margin = new Thickness(20) };
            var hint = new TextBlock { Text = "自动保留编辑前的版本（间隔至少 5 分钟），最多 30 份；恢复前也会保留当前内容。", TextWrapping = TextWrapping.Wrap, Foreground = Color("#5F554B"), Margin = new Thickness(0, 0, 0, 12) }; DockPanel.SetDock(hint, Dock.Top); layout.Children.Add(hint);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var close = new Button { Content = "关闭", IsCancel = true }; close.Click += delegate { dialog.Close(); }; actions.Children.Add(close);
            var restore = new Button { Content = "恢复所选版本", Background = Color("#C8602F"), Foreground = Brushes.White, IsEnabled = false, Margin = new Thickness(8, 0, 0, 0) }; actions.Children.Add(restore); DockPanel.SetDock(actions, Dock.Bottom); layout.Children.Add(actions);
            var split = new Grid(); split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) }); split.ColumnDefinitions.Add(new ColumnDefinition());
            var versions = new ListBox { DisplayMemberPath = "Label", ItemsSource = (note.Versions ?? new List<NotebookVersion>()).ToArray() }; split.Children.Add(versions);
            var previewEditor = new NotebookEditor { IsReadOnly = true, Margin = new Thickness(14, 0, 0, 0), BorderThickness = new Thickness(0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; Grid.SetColumn(previewEditor, 1); split.Children.Add(previewEditor); layout.Children.Add(split);
            versions.SelectionChanged += delegate { var v = versions.SelectedItem as NotebookVersion; restore.IsEnabled = false; if (v != null) { try { previewEditor.LoadNote(new NotebookEntry { Text = v.Text, RichFile = v.RichFile }); restore.IsEnabled = true; } catch (Exception ex) { hint.Text = ex.Message; } } };
            restore.Click += delegate
            {
                var v = versions.SelectedItem as NotebookVersion; if (v == null) return;
                if (!ShowNotice(dialog, "恢复所选版本？当前内容会先保留为历史版本。", "恢复历史版本", true, "恢复版本")) return;
                RestoreNotebookVersion(note, v); dialog.Close(); Toast("已恢复所选版本");
            };
            dialog.Content = layout; if (versions.Items.Count > 0) versions.SelectedIndex = 0; else hint.Text = "还没有历史版本。编辑后会自动保留，也可在“更多”中保存当前版本。"; dialog.ShowDialog();
        }
        private void RestoreNotebookVersion(NotebookEntry note, NotebookVersion version)
        {
            FlushNotebook(); CaptureNotebookVersion(note, true);
            note.Text = version.Text; note.RichFile = version.RichFile; note.UpdatedAt = DateTime.Now;
            loadingNotebook = true; try { LoadNotebookEditor(note); } finally { loadingNotebook = false; }
            state.NotebookText = note.Text; NotebookMetadataChanged();
        }
        private void AppendEntryToNotebook(ClipEntry entry)
        {
            var menu = new ContextMenu { PlacementTarget = list, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
            FeatureAction(menu, "追加这条记录…", () => PickAndAppendNotebook(new[] { entry }));
            FeatureAction(menu, "选择多条记录合并追加…", ShowBatchAppend);
            menu.IsOpen = true;
        }
        private void ShowBatchAppend()
        {
            var dialog = NewDialog("选择要追加的剪贴板记录", 620, 520);
            var layout = new DockPanel { Margin = new Thickness(20) };
            var hint = new TextBlock { Text = "从当前筛选结果中选择，按列表顺序追加。", Margin = new Thickness(0, 0, 0, 12) }; DockPanel.SetDock(hint, Dock.Top); layout.Children.Add(hint);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var cancel = new Button { Content = "取消", IsCancel = true }; cancel.Click += delegate { dialog.Close(); }; actions.Children.Add(cancel);
            var next = new Button { Content = "选择记事本…", Background = Color("#C8602F"), Foreground = Brushes.White }; actions.Children.Add(next); DockPanel.SetDock(actions, Dock.Bottom); layout.Children.Add(actions);
            var selected = new List<ClipEntry>(); var content = new StackPanel();
            foreach (var entry in view.Cast<ClipEntry>())
            {
                var value = entry; var check = new CheckBox { Content = new TextBlock { Text = value.Title, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 510 }, Margin = new Thickness(0, 6, 0, 6) };
                check.Checked += delegate { selected.Add(value); }; check.Unchecked += delegate { selected.Remove(value); }; content.Children.Add(check);
            }
            layout.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            next.Click += delegate { if (selected.Count == 0) { hint.Text = "请至少选择一条记录"; return; } dialog.DialogResult = true; };
            dialog.Content = layout;
            if (dialog.ShowDialog() == true) PickAndAppendNotebook(view.Cast<ClipEntry>().Where(selected.Contains).ToArray());
        }
        private void PickAndAppendNotebook(ClipEntry[] selected)
        {
            var note = PickNotebook("追加到记事本", state.Notebooks.Where(n => !n.Archived)); if (note == null) return;
            bool includeTime = false;
            var dialog = NewDialog("追加选项", 440, 220); var panel = new StackPanel { Margin = new Thickness(24) };
            var check = new CheckBox { Content = "为每条内容附带复制时间", Margin = new Thickness(0, 0, 0, 20) }; panel.Children.Add(check);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = "取消", IsCancel = true }; cancel.Click += delegate { dialog.Close(); }; actions.Children.Add(cancel);
            var confirm = new Button { Content = "追加 " + selected.Length + " 条", IsDefault = true, Foreground = Brushes.White, Background = Color("#C8602F") }; confirm.Click += delegate { includeTime = check.IsChecked == true; dialog.DialogResult = true; }; actions.Children.Add(confirm); panel.Children.Add(actions); dialog.Content = panel;
            if (dialog.ShowDialog() != true) return;
            try { AppendNotebookEntries(note, selected, includeTime); Toast("已追加到“" + note.Title + "”"); }
            catch (Exception ex) { Toast("追加失败：" + ex.Message); }
        }
        private void AppendNotebookEntries(NotebookEntry note, ClipEntry[] selected, bool includeTime)
        {
            FlushNotebook(); var editor = new NotebookEditor(); editor.LoadNote(note);
            foreach (var entry in selected)
            {
                string value = entry.Kind == "Image" ? "" : entry.Kind == "File" ? entry.Text ?? string.Join("\r\n", entry.Paths ?? new string[0]) : entry.Text ?? "";
                string prefix = (editor.Text.Length > 0 ? "\r\n\r\n" : "") + (includeTime ? entry.CopiedAt.ToString("'['yyyy-MM-dd HH:mm:ss']'") + "\r\n" : "");
                if (editor.Text.Length + value.Length + prefix.Length > ClipboardService.MaxTextLength) throw new IOException("追加后超过每篇 100 万字符的限制");
                editor.CaretPosition = editor.Document.ContentEnd; editor.Selection.Text = prefix + value;
                if (entry.Kind == "Image")
                {
                    var bitmap = ClipEntry.ReadBitmap(Store.Resolve(entry.ImageFile), 0); if (bitmap == null) throw new IOException("图片已丢失，未追加任何内容");
                    editor.CaretPosition = editor.Document.ContentEnd; editor.InsertImage(bitmap);
                }
            }
            string package = Store.SaveNotebookPackage(editor.Package());
            CaptureNotebookVersion(note, true); note.Text = editor.Text; note.RichFile = package; note.UpdatedAt = DateTime.Now; note.Refresh();
            if (note == ActiveNotebook) { loadingNotebook = true; try { LoadNotebookEditor(note); } finally { loadingNotebook = false; } state.NotebookText = note.Text; }
            NotebookMetadataChanged();
        }
        private void ExportNotebook()
        {
            FlushNotebook();
            string title = ActiveNotebook.Title; foreach (char ch in Path.GetInvalidFileNameChars()) title = title.Replace(ch, '_');
            var picker = new Microsoft.Win32.SaveFileDialog { Title = "导出记事本", FileName = title, Filter = "纯文本（仅文字）|*.txt|Markdown（图片另存到附件文件夹，颜色和下划线用 HTML 标记）|*.md|富文本（保留颜色、表格和图片）|*.rtf", AddExtension = true };
            if (picker.ShowDialog(window) != true) return;
            Toast(ExportNotebookTo(picker.FileName, picker.FilterIndex));
        }
        // Returns the notice to show; a Markdown export names what it could only approximate.
        private string ExportNotebookTo(string path, int kind)
        {
            if (kind == 1) File.WriteAllText(path, RichEditor.Text, new UTF8Encoding(true));
            // RTF has no checklist rows; they are written as their "○ / ◉" lines.
            else if (kind == 3) File.WriteAllBytes(path, NotebookChecklist.Save(new TextRange(RichEditor.Document.ContentStart, RichEditor.Document.ContentEnd), DataFormats.Rtf));
            else
            {
                var notes = new MarkdownExportNotes();
                File.WriteAllText(path, NotebookMarkdown.Write(RichEditor.Document, path, RichEditor.BodyFontSize, notes), new UTF8Encoding(true));
                return notes.Summary("已导出 Markdown");
            }
            return "已导出记事本";
        }
        private void PrintNotebook()
        {
            FlushNotebook();
            var dialog = new PrintDialog(); if (dialog.ShowDialog() != true) return;
            var document = new FlowDocument();
            using (var stream = new MemoryStream(RichEditor.Package())) new TextRange(document.ContentStart, document.ContentEnd).Load(stream, DataFormats.XamlPackage);
            NotebookChecklist.Restore(document); NotebookBlocks.Repaint(document);
            document.PageWidth = dialog.PrintableAreaWidth; document.PageHeight = dialog.PrintableAreaHeight; document.PagePadding = new Thickness(36); document.ColumnWidth = double.PositiveInfinity;
            dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, ActiveNotebook.Title);
        }
    }
}
