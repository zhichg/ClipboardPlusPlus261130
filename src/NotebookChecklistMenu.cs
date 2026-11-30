using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private ContextMenu checklistMenu;

        // A checklist row's menu: its gestures as commands, plus adding, converting and deleting rows.
        private void ShowChecklistMenu(BlockUIContainer row, bool fromKeyboard)
        {
            var item = NotebookChecklist.ItemOf(row); var editor = RichEditor;
            if (item == null || editor.IsReadOnly || loadingHistory || historyLoadFailed) return;
            if (checklistMenu != null) checklistMenu.IsOpen = false;
            var menu = new ContextMenu { PlacementTarget = fromKeyboard ? (UIElement)item : editor, Placement = fromKeyboard ? PlacementMode.Bottom : PlacementMode.MousePoint };
            checklistMenu = menu;
            long epoch = notebookEpoch; string id = state.ActiveNotebookId;
            Action<string, string, string, string, Action> add = (header, gesture, glyph, tag, action) =>
            {
                var entry = new MenuItem { Header = header, InputGestureText = gesture, Icon = SidebarMenuIcon(glyph), Tag = tag };
                if (tag == "Delete") entry.Foreground = Color(Theme.Danger);
                entry.Click += delegate
                {
                    menu.IsOpen = false;
                    // Act only on the row of the notebook the menu opened for; it may have changed meanwhile.
                    if (!notebookActive || epoch != notebookEpoch || state.ActiveNotebookId != id || editor.ChecklistBlockOf(item) != row || editor.IsReadOnly) return;
                    try { action(); } catch (Exception ex) { Toast("操作未完成：" + ex.Message); }
                };
                menu.Items.Add(entry);
            };
            add("编辑文字", "双击", "", "Edit", () => item.StartEditing());
            add(item.IsDone ? "标记为未完成" : "标记为已完成", "单击圆圈", "", "Toggle", () => editor.ToggleChecklist(row));
            menu.Items.Add(new Separator());
            add("在下方添加事项", "", "", "AddBelow", () => editor.InsertChecklistAfter(row));
            add("转为普通段落", "", "", "ToParagraph", () => editor.ChecklistToParagraph(row));
            menu.Items.Add(new Separator());
            add("删除事项", "Delete", "", "Delete", () => editor.RemoveChecklist(row));
            menu.IsOpen = true;
        }
    }
}
