using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    // Checklist rows inside the rich editor: every change replaces the row's block inside one change block, so each
    // change is a single undo step, and WPF's undo brings the previous row back with its text and state.
    public sealed partial class NotebookEditor
    {
        private List<BlockUIContainer> checklistBlocks;
        private FlowDocument checklistDocument;
        private bool checklistSelectionQueued, restoreChecklistAfterDrop;
        private BlockUIContainer locatedChecklist;
        private SearchPattern checklistPattern;

        private void InitializeChecklist()
        {
            AddHandler(NotebookChecklistItem.ActionEvent, new EventHandler<NotebookChecklistEventArgs>(OnChecklistAction));
            DataObject.AddCopyingHandler(this, OnChecklistCopying);
            CommandManager.AddPreviewExecutedHandler(this, OnChecklistLineBreak);
        }

        // Rows of the current document in document order, rebuilt after each change. Rows only arrive by loading a note,
        // through the methods below, or by undoing those, so a note that never had one skips the scan on every keystroke.
        private static readonly List<BlockUIContainer> NoChecklist = new List<BlockUIContainer>();
        private bool checklistSeen;
        internal List<BlockUIContainer> ChecklistBlocks
        {
            get
            {
                if (!checklistSeen) return NoChecklist;
                // Small edits keep the list (see OnTextChanged); a row that has since left the document rebuilds it.
                if (checklistBlocks == null || checklistDocument != Document || checklistBlocks.Any(b => b.Parent == null || !(b.Child is NotebookChecklistItem)))
                { checklistBlocks = NotebookChecklist.Blocks(Document); checklistDocument = Document; }
                return checklistBlocks;
            }
        }
        private void InvalidateChecklist() { checklistBlocks = null; }
        private void ExpectChecklist() { checklistSeen = true; checklistBlocks = null; }
        private List<BlockUIContainer> ChecklistBetween(TextPointer start, TextPointer end)
        {
            return ChecklistBlocks.Where(b => start.CompareTo(b.ContentStart) <= 0 && b.ContentEnd.CompareTo(end) <= 0).ToList();
        }

        // Search marks inside rows; the editor's own highlight adorner only sees document text.
        internal SearchPattern ChecklistPattern
        {
            get { return checklistPattern; }
            set
            {
                if (ReferenceEquals(checklistPattern, value)) return;
                checklistPattern = value;
                foreach (var block in ChecklistBlocks) NotebookChecklist.ItemOf(block).Highlight(value);
            }
        }

        // The row the caret rests in (on either side of its row) while nothing is selected.
        internal BlockUIContainer CaretChecklist
        {
            get
            {
                if (!Selection.IsEmpty) return null;
                var block = CaretPosition.Parent as BlockUIContainer;
                return block != null && block.Child is NotebookChecklistItem ? block : null;
            }
        }

        // The row whose line contains a plain-text index.
        internal BlockUIContainer ChecklistAt(int index)
        {
            foreach (var block in ChecklistBlocks)
            {
                int start = PlainLength(block.ContentStart);
                if (index < start) return null;
                if (index < start + NotebookChecklist.Line(block).Length) return block;
            }
            return null;
        }

        internal BlockUIContainer ChecklistBlockOf(NotebookChecklistItem item)
        {
            var block = item == null ? null : item.Parent as BlockUIContainer;
            return block != null && block.ContentStart.IsInSameDocument(Document.ContentStart) ? block : null;
        }

        // The row an input event came from, if any: its edit box handles its own keys, clicks and clipboard.
        internal static NotebookChecklistItem ChecklistItemFrom(object source)
        {
            for (var node = source as DependencyObject; node != null; node = ParentOf(node))
            {
                var item = node as NotebookChecklistItem; if (item != null) return item;
                if (node is RichTextBox) return null;
            }
            return null;
        }
        private static DependencyObject ParentOf(DependencyObject node)
        {
            return node is Visual ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        }

        private void OnChecklistAction(object sender, NotebookChecklistEventArgs e)
        {
            e.Handled = true;
            var item = e.OriginalSource as NotebookChecklistItem; var block = ChecklistBlockOf(item);
            if (block == null || IsReadOnly) return;
            // Enter or Esc in the edit box keeps typing in the note once the box is gone; a click elsewhere keeps its focus.
            bool keepTyping = e.KeepTyping;
            // Rows act inside WPF's focus and mouse handling (an edit box saves as a click moves focus away), where an
            // error would end the program; a failed row action is reported instead.
            try
            {
                if (e.Action == NotebookChecklistAction.Toggle) ToggleChecklist(block);
                else if (e.Action == NotebookChecklistAction.Select) SelectChecklist(block);
                else if (e.Action == NotebookChecklistAction.Commit) CommitChecklist(block, e.Text, e.AddNext);
                else if (string.IsNullOrEmpty(item.Text)) DiscardChecklist(block);
                else SelectChecklist(block);
            }
            catch (Exception ex) { InvalidateChecklist(); Notice("清单操作失败：" + ex.Message); }
            // The removed box can still read as focused inside the editor until WPF re-checks focus, so ask the editor itself.
            if (keepTyping && !IsKeyboardFocused) Focus();
        }

        // Saves the text of rows still being edited, as leaving their edit boxes would. Called before the note is
        // saved and replaced (switching notes, restoring a version), never by the timed save while the user types.
        internal void FinishChecklistEdits()
        {
            foreach (var block in ChecklistBlocks.ToArray()) { var item = NotebookChecklist.ItemOf(block); if (item != null && item.IsEditing) item.FinishEdit(); }
        }

        internal void SelectChecklist(BlockUIContainer block)
        {
            CaretPosition = block.ContentEnd; Focus(); UpdateChecklistSelection();
        }

        internal BlockUIContainer ReplaceChecklist(BlockUIContainer block, string text, bool done)
        {
            var replacement = NotebookChecklist.Create(text, done, block);
            bool caretInside = Selection.IsEmpty && CaretPosition.Parent == block;
            ExpectChecklist();
            BeginChange();
            try
            {
                block.SiblingBlocks.InsertAfter(block, replacement); block.SiblingBlocks.Remove(block);
                if (caretInside) CaretPosition = replacement.ContentEnd;
            }
            finally { EndChange(); }
            return replacement;
        }

        internal void ToggleChecklist(BlockUIContainer block)
        {
            var item = NotebookChecklist.ItemOf(block); if (item == null || IsReadOnly) return;
            ReplaceChecklist(block, item.Text, !item.IsDone);
        }

        private void CommitChecklist(BlockUIContainer block, string text, bool addNext)
        {
            var item = NotebookChecklist.ItemOf(block); string value = NotebookChecklist.Clean(text);
            if (value.Length == 0)
            {
                if (!addNext) { DiscardChecklist(block); return; }
                // Enter on an empty row ends the list: the row becomes an empty line for ordinary text, in the body's format.
                var paragraph = NotebookChecklist.BodyParagraph(block);
                BeginChange();
                try { block.SiblingBlocks.InsertAfter(block, paragraph); block.SiblingBlocks.Remove(block); CaretPosition = paragraph.ContentStart; }
                finally { EndChange(); }
                Focus(); return;
            }
            BeginChange();
            try
            {
                var current = value == (item.Text ?? "") ? block : ReplaceChecklist(block, value, item.IsDone);
                if (addNext)
                {
                    var added = NotebookChecklist.Create("", false, current);
                    ExpectChecklist(); current.SiblingBlocks.InsertAfter(current, added);
                    NotebookChecklist.ItemOf(added).StartEditing();
                }
            }
            finally { EndChange(); }
        }

        // A row left empty disappears; one that stood in for an empty paragraph gives that paragraph back.
        private void DiscardChecklist(BlockUIContainer block)
        {
            var item = NotebookChecklist.ItemOf(block);
            if (item != null && item.ReplacedEmptyParagraph)
            {
                var paragraph = NotebookChecklist.BodyParagraph(block);
                BeginChange();
                try { block.SiblingBlocks.InsertAfter(block, paragraph); block.SiblingBlocks.Remove(block); CaretPosition = paragraph.ContentStart; }
                finally { EndChange(); }
                return;
            }
            RemoveChecklist(block);
        }

        internal void RemoveChecklist(BlockUIContainer block)
        {
            if (IsReadOnly) return;
            BeginChange();
            try
            {
                var next = block.NextBlock; var previous = block.PreviousBlock;
                // SiblingBlocks follows the block, so once removed it would list the block itself: decide before removing.
                if (next == null && previous == null)
                {
                    // The last block of the note (or of its list item or cell) leaves an empty line for the caret.
                    var empty = NotebookChecklist.BodyParagraph(block);
                    block.SiblingBlocks.InsertAfter(block, empty); block.SiblingBlocks.Remove(block); CaretPosition = empty.ContentStart;
                }
                else
                {
                    block.SiblingBlocks.Remove(block);
                    CaretPosition = next != null ? next.ContentStart.GetInsertionPosition(LogicalDirection.Forward) ?? next.ContentStart :
                        previous.ContentEnd.GetInsertionPosition(LogicalDirection.Backward) ?? previous.ContentEnd;
                }
            }
            finally { EndChange(); }
        }

        internal void ChecklistToParagraph(BlockUIContainer block)
        {
            var item = NotebookChecklist.ItemOf(block); if (item == null || IsReadOnly) return;
            var paragraph = NotebookChecklist.BodyParagraph(block, new Run(item.Text ?? ""));
            BeginChange();
            try { block.SiblingBlocks.InsertAfter(block, paragraph); block.SiblingBlocks.Remove(block); CaretPosition = paragraph.ContentEnd; }
            finally { EndChange(); }
            Focus();
        }

        internal void InsertChecklistAfter(Block anchor)
        {
            if (IsReadOnly) return;
            var added = NotebookChecklist.Create("", false, anchor);
            ExpectChecklist();
            BeginChange();
            try { if (anchor != null) anchor.SiblingBlocks.InsertAfter(anchor, added); else Document.Blocks.Add(added); }
            finally { EndChange(); }
            NotebookChecklist.ItemOf(added).StartEditing();
        }

        // The toolbar's 清单: selected paragraphs become rows; otherwise an empty row opens under the caret for typing,
        // taking the place of an empty line the caret is on.
        public void AddChecklist()
        {
            if (IsReadOnly) return;
            if (!Selection.IsEmpty)
            {
                var start = Selection.Start; var end = Selection.End;
                var paragraphs = NotebookChecklist.Paragraphs(Document).Where(p => p.ContentEnd.CompareTo(start) > 0 && p.ContentStart.CompareTo(end) < 0 &&
                    new TextRange(p.ContentStart, p.ContentEnd).Text.Trim().Length > 0).ToList();
                if (paragraphs.Count > 0)
                {
                    BlockUIContainer last = null;
                    ExpectChecklist();
                    BeginChange();
                    try
                    {
                        foreach (var paragraph in paragraphs)
                        {
                            var row = NotebookChecklist.Create(new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text, false, paragraph);
                            paragraph.SiblingBlocks.InsertAfter(paragraph, row); paragraph.SiblingBlocks.Remove(paragraph); last = row;
                        }
                        CaretPosition = last.ContentEnd;
                    }
                    finally { EndChange(); }
                    return;
                }
            }
            Block current = (Block)CaretPosition.Paragraph ?? CaretPosition.Parent as BlockUIContainer;
            var empty = current as Paragraph;
            if (empty != null && new TextRange(empty.ContentStart, empty.ContentEnd).Text.Length == 0)
            {
                var added = NotebookChecklist.Create("", false, empty); NotebookChecklist.ItemOf(added).ReplacedEmptyParagraph = true;
                ExpectChecklist();
                BeginChange();
                try { empty.SiblingBlocks.InsertAfter(empty, added); empty.SiblingBlocks.Remove(empty); }
                finally { EndChange(); }
                NotebookChecklist.ItemOf(added).StartEditing();
                return;
            }
            InsertChecklistAfter(current);
        }

        // Moves finished top-level rows to the end of the note, keeping their order. Returns how many moved.
        internal int MoveCompletedChecklist()
        {
            var done = ChecklistBlocks.Where(b => b.Parent == Document && NotebookChecklist.ItemOf(b).IsDone).ToList();
            if (done.Count == 0 || IsReadOnly) return 0;
            BeginChange();
            try { foreach (var block in done) { Document.Blocks.Remove(block); Document.Blocks.Add(block); } }
            finally { EndChange(); }
            return done.Count;
        }

        internal void LocateChecklist(BlockUIContainer block)
        {
            if (locatedChecklist != null && locatedChecklist != block) { var previous = NotebookChecklist.ItemOf(locatedChecklist); if (previous != null) previous.SetLocated(false); }
            locatedChecklist = block;
            if (block != null) NotebookChecklist.ItemOf(block).SetLocated(true);
        }

        // With the caret on a row: Delete or Backspace removes it, Space ticks it. A key that types text opens an
        // ordinary line beside the row first and lets the key through, so the text lands there in the body's format.
        // Keys an input method takes arrive here before it composes (it gets them after this preview), so Chinese input
        // lands in that line too. Without this, WPF would make a bare paragraph in the notebook's default face and size.
        private bool HandleChecklistKey(KeyEventArgs e)
        {
            var block = CaretChecklist;
            if (block == null || IsReadOnly) return false;
            var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key; var modifiers = Keyboard.Modifiers;
            if (modifiers == ModifierKeys.None && (key == Key.Delete || key == Key.Back)) { e.Handled = true; RemoveChecklist(block); return true; }
            if (modifiers == ModifierKeys.None && key == Key.Space) { e.Handled = true; ToggleChecklist(block); return true; }
            if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0 && TypesText(key)) OpenLineBeside(block);
            return false;
        }
        private static bool TypesText(Key key)
        {
            return key >= Key.A && key <= Key.Z || key >= Key.D0 && key <= Key.D9 || key >= Key.NumPad0 && key <= Key.Divide || key >= Key.Oem1 && key <= Key.Oem102;
        }

        // Enter (or Shift+Enter) with the caret on a row opens a line below it, or above it from the row's start.
        private void OnChecklistLineBreak(object sender, ExecutedRoutedEventArgs e)
        {
            if (e.Command != EditingCommands.EnterParagraphBreak && e.Command != EditingCommands.EnterLineBreak || ChecklistItemFrom(e.OriginalSource) != null) return;
            var block = CaretChecklist; if (block == null || IsReadOnly) return;
            e.Handled = true; OpenLineBeside(block);
        }

        // An empty line in the body's format above the row (caret at the row's start) or below it, holding the caret.
        internal Paragraph OpenLineBeside(BlockUIContainer block)
        {
            var line = NotebookChecklist.BodyParagraph(block);
            bool above = CaretPosition.CompareTo(block.ContentStart) <= 0;
            BeginChange();
            try
            {
                if (above) block.SiblingBlocks.InsertBefore(block, line); else block.SiblingBlocks.InsertAfter(block, line);
                CaretPosition = line.ContentStart;
            }
            finally { EndChange(); }
            return line;
        }

        protected override void OnSelectionChanged(RoutedEventArgs e)
        {
            base.OnSelectionChanged(e);
            if (checklistSelectionQueued) return;
            checklistSelectionQueued = true;
            Dispatcher.BeginInvoke(new Action(UpdateChecklistSelection), DispatcherPriority.Input);
        }

        // A row shows as selected while the caret rests on it or a selection covers it.
        internal void UpdateChecklistSelection()
        {
            checklistSelectionQueued = false;
            var start = Selection.Start; var end = Selection.End; bool empty = Selection.IsEmpty;
            // On a row the caret would blink at the row's far edge; the row's selected look marks the spot instead.
            if (empty && start.Parent is BlockUIContainer) CaretBrush = Brushes.Transparent; else ClearValue(CaretBrushProperty);
            foreach (var block in ChecklistBlocks)
            {
                if (!block.ContentStart.IsInSameDocument(start)) { InvalidateChecklist(); return; }
                bool selected = empty ? start.Parent == block : start.CompareTo(block.ContentStart) <= 0 && block.ContentEnd.CompareTo(end) <= 0;
                NotebookChecklist.ItemOf(block).SetSelected(selected);
            }
        }

        // Rows pasted from this program arrive as marked paragraphs and are inserted as whole blocks in one undo step.
        private bool PasteChecklist(DataObjectPastingEventArgs e)
        {
            if (!e.DataObject.GetDataPresent(DataFormats.XamlPackage)) return false;
            var stream = e.DataObject.GetData(DataFormats.XamlPackage) as Stream; if (stream == null) return false;
            var fragment = CreateDocument();
            try
            {
                if (stream.CanSeek) stream.Position = 0;
                new TextRange(fragment.ContentStart, fragment.ContentEnd).Load(stream, DataFormats.XamlPackage);
            }
            catch (Exception) { return false; }
            if (!NotebookChecklist.HasMarkers(fragment)) return false;
            if (e.IsDragDrop) { e.FormatToApply = DataFormats.XamlPackage; restoreChecklistAfterDrop = true; return true; }
            e.CancelCommand();
            NotebookChecklist.Restore(fragment);
            string added = NotebookChecklist.RangeText(fragment.ContentStart, fragment.ContentEnd, NotebookChecklist.Blocks(fragment));
            if (CurrentText.Length - SelectedText.Length + added.Length > MaxLength) { Notice("内容过长，无法粘贴"); return true; }
            InsertFragment(fragment);
            return true;
        }

        private void InsertFragment(FlowDocument fragment)
        {
            var blocks = fragment.Blocks.ToList(); fragment.Blocks.Clear();
            if (blocks.Count == 0) return;
            ExpectChecklist();
            BeginChange();
            try
            {
                if (!Selection.IsEmpty) Selection.Text = "";
                var position = CaretPosition; Block anchor = null; bool before = false; Paragraph replaced = null;
                var row = position.Parent as BlockUIContainer;
                if (row != null) { anchor = row; before = position.CompareTo(row.ContentStart) == 0; }
                else if (position.Paragraph != null)
                {
                    var paragraph = position.Paragraph;
                    bool atStart = new TextRange(paragraph.ContentStart, position).Text.Length == 0, atEnd = new TextRange(position, paragraph.ContentEnd).Text.Length == 0;
                    if (atStart && atEnd) { anchor = paragraph; before = true; replaced = paragraph; }
                    else if (atStart) { anchor = paragraph; before = true; }
                    else if (atEnd) anchor = paragraph;
                    else { anchor = position.InsertParagraphBreak().Paragraph; before = true; }
                }
                Block last = null;
                foreach (var block in blocks)
                {
                    if (anchor == null) Document.Blocks.Add(block);
                    else if (before) anchor.SiblingBlocks.InsertBefore(anchor, block);
                    else anchor.SiblingBlocks.InsertAfter(last ?? anchor, block);
                    last = block;
                }
                if (replaced != null && replaced.SiblingBlocks.Count > 1) replaced.SiblingBlocks.Remove(replaced);
                CaretPosition = last is BlockUIContainer ? last.ContentEnd : last.ContentEnd.GetInsertionPosition(LogicalDirection.Backward) ?? last.ContentEnd;
            }
            finally { EndChange(); }
        }

        private void RestoreDroppedChecklist()
        {
            if (!NotebookChecklist.HasMarkers(Document)) return;
            ExpectChecklist();
            BeginChange();
            try { NotebookChecklist.Restore(Document); }
            finally { EndChange(); }
        }

        // Dragging a selection carries its rows as marked paragraphs, like copying does.
        private void OnChecklistCopying(object sender, DataObjectCopyingEventArgs e)
        {
            if (!e.IsDragDrop || Selection.IsEmpty || ChecklistItemFrom(e.OriginalSource) != null) return;
            var range = new TextRange(Selection.Start, Selection.End);
            if (ChecklistBetween(range.Start, range.End).Count == 0) return;
            try
            {
                e.DataObject.SetData(DataFormats.XamlPackage, new MemoryStream(NotebookChecklist.Save(range, DataFormats.XamlPackage)));
                e.DataObject.SetData(DataFormats.Xaml, Encoding.UTF8.GetString(NotebookChecklist.Save(range, DataFormats.Xaml)));
                e.DataObject.SetData(DataFormats.Rtf, Encoding.ASCII.GetString(NotebookChecklist.Save(range, DataFormats.Rtf)));
                e.DataObject.SetData(DataFormats.UnicodeText, SelectedText);
            }
            catch (Exception) { e.CancelCommand(); }
        }
    }
}
