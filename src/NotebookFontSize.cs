using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace ClipboardPlusPlus
{
    internal static class NotebookParagraphs
    {
        internal static Paragraph[] All(FlowDocument doc)
        {
            var found = new HashSet<Paragraph>();
            for (var p = doc.ContentStart; p != null; p = p.GetNextContextPosition(LogicalDirection.Forward)) if (p.Paragraph != null) found.Add(p.Paragraph);
            return found.ToArray();
        }
    }
    public sealed partial class MainController
    {
        // The note's body text size; headings are set in proportion to it.
        private double CurrentNotebookFontSize { get { return RichEditor.BodyFontSize; } }
        private bool HandleNotebookFontKey(Key key, ModifierKeys modifiers)
        {
            if (ActiveNotebook == null || loadingHistory || historyLoadFailed || notebookLoadError ||
                (modifiers != ModifierKeys.Control && modifiers != (ModifierKeys.Control | ModifierKeys.Shift))) return false;
            if (key == Key.OemPlus || key == Key.Add) { ChangeNotebookFontSize(2); return true; }
            if (key == Key.OemMinus || key == Key.Subtract) { ChangeNotebookFontSize(-2); return true; }
            return false;
        }
        private void ShowNotebookFontSize()
        {
            var menu = FeatureMenu("FontSize");
            double current = CurrentNotebookFontSize;
            FeatureAction(menu, "当前全文字号：" + current.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture), () => { }, false);
            menu.Items.Add(new Separator());
            FeatureAction(menu, "全文放大（Ctrl++）", () => ChangeNotebookFontSize(2));
            FeatureAction(menu, "全文缩小（Ctrl+-）", () => ChangeNotebookFontSize(-2));
            menu.Items.Add(new Separator());
            foreach (double size in new double[] { 12, 14, 16, 18, 20, 24, 28, 32 }.Concat(new[] { current }).Distinct().OrderBy(value => value))
            {
                double value = size;
                var item = FeatureItem(menu, "全文字号 " + size.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture), () => SetNotebookFontSize(value));
                item.IsCheckable = true; item.IsChecked = Math.Abs(size - current) < .01; menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }
        private void ChangeNotebookFontSize(double delta)
        {
            SetNotebookFontSize(Math.Max(8, Math.Min(48, CurrentNotebookFontSize + delta)));
        }
        private void SetNotebookFontSize(double size)
        {
            if (loadingHistory || historyLoadFailed || RichEditor.IsReadOnly || size < 8 || size > 48) return;
            CloseNotebookSelectionTools();
            RichEditor.ApplyBodyFontSize(size);
            RefreshNotebookFeatureStatus();
            if (notebookReading) RefreshNotebookReading(); else RichEditor.Focus();
        }
        private static bool IsNotebookHeading(Paragraph paragraph) { return NotebookBlocks.IsHeading(paragraph); }
    }
}
