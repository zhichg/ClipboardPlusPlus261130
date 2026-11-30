using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        // Only drags created by this window can change an existing record's group.
        private readonly string groupDragFormat = "ClipboardPlusPlus.Entry." + Guid.NewGuid().ToString("N");
        private ClipEntry groupDragCandidate;
        private Point groupDragStart;
        private bool groupDragActive;
        private Button groupDropHighlight;
        private DispatcherTimer groupDragScrollTimer;
        private int groupDragScrollDirection;

        private void InitializeGroupDragDrop()
        {
            list.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                var item = ItemsControl.ContainerFromElement(list, e.OriginalSource as DependencyObject) as ListBoxItem;
                groupDragCandidate = e.ClickCount == 1 && item != null ? item.Content as ClipEntry : null;
                groupDragStart = e.GetPosition(list);
            };
            list.PreviewMouseLeftButtonUp += delegate { groupDragCandidate = null; };
            list.PreviewMouseMove += BeginGroupDrag;
            var scroll = Get<ScrollViewer>("NavigationScroll");
            scroll.AllowDrop = true;
            groupDragScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
            groupDragScrollTimer.Tick += delegate { scroll.ScrollToVerticalOffset(scroll.VerticalOffset + groupDragScrollDirection * 12); };
            scroll.PreviewDragOver += delegate(object sender, DragEventArgs e)
            {
                var point = e.GetPosition(scroll);
                groupDragScrollDirection = DraggedGroupEntry(e.Data) == null ? 0 : point.Y < 28 ? -1 : point.Y > scroll.ActualHeight - 28 ? 1 : 0;
                if (groupDragScrollDirection == 0) groupDragScrollTimer.Stop(); else groupDragScrollTimer.Start();
            };
            scroll.DragOver += delegate(object sender, DragEventArgs e) { e.Effects = DragDropEffects.None; e.Handled = true; };
            scroll.DragLeave += delegate(object sender, DragEventArgs e)
            {
                var point = e.GetPosition(scroll);
                if (point.X < 0 || point.Y < 0 || point.X >= scroll.ActualWidth || point.Y >= scroll.ActualHeight) ResetGroupDragFeedback();
            };
        }

        private void BeginGroupDrag(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) { groupDragCandidate = null; return; }
            var entry = groupDragCandidate;
            if (entry == null || groupDragActive || loadingHistory || historyLoadFailed || !entries.Contains(entry) || !view.Contains(entry)) return;
            var point = e.GetPosition(list);
            if (Math.Abs(point.X - groupDragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(point.Y - groupDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            groupDragCandidate = null; groupDragActive = true; e.Handled = true;
            EndImageHover(); list.SelectedItem = entry;
            DragEntry(list, entry);
        }

        private ClipEntry DraggedGroupEntry(IDataObject data)
        {
            if (loadingHistory || historyLoadFailed || data == null) return null;
            try
            {
                if (!data.GetDataPresent(groupDragFormat, false)) return null;
                var id = data.GetData(groupDragFormat, false) as string;
                return entries.FirstOrDefault(entry => entry.Id == id);
            }
            catch (System.Runtime.InteropServices.COMException) { return null; }
        }

        private bool CanDropInGroup(IDataObject data, string id, DragDropEffects allowed)
        {
            var entry = DraggedGroupEntry(data);
            return entry != null && GroupDropEffect(entry, allowed) != DragDropEffects.None && entry.GroupId != id && state.Groups.Any(group => group.Id == id);
        }

        private static DragDropEffects GroupDropEffect(ClipEntry entry, DragDropEffects allowed)
        {
            if ((allowed & DragDropEffects.Move) != 0) return DragDropEffects.Move;
            // Image files are copy-only outside the app; grouping still changes their membership.
            return entry != null && entry.Category == "Image" ? allowed & DragDropEffects.Copy : DragDropEffects.None;
        }

        private void EnableGroupDrop(Button button, string id)
        {
            button.AllowDrop = true;
            DragEventHandler over = delegate(object sender, DragEventArgs e)
            {
                bool accepted = CanDropInGroup(e.Data, id, e.AllowedEffects);
                e.Effects = accepted ? GroupDropEffect(DraggedGroupEntry(e.Data), e.AllowedEffects) : DragDropEffects.None; e.Handled = true;
                SetGroupDropHighlight(accepted ? button : null);
            };
            button.DragEnter += over; button.DragOver += over;
            button.DragLeave += delegate { if (groupDropHighlight == button) SetGroupDropHighlight(null); };
            button.Drop += delegate(object sender, DragEventArgs e)
            {
                bool accepted = CanDropInGroup(e.Data, id, e.AllowedEffects);
                e.Effects = accepted ? GroupDropEffect(DraggedGroupEntry(e.Data), e.AllowedEffects) : DragDropEffects.None; e.Handled = true;
                ResetGroupDragFeedback();
                if (accepted) AssignGroup(DraggedGroupEntry(e.Data), id);
            };
        }

        private void SetGroupDropHighlight(Button button)
        {
            if (groupDropHighlight == button) return;
            if (groupDropHighlight != null) groupDropHighlight.BorderThickness = new Thickness(0);
            groupDropHighlight = button;
            UpdateNavigationSelection(selectedGroupId != null ? "Group:" + selectedGroupId : favorites ? "Favorites" : filter);
            if (button != null) { button.Background = Color("#F7E6DA"); button.Foreground = Color("#C8602F"); button.BorderBrush = Color("#C8602F"); button.BorderThickness = new Thickness(1); }
        }

        private void ResetGroupDragFeedback()
        {
            groupDragScrollDirection = 0;
            if (groupDragScrollTimer != null) groupDragScrollTimer.Stop();
            SetGroupDropHighlight(null);
        }
    }
}
