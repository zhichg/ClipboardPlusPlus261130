using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private DragEventArgs RaiseGroupDrag(UIElement target, RoutedEvent action, IDataObject data, DragDropEffects allowed = DragDropEffects.Move, Point? point = null)
        {
            // WPF exposes these events publicly but keeps the event-args constructor internal.
            var args = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                new object[] { data, DragDropKeyStates.LeftMouseButton, allowed, target, point ?? new Point(10, 10) }, null);
            args.RoutedEvent = action; target.RaiseEvent(args); return args;
        }

        private DataObject GroupDragData(ClipEntry entry)
        {
            var data = new DataObject(); data.SetData(groupDragFormat, entry.Id); return data;
        }

        private async Task VerifyGroupDragDrop(string output, Action<string, bool> assert)
        {
            var work = SaveGroup("拖放工作分组", null); var personal = SaveGroup("拖放个人分组", null);
            var workButton = groupNavigation.First(b => (string)b.Tag == "Group:" + work.Id);
            var personalButton = groupNavigation.First(b => (string)b.Tag == "Group:" + personal.Id);
            int originalCount = entries.Count;
            var times = entries.ToDictionary(entry => entry.Id, entry => entry.CopiedAt);
            var text = entries.First(entry => entry.Kind == "Text"); var data = GroupDragData(text);
            var over = RaiseGroupDrag(workButton, DragDrop.DragEnterEvent, data);
            assert("拖入目标分组显示移动反馈且未提前修改归属", over.Effects == DragDropEffects.Move && groupDropHighlight == workButton && workButton.BorderThickness.Left == 1 && text.GroupId == null);
            window.UpdateLayout(); Screenshot(Path.Combine(output, "拖放目标高亮.png"));
            RaiseGroupDrag(workButton, DragDrop.DragLeaveEvent, data);
            assert("拖离或取消恢复目标外观且保留原归属", groupDropHighlight == null && workButton.BorderThickness.Left == 0 && text.GroupId == null);
            foreach (var kind in new[] { "Text", "Link", "Image", "File" })
            {
                var entry = entries.First(item => item.Kind == kind);
                var drop = RaiseGroupDrag(workButton, DragDrop.DropEvent, GroupDragData(entry));
                assert(kind + "记录拖放入组成功", drop.Effects == DragDropEffects.Move && entry.GroupId == work.Id);
            }
            assert("拖放更新组内计数但不重复新增记录或修改复制时间", entries.Count == originalCount && entries.All(entry => entry.CopiedAt == times[entry.Id]) && ((TextBlock)((Grid)workButton.Content).Children[2]).Text == "4");
            var sameGroup = RaiseGroupDrag(workButton, DragDrop.DropEvent, data);
            assert("重复拖入同组不重复添加", sameGroup.Effects == DragDropEffects.None && text.GroupId == work.Id && entries.Count == originalCount);
            Navigate(workButton, new RoutedEventArgs());
            var moved = RaiseGroupDrag(personalButton, DragDrop.DropEvent, data);
            assert("跨组拖放同步移出当前列表和两侧计数", moved.Effects == DragDropEffects.Move && text.GroupId == personal.Id && list.Items.Count == 3 && !list.Items.Contains(text) && ((TextBlock)((Grid)personalButton.Content).Children[2]).Text == "1");
            var external = new DataObject(); external.SetText("外部文本"); external.SetFileDropList(new System.Collections.Specialized.StringCollection { Path.Combine(Store.Root, "external.txt") });
            var rejected = RaiseGroupDrag(workButton, DragDrop.DropEvent, external);
            assert("外部数据不会被误识别为内部历史记录", rejected.Effects == DragDropEffects.None && entries.Count == originalCount);
            var copyOnly = RaiseGroupDrag(workButton, DragDrop.DropEvent, data, DragDropEffects.Copy);
            assert("不允许移动的拖放不会改变归属", copyOnly.Effects == DragDropEffects.None && text.GroupId == personal.Id);
            var missing = new ClipEntry { Id = "drag-removed", Kind = "Text" }; var staleData = GroupDragData(missing);
            var stale = RaiseGroupDrag(workButton, DragDrop.DropEvent, staleData);
            assert("已删除记录的过期拖放不会改变历史", stale.Effects == DragDropEffects.None && entries.Count == originalCount);
            saveTimer.Stop(); SaveNow(); await saveTail;
            var loaded = store.Load();
            assert("拖放后的归属保存并可重新读取", LastSaveError == null && loaded.Entries.First(entry => entry.Id == text.Id).GroupId == personal.Id && loaded.Entries.Count(entry => entry.GroupId == work.Id) == 3);
            RemoveGroup(personal);
            var removedTarget = RaiseGroupDrag(personalButton, DragDrop.DropEvent, GroupDragData(entries.First(entry => entry.Kind == "Image")));
            assert("过期目标分组不会接收记录", removedTarget.Effects == DragDropEffects.None);
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i = 0; i < 16; i++) SaveGroup("拖放滚动验证 " + i, null);
            window.Width = 980; window.Height = 660; await Task.Delay(120); window.UpdateLayout();
            var scroll = Get<ScrollViewer>("NavigationScroll"); scroll.ScrollToTop(); window.UpdateLayout();
            RaiseGroupDrag(scroll, DragDrop.PreviewDragOverEvent, data, DragDropEffects.Move, new Point(10, scroll.ActualHeight - 2));
            await Task.Delay(240);
            assert("拖至分组区域下边缘可自动滚动", scroll.VerticalOffset > 0 && groupDragScrollTimer.IsEnabled);
            ResetGroupDragFeedback(); var offset = scroll.VerticalOffset; await Task.Delay(140);
            assert("结束拖放停止自动滚动并清理反馈", !groupDragScrollTimer.IsEnabled && scroll.VerticalOffset == offset && groupDropHighlight == null);
            foreach (var group in state.Groups.ToArray()) RemoveGroup(group);
            scroll.ScrollToTop(); window.Width = 1120; window.Height = 760;
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }
}
