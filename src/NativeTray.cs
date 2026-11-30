using System;
using System.Runtime.InteropServices;

namespace ClipboardPlusPlus
{
    internal sealed class NativeTray : IDisposable
    {
        internal const int CallbackMessage = 0x8001;
        private IntPtr handle;
        private System.Drawing.Icon icon;
        private string text = "Clipboard++";
        private bool added;
        private bool enabled;
        public bool Visible { get { return added; } set { enabled = value; if (handle != IntPtr.Zero) { if (value) Restore(); else Remove(); } } }
        public string Text { get { return text; } set { text = value; if (added) { var data = Data(); Shell_NotifyIcon(1, ref data); } } }
        public NativeTray(System.Drawing.Icon icon, bool enabled) { this.icon = icon; this.enabled = enabled; }
        public void Initialize(IntPtr hwnd) { handle = hwnd; if (enabled) Restore(); }
        public void Restore()
        {
            if (!enabled || handle == IntPtr.Zero) return;
            var data = Data(); added = Shell_NotifyIcon(0, ref data);
            if (added) { data.timeout = 4; Shell_NotifyIcon(4, ref data); }
        }
        private NotifyData Data() { return new NotifyData { cbSize = Marshal.SizeOf(typeof(NotifyData)), hwnd = handle, id = 1, flags = 1 | 2 | 4 | 0x80, callback = CallbackMessage, hIcon = icon.Handle, tip = text, info = "", infoTitle = "" }; }
        private void Remove() { if (!added) return; var data = Data(); Shell_NotifyIcon(2, ref data); added = false; }
        public int Menu(bool paused)
        {
            IntPtr menu = CreatePopupMenu();
            try
            {
                AppendMenu(menu, 0, new IntPtr(1), "打开 Clipboard++");
                AppendMenu(menu, 0, new IntPtr(2), paused ? "恢复记录" : "暂停记录");
                AppendMenu(menu, 0x800, IntPtr.Zero, null);
                AppendMenu(menu, 0, new IntPtr(3), "退出");
                Point point; GetCursorPos(out point); Native.SetForegroundWindow(handle);
                int command = TrackPopupMenu(menu, 0x100 | 0x002, point.x, point.y, 0, handle, IntPtr.Zero);
                Native.PostMessage(handle, 0, IntPtr.Zero, IntPtr.Zero);
                return command;
            }
            finally { DestroyMenu(menu); }
        }
        public void Dispose() { Remove(); if (icon != null) { icon.Dispose(); icon = null; } }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NotifyData
        {
            public int cbSize; public IntPtr hwnd; public uint id, flags, callback; public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string tip;
            public uint state, stateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string info;
            public uint timeout;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string infoTitle;
            public uint infoFlags; public Guid guid; public IntPtr balloonIcon;
        }
        [StructLayout(LayoutKind.Sequential)] private struct Point { public int x, y; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint action, ref NotifyData data);
        [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr menu, uint flags, IntPtr id, string text);
        [DllImport("user32.dll")] private static extern int TrackPopupMenu(IntPtr menu, uint flags, int x, int y, int reserved, IntPtr hwnd, IntPtr rect);
        [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    }
}
