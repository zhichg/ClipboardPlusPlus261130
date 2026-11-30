using System;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private DataObject EntryDragData(ClipEntry entry)
        {
            var data = new DataObject();
            data.SetData(groupDragFormat, entry.Id);
            if (entry.Category == "Image")
            {
                var paths = entry.IsImageFile ? entry.Paths.Where(File.Exists).ToArray() : new[] { entry.ImagePath };
                if (!entry.IsImageFile && !File.Exists(paths[0])) throw new FileNotFoundException("图片文件已丢失或无法读取");
                if (paths.Length == 0) return data;
                var files = new StringCollection(); files.AddRange(paths);
                data.SetFileDropList(files);
                var shellIds = NativeFileClipboard.BuildShellIds(paths);
                if (shellIds != null) data.SetData("Shell IDList Array", new MemoryStream(shellIds));
                data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes((int)DragDropEffects.Copy)));
            }
            return data;
        }

        private void DragEntry(DependencyObject source, ClipEntry entry)
        {
            groupDragActive = true;
            EndImageHover();
            try
            {
                var data = EntryDragData(entry);
                // Never allow Explorer (including Shift-drag) to move/delete the stored original.
                DragDrop.DoDragDrop(source, data, entry.Category == "Image" ? DragDropEffects.Copy : DragDropEffects.Move);
            }
            catch (Exception ex) { Toast("拖动失败：" + ex.Message); }
            finally { groupDragActive = false; groupDragCandidate = null; ResetGroupDragFeedback(); QueueGallerySelection(); }
        }

        private void EnableImageDrag(Image image, Func<ClipEntry> getEntry, Action click)
        {
            ClipEntry candidate = null;
            Point start = new Point();
            image.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                candidate = getEntry(); start = e.GetPosition(image);
                if (candidate == null || candidate.Category != "Image" || !image.CaptureMouse()) candidate = null;
                else e.Handled = true;
            };
            image.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (e.LeftButton != MouseButtonState.Pressed) { candidate = null; image.ReleaseMouseCapture(); return; }
                if (candidate == null || groupDragActive) return;
                var point = e.GetPosition(image);
                if (Math.Abs(point.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(point.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                var entry = candidate; candidate = null; image.ReleaseMouseCapture(); e.Handled = true;
                if (!loadingHistory && !historyLoadFailed && entries.Contains(entry)) DragEntry(image, entry);
            };
            image.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                var entry = candidate; candidate = null; image.ReleaseMouseCapture();
                if (entry == null) return;
                e.Handled = true;
                var point = e.GetPosition(image);
                if (click != null && entry == getEntry() && point.X >= 0 && point.Y >= 0 && point.X <= image.ActualWidth && point.Y <= image.ActualHeight) click();
            };
            image.LostMouseCapture += delegate { candidate = null; };
        }
    }
}
