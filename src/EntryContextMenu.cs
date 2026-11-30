using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private ContextMenu entryContextMenu;
        private ClipEntry pointerContextEntry;

        private void InitializeEntryContextMenu()
        {
            entryContextMenu = new ContextMenu
            {
                MinWidth = 190, Padding = new Thickness(4), Background = Brushes.White,
                BorderBrush = Color("#DCD2C2"), BorderThickness = new Thickness(1),
                FontFamily = window.FontFamily, FontSize = 12, Foreground = Color("#2B241E")
            };
            list.ContextMenu = entryContextMenu;
            list.PreviewMouseDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.ChangedButton != MouseButton.Right) return;
                SelectPointerContextEntry(e.OriginalSource as DependencyObject);
            };
            list.PreviewMouseUp += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.ChangedButton != MouseButton.Right) return;
                SelectPointerContextEntry(e.OriginalSource as DependencyObject);
                e.Handled = true; OpenEntryContextMenu(pointerContextEntry, false);
            };
            list.ContextMenuOpening += delegate(object sender, ContextMenuEventArgs e)
            {
                e.Handled = true;
                if (entryContextMenu.IsOpen) return;
                bool keyboard = e.CursorLeft < 0 && e.CursorTop < 0;
                var target = keyboard ? Selected : pointerContextEntry;
                OpenEntryContextMenu(target, keyboard);
            };
            entryContextMenu.Closed += delegate { pointerContextEntry = null; QueueGallerySelection(); };
        }

        private bool OpenEntryContextMenu(ClipEntry entry, bool keyboard)
        {
            if (!PrepareEntryContextMenu(entry)) return false;
            entryContextMenu.PlacementTarget = list.ItemContainerGenerator.ContainerFromItem(entry) as UIElement ?? list;
            entryContextMenu.Placement = keyboard ? PlacementMode.Bottom : PlacementMode.MousePoint;
            entryContextMenu.IsOpen = true; return true;
        }

        private void SelectPointerContextEntry(DependencyObject sourceElement)
        {
            var container = sourceElement == null ? null : ItemsControl.ContainerFromElement(list, sourceElement) as ListBoxItem;
            pointerContextEntry = container == null ? null : container.DataContext as ClipEntry;
            if (pointerContextEntry == null) return;
            EndImageHover(); list.SelectedItem = pointerContextEntry; container.Focus();
        }

        private bool PrepareEntryContextMenu(ClipEntry entry)
        {
            entryContextMenu.Items.Clear();
            if (entry == null || !entries.Contains(entry) || !view.Contains(entry)) return false;
            EndImageHover(); list.SelectedItem = entry;
            AddEntryAction("Copy", "复制内容", "\uE8C8", entry, () => CopySelected(false));
            entryContextMenu.Items.Add(new Separator());
            AddEntryAction("Favorite", entry.Favorite ? "取消收藏" : "加入收藏", entry.Favorite ? "\uE735" : "\uE734", entry, ToggleFavorite);
            var groups = new MenuItem { Header = "移入分组", Tag = "Groups", Icon = SidebarMenuIcon("\uE8B7") };
            PopulateGroupMenu(groups.Items, entry); entryContextMenu.Items.Add(groups);
            AddEntryAction("Note", entry.HasNote ? "编辑备注" : "添加备注", "\uE70F", entry, EditNote);
            AddEntryAction("AppendNotebook", "追加到记事本…", "\uE70B", entry, () => AppendEntryToNotebook(entry));
            if (entry.Favorite) AddEntryAction("Pin", entry.Pinned ? "取消置顶" : "置顶收藏", "\uE718", entry, TogglePin);
            if (entry.Category == "Image") AddEntryAction("Preview", "查看原图", "\uE8B9", entry, PreviewImage);
            if (entry.Kind == "Link") AddEntryAction("OpenLink", "在浏览器中打开", "\uE774", entry, OpenLink);
            else if (entry.Kind == "File")
            {
                // Checked off the UI thread with a short wait; a slow (offline) share leaves the item enabled and
                // the click resolves the location in the background instead of freezing the menu.
                var candidates = entry.Paths ?? new string[0];
                var check = System.Threading.Tasks.Task.Run(() => candidates.FirstOrDefault(p => System.IO.File.Exists(p) || System.IO.Directory.Exists(p)));
                bool known = check.Wait(QuickPathCheckMilliseconds); string path = known ? check.Result : null;
                var reveal = AddEntryAction("Reveal", "打开所在位置", "\uE8B7", entry, () => { if (path != null) RevealFile(path); else RevealFirstExisting(candidates); });
                reveal.IsEnabled = path != null || !known;
            }
            entryContextMenu.Items.Add(new Separator());
            var delete = AddEntryAction("Delete", "删除记录", "\uE74D", entry, DeleteSelected);
            delete.Foreground = Color("#B83A2E"); delete.InputGestureText = "Delete";
            return true;
        }

        private MenuItem AddEntryAction(string key, string label, string glyph, ClipEntry entry, Action action)
        {
            var item = new MenuItem
            {
                Header = label, Tag = key,
                Icon = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center }
            };
            item.Click += delegate
            {
                entryContextMenu.IsOpen = false;
                if (!entries.Contains(entry) || !view.Contains(entry)) return;
                list.SelectedItem = entry; action();
            };
            entryContextMenu.Items.Add(item); return item;
        }
    }
}
