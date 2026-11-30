using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    // While any program listens for UI Automation events (input methods and capture tools do), WPF keeps an automation
    // object for every table cell, link and picture of a note and measures each one again after every layout. The note's
    // text stays readable through the text pattern; its parts are listed for screen readers only.
    internal sealed class NotebookPeer : RichTextBoxAutomationPeer
    {
        internal NotebookPeer(RichTextBox owner) : base(owner) { }
        protected override System.Collections.Generic.List<AutomationPeer> GetChildrenCore() { return Native.ScreenReaderRunning ? base.GetChildrenCore() : null; }
    }

    // One section of the folded reading view.
    internal sealed class NotebookReadingBox : RichTextBox
    {
        protected override AutomationPeer OnCreateAutomationPeer() { return new NotebookPeer(this); }
    }

    // Keep the plain-text index used by search, excerpts and timestamps while editing a FlowDocument.
    public sealed partial class NotebookEditor : RichTextBox
    {
        private string newline = "\r\n";
        private string originalText, originalCanonical;
        private bool settingText;
        // Plain text as of the last content change. Each extraction walks the whole FlowDocument, and status
        // updates read it several times per keystroke; Text always recomputes and refreshes this snapshot.
        private string cachedText;
        private bool cachedTextValid;
        internal static int TextExtractions;
        public int MaxLength { get; set; }
        public event Action<string> OpenNotebookLink;
        public event Action<BitmapSource> OpenImage;
        public event Action<string> EditorNotice;
        public event Action RequestNotebookLink;
        public NotebookEditor()
        {
            MaxLength = 1000000;
            Document = CreateDocument();
            IsDocumentEnabled = true;
            NotebookImageOutline.Attach(this);
            NotebookQuoteBar.Attach(this);
            PreviewTextInput += delegate(object sender, TextCompositionEventArgs e)
            {
                if (ChecklistItemFrom(e.OriginalSource) != null) return;
                if (CurrentText.Length - SelectedText.Length + e.Text.Length > MaxLength) { e.Handled = true; Notice("每篇最多 100 万字符"); return; }
                // Text that arrives with the caret still on a row (typed keys have already moved it) gets a body-format line.
                var row = CaretChecklist; if (row != null && !IsReadOnly && e.Text.Length > 0 && !char.IsControl(e.Text[0])) OpenLineBeside(row);
                else if (e.Text == ">" && SelectionLength == 0 && CaretIndex > 0 && Text[CaretIndex - 1] == '>' && RequestNotebookLink != null)
                    Dispatcher.BeginInvoke(new Action(delegate { if (RequestNotebookLink != null) RequestNotebookLink(); }), System.Windows.Threading.DispatcherPriority.Background);
            };
            DataObject.AddPastingHandler(this, OnPaste);
            PreviewMouseLeftButtonDown += OnDocumentClick;
            PreviewKeyDown += OnEditorKey;
            InitializeChecklist();
            CommandManager.AddPreviewExecutedHandler(this, OnBlockLineBreak);
            // Ctrl+X / Ctrl+C, the context menu and the selection toolbar all arrive here before RichTextBox's own handling.
            CommandManager.AddPreviewExecutedHandler(this, OnClipboardCommand);
            CommandManager.AddPreviewCanExecuteHandler(this, OnPasteAvailability);
        }
        protected override AutomationPeer OnCreateAutomationPeer() { return new NotebookPeer(this); }
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool IsClipboardFormatAvailable(uint format);
        private static readonly uint[] PasteFormats = { 13, 1, 2, 8,
            NativeFileClipboard.RegisterClipboardFormat("PNG"), NativeFileClipboard.RegisterClipboardFormat("Rich Text Format"),
            NativeFileClipboard.RegisterClipboardFormat("Xaml"), NativeFileClipboard.RegisterClipboardFormat("XamlPackage") };
        private void OnPasteAvailability(object sender, CanExecuteRoutedEventArgs e)
        {
            if (e.Command != ApplicationCommands.Paste || ChecklistItemFrom(e.OriginalSource) != null) return;
            // WPF queries Paste while menus re-evaluate their commands, even when the user is not
            // pasting. Check format availability without opening or unmarshalling the clipboard.
            e.CanExecute = !IsReadOnly && PasteFormats.Any(IsClipboardFormatAvailable); e.Handled = true;
        }
        private void Notice(string text) { if (EditorNotice != null) EditorNotice(text); }
        internal const string ClipboardBusy = "剪贴板正被其他程序占用，请稍后再试";
        // WPF's own cut offers its formats with delayed rendering and then flushes them; if another program holds the
        // clipboard during that flush (a clipboard recorder reading the change, for instance) it quietly keeps the
        // selected text, so the cut turns into a copy. Write every format at once instead and cut only after that worked.
        private void OnClipboardCommand(object sender, ExecutedRoutedEventArgs e)
        {
            bool cut = e.Command == ApplicationCommands.Cut;
            if (!cut && e.Command != ApplicationCommands.Copy || ChecklistItemFrom(e.OriginalSource) != null) return;
            e.Handled = true;
            // With the caret on a row and nothing selected, the row itself is copied or cut.
            var row = CaretChecklist;
            if (row != null)
            {
                Selection.Select(row.ContentStart, row.ContentEnd);
                bool copied = CopySelection(false);
                if (!copied) { Selection.Select(row.ContentEnd, row.ContentEnd); Notice(ClipboardBusy); return; }
                if (cut && !IsReadOnly) RemoveChecklist(row); else Selection.Select(row.ContentEnd, row.ContentEnd);
                return;
            }
            if (Selection.IsEmpty || cut && IsReadOnly) return;
            if (!CopySelection(cut)) Notice(ClipboardBusy);
        }
        // Puts the selection on the clipboard (text, RTF, XAML, XAML package, and the picture when one is selected alone)
        // and, for a cut, then removes it as a single undo step. Returns whether the clipboard was written.
        public bool CopySelection(bool cut)
        {
            if (Selection.IsEmpty || cut && IsReadOnly) return false;
            var source = PresentationSource.FromVisual(this) as System.Windows.Interop.HwndSource;
            if (source == null) return false;
            var range = new TextRange(Selection.Start, Selection.End);
            bool written;
            try
            {
                written = ClipboardWriter.WriteRichText(source.Handle, NotebookChecklist.RangeText(range.Start, range.End, ChecklistBetween(range.Start, range.End)), SaveRange(range, DataFormats.Rtf),
                    SaveRange(range, DataFormats.Xaml), SaveRange(range, DataFormats.XamlPackage), SelectedImage(range));
            }
            catch (Exception) { written = false; }
            if (!written || !cut) return written;
            BeginChange();
            try { Selection.Text = ""; }
            finally { EndChange(); }
            return true;
        }
        private static byte[] SaveRange(TextRange range, string format)
        {
            try { return NotebookChecklist.Save(range, format); }
            catch (Exception) { return null; } // The plain text still goes on the clipboard.
        }
        // A picture selected on its own is also offered as an image, as WPF's copy does, so it pastes into chats and editors.
        private static BitmapSource SelectedImage(TextRange range)
        {
            if (range.Text.Trim().Length > 0) return null;
            BitmapSource found = null;
            for (var p = range.Start; p != null && p.CompareTo(range.End) < 0; p = p.GetNextContextPosition(LogicalDirection.Forward))
            {
                if (p.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.EmbeddedElement) continue;
                var image = p.GetAdjacentElement(LogicalDirection.Forward) as Image;
                if (image == null || found != null || !(image.Source is BitmapSource)) return null;
                found = (BitmapSource)image.Source;
            }
            return found;
        }
        internal static FlowDocument CreateDocument()
        {
            var doc = new FlowDocument { PagePadding = new Thickness(0), FontSize = 14, FontFamily = new FontFamily("SimSun, Microsoft YaHei UI"), Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#382C23")) };
            doc.Resources.Add(typeof(Paragraph), new Style(typeof(Paragraph)) { Setters = { new Setter(Paragraph.MarginProperty, new Thickness(0, 0, 0, 6)) } });
            return doc;
        }
        // Checklist rows count as their "○ text" / "◉ text" line, so search, titles, exports and the unfinished-item
        // list read rows like any other line.
        private static string DocumentText(FlowDocument document) { return DocumentText(document, NotebookChecklist.Blocks(document)); }
        private static string DocumentText(FlowDocument document, System.Collections.Generic.List<BlockUIContainer> rows)
        {
            TextExtractions++;
            string value = NotebookChecklist.RangeText(document.ContentStart, document.ContentEnd, rows);
            return value.EndsWith("\r\n", StringComparison.Ordinal) ? value.Substring(0, value.Length - 2) : value;
        }
        private string CanonicalText
        {
            get
            {
                return DocumentText(Document, ChecklistBlocks);
            }
        }
        public string Text
        {
            get
            {
                string value = CanonicalText;
                string text = originalText != null && value == originalCanonical ? originalText : newline == "\n" ? value.Replace("\r\n", "\n") : value;
                cachedText = text; cachedTextValid = true;
                return text;
            }
            set
            {
                value = value ?? "";
                newline = value.Contains("\r\n") ? "\r\n" : "\n";
                settingText = true;
                try
                {
                    var doc = CreateDocument();
                    new TextRange(doc.ContentStart, doc.ContentEnd).Text = value;
                    originalText = value; originalCanonical = DocumentText(doc);
                    Document = doc; cachedTextValid = false; checklistSeen = false; InvalidateChecklist(); ForgetRecentEdits();
                }
                finally { settingText = false; }
            }
        }
        // For counts, limits and placeholders that read the text repeatedly between edits. Code that edits
        // inside a change block and then reads the result must use Text, which sees uncommitted changes.
        internal string CurrentText { get { return cachedTextValid ? cachedText : Text; } }
        protected override void OnTextChanged(TextChangedEventArgs e)
        {
            cachedTextValid = false;
            // Typing and line breaks change at most two symbols, while a checklist row takes three (its tags and
            // its element), so they keep the row list; positions inside it follow the edit by themselves.
            if (e.Changes.Count == 0 || e.Changes.Any(c => c.AddedLength > 2 || c.RemovedLength > 2)) InvalidateChecklist();
            TrackRecentEdit(e);
            if (restoreChecklistAfterDrop) { restoreChecklistAfterDrop = false; Dispatcher.BeginInvoke(new Action(RestoreDroppedChecklist), System.Windows.Threading.DispatcherPriority.Background); }
            base.OnTextChanged(e);
        }
        internal bool SettingText { get { return settingText; } }
        public bool HasContent
        {
            get
            {
                if (CurrentText.Length > 0 || Document.Blocks.OfType<Table>().Any()) return true;
                for (var p = Document.ContentStart; p != null && p.CompareTo(Document.ContentEnd) < 0; p = p.GetNextContextPosition(LogicalDirection.Forward))
                    if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.EmbeddedElement) return true;
                return false;
            }
        }
        // Length of the plain text before a position. A row counts as its whole line once the position is past the row.
        private int PlainLength(TextPointer position)
        {
            var value = new TextRange(Document.ContentStart, position).Text;
            int length = newline == "\n" ? value.Replace("\r\n", "\n").Length : value.Length;
            foreach (var block in ChecklistBlocks)
            {
                if (block.ContentEnd.CompareTo(position) > 0) break;
                length += NotebookChecklist.Line(block).Length - 1;
            }
            return length;
        }
        public TextPointer PositionAt(int index)
        {
            index = Math.Max(0, Math.Min(index, Text.Length));
            int low = 0, high = Document.ContentStart.GetOffsetToPosition(Document.ContentEnd);
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                var p = Document.ContentStart.GetPositionAtOffset(mid, LogicalDirection.Forward);
                if (PlainLength(p) < index) low = mid + 1; else high = mid;
            }
            var found = Document.ContentStart.GetPositionAtOffset(low, LogicalDirection.Forward);
            return found.GetInsertionPosition(LogicalDirection.Forward) ?? Document.ContentEnd;
        }
        public int SelectionStart { get { return Math.Min(Text.Length, PlainLength(Selection.Start)); } }
        public int SelectionLength { get { return SelectedText.Length; } }
        public int CaretIndex { get { return Math.Min(Text.Length, PlainLength(CaretPosition)); } set { CaretPosition = PositionAt(value); } }
        public string SelectedText
        {
            get
            {
                string value = NotebookChecklist.RangeText(Selection.Start, Selection.End, ChecklistBetween(Selection.Start, Selection.End));
                return newline == "\n" ? value.Replace("\r\n", "\n") : value;
            }
            set { Selection.Text = value; }
        }
        public void Select(int start, int length) { Selection.Select(PositionAt(start), PositionAt(start + length)); }
        public void Clear() { Text = ""; }
        public int GetLineIndexFromCharacterIndex(int index) { return Text.Substring(0, Math.Max(0, Math.Min(index, Text.Length))).Count(c => c == '\n'); }
        public Rect GetRectFromCharacterIndex(int index) { return PositionAt(index).GetCharacterRect(LogicalDirection.Forward); }
        public void ScrollToCharacter(int index)
        {
            UpdateLayout(); var p = PositionAt(index);
            var rect = p.GetCharacterRect(LogicalDirection.Forward);
            if (!rect.IsEmpty) ScrollToVerticalOffset(Math.Max(0, VerticalOffset + rect.Top - 20));
        }
        public void ScrollToLine(int line)
        {
            int index = 0; string value = Text;
            for (int n = 0; n < line; n++) { int next = value.IndexOf('\n', index); if (next < 0) break; index = next + 1; }
            var p = PositionAt(index); var paragraph = p.Paragraph; if (paragraph != null) paragraph.BringIntoView();
            var rect = p.GetCharacterRect(LogicalDirection.Forward); if (!rect.IsEmpty) ScrollToVerticalOffset(VerticalOffset + rect.Top - 12);
        }
        public void LoadNote(NotebookEntry note)
        {
            IsUndoEnabled = false;
            try
            {
                // Build off-screen and replace once. Mutating a live image document in place can
                // leave Windows TSF/IME character offsets stale while a selection notification runs.
                var document = CreateDocument();
                if (string.IsNullOrEmpty(note.RichFile)) new TextRange(document.ContentStart, document.ContentEnd).Text = note.Text ?? "";
                else
                {
                    string path = Store.Resolve(note.RichFile);
                    if (path == null || !File.Exists(path)) throw new IOException("记事本格式文件丢失，请从历史版本恢复");
                    NotebookPackage.Load(document, File.ReadAllBytes(path));
                }
                newline = (note.Text ?? "").Contains("\r\n") ? "\r\n" : "\n";
                var rows = NotebookChecklist.Restore(document) > 0 ? NotebookChecklist.Blocks(document) : new System.Collections.Generic.List<BlockUIContainer>();
                NotebookBlocks.Repaint(document);
                originalText = note.Text ?? ""; originalCanonical = DocumentText(document, rows);
                Document = document; cachedTextValid = false; checklistSeen = rows.Count > 0; InvalidateChecklist(); ForgetRecentEdits();
                if (checklistPattern != null) foreach (var block in ChecklistBlocks) NotebookChecklist.ItemOf(block).Highlight(checklistPattern);
            }
            finally { IsUndoEnabled = true; }
        }
        public byte[] Package()
        {
            return NotebookChecklist.Save(new TextRange(Document.ContentStart, Document.ContentEnd), DataFormats.XamlPackage);
        }
        public void InsertImage(BitmapSource source)
        {
            if (IsReadOnly || source == null) return;
            if ((long)source.PixelWidth * source.PixelHeight > 20000000) { Notice("图片超过 2000 万像素，请缩小后再插入"); return; }
            var image = CreateImage(source);
            BeginChange();
            try
            {
                Selection.Text = "";
                // A picture cannot sit inside a checklist row: give it its own body-format line after the row.
                var row = CaretPosition.Parent as BlockUIContainer;
                if (row != null) { var below = NotebookChecklist.BodyParagraph(row); row.SiblingBlocks.InsertAfter(row, below); CaretPosition = below.ContentStart; }
                var paragraph = CaretPosition.Paragraph;
                if (paragraph != null && !string.IsNullOrEmpty(new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text))
                    CaretPosition = CaretPosition.InsertParagraphBreak();
                var inline = new InlineUIContainer(image, CaretPosition);
                CaretPosition = inline.ElementEnd.InsertParagraphBreak();
            }
            finally { EndChange(); }
        }
        private static Image CreateImage(BitmapSource source)
        {
            return new Image { Source = source, Width = Math.Min(480, source.PixelWidth), Stretch = Stretch.Uniform, ToolTip = "双击查看原图", Cursor = Cursors.Hand };
        }
        private void OnPaste(object sender, DataObjectPastingEventArgs e)
        {
            // A row's edit box pastes plain text by itself.
            if (ChecklistItemFrom(e.OriginalSource) != null) return;
            if (IsReadOnly) { e.CancelCommand(); return; }
            try
            {
                if (PasteChecklist(e)) return;
                // Our image cut/copy publishes a lossless PNG and a compatibility DIB. Windows can synthesize
                // CF_BITMAP from the 24-bit DIB with zero alpha; WPF exposes it as transparent Bgra32. Prefer
                // the original PNG, and fully decode it before the clipboard stream can be released/replaced.
                if (e.DataObject.GetDataPresent("PNG", false))
                {
                    var png = e.DataObject.GetData("PNG", false) as Stream;
                    BitmapSource bitmap = null;
                    if (png != null)
                    {
                        if (png.CanSeek)
                        {
                            if (png.Length > ClipboardService.MaxImageBytes) { e.CancelCommand(); Notice("图片超过 25 MB，请缩小后再粘贴"); return; }
                            png.Position = 0;
                        }
                        // Use the public BitmapImage type (OnLoad + frozen), just like file imports.
                        // WPF cannot serialize the private BitmapFrameDecode type into its undo records.
                        try { bitmap = ClipEntry.ReadBitmap(png, 0, 0); }
                        catch (Exception) { } // An invalid optional PNG must not prevent a valid bitmap/text paste.
                    }
                    if (bitmap != null)
                    {
                        if ((long)bitmap.PixelWidth * bitmap.PixelHeight > ClipboardService.MaxPixels) { e.CancelCommand(); Notice("图片超过 2000 万像素，请缩小后再插入"); return; }
                        // The built-in Bitmap paste converts through an opaque BMP. A local XAML package
                        // preserves alpha and our display width, while WPF owns the undo/redo transaction.
                        var document = CreateDocument(); document.Blocks.Add(new Paragraph(new InlineUIContainer(CreateImage(bitmap))));
                        var package = new MemoryStream();
                        new TextRange(document.ContentStart, document.ContentEnd).Save(package, DataFormats.XamlPackage); package.Position = 0;
                        var data = new DataObject(); data.SetData(DataFormats.XamlPackage, package);
                        OpenLineForPaste(e);
                        e.DataObject = data; e.FormatToApply = DataFormats.XamlPackage; return;
                    }
                }
                if (e.DataObject.GetDataPresent(DataFormats.Bitmap))
                {
                    var bitmap = e.DataObject.GetData(DataFormats.Bitmap) as BitmapSource;
                    if (bitmap != null) { InsertImage(bitmap); e.CancelCommand(); return; }
                }
                // External text is pasted without foreign document objects; toolbar formatting stays local.
                if (e.DataObject.GetDataPresent(DataFormats.UnicodeText))
                {
                    string value = e.DataObject.GetData(DataFormats.UnicodeText) as string ?? "";
                    if (Text.Length - SelectedText.Length + value.Length > MaxLength) { e.CancelCommand(); Notice("内容过长，无法粘贴"); return; }
                    OpenLineForPaste(e);
                    if (!e.IsDragDrop) NoteTextPaste(value);
                    e.FormatToApply = e.DataObject.GetDataPresent(DataFormats.Rtf) ? DataFormats.Rtf : DataFormats.UnicodeText;
                }
                else { e.CancelCommand(); Notice("请粘贴文字或图片"); }
            }
            catch (Exception ex) { e.CancelCommand(); Notice("粘贴失败：" + ex.Message); }
        }
        // Pasting with the caret on a row puts the pasted content on a new body-format line beside it.
        private void OpenLineForPaste(DataObjectPastingEventArgs e)
        {
            var row = e.IsDragDrop ? null : CaretChecklist;
            if (row != null) OpenLineBeside(row);
        }
        private void OnDocumentClick(object sender, MouseButtonEventArgs e)
        {
            if (ChecklistItemFrom(e.OriginalSource) != null) return;
            var image = e.OriginalSource as Image;
            if (image != null && e.ClickCount == 2 && OpenImage != null) { OpenImage(image.Source as BitmapSource); e.Handled = true; return; }
            var position = GetPositionFromPoint(e.GetPosition(this), true);
            if (position == null) return;
            var element = position.Parent as FrameworkContentElement;
            while (element != null && !(element is Hyperlink)) element = element.Parent as FrameworkContentElement;
            var link = element as Hyperlink;
            // Ctrl+click follows a link: another notebook, a heading of this one, or a web or mail address.
            if (link != null && link.NavigateUri != null && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true; OpenLink(link.NavigateUri); return;
            }
        }
        private void OnEditorKey(object sender, KeyEventArgs e)
        {
            // Keys typed into a checklist row's edit box belong to that box.
            if (IsReadOnly || ChecklistItemFrom(e.OriginalSource) != null) return;
            if (HandleBlockKey(e)) return;
            if (HandleChecklistKey(e)) return;
            if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control && RequestNotebookLink != null) { e.Handled = true; RequestNotebookLink(); return; }
        }
    }
}
