using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private bool notebookRichDirty, notebookLoadError, notebookReading;
        private NotebookEntry notebookVersionBaseline;
        private ContextMenu notebookFeatureMenu;
        private string notebookFilter = "全部", notebookTagFilter = "";
        private NotebookEditor RichEditor { get { return Get<NotebookEditor>("NotebookEditor"); } }
        private readonly Dictionary<string, Button> notebookButtons = new Dictionary<string, Button>();
        // Before the note is switched or replaced, a checklist row still being edited keeps what was typed in it. The timed
        // save passes false: it must not close an edit box the user is typing in.
        private void FlushNotebook(bool finishEdits = true)
        {
            if (finishEdits && !loadingHistory && ActiveNotebook != null) RichEditor.FinishChecklistEdits();
            if (!notebookRichDirty || notebookLoadError || loadingHistory || ActiveNotebook == null) return;
            string file = Store.SaveNotebookPackage(RichEditor.Package());
            ActiveNotebook.RichFile = file; ActiveNotebook.Text = RichEditor.Text; notebookRichDirty = false;
            notebookVersionBaseline = ActiveNotebook.Clone();
        }
        private void CaptureNotebookVersion(NotebookEntry note, bool force)
        {
            if (note == null) return;
            if (note.Versions == null) note.Versions = new List<NotebookVersion>();
            var last = note.Versions.FirstOrDefault();
            if (!force && last != null && DateTime.Now - last.SavedAt < TimeSpan.FromMinutes(5)) return;
            if (last != null && last.Text == note.Text && last.RichFile == note.RichFile) return;
            var source = !force && notebookRichDirty && notebookVersionBaseline != null && notebookVersionBaseline.Id == note.Id ? notebookVersionBaseline : note;
            note.Versions.Insert(0, new NotebookVersion { SavedAt = DateTime.Now, Text = source.Text, RichFile = source.RichFile });
            if (note.Versions.Count > 30) note.Versions.RemoveRange(30, note.Versions.Count - 30);
        }
        private void InitializeNotebookFeatures()
        {
            InitializeNotebookSelectionToolbar();
            AddNotebookButton("Cut", "剪切", () => { if (!RichEditor.CopySelection(true)) Toast(NotebookEditor.ClipboardBusy); });
            AddNotebookButton("Copy", "复制", () => Toast(RichEditor.CopySelection(false) ? "已复制，可以粘贴了" : NotebookEditor.ClipboardBusy));
            AddNotebookButton("Format", "Aa 格式", () => ShowNotebookFormat());
            AddNotebookButton("Color", "文字颜色 ▾", () => ShowNotebookColors(false));
            AddNotebookButton("Highlight", "高亮 ▾", () => ShowNotebookColors(true));
            AddNotebookButton("Checklist", "○ 清单", () => RichEditor.AddChecklist());
            AddNotebookButton("Insert", "插入 ▾", ShowNotebookInsert);
            AddNotebookButton("Outline", "目录 ▾", ShowNotebookOutline);
            AddNotebookButton("Organize", "整理 ▾", ShowNotebookOrganize);
            AddNotebookButton("FontSize", "字号 ▾", ShowNotebookFontSize);
            AddNotebookButton("More", "更多 ···", ShowNotebookMore);
            InitializeNotebookCompactHeader();
            Get<Button>("NotebookReadingExit").Click += delegate { if (!notebookReading) return; notebookReading = false; RefreshNotebookReading(); RefreshNotebookFeatureStatus(); };
            RichEditor.EditorNotice += Toast;
            RichEditor.OpenNotebookLink += OpenLinkedNotebook;
            RichEditor.RequestNotebookLink += ShowNotebookLink;
            RichEditor.OpenImage += ShowNotebookImage;
        }
        private static readonly Dictionary<string, string> notebookIcons = new Dictionary<string, string>
        {
            { "Cut", "" }, { "Copy", "" },
            { "Format", "" }, { "Color", "" }, { "Highlight", "" }, { "Checklist", "" }, { "Insert", "" },
            { "Outline", "" }, { "Organize", "" }, { "FontSize", "" }, { "More", "" }
        };
        // Toolbar buttons show an icon, their name and a small chevron when they open a menu.
        private static object NotebookButtonContent(string id, string label)
        {
            bool menu = label.EndsWith(" ▾", StringComparison.Ordinal);
            string text = label.Replace(" ▾", "").Replace(" ···", "").Replace("○ ", "").Replace("Aa ", "");
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            string glyph;
            if (notebookIcons.TryGetValue(id, out glyph))
            {
                panel.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
            }
            panel.Children.Add(new TextBlock { Text = text, MaxWidth = 96, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            if (menu) panel.Children.Add(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 1, 0, 0), Opacity = 0.65 });
            return panel;
        }
        // The organize button names the active notebook filter and is tinted while one applies.
        private void SetNotebookOrganizeLabel(string label)
        {
            var button = notebookButtons["Organize"]; bool filtered = label != "整理";
            button.Content = NotebookButtonContent("Organize", label + " ▾");
            button.ToolTip = label;
            button.Background = filtered ? Color(Theme.AccentSoft) : Brushes.Transparent;
            button.Foreground = Color(filtered ? Theme.AccentPressed : Theme.Ink2);
        }
        private void AddNotebookButton(string id, string label, Action action)
        {
            bool selectionTool = id == "Cut" || id == "Copy" || id == "Format" || id == "Color" || id == "Highlight";
            var button = new Button { Content = NotebookButtonContent(id, label), Height = 26, Padding = new Thickness(7, 0, 7, 0), Margin = new Thickness(0, 0, 1, 0), FontSize = 12, Focusable = false, ToolTip = label.Replace(" ▾", "").Replace(" ···", ""), Style = (Style)window.Resources[typeof(Button)] };
            System.Windows.Automation.AutomationProperties.SetName(button, label);
            button.Click += delegate
            {
                if (loadingHistory || historyLoadFailed) return;
                if (selectionTool && (!notebookActive || notebookSelectionSource != state.ActiveNotebookId || RichEditor.Selection.IsEmpty)) return;
                try { action(); } catch (Exception ex) { Toast("操作未完成：" + ex.Message); }
            };
            notebookButtons[id] = button; (selectionTool ? notebookSelectionTools : Get<WrapPanel>("NotebookToolbar")).Children.Add(button);
        }
        private ContextMenu FeatureMenu(string button)
        {
            if (notebookFeatureMenu != null) notebookFeatureMenu.IsOpen = false;
            var menu = new ContextMenu { PlacementTarget = notebookButtons[button], Placement = PlacementMode.Bottom, Tag = state.ActiveNotebookId };
            notebookFeatureMenu = menu;
            if (button == "Format" || button == "Color" || button == "Highlight") ConfigureNotebookSelectionMenu(menu);
            return menu;
        }
        private void FeatureAction(ContextMenu menu, string label, Action action, bool enabled = true)
        {
            menu.Items.Add(FeatureItem(menu, label, action, enabled));
        }
        private MenuItem FeatureItem(ContextMenu menu, string label, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = label, IsEnabled = enabled };
            item.Click += delegate
            {
                menu.IsOpen = false;
                if (menu.Tag is string && (!notebookActive || state.ActiveNotebookId != (string)menu.Tag)) return;
                try { action(); } catch (Exception ex) { Toast("操作未完成：" + ex.Message); }
            };
            return item;
        }
        private void RefreshNotebookFeatureStatus()
        {
            foreach (var pair in notebookButtons)
            {
                bool edits = pair.Key == "Cut" || pair.Key == "Format" || pair.Key == "Color" || pair.Key == "Highlight" || pair.Key == "Checklist" || pair.Key == "Insert" || pair.Key == "FontSize";
                pair.Value.IsEnabled = !loadingHistory && !historyLoadFailed && (ActiveNotebook != null || pair.Key == "More" || pair.Key == "Organize") && (!edits || !RichEditor.IsReadOnly && !notebookReading);
            }
            string size = CurrentNotebookFontSize.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
            if ((string)notebookButtons["FontSize"].Tag != size)
            {
                notebookButtons["FontSize"].Content = NotebookButtonContent("FontSize", "字号 " + size + " ▾");
                notebookButtons["FontSize"].Tag = size;
            }
            notebookButtons["FontSize"].ToolTip = "当前全文字号：" + size + "（Ctrl++ / Ctrl+-）";
        }
        private void ShowNotebookFormat()
        {
            var menu = FeatureMenu("Format");
            FormatItem(menu, "正文", "Ctrl+0", () => RichEditor.SetHeadingLevel(0));
            FormatItem(menu, "一级标题", "Ctrl+1", () => RichEditor.SetHeadingLevel(1));
            FormatItem(menu, "二级标题", "Ctrl+2", () => RichEditor.SetHeadingLevel(2));
            menu.Items.Add(new Separator());
            FormatItem(menu, "加粗", "Ctrl+B", () => EditingCommands.ToggleBold.Execute(null, RichEditor));
            FormatItem(menu, "斜体", "Ctrl+I", () => EditingCommands.ToggleItalic.Execute(null, RichEditor));
            FormatItem(menu, "下划线", "Ctrl+U", () => EditingCommands.ToggleUnderline.Execute(null, RichEditor));
            FormatItem(menu, "删除线", "~~文字~~", RichEditor.ToggleStrikethrough);
            FormatItem(menu, "行内代码", "`文字`", RichEditor.ToggleInlineCode);
            menu.Items.Add(new Separator());
            FormatItem(menu, "项目符号", "- 文字", () => EditingCommands.ToggleBullets.Execute(null, RichEditor));
            FormatItem(menu, "编号列表", "1. 文字", () => EditingCommands.ToggleNumbering.Execute(null, RichEditor));
            FormatItem(menu, "引用", "> 文字", RichEditor.ToggleQuote);
            menu.Items.Add(new Separator());
            FormatItem(menu, "智能转换", "Ctrl+M", RichEditor.RunSmartConvert);
            menu.IsOpen = true;
        }
        // The right column names the shortcut, or the Markdown writing that Ctrl+M turns into this format.
        private void FormatItem(ContextMenu menu, string label, string hint, Action action)
        {
            var item = FeatureItem(menu, label, () => { action(); RichEditor.Focus(); });
            item.InputGestureText = hint; menu.Items.Add(item);
        }
        private void ShowNotebookColors(bool background)
        {
            var menu = FeatureMenu(background ? "Highlight" : "Color");
            string[] labels = { "默认", "红色", "橙色", "绿色", "蓝色", "紫色", "灰色" };
            string[] foreground = { "#242F35", "#C43838", "#A85A12", "#25734E", "#245FC5", "#8148AD", "#737C86" };
            string[] highlights = { "#00FFFFFF", "#FFDADA", "#FFF0BC", "#D7EEDB", "#DCEBFF", "#EDDEFA", "#E8EAED" };
            for (int i = 0; i < labels.Length; i++)
            {
                string color = background ? highlights[i] : foreground[i];
                var item = new MenuItem { Header = i == 0 && background ? "清除高亮" : labels[i], Icon = new Border { Width = 16, Height = 16, Background = Color(color), BorderBrush = Color("#D3C8B7"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3) } };
                item.Click += delegate { menu.IsOpen = false; if (notebookActive && state.ActiveNotebookId == (string)menu.Tag) ApplyNotebookColor(color, background); }; menu.Items.Add(item);
            }
            menu.Items.Add(new Separator());
            FeatureAction(menu, "自定义颜色…", () => PromptNotebookValue("自定义" + (background ? "高亮颜色" : "文字颜色"), "输入十六进制颜色，例如 #E74C3C", "#C8602F", value =>
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(value, "^#[0-9a-fA-F]{6}$")) return "请输入 # 加 6 位十六进制颜色";
                ApplyNotebookColor(value, background); return null;
            }));
            menu.IsOpen = true;
        }
        private void ApplyNotebookColor(string value, bool background)
        {
            RichEditor.Selection.ApplyPropertyValue(background ? TextElement.BackgroundProperty : TextElement.ForegroundProperty, Color(value));
            RichEditor.Focus();
        }
        private void ShowNotebookInsert()
        {
            var menu = FeatureMenu("Insert");
            FeatureAction(menu, "图片…（也可直接粘贴截图）", () =>
            {
                var picker = new Microsoft.Win32.OpenFileDialog { Title = "插入图片", Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif", Multiselect = false };
                if (picker.ShowDialog(window) == true)
                {
                    if (new FileInfo(picker.FileName).Length > 25 * 1024 * 1024) { Toast("图片文件超过 25 MB"); return; }
                    var bitmap = ClipEntry.ReadBitmap(picker.FileName, 0); if (bitmap == null) { Toast("无法读取这张图片"); return; }
                    RichEditor.InsertImage(bitmap);
                }
            });
            FeatureAction(menu, "链接到其他记事本…（Ctrl+K）", ShowNotebookLink);
            FeatureAction(menu, "表格（3 行 × 3 列）", () => InsertNotebookTable(3, 3));
            // The five table edits share one submenu so the insert menu stays short.
            var table = new MenuItem { Header = "表格操作" };
            table.Items.Add(FeatureItem(menu, "添加一行", () => EditNotebookTable("row")));
            table.Items.Add(FeatureItem(menu, "添加一列", () => EditNotebookTable("column")));
            table.Items.Add(new Separator());
            table.Items.Add(FeatureItem(menu, "删除当前行", () => EditNotebookTable("delete-row")));
            table.Items.Add(FeatureItem(menu, "删除当前列", () => EditNotebookTable("delete-column")));
            var deleteTable = FeatureItem(menu, "删除当前表格", () => EditNotebookTable("delete")); deleteTable.Tag = "Delete"; deleteTable.Foreground = Color(Theme.Danger);
            table.Items.Add(deleteTable); menu.Items.Add(table);
            var code = FeatureItem(menu, "代码块", () => { RichEditor.InsertCodeBlock(); RichEditor.Focus(); }); code.InputGestureText = "``` 回车"; menu.Items.Add(code);
            menu.Items.Add(new Separator());
            FeatureAction(menu, "当前时间", () => InsertNotebookTimestamp(state.ActiveNotebookId, notebookEpoch, notebookRevision, RichEditor.CaretIndex));
            menu.IsOpen = true;
        }
        private static TableCell NotebookCell(string text)
        {
            return new TableCell(new Paragraph(new Run(text)) { Margin = new Thickness(0) }) { BorderBrush = Color("#DCD2C2"), BorderThickness = new Thickness(.5), Padding = new Thickness(8) };
        }
        private void InsertNotebookTable(int rows, int columns)
        {
            var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 10, 0, 12) };
            var group = new TableRowGroup(); table.RowGroups.Add(group);
            for (int r = 0; r < rows; r++) { var row = new TableRow(); for (int c = 0; c < columns; c++) row.Cells.Add(NotebookCell("")); group.Rows.Add(row); }
            RichEditor.BeginChange();
            try
            {
                Block p = (Block)RichEditor.CaretPosition.Paragraph ?? RichEditor.CaretPosition.Parent as BlockUIContainer;
                if (p != null && p.Parent == RichEditor.Document) RichEditor.Document.Blocks.InsertAfter(p, table); else RichEditor.Document.Blocks.Add(table);
                RichEditor.Document.Blocks.InsertAfter(table, new Paragraph());
                RichEditor.CaretPosition = group.Rows[0].Cells[0].ContentStart;
            }
            finally { RichEditor.EndChange(); }
            RichEditor.Focus();
        }
        private void EditNotebookTable(string action)
        {
            var element = RichEditor.CaretPosition.Parent as FrameworkContentElement;
            while (element != null && !(element is TableCell)) element = element.Parent as FrameworkContentElement;
            var cell = element as TableCell; if (cell == null) { Toast("请先把光标放到表格单元格内"); return; }
            var row = (TableRow)cell.Parent; var group = (TableRowGroup)row.Parent; var table = (Table)group.Parent;
            RichEditor.BeginChange();
            try
            {
                if (action == "row") { var added = new TableRow(); for (int i = 0; i < row.Cells.Count; i++) added.Cells.Add(NotebookCell("")); group.Rows.Insert(group.Rows.IndexOf(row) + 1, added); }
                else if (action == "column") { int index = row.Cells.IndexOf(cell) + 1; foreach (var r in group.Rows) r.Cells.Insert(Math.Min(index, r.Cells.Count), NotebookCell("")); }
                else if (action == "delete" || action == "delete-row" && group.Rows.Count == 1 || action == "delete-column" && row.Cells.Count == 1) RichEditor.Document.Blocks.Remove(table);
                else if (action == "delete-row") group.Rows.Remove(row);
                else if (action == "delete-column") { int index = row.Cells.IndexOf(cell); foreach (var r in group.Rows) if (r.Cells.Count > index) r.Cells.RemoveAt(index); }
            }
            finally { RichEditor.EndChange(); }
        }
        private void ShowNotebookLink()
        {
            int caret = RichEditor.CaretIndex;
            bool shorthand = RichEditor.SelectionLength == 0 && caret >= 2 && RichEditor.Text.Substring(caret - 2, 2) == ">>";
            var note = PickNotebook("链接到记事本", state.Notebooks.Where(n => n != ActiveNotebook)); if (note == null) return;
            RichEditor.BeginChange();
            try
            {
                if (shorthand) RichEditor.Select(caret - 2, 2);
                string text = shorthand ? "" : RichEditor.SelectedText; RichEditor.SelectedText = "";
                var link = new Hyperlink(new Run(string.IsNullOrEmpty(text) ? note.Title : text), RichEditor.CaretPosition) { NavigateUri = new Uri("note://" + note.Id), ToolTip = "Ctrl+单击打开记事本" };
                RichEditor.CaretPosition = link.ElementEnd;
            }
            finally { RichEditor.EndChange(); }
            RichEditor.Focus();
        }
        private void OpenLinkedNotebook(string id)
        {
            var note = state.Notebooks.FirstOrDefault(n => n.Id == id);
            if (note == null) { Toast("这篇记事本已删除，可到最近删除中恢复"); return; }
            FlushNotebook();
            RevealNotebook(note);
        }
        private void RevealNotebook(NotebookEntry note)
        {
            if (!NotebookState.InScope(note, state.NotebookScope))
                state.NotebookScope = note.Archived ? NotebookState.Archive : note.FolderId ?? NotebookState.Unfiled;
            ResetNotebookFilters();
            SelectNotebook(note, true);
        }
        private void ShowNotebookImage(BitmapSource bitmap)
        {
            if (bitmap == null) return;
            var dialog = NewDialog("记事本图片 · " + bitmap.PixelWidth + " × " + bitmap.PixelHeight, 860, 620);
            dialog.ResizeMode = ResizeMode.CanResize; dialog.MinWidth = 400; dialog.MinHeight = 300;
            dialog.Content = new ScrollViewer { Content = new Image { Source = bitmap, Stretch = Stretch.Uniform }, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(16) };
            dialog.ShowDialog();
        }
        private void ShowNotebookOutline()
        {
            var menu = FeatureMenu("Outline");
            FeatureAction(menu, notebookReading ? "返回编辑" : "折叠阅读（按标题展开 / 收起）", () => { notebookReading = !notebookReading; RefreshNotebookReading(); RefreshNotebookFeatureStatus(); });
            menu.Items.Add(new Separator());
            var headings = RichEditor.Document.Blocks.OfType<Paragraph>().Where(p => IsNotebookHeading(p)).ToArray();
            foreach (var p in headings)
            {
                var heading = p; string title = new TextRange(p.ContentStart, p.ContentEnd).Text.Trim();
                FeatureAction(menu, title.Length == 0 ? "无标题" : title, () => { notebookReading = false; RefreshNotebookReading(); RichEditor.CaretPosition = heading.ContentStart; heading.BringIntoView(); RichEditor.Focus(); });
            }
            if (headings.Length == 0) FeatureAction(menu, "用 Ctrl+1 / Ctrl+2 或“格式 → 标题”建立目录", () => { }, false);
            menu.IsOpen = true;
        }
        private void RefreshNotebookReading()
        {
            RememberNotebookViewMode();
            if (notebookReading) CloseNotebookSelectionTools();
            var viewer = Get<ScrollViewer>("NotebookReading"); if (viewer == null) return;
            Get<Border>("NotebookReadingBar").Visibility = notebookReading ? Visibility.Visible : Visibility.Collapsed;
            viewer.Visibility = notebookReading ? Visibility.Visible : Visibility.Collapsed;
            RichEditor.Visibility = notebookReading ? Visibility.Collapsed : Visibility.Visible;
            Get<TextBlock>("NotebookPlaceholder").Visibility = !RichEditor.HasContent && !notebookReading ? Visibility.Visible : Visibility.Collapsed;
            var container = Get<StackPanel>("NotebookReadingSections"); container.Children.Clear();
            if (!notebookReading) return;
            var blocks = RichEditor.Document.Blocks.ToArray();
            int start = 0;
            while (start < blocks.Length)
            {
                int end = start + 1;
                while (end < blocks.Length && !(blocks[end] is Paragraph && IsNotebookHeading((Paragraph)blocks[end]))) end++;
                bool heading = blocks[start] is Paragraph && IsNotebookHeading((Paragraph)blocks[start]);
                var content = new RichTextBox { IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Margin = new Thickness(0, 6, 0, 12), IsDocumentEnabled = true };
                content.Document.PagePadding = new Thickness(0);
                NotebookImageOutline.Attach(content);
                NotebookSearchHighlight.Attach(content, Get<TextBox>("NotebookSearch"));
                var begin = heading && end > start + 1 ? blocks[start + 1].ElementStart : blocks[start].ElementStart;
                using (var stream = new MemoryStream(NotebookChecklist.Save(new TextRange(begin, blocks[end - 1].ElementEnd), DataFormats.XamlPackage)))
                    new TextRange(content.Document.ContentStart, content.Document.ContentEnd).Load(stream, DataFormats.XamlPackage);
                NotebookChecklist.Restore(content.Document);
                var decorated = new AdornerDecorator { Child = content };
                if (heading) container.Children.Add(new Expander { Header = new TextRange(blocks[start].ContentStart, blocks[start].ContentEnd).Text.Trim(), Content = decorated, IsExpanded = true, FontSize = 16, Margin = new Thickness(0, 4, 0, 6) });
                else container.Children.Add(decorated);
                start = end;
            }
        }
        private bool MatchesNotebookFilter(NotebookEntry note)
        {
            if (!NotebookState.InScope(note, state.NotebookScope)) return false;
            if (notebookFilter == "已固定" && !note.Pinned) return false;
            if (notebookFilter == "最近七天" && note.UpdatedAt < DateTime.Now.AddDays(-7)) return false;
            // The same lines the unfinished-items list shows, so every listed notebook has rows there.
            if (notebookFilter == UnfinishedFilter && NotebookTodosOf(note).Count == 0) return false;
            return string.IsNullOrEmpty(notebookTagFilter) || NotebookTags(note).Contains(notebookTagFilter, StringComparer.OrdinalIgnoreCase);
        }
        private static string[] NotebookTags(NotebookEntry note)
        {
            string values = note.Tags ?? "";
            var inline = System.Text.RegularExpressions.Regex.Matches(note.Text ?? "", @"(?<!\S)#([\p{L}\p{N}_-]+)").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value);
            return values.Split(new[] { ' ', ',', '，', '#', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Concat(inline).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        private void ShowNotebookOrganize()
        {
            var menu = FeatureMenu("Organize");
            if (ActiveNotebook != null)
            {
                AddNotebookFilingActions(menu, ActiveNotebook);
                FeatureAction(menu, ActiveNotebook.Pinned ? "取消固定当前篇" : "固定当前篇到顶部", () => ToggleNotebookPin(ActiveNotebook));
                FeatureAction(menu, "编辑当前篇标签…", () => PromptNotebookValue("记事本标签", "用空格分隔，例如：工作 项目A 学习", ActiveNotebook.Tags ?? "", value => { ActiveNotebook.Tags = value.Trim(); NotebookMetadataChanged(); return null; }));
                menu.Items.Add(new Separator());
            }
            foreach (string value in new[] { "全部", "已固定", "最近七天", "未完成事项" })
            {
                string selected = value; FeatureAction(menu, (notebookFilter == value && notebookTagFilter == "" ? "✓ " : "") + value, () => SetNotebookFilter(selected, ""));
            }
            var tags = state.Notebooks.Where(n => NotebookState.InScope(n, state.NotebookScope)).SelectMany(NotebookTags).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t).ToArray();
            if (tags.Length > 0) menu.Items.Add(new Separator());
            foreach (string tag in tags) { string selected = tag; FeatureAction(menu, "#" + tag, () => SetNotebookFilter("全部", selected)); }
            menu.IsOpen = true;
        }
        private void SetNotebookFilter(string filterValue, string tag)
        {
            notebookFilter = filterValue; notebookTagFilter = tag; RefreshNotebookList();
            var note = notebookView.Cast<NotebookEntry>().FirstOrDefault(); if (note != null && (ActiveNotebook == null || !notebookView.Contains(ActiveNotebook))) SelectNotebook(note);
            SetNotebookOrganizeLabel(tag.Length > 0 ? "#" + tag : filterValue == "全部" ? "整理" : filterValue);
            if (note == null) Toast("没有符合筛选条件的记事本，当前正文仍可查看");
            else LocateFirstNotebookTodo();
        }
        private void ToggleNotebookPin(NotebookEntry note)
        {
            note.Pinned = !note.Pinned;
            state.Notebooks.Remove(note); int index = state.Notebooks.Count(n => n.Pinned); state.Notebooks.Insert(index, note); NotebookState.Reindex(state.Notebooks);
            NotebookMetadataChanged();
            var list = Get<ListBox>("NotebookList");
            if (list.SelectedItem == note) list.ScrollIntoView(note);
        }
        private void NotebookMetadataChanged()
        {
            if (ActiveNotebook != null) ActiveNotebook.Refresh(); notebookRevision++; RefreshNotebookList(); RefreshNotebookStatus(); QueueSave();
        }
        private void ShowNotebookMore()
        {
            var menu = FeatureMenu("More");
            FeatureAction(menu, "最近删除…", ShowDeletedNotebooks);
            if (ActiveNotebook == null) { menu.IsOpen = true; return; }
            if (!RichEditor.IsReadOnly)
            {
                FeatureAction(menu, "重命名", RenameNotebook);
                FeatureAction(menu, "删除记事本", DeleteNotebook);
            }
            FeatureAction(menu, "历史版本…", ShowNotebookVersions);
            FeatureAction(menu, "复制为 Markdown", CopyNotebookAsMarkdown);
            FeatureAction(menu, "保存当前版本", () => { FlushNotebook(); CaptureNotebookVersion(ActiveNotebook, true); NotebookMetadataChanged(); Toast("当前版本已保存"); });
            FeatureAction(menu, "将已完成清单移到底部", MoveCompletedChecklist);
            menu.Items.Add(new Separator());
            FeatureAction(menu, "导出 TXT / Markdown / 富文本…", ExportNotebook);
            FeatureAction(menu, "打印 / 导出 PDF…", PrintNotebook);
            menu.IsOpen = true;
        }
        private void MoveCompletedChecklist()
        {
            Toast(RichEditor.MoveCompletedChecklist() + " 项已完成事项已移到底部");
        }
    }
}
