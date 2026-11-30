using System;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ClipboardPlusPlus
{
    public sealed class ImageGalleryPanel : VirtualizingPanel, IScrollInfo
    {
        internal const double RowHeight = 333;
        private const double MinimumCellWidth = 327;
        private double offset, cellWidth;
        private int columns = 1;
        private Size extent, viewport;
        public bool CanHorizontallyScroll { get; set; }
        public bool CanVerticallyScroll { get; set; }
        public double ExtentWidth { get { return extent.Width; } }
        public double ExtentHeight { get { return extent.Height; } }
        public double ViewportWidth { get { return viewport.Width; } }
        public double ViewportHeight { get { return viewport.Height; } }
        public double HorizontalOffset { get { return 0; } }
        public double VerticalOffset { get { return offset; } }
        public ScrollViewer ScrollOwner { get; set; }
        protected override Size MeasureOverride(Size available)
        {
            var owner = ItemsControl.GetItemsOwner(this);
            int count = owner == null ? 0 : owner.Items.Count;
            double width = double.IsInfinity(available.Width) ? Math.Max(MinimumCellWidth, ActualWidth) : Math.Max(1, available.Width);
            double height = double.IsInfinity(available.Height) ? 500 : Math.Max(1, available.Height);
            columns = Math.Max(1, (int)Math.Floor(width / MinimumCellWidth)); cellWidth = width / columns;
            viewport = new Size(width, height); extent = new Size(width, Math.Ceiling((double)count / columns) * RowHeight);
            offset = Math.Min(offset, Math.Max(0, extent.Height - viewport.Height));
            if (ScrollOwner != null) ScrollOwner.InvalidateScrollInfo();
            int first = Math.Max(0, ((int)(offset / RowHeight) - 1) * columns);
            int last = Math.Min(count - 1, ((int)Math.Ceiling((offset + height) / RowHeight) + 1) * columns - 1);
            // Accessing InternalChildren attaches the panel's generator on first layout.
            var children = InternalChildren;
            var generator = ItemContainerGenerator;
            if (generator == null || owner == null) return viewport;
            for (int child = InternalChildren.Count - 1; child >= 0; child--)
            {
                var position = new GeneratorPosition(child, 0);
                int index = generator.IndexFromGeneratorPosition(position);
                if (index < first || index > last)
                {
                    var recycling = generator as IRecyclingItemContainerGenerator;
                    if (recycling != null) recycling.Recycle(position, 1); else generator.Remove(position, 1);
                    RemoveInternalChildRange(child, 1);
                }
            }
            if (last >= first)
            {
                var position = generator.GeneratorPositionFromIndex(first);
                int child = position.Offset == 0 ? position.Index : position.Index + 1;
                using (generator.StartAt(position, GeneratorDirection.Forward, true))
                {
                    for (int index = first; index <= last; index++, child++)
                    {
                        bool created; var container = (UIElement)generator.GenerateNext(out created);
                        // A previously realized container may have been detached during recycling.
                        // Keep the visual children in generator order, even when created is false.
                        int visualIndex = InternalChildren.IndexOf(container);
                        if (visualIndex != child)
                        {
                            if (visualIndex >= 0) RemoveInternalChildRange(visualIndex, 1);
                            if (child >= InternalChildren.Count) AddInternalChild(container); else InsertInternalChild(child, container);
                        }
                        if (created || visualIndex < 0) generator.PrepareItemContainer(container);
                        container.Measure(new Size(cellWidth, RowHeight));
                    }
                }
            }
            return viewport;
        }
        protected override Size ArrangeOverride(Size final)
        {
            for (int child = 0; child < InternalChildren.Count; child++)
            {
                int index = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(child, 0));
                InternalChildren[child].Arrange(new Rect(index % columns * cellWidth, index / columns * RowHeight - offset, cellWidth, RowHeight));
            }
            return final;
        }
        protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
        {
            if (args.Action == NotifyCollectionChangedAction.Reset) RemoveInternalChildRange(0, InternalChildren.Count);
            else if (args.Action == NotifyCollectionChangedAction.Remove || args.Action == NotifyCollectionChangedAction.Replace) RemoveInternalChildRange(Math.Max(0, args.Position.Index), args.ItemUICount);
            else if (args.Action == NotifyCollectionChangedAction.Move) RemoveInternalChildRange(Math.Max(0, args.OldPosition.Index), args.ItemUICount);
            InvalidateMeasure();
        }
        protected override void BringIndexIntoView(int index) { SetVerticalOffset(index / columns * RowHeight); }
        public void SetVerticalOffset(double value)
        {
            value = Math.Max(0, Math.Min(value, Math.Max(0, extent.Height - viewport.Height)));
            if (Math.Abs(offset - value) < 0.1) return;
            offset = value; InvalidateMeasure(); if (ScrollOwner != null) ScrollOwner.InvalidateScrollInfo();
        }
        public void SetHorizontalOffset(double value) { }
        public void LineUp() { SetVerticalOffset(offset - 36); }
        public void LineDown() { SetVerticalOffset(offset + 36); }
        public void MouseWheelUp() { SetVerticalOffset(offset - RowHeight / 2); }
        public void MouseWheelDown() { SetVerticalOffset(offset + RowHeight / 2); }
        public void PageUp() { SetVerticalOffset(offset - viewport.Height); }
        public void PageDown() { SetVerticalOffset(offset + viewport.Height); }
        public void LineLeft() { }
        public void LineRight() { }
        public void MouseWheelLeft() { }
        public void MouseWheelRight() { }
        public void PageLeft() { }
        public void PageRight() { }
        public Rect MakeVisible(Visual visual, Rect rectangle)
        {
            DependencyObject child = visual;
            while (child != null && VisualTreeHelper.GetParent(child) != this) child = VisualTreeHelper.GetParent(child);
            var owner = ItemsControl.GetItemsOwner(this); if (child == null || owner == null) return Rect.Empty;
            int index = owner.ItemContainerGenerator.IndexFromContainer(child); if (index < 0) return Rect.Empty;
            double top = index / columns * RowHeight;
            if (top < offset) SetVerticalOffset(top); else if (top + RowHeight > offset + viewport.Height) SetVerticalOffset(top + RowHeight - viewport.Height);
            return new Rect(index % columns * cellWidth, top - offset, cellWidth, RowHeight);
        }
    }
}
