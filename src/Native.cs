using System;
using System.Runtime.InteropServices;

namespace ClipboardPlusPlus
{
    internal static class Native
    {
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool AddClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] internal static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] internal static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool AllowSetForegroundWindow(uint processId);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
        [DllImport("user32.dll")] internal static extern uint RegisterWindowMessage(string message);
        [DllImport("user32.dll")] internal static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wparam, IntPtr lparam);
        [DllImport("user32.dll")] internal static extern bool EnumWindows(EnumWindowProc callback, IntPtr param);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder text, int count);
        internal delegate bool EnumWindowProc(IntPtr hwnd, IntPtr param);
        internal const int WM_CLIPBOARDUPDATE = 0x031D;
        internal const int WM_HOTKEY = 0x0312;
        internal const int HotkeyId = 7201;
        internal static readonly uint ShowMessage = RegisterWindowMessage("ClipboardPlusPlus.Show.v1");
        internal static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
        [StructLayout(LayoutKind.Sequential)] internal struct Point { internal int X, Y; }
        [StructLayout(LayoutKind.Sequential)] internal struct Rect { internal int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] internal struct MonitorInfo { internal int Size; internal Rect Monitor, Work; internal uint Flags; }
        [StructLayout(LayoutKind.Sequential)] private struct MinMaxInfo { internal Point Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
        [DllImport("user32.dll")] internal static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] internal static extern IntPtr MonitorFromRect(ref Rect rect, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] internal static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        internal static IntPtr MaximizeToWorkArea(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam, ref bool handled)
        {
            // Transparent WPF windows otherwise maximize beyond the monitor's work area.
            if (message == 0x0024) // WM_GETMINMAXINFO
            {
                var monitor = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
                if (GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref monitor)) // MONITOR_DEFAULTTONEAREST
                {
                    var limits = (MinMaxInfo)Marshal.PtrToStructure(lparam, typeof(MinMaxInfo));
                    limits.MaxPosition.X = monitor.Work.Left - monitor.Monitor.Left;
                    limits.MaxPosition.Y = monitor.Work.Top - monitor.Monitor.Top;
                    limits.MaxSize.X = monitor.Work.Right - monitor.Work.Left;
                    limits.MaxSize.Y = monitor.Work.Bottom - monitor.Work.Top;
                    Marshal.StructureToPtr(limits, lparam, false);
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }
        internal static bool RequestForegroundShow(IntPtr hwnd, IntPtr previous)
        {
            if (hwnd == IntPtr.Zero) return false;
            uint processId;
            GetWindowThreadProcessId(hwnd, out processId);
            // A posted wake-up is not input and does not grant foreground rights.
            // Transfer permission while this newly launched instance has it.
            if (processId != 0) AllowSetForegroundWindow(processId);
            return PostMessage(hwnd, ShowMessage, previous, IntPtr.Zero);
        }
        internal static void ActivateExisting()
        {
            EnumWindows(delegate(IntPtr hwnd, IntPtr unused)
            {
                var title = new System.Text.StringBuilder(256); GetWindowText(hwnd, title, title.Capacity);
                if (title.ToString() == "Clipboard++") { RequestForegroundShow(hwnd, IntPtr.Zero); return false; }
                return true;
            }, IntPtr.Zero);
        }
    }
}
