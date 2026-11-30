using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace ClipboardPlusPlus
{
    internal static class NativeFileClipboard
    {
        internal const uint FileDrop = 15;
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool OpenClipboard(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool CloseClipboard();
        [DllImport("user32.dll")] internal static extern bool EmptyClipboard();
        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr SetClipboardData(uint format, IntPtr memory);
        [DllImport("user32.dll")] internal static extern IntPtr GetClipboardData(uint format);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern uint RegisterClipboardFormat(string name);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr size);
        [DllImport("kernel32.dll")] internal static extern IntPtr GlobalLock(IntPtr memory);
        [DllImport("kernel32.dll")] internal static extern bool GlobalUnlock(IntPtr memory);
        [DllImport("kernel32.dll")] internal static extern IntPtr GlobalFree(IntPtr memory);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] internal static extern uint DragQueryFile(IntPtr drop, uint index, StringBuilder name, uint size);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr ILCreateFromPath(string path);
        [DllImport("shell32.dll")] private static extern uint ILGetSize(IntPtr pidl);
        [DllImport("shell32.dll")] private static extern void ILFree(IntPtr pidl);
        internal static byte[] BuildDrop(string[] paths)
        {
            if (paths == null || paths.Length == 0 || paths.Any(p => !Path.IsPathRooted(p) || p.IndexOf('\0') >= 0)) throw new InvalidDataException("文件路径无效。");
            var names = Encoding.Unicode.GetBytes(string.Join("\0", paths) + "\0\0");
            var bytes = new byte[20 + names.Length];
            Buffer.BlockCopy(BitConverter.GetBytes(20), 0, bytes, 0, 4); // DROPFILES.pFiles
            Buffer.BlockCopy(BitConverter.GetBytes(1), 0, bytes, 16, 4); // DROPFILES.fWide
            Buffer.BlockCopy(names, 0, bytes, 20, names.Length); return bytes;
        }
        internal static byte[] BuildShellIds(string[] paths)
        {
            var items = new byte[paths.Length][];
            for (int i = 0; i < paths.Length; i++)
            {
                var pidl = ILCreateFromPath(paths[i]); if (pidl == IntPtr.Zero) return null;
                try { items[i] = new byte[(int)ILGetSize(pidl)]; Marshal.Copy(pidl, items[i], 0, items[i].Length); }
                finally { ILFree(pidl); }
            }
            int header = 4 + 4 * (paths.Length + 1), length = header + 2 + items.Sum(b => b.Length);
            var result = new byte[length]; Buffer.BlockCopy(BitConverter.GetBytes(paths.Length), 0, result, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(header), 0, result, 4, 4); // Empty PIDL denotes desktop parent.
            int offset = header + 2;
            for (int i = 0; i < items.Length; i++) { Buffer.BlockCopy(BitConverter.GetBytes(offset), 0, result, 8 + i * 4, 4); Buffer.BlockCopy(items[i], 0, result, offset, items[i].Length); offset += items[i].Length; }
            return result;
        }
        internal static IntPtr Allocate(byte[] bytes, int offset = 0)
        {
            int count = bytes.Length - offset;
            var memory = GlobalAlloc(0x0042, new UIntPtr((uint)count));
            if (memory == IntPtr.Zero) throw new OutOfMemoryException();
            var pointer = GlobalLock(memory);
            if (pointer == IntPtr.Zero) { GlobalFree(memory); throw new InvalidOperationException("无法锁定剪贴板内存。"); }
            try { Marshal.Copy(bytes, offset, pointer, count); } finally { GlobalUnlock(memory); }
            return memory;
        }
    }
}
