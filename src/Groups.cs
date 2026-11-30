using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private string selectedGroupId;
        private readonly List<Button> groupNavigation = new List<Button>();
        private ContextMenu groupPicker;

        private void InitializeGroups()
        {
            if (state.Groups == null) state.Groups = new List<ClipGroup>();
            InitializeGroupDragDrop();
            Get<Button>("AddGroupButton").Click += delegate { EditGroup(null); };
            Get<Button>("MoveGroupButton").Click += delegate
            {
                var entry = Selected; if (entry == null) return;
                if (groupPicker != null) groupPicker.IsOpen = false;
                groupPicker = new ContextMenu { PlacementTarget = Get<Button>("MoveGroupButton"), Placement = PlacementMode.Top };
                PopulateGroupMenu(groupPicker.Items, entry); groupPicker.IsOpen = true;
            };
            RebuildGroupNavigation();
        }

        // The sidebar row (collection) and the type tab are marked separately; styles draw the active state.
        private void UpdateNavigationSelection(string tag)
        {
            foreach (var button in navigation.Concat(groupNavigation))
            {
                string id = (string)button.Tag;
                bool active = IsTypeTab(id) ? (id == "AllTypes" ? typeFilter == "All" : typeFilter == id) : id == tag;
                NavState.SetIsActive(button, active);
            }
        }

        private void RebuildGroupNavigation()
        {
            var panel = Get<StackPanel>("GroupNavigation"); panel.Children.Clear(); groupNavigation.Clear();
            for (int index = 0; index < state.Groups.Count; index++)
            {
                var group = state.Groups[index];
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(2), Background = Theme.Brush(Theme.GroupColor(index)), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0) });
                var label = new TextBlock { Text = group.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(label, 1); row.Children.Add(label);
                var count = new TextBlock { Style = (Style)window.Resources["NavCount"] };
                Grid.SetColumn(count, 2); row.Children.Add(count);
                var button = new Button { Tag = "Group:" + group.Id, Content = row, ToolTip = group.Name + " · 拖入记录归组 · 右键管理", Style = (Style)window.Resources["CollectionNav"] };
                System.Windows.Automation.AutomationProperties.SetName(button, group.Name);
                button.Click += Navigate;
                EnableGroupDrop(button, group.Id);
                var menu = new ContextMenu();
                var captured = group;
                var rename = new MenuItem { Header = "重命名分组", Icon = SidebarMenuIcon("\uE70F") }; rename.Click += delegate { EditGroup(captured); };
                var delete = new MenuItem { Header = "删除分组", Tag = "Delete", Icon = SidebarMenuIcon("\uE74D"), Foreground = Color("#B83A2E") };
                delete.Click += delegate
                {
                    if (ShowNotice(window, "删除分组“" + captured.Name + "”？分组内的记录会保留在全部记录中。", "删除分组", true, "删除分组"))
                        RemoveGroup(captured);
                };
                menu.Items.Add(rename); menu.Items.Add(delete); button.ContextMenu = menu;
                groupNavigation.Add(button);
                var branch = new Grid { Height = button.Height };
                var ink = Color("#97876C");
                branch.Children.Add(new Border { Width = 1, Background = ink, HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 0, 0, index == state.Groups.Count - 1 ? Math.Floor(button.Height / 2) : 0), IsHitTestVisible = false });
                branch.Children.Add(new Border { Width = 8, Height = 1, Background = ink, HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false });
                button.Margin = new Thickness(9, 0, 0, 0); branch.Children.Add(button); panel.Children.Add(branch);
            }
            RefreshGroupCounts(); UpdateNavigationSelection(notebookActive ? "Notebook" : selectedGroupId != null ? "Group:" + selectedGroupId : favorites ? "Favorites" : filter);
        }

        private void RefreshGroupCounts()
        {
            // Group colors follow the group order; rows read them from the entry, so refresh only changed ones.
            var brushes = new Dictionary<string, Brush>(StringComparer.Ordinal);
            for (int index = 0; index < state.Groups.Count; index++) brushes[state.Groups[index].Id] = Theme.Brush(Theme.GroupColor(index));
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                Brush brush = null; if (entry.GroupId != null) brushes.TryGetValue(entry.GroupId, out brush);
                var current = entry.GroupBrush as SolidColorBrush; var next = brush as SolidColorBrush;
                if ((current == null) != (next == null) || current != null && current.Color != next.Color) { entry.GroupBrush = brush; entry.Refresh(); }
                if (entry.GroupId == null) continue;
                int count; counts.TryGetValue(entry.GroupId, out count); counts[entry.GroupId] = count + 1;
            }
            if (groupNavigation.Count == 0) return;
            foreach (var button in groupNavigation)
            {
                int count; counts.TryGetValue(((string)button.Tag).Substring(6), out count);
                ((TextBlock)((Grid)button.Content).Children[2]).Text = count.ToString();
            }
        }

        private void RefreshGroupDetails(ClipEntry entry)
        {
            var button = Get<Button>("MoveGroupButton");
            button.Visibility = entry == null ? Visibility.Collapsed : Visibility.Visible;
            var group = entry == null ? null : state.Groups.FirstOrDefault(g => g.Id == entry.GroupId);
            Get<TextBlock>("GroupActionLabel").Text = group == null ? "分组" : group.Name;
            button.ToolTip = group == null ? "选择记录所属分组" : "当前分组：" + group.Name + " · 点击更改";
            var chip = Get<Border>("DetailGroupChip"); chip.Visibility = group == null ? Visibility.Collapsed : Visibility.Visible;
            if (group == null) return;
            Get<TextBlock>("DetailGroupName").Text = group.Name;
            Get<System.Windows.Shapes.Rectangle>("DetailGroupMark").Fill = Theme.Brush(Theme.GroupColor(state.Groups.IndexOf(group)));
        }

        private string GroupNameError(string name, ClipGroup editing)
        {
            if (string.IsNullOrWhiteSpace(name)) return "请输入分组名称。";
            if (name.Length > 40) return "分组名称最多 40 字。";
            if (state.Groups.Any(g => g != editing && string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase))) return "已有同名分组，请换一个名称。";
            return null;
        }

        private ClipGroup SaveGroup(string name, ClipGroup editing)
        {
            if (loadingHistory || historyLoadFailed) return null;
            name = (name ?? "").Trim();
            if (GroupNameError(name, editing) != null || editing != null && !state.Groups.Contains(editing)) return null;
            var group = editing ?? new ClipGroup { Id = Guid.NewGuid().ToString("N") };
            group.Name = name; if (editing == null) state.Groups.Add(group);
            RebuildGroupNavigation(); RefreshUi(); RefreshDetails(); QueueSave();
            if (selectedGroupId == group.Id) Get<TextBlock>("SectionTitle").Text = group.Name;
            return group;
        }

        private void RemoveGroup(ClipGroup group)
        {
            if (!state.Groups.Remove(group)) return;
            foreach (var entry in entries.Where(e => e.GroupId == group.Id)) { entry.GroupId = null; entry.Refresh(); }
            if (selectedGroupId == group.Id) Navigate(Get<Button>("NavAll"), new RoutedEventArgs());
            RebuildGroupNavigation(); view.Refresh(); RefreshUi(); RefreshDetails(); QueueSave(true);
            Toast("分组已删除，记录已保留");
        }

        private void AssignGroup(ClipEntry entry, string id)
        {
            if (entryContextMenu != null) entryContextMenu.IsOpen = false;
            if (groupPicker != null) groupPicker.IsOpen = false;
            if (!entries.Contains(entry) || id != null && !state.Groups.Any(g => g.Id == id)) return;
            entry.GroupId = id; entry.Refresh(); view.Refresh();
            if (view.Contains(entry)) list.SelectedItem = entry;
            else if (list.Items.Count > 0) list.SelectedIndex = 0;
            RefreshUi(); RefreshDetails(); QueueSave(); Toast(id == null ? "已移出分组" : "已移入分组");
        }

        private void PopulateGroupMenu(ItemCollection items, ClipEntry entry)
        {
            foreach (var group in state.Groups)
            {
                var id = group.Id;
                var item = new MenuItem { Header = group.Name, Tag = id, IsCheckable = true, IsChecked = entry.GroupId == id, Icon = SidebarMenuIcon("\uE8B7") };
                item.Click += delegate(object sender, RoutedEventArgs e) { e.Handled = true; AssignGroup(entry, id); };
                items.Add(item);
            }
            if (state.Groups.Count > 0) items.Add(new Separator());
            if (entry.GroupId != null)
            {
                var remove = new MenuItem { Header = "移出分组", Tag = "RemoveGroup", Icon = SidebarMenuIcon("\uE738") };
                remove.Click += delegate(object sender, RoutedEventArgs e) { e.Handled = true; AssignGroup(entry, null); }; items.Add(remove);
            }
            var create = new MenuItem { Header = "添加分组…", Tag = "CreateGroup", Icon = SidebarMenuIcon("\uE710") };
            create.Click += delegate(object sender, RoutedEventArgs e)
            {
                e.Handled = true;
                if (entryContextMenu != null) entryContextMenu.IsOpen = false;
                if (groupPicker != null) groupPicker.IsOpen = false;
                if (entries.Contains(entry)) EditGroup(null, entry);
            };
            items.Add(create);
        }

        private void EditGroup(ClipGroup group, ClipEntry entry = null, Action<ClipGroup> created = null)
        {
            if (loadingHistory || historyLoadFailed) return;
            var dialog = NewDialog(group == null ? "添加分组" : "重命名分组", 420, 260);
            NameScope.SetNameScope(dialog, new NameScope());
            var layout = new StackPanel { Margin = new Thickness(24) };
            layout.Children.Add(new TextBlock { Text = "分组名称", Margin = new Thickness(0, 0, 0, 10) });
            var editor = new TextBox { Text = group == null ? "" : group.Name, Padding = new Thickness(10, 8, 10, 8), Background = Brushes.White, BorderBrush = Color("#DCD2C2"), BorderThickness = new Thickness(1) };
            System.Windows.Automation.AutomationProperties.SetName(editor, "分组名称"); dialog.RegisterName("GroupNameEditor", editor); layout.Children.Add(editor);
            var error = new TextBlock { Text = "最多 40 字", Foreground = Color("#968A7C"), FontSize = 11, Margin = new Thickness(0, 8, 0, 14) };
            editor.TextChanged += delegate { error.Text = "最多 40 字"; error.Foreground = Color("#968A7C"); };
            layout.Children.Add(error);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = "取消", IsCancel = true, Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 8, 0) };
            var save = new Button { Content = group == null ? "添加" : "保存", IsDefault = true, Padding = new Thickness(18, 8, 18, 8), Background = Color("#C8602F"), Foreground = Brushes.White };
            dialog.RegisterName("GroupSaveButton", save); dialog.RegisterName("GroupCancelButton", cancel); dialog.RegisterName("GroupNameError", error);
            cancel.Click += delegate { dialog.Close(); };
            save.Click += delegate
            {
                var message = GroupNameError(editor.Text.Trim(), group);
                if (message != null) { error.Text = message; error.Foreground = Color("#B83A2E"); editor.Focus(); return; }
                var saved = SaveGroup(editor.Text, group); if (saved == null) return;
                if (entry != null) AssignGroup(entry, saved.Id);
                dialog.DialogResult = true;
                if (created != null) created(saved);
                else if (group == null) Navigate(groupNavigation.First(b => (string)b.Tag == "Group:" + saved.Id), new RoutedEventArgs());
                Toast(group == null ? "分组已添加" : "分组名称已保存");
            };
            actions.Children.Add(cancel); actions.Children.Add(save); layout.Children.Add(actions); dialog.Content = layout;
            dialog.Loaded += delegate { editor.Focus(); editor.SelectAll(); };
            dialog.ShowDialog();
        }
    }
}
