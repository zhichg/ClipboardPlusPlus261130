using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private readonly string notebookDragFormat = "ClipboardPlusPlus.Notebook." + Guid.NewGuid().ToString("N");
        private NotebookEntry notebookDragCandidate, notebookDragSource;
        private Point notebookDragStart;
        private bool notebookDragActive;
        private ListBoxItem notebookDropMarker;
        private DispatcherTimer notebookDragScrollTimer;
        private int notebookDragScrollDirection;

        private void InitializeNotebookReorder()
        {
            var tabs = Get<ListBox>("NotebookList");
            var scroll = Get<ScrollViewer>("NavigationScroll");
            tabs.AllowDrop = true;
            tabs.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                var item = ItemsControl.ContainerFromElement(tabs, e.OriginalSource as DependencyObject) as ListBoxItem;
                notebookDragCandidate = e.ClickCount == 1 && item != null ? item.Content as NotebookEntry : null;
                notebookDragStart = e.GetPosition(tabs);
            };
            tabs.PreviewMouseLeftButtonUp += delegate { notebookDragCandidate = null; };
            tabs.PreviewMouseMove += BeginNotebookDrag;
            tabs.QueryContinueDrag += delegate(object sender, QueryContinueDragEventArgs e)
            {
                if (notebookDragActive && e.EscapePressed) { e.Action = DragAction.Cancel; e.Handled = true; }
            };
            notebookDragScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
            notebookDragScrollTimer.Tick += delegate
            {
                if (!notebookDragActive || notebookDragScrollDirection == 0) { ResetNotebookDragFeedback(); return; }
                if (notebookDragScrollDirection > 0) scroll.LineDown(); else scroll.LineUp();
            };
            DragEventHandler over = delegate(object sender, DragEventArgs e)
            {
                ListBoxItem target; int insertion; bool after;
                bool accepted = TryNotebookDrop(e, out target, out insertion, out after);
                e.Effects = accepted ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true;
                SetNotebookDropMarker(accepted ? target : null, after);
                var point = e.GetPosition(scroll);
                notebookDragScrollDirection = 0;
                if (DraggedNotebook(e.Data) != null && point.Y >= 0 && point.Y < scroll.ViewportHeight)
                {
                    if (point.Y < 24 && scroll.VerticalOffset > 0) notebookDragScrollDirection = -1;
                    else if (point.Y > scroll.ViewportHeight - 24 && scroll.VerticalOffset < scroll.ScrollableHeight) notebookDragScrollDirection = 1;
                }
                if (notebookDragScrollDirection == 0) notebookDragScrollTimer.Stop(); else notebookDragScrollTimer.Start();
            };
            tabs.PreviewDragEnter += over; tabs.PreviewDragOver += over;
            tabs.PreviewDragLeave += delegate(object sender, DragEventArgs e)
            {
                var point = e.GetPosition(tabs);
                if (point.X < 0 || point.Y < 0 || point.X >= tabs.ActualWidth || point.Y >= tabs.ActualHeight) ResetNotebookDragFeedback();
            };
            tabs.PreviewDrop += delegate(object sender, DragEventArgs e)
            {
                ListBoxItem target; int insertion; bool after;
                bool accepted = TryNotebookDrop(e, out target, out insertion, out after);
                var note = DraggedNotebook(e.Data); ResetNotebookDragFeedback();
                e.Effects = accepted && MoveNotebook(note, insertion) ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true;
            };
        }

        private void BeginNotebookDrag(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) { notebookDragCandidate = null; return; }
            var note = notebookDragCandidate;
            if (note == null || notebookDragActive || !notebookActive || loadingHistory || historyLoadFailed || !state.Notebooks.Contains(note) || !notebookView.Contains(note)) return;
            var tabs = Get<ListBox>("NotebookList"); var point = e.GetPosition(tabs);
            if (Math.Abs(point.X - notebookDragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(point.Y - notebookDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            notebookDragCandidate = null; notebookDragSource = note; notebookDragActive = true; e.Handled = true;
            notebookMenu.IsOpen = notebookTabMenu.IsOpen = false;
            SelectNotebook(note);
            var data = new DataObject(); data.SetData(notebookDragFormat, note.Id);
            try { DragDrop.DoDragDrop(tabs, data, DragDropEffects.Move); }
            finally { notebookDragActive = false; notebookDragSource = null; ResetNotebookDragFeedback(); }
        }

        private NotebookEntry DraggedNotebook(IDataObject data)
        {
            if (!notebookDragActive || !notebookActive || loadingHistory || historyLoadFailed || data == null || notebookDragSource == null || !state.Notebooks.Contains(notebookDragSource)) return null;
            try
            {
                return data.GetDataPresent(notebookDragFormat, false) && data.GetData(notebookDragFormat, false) as string == notebookDragSource.Id ? notebookDragSource : null;
            }
            catch (System.Runtime.InteropServices.COMException) { return null; }
        }

        private bool TryNotebookDrop(DragEventArgs e, out ListBoxItem target, out int insertion, out bool after)
        {
            target = null; insertion = 0; after = false;
            var source = DraggedNotebook(e.Data);
            if (source == null || (e.AllowedEffects & DragDropEffects.Move) == 0) return false;
            var tabs = Get<ListBox>("NotebookList"); var point = e.GetPosition(tabs);
            if (point.X < 0 || point.Y < 0 || point.X >= tabs.ActualWidth || point.Y >= tabs.ActualHeight) return false;
            var origin = e.OriginalSource as DependencyObject;
            if (origin != null) target = ItemsControl.ContainerFromElement(tabs, origin) as ListBoxItem;
            var hit = target == null ? tabs.InputHitTest(point) as DependencyObject : null;
            if (hit != null) target = ItemsControl.ContainerFromElement(tabs, hit) as ListBoxItem;
            if (target != null) after = e.GetPosition(target).Y >= target.ActualHeight / 2;
            else if (tabs.Items.Count > 0)
            {
                target = tabs.ItemContainerGenerator.ContainerFromItem(tabs.Items[tabs.Items.Count - 1]) as ListBoxItem;
                if (target == null || point.Y < target.TranslatePoint(new Point(0, target.ActualHeight), tabs).Y) return false;
                after = true;
            }
            var note = target == null ? null : target.Content as NotebookEntry;
            if (note == null || note == source || !state.Notebooks.Contains(note)) return false;
            insertion = state.Notebooks.IndexOf(note) + (after ? 1 : 0);
            int before = state.Notebooks.IndexOf(source);
            return before != (insertion > before ? insertion - 1 : insertion);
        }

        private bool MoveNotebook(NotebookEntry note, int insertion)
        {
            if (!notebookActive || loadingHistory || historyLoadFailed || !NotebookState.Move(state.Notebooks, note, insertion)) return false;
            foreach (var entry in state.Notebooks) entry.Refresh();
            notebookRevision++; RefreshNotebookList(); RefreshNotebookStatus(); QueueSave();
            var tabs = Get<ListBox>("NotebookList"); if (tabs.SelectedItem != null) tabs.ScrollIntoView(tabs.SelectedItem);
            return true;
        }

        private void SetNotebookDropMarker(ListBoxItem target, bool after)
        {
            if (notebookDropMarker != null && notebookDropMarker != target) notebookDropMarker.ClearValue(FrameworkElement.TagProperty);
            notebookDropMarker = target;
            if (target != null) target.Tag = after ? "NotebookDropAfter" : "NotebookDropBefore";
        }

        private void ResetNotebookDragFeedback()
        {
            SetNotebookDropMarker(null, false); notebookDragScrollDirection = 0;
            if (notebookDragScrollTimer != null) notebookDragScrollTimer.Stop();
        }
    }
}
