using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace ClipboardPlusPlus
{
    internal static class ClipboardIntegrationTest
    {
        [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
        [DllImport("shell32.dll")] private static extern int SHCreateShellItemArrayFromDataObject(System.Runtime.InteropServices.ComTypes.IDataObject data, ref Guid iid, out IntPtr array);
        [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItemArray
        {
            void BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, out IntPtr result);
            void GetPropertyStore(int flags, ref Guid iid, out IntPtr result);
            void GetPropertyDescriptionList(IntPtr key, ref Guid iid, out IntPtr result);
            void GetAttributes(int flags, uint mask, out uint attributes);
            void GetCount(out uint count);
        }
        internal static bool ShellAcceptsFiles(System.Runtime.InteropServices.ComTypes.IDataObject data, uint expectedCount)
        {
            Guid iid = new Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"); IntPtr array;
            if (SHCreateShellItemArrayFromDataObject(data, ref iid, out array) != 0) return false;
            var items = (IShellItemArray)Marshal.GetObjectForIUnknown(array); Marshal.Release(array);
            try { uint count; items.GetCount(out count); return count == expectedCount; }
            finally { Marshal.FinalReleaseComObject(items); }
        }
        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        private sealed class FileObject : System.Runtime.InteropServices.ComTypes.IDataObject
        {
            private readonly byte[] drop;
            private readonly byte[] shell;
            internal readonly StringBuilder Calls = new StringBuilder();
            internal FileObject(string[] paths) { drop = NativeFileClipboard.BuildDrop(paths); shell = NativeFileClipboard.BuildShellIds(paths); }
            public void GetData(ref FORMATETC format, out STGMEDIUM medium)
            {
                if (QueryGetData(ref format) != 0) throw new COMException("Unsupported format", unchecked((int)0x80040064));
                var bytes = format.cfFormat == 15 ? drop : (ushort)format.cfFormat == NativeFileClipboard.RegisterClipboardFormat("Shell IDList Array") ? shell : BitConverter.GetBytes(1);
                medium = new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL, unionmember = NativeFileClipboard.Allocate(bytes), pUnkForRelease = null };
            }
            public int QueryGetData(ref FORMATETC format) { Calls.AppendLine("cf=" + (ushort)format.cfFormat + " aspect=" + format.dwAspect + " medium=" + format.tymed); return (format.tymed & TYMED.TYMED_HGLOBAL) != 0 && format.dwAspect == DVASPECT.DVASPECT_CONTENT && (format.cfFormat == 15 || (ushort)format.cfFormat == NativeFileClipboard.RegisterClipboardFormat("Preferred DropEffect") || shell != null && (ushort)format.cfFormat == NativeFileClipboard.RegisterClipboardFormat("Shell IDList Array")) ? 0 : unchecked((int)0x80040064); }
            public void GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) { throw new NotImplementedException(); }
            public int GetCanonicalFormatEtc(ref FORMATETC input, out FORMATETC output) { output = input; return 1; }
            public void SetData(ref FORMATETC format, ref STGMEDIUM medium, bool release) { throw new NotImplementedException(); }
            public IEnumFORMATETC EnumFormatEtc(DATADIR direction) { throw new NotImplementedException(); }
            public int DAdvise(ref FORMATETC format, ADVF flags, IAdviseSink sink, out int connection) { connection = 0; return unchecked((int)0x80040003); }
            public void DUnadvise(int connection) { }
            public int EnumDAdvise(out IEnumSTATDATA enumerator) { enumerator = null; return unchecked((int)0x80040003); }
        }
        internal static int Run(string root)
        {
            Directory.CreateDirectory(root); var report = new StringBuilder();
            try
            {
                var folder = Path.Combine(root, "中文 文件夹"); Directory.CreateDirectory(folder);
                var file = Path.Combine(root, "文件 😀.txt"); File.WriteAllText(file, "原文件内容");
                var paths = new[] { file, folder }; var data = new FileObject(paths);
                var format = new FORMATETC { cfFormat = 15, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = TYMED.TYMED_HGLOBAL };
                STGMEDIUM medium; data.GetData(ref format, out medium);
                try
                {
                    if (NativeFileClipboard.DragQueryFile(medium.unionmember, uint.MaxValue, null, 0) != 2) throw new Exception("CF_HDROP 文件数量错误。");
                    for (uint i = 0; i < 2; i++) { var name = new StringBuilder(32768); NativeFileClipboard.DragQueryFile(medium.unionmember, i, name, (uint)name.Capacity); if (name.ToString() != paths[i]) throw new Exception("文件路径不一致。"); }
                }
                finally { ReleaseStgMedium(ref medium); }
                report.AppendLine("PASS 原生 CF_HDROP 内存：Unicode、空格、文件夹与多文件路径正确");
                format.cfFormat = (short)NativeFileClipboard.RegisterClipboardFormat("Preferred DropEffect"); data.GetData(ref format, out medium);
                try { var pointer = NativeFileClipboard.GlobalLock(medium.unionmember); if (pointer == IntPtr.Zero || Marshal.ReadInt32(pointer) != 1) throw new Exception("复制标记错误。"); NativeFileClipboard.GlobalUnlock(medium.unionmember); }
                finally { ReleaseStgMedium(ref medium); }
                report.AppendLine("PASS OLE 数据对象返回 HGLOBAL 和 DROPEFFECT_COPY");
                Guid iid = new Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"); IntPtr array;
                int result = SHCreateShellItemArrayFromDataObject(data, ref iid, out array);
                if (result != 0) throw new Exception("Windows Shell 不接受文件数据对象：0x" + result.ToString("X") + "\n" + data.Calls);
                var shellItems = (IShellItemArray)Marshal.GetObjectForIUnknown(array); Marshal.Release(array);
                uint count; shellItems.GetCount(out count); if (count != 2) throw new Exception("Shell 文件数量错误。"); Marshal.FinalReleaseComObject(shellItems);
                report.AppendLine("PASS Windows Shell 将同一文件数据对象识别为两个文件系统项目");
                if (File.ReadAllText(file) != "原文件内容" || !Directory.Exists(folder)) throw new Exception("原文件发生变化。");
                report.AppendLine("PASS 原文件完整，测试未修改用户剪贴板");
                report.AppendLine("LIMIT 未调用真实 SetClipboardData 或资源管理器粘贴；隔离窗口站被主机拒绝（Win32 error 5）。");
                File.WriteAllText(Path.Combine(root, "clipboard-test-results.txt"), report.ToString(), Encoding.UTF8); return 0;
            }
            catch (Exception ex) { report.AppendLine("FAIL " + ex); File.WriteAllText(Path.Combine(root, "clipboard-test-results.txt"), report.ToString(), Encoding.UTF8); return 1; }
        }
    }
}
