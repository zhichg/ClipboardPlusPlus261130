using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref STGMEDIUM medium);

        private void VerifyImageDragDrop(string output, Action<string, bool> assert)
        {
            var entry = entries.First(item => item.Kind == "Image");
            var originalPath = Store.Resolve(entry.ImageFile);
            var originalBytes = File.ReadAllBytes(originalPath);
            var originalTime = entry.CopiedAt;
            var originalGroup = entry.GroupId;
            var data = EntryDragData(entry);
            assert("图片拖放提供原图 PNG 文件且保留内部记录标记", data.GetFileDropList().Count == 1 && data.GetFileDropList()[0] == originalPath && DraggedGroupEntry(data) == entry);
            var ole = (System.Runtime.InteropServices.ComTypes.IDataObject)data;
            var format = new FORMATETC { cfFormat = 15, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = TYMED.TYMED_HGLOBAL };
            STGMEDIUM medium; ole.GetData(ref format, out medium);
            try
            {
                var path = new StringBuilder(32768);
                NativeFileClipboard.DragQueryFile(medium.unionmember, 0, path, (uint)path.Capacity);
                assert("OLE CF_HDROP 可读取完整原图路径", NativeFileClipboard.DragQueryFile(medium.unionmember, uint.MaxValue, null, 0) == 1 && path.ToString() == originalPath);
            }
            finally { ReleaseStgMedium(ref medium); }
            format.cfFormat = (short)NativeFileClipboard.RegisterClipboardFormat("Preferred DropEffect");
            ole.GetData(ref format, out medium);
            try
            {
                var pointer = NativeFileClipboard.GlobalLock(medium.unionmember);
                try { assert("外部文件拖放默认复制", pointer != IntPtr.Zero && Marshal.ReadInt32(pointer) == 1); }
                finally { if (pointer != IntPtr.Zero) NativeFileClipboard.GlobalUnlock(medium.unionmember); }
            }
            finally { ReleaseStgMedium(ref medium); }
            assert("Windows Shell 接受图片拖放数据为文件系统项目", ClipboardIntegrationTest.ShellAcceptsFiles(ole, 1));
            assert("准备图片拖放不改变原图或历史记录", originalBytes.SequenceEqual(File.ReadAllBytes(originalPath)) && entry.CopiedAt == originalTime && entry.GroupId == originalGroup);
            var group = SaveGroup("图片拖出兼容测试", null);
            try
            {
                var button = groupNavigation.First(b => (string)b.Tag == "Group:" + group.Id);
                var drop = RaiseGroupDrag(button, DragDrop.DropEvent, data, DragDropEffects.Copy);
                assert("图片仅允许复制时仍可拖入应用内分组", drop.Effects == DragDropEffects.Copy && entry.GroupId == group.Id && originalBytes.SequenceEqual(File.ReadAllBytes(originalPath)));
            }
            finally { AssignGroup(entry, originalGroup); RemoveGroup(group); }
            bool missingRejected = false;
            try { EntryDragData(new ClipEntry { Id = "missing-drag-image", Kind = "Image", ImageFile = "images/missing-drag-image.png" }); }
            catch (FileNotFoundException) { missingRejected = true; }
            assert("丢失图片不会生成无效文件拖放", missingRejected);
            assert("文本记录拖放不暴露文件格式", !EntryDragData(entries.First(item => item.Kind == "Text")).ContainsFileDropList());
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            list.SelectedItem = entry; window.UpdateLayout();
            var groupButton = Get<Button>("MoveGroupButton");
            var noteButton = Get<Button>("NoteButton");
            assert("分组与备注按钮等宽同行且统一次要操作高度", Math.Abs(groupButton.ActualWidth - noteButton.ActualWidth) <= 1 && groupButton.ActualHeight == noteButton.ActualHeight && groupButton.ActualHeight == Get<Button>("PreviewButton").ActualHeight && Math.Abs(groupButton.TranslatePoint(new Point(), window).Y - noteButton.TranslatePoint(new Point(), window).Y) < 1 && Get<Button>("CopyButton").ActualHeight > groupButton.ActualHeight);
            Screenshot(Path.Combine(output, "图片拖出与紧凑分组按钮.png"));
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }
}
