using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private Popup notebookSelectionPopup;
        private WrapPanel notebookSelectionTools;
        private DispatcherTimer notebookSelectionTimer;
        private string notebookSelectionSource;
        private Rect notebookSelectionPopupBounds = Rect.Empty;
        private bool notebookSelectionSuppressed;
        private Rect notebookSelectionMenuRequested = Rect.Empty;

        private void InitializeNotebookSelectionToolbar()
        {
            notebookSelectionTools = new WrapPanel { Orientation = Orientation.Horizontal };
            var surface = new Border { Child = notebookSelectionTools, Background = Brushes.White, BorderBrush = Color("#DCD2C2"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(4), SnapsToDevicePixels = true };
            surface.Resources.MergedDictionaries.Add(window.Resources);
            notebookSelectionPopup = new Popup { Child = surface, PlacementTarget = RichEditor, Placement = PlacementMode.Custom, AllowsTransparency = true, StaysOpen = true, Focusable = false };
            notebookSelectionPopup.CustomPopupPlacementCallback = delegate(Size size, Size targetSize, Point offset)
            {
                var dpi = NotebookPopupScale(); size = new Size(size.Width / dpi.M11, size.Height / dpi.M22);
                Rect selected = NotebookSelectionBounds();
                Point position = ChooseNotebookPopupPosition(size, selected, NotebookPopupAvailableBounds());
                notebookSelectionPopupBounds = new Rect(position, size);
                return new[] { new CustomPopupPlacement(dpi.Transform(position), PopupPrimaryAxis.None) };
            };
            notebookSelectionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
            notebookSelectionTimer.Tick += delegate
            {
                notebookSelectionTimer.Stop();
                if (Mouse.LeftButton == MouseButtonState.Pressed) { ScheduleNotebookSelectionTools(); return; }
                UpdateNotebookSelectionTools();
            };
            RichEditor.SelectionChanged += delegate { notebookSelectionSuppressed = false; if (RichEditor.Selection.IsEmpty) HideNotebookSelectionTools(); else ScheduleNotebookSelectionTools(); };
            RichEditor.GotKeyboardFocus += delegate { ScheduleNotebookSelectionTools(); };
            RichEditor.PreviewMouseDown += delegate { HideNotebookSelectionTools(); };
            RichEditor.PreviewMouseUp += delegate { ScheduleNotebookSelectionTools(); };
            RichEditor.PreviewTextInput += delegate { HideNotebookSelectionTools(); };
            RichEditor.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(delegate(object sender, ScrollChangedEventArgs e)
            {
                if (Math.Abs(e.VerticalChange) > .1 || Math.Abs(e.HorizontalChange) > .1) { HideNotebookSelectionTools(); ScheduleNotebookSelectionTools(); }
            }));
            RichEditor.LostKeyboardFocus += delegate
            {
                RichEditor.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (!RichEditor.IsKeyboardFocusWithin && !notebookSelectionPopup.IsMouseOver && (notebookFeatureMenu == null || !notebookFeatureMenu.IsOpen)) HideNotebookSelectionTools();
                }), DispatcherPriority.Input);
            };
            RichEditor.ContextMenuOpening += delegate { HideNotebookSelectionTools(); };
            window.PreviewMouseDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (FindAncestor<NotebookEditor>(e.OriginalSource as DependencyObject) != RichEditor) HideNotebookSelectionTools();
            };
            window.Deactivated += delegate { HideNotebookSelectionTools(); };
            window.LocationChanged += delegate { HideNotebookSelectionTools(); };
            window.SizeChanged += delegate { HideNotebookSelectionTools(); };
            window.IsVisibleChanged += delegate { if (!window.IsVisible) HideNotebookSelectionTools(); };
        }
        private void ScheduleNotebookSelectionTools()
        {
            if (notebookSelectionTimer == null) return;
            notebookSelectionTimer.Stop(); notebookSelectionTimer.Start();
        }
        private void HideNotebookSelectionTools()
        {
            if (notebookSelectionTimer != null) notebookSelectionTimer.Stop();
            if (notebookSelectionPopup != null) notebookSelectionPopup.IsOpen = false;
            notebookSelectionPopupBounds = Rect.Empty;
        }
        private void CloseNotebookSelectionTools()
        {
            HideNotebookSelectionTools();
            if (notebookFeatureMenu != null) notebookFeatureMenu.IsOpen = false;
        }
        private void UpdateNotebookSelectionTools()
        {
            if (!notebookActive || loadingNotebook || loadingHistory || historyLoadFailed || notebookReading || notebookSelectionSuppressed ||
                RichEditor.IsReadOnly || !RichEditor.IsVisible || !window.IsActive || !RichEditor.IsKeyboardFocusWithin ||
                notebookHasSearchSelection || selectingNotebookMatch || string.IsNullOrWhiteSpace(RichEditor.SelectedText) || notebookMenu.IsOpen)
            { HideNotebookSelectionTools(); return; }
            if (notebookFeatureMenu != null && notebookFeatureMenu.IsOpen) return;
            if (NotebookSelectionBounds().IsEmpty) { HideNotebookSelectionTools(); return; }
            notebookSelectionSource = state.ActiveNotebookId;
            // Reopen after selection changes so the popup recalculates the safe placement.
            notebookSelectionPopup.IsOpen = false; notebookSelectionPopup.IsOpen = true;
        }
        private Rect NotebookSelectionBounds()
        {
            if (RichEditor.Selection.IsEmpty || RichEditor.ActualWidth <= 0 || RichEditor.ActualHeight <= 0) return Rect.Empty;
            var start = RichEditor.Selection.Start.GetCharacterRect(LogicalDirection.Forward);
            var end = RichEditor.Selection.End.GetCharacterRect(LogicalDirection.Backward);
            if (start.IsEmpty || end.IsEmpty) return Rect.Empty;
            double top = Math.Min(start.Top, end.Top), bottom = Math.Max(start.Bottom, end.Bottom);
            double left = Math.Abs(start.Top - end.Top) < 2 ? Math.Min(start.Left, end.Left) : 0;
            double right = Math.Abs(start.Top - end.Top) < 2 ? Math.Max(start.Right, end.Right) : RichEditor.ActualWidth;
            var rect = new Rect(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
            rect.Intersect(new Rect(0, 0, RichEditor.ActualWidth, RichEditor.ActualHeight));
            return rect;
        }
        private Rect NotebookPopupAvailableBounds()
        {
            var origin = RichEditor.TranslatePoint(new Point(), window);
            // Keep popups inside this window. The sidebar provides a safe lane for tall menus
            // when a multi-line selection fills the entire editor viewport.
            return new Rect(8 - origin.X, 8 - origin.Y, Math.Max(1, window.ActualWidth - 16), Math.Max(1, window.ActualHeight - 16));
        }
        private Matrix NotebookPopupScale()
        {
            // Framework WPF supplies CustomPopupPlacement sizes/coordinates in device pixels.
            // TextPointer rectangles and the window layout are in DIPs (150% display scaling differs).
            var source = PresentationSource.FromVisual(RichEditor);
            return source != null && source.CompositionTarget != null ? source.CompositionTarget.TransformToDevice : Matrix.Identity;
        }
        internal static Point ChooseNotebookPopupPosition(Size size, Rect selected, Rect available)
        {
            if (selected.IsEmpty) selected = new Rect(0, 0, 1, 1);
            Func<double, double> clampX = x => Math.Max(available.Left, Math.Min(x, available.Right - size.Width));
            Func<double, double> clampY = y => Math.Max(available.Top, Math.Min(y, available.Bottom - size.Height));
            var choices = new[]
            {
                new Point(clampX(selected.Left), selected.Top - size.Height - 8),
                new Point(clampX(selected.Left), selected.Bottom + 8),
                new Point(selected.Left - size.Width - 8, clampY(selected.Top)),
                new Point(selected.Right + 8, clampY(selected.Top))
            };
            foreach (var point in choices)
            {
                var candidate = new Rect(point, size);
                if (available.Contains(candidate) && !candidate.IntersectsWith(selected)) return point;
            }
            // The compact selection toolbar always fits above the editor in the tab/header area.
            return new Point(clampX(selected.Left), available.Top);
        }
        private void ConfigureNotebookSelectionMenu(ContextMenu menu)
        {
            menu.PlacementTarget = RichEditor; menu.Placement = PlacementMode.Custom; menu.MinWidth = 190; menu.MaxWidth = 218;
            menu.CustomPopupPlacementCallback = delegate(Size size, Size target, Point offset)
            {
                var dpi = NotebookPopupScale(); size = new Size(size.Width / dpi.M11, size.Height / dpi.M22);
                Rect exclude = NotebookSelectionBounds();
                if (!notebookSelectionPopupBounds.IsEmpty) exclude.Union(notebookSelectionPopupBounds);
                var point = ChooseNotebookPopupPosition(size, exclude, NotebookPopupAvailableBounds()); notebookSelectionMenuRequested = new Rect(point, size);
                return new[] { new CustomPopupPlacement(dpi.Transform(point), PopupPrimaryAxis.None) };
            };
            menu.Closed += delegate { ScheduleNotebookSelectionTools(); };
        }
    }
}
