using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace ClipboardPlusPlus
{
    internal static class AgentBridge
    {
        internal const int Attach = 0x800A, Detach = 0x800B, Rebind = 0x800C, Reload = 0x800D, Stop = 0x800E, Stages = 0x800F;
        internal const int Query = 0x8010;
        internal static int UiPid { get { var handle = Handle; return handle == IntPtr.Zero ? 0 : SendMessage(handle, Query + 1, IntPtr.Zero, IntPtr.Zero).ToInt32(); } }
        internal static int StageWorkerPid { get { var handle = Handle; return handle == IntPtr.Zero ? 0 : SendMessage(handle, Query + 3, IntPtr.Zero, IntPtr.Zero).ToInt32(); } }
        internal static IntPtr Editor { get { var handle = Handle; return handle == IntPtr.Zero ? IntPtr.Zero : SendMessage(handle, Query + 2, IntPtr.Zero, IntPtr.Zero); } }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string caption);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wp, IntPtr lp);
        internal static IntPtr Handle { get { return FindWindow("ClipboardPlusPlus.Monitor", null); } }
        internal static bool Command(int message, IntPtr wp, IntPtr lp) { var handle = Handle; return handle != IntPtr.Zero && SendMessage(handle, message, wp, lp) != IntPtr.Zero; }
        internal static int State { get { var handle = Handle; return handle == IntPtr.Zero ? 0 : SendMessage(handle, Query, IntPtr.Zero, IntPtr.Zero).ToInt32(); } }
        internal static void Notify(int message) { var handle = Handle; if (handle != IntPtr.Zero) Native.PostMessage(handle, (uint)message, IntPtr.Zero, IntPtr.Zero); }
        internal static bool TryHotkey(uint modifiers, uint key) { return Command(Rebind, new IntPtr(modifiers), new IntPtr(key)); }
        internal static int Launch(string root, bool minimized)
        {
            var existing = Handle;
            if (existing != IntPtr.Zero)
            {
                if (!minimized) Native.RequestForegroundShow(existing, Native.GetForegroundWindow());
                return 0;
            }
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ClipboardAgent.exe");
            if (!File.Exists(path)) throw new FileNotFoundException("缺少 ClipboardAgent.exe，请保留完整便携文件夹。");
            Directory.CreateDirectory(root); Directory.CreateDirectory(Path.Combine(root, "pending"));
            if (!File.Exists(Path.Combine(root, "agent.ini")))
            {
                var old = new Store(root).Load(); new HotkeySettings { Paused = old.Paused, MaxItems = old.MaxItems, MaxMegabytes = old.MaxMegabytes }.Save(root);
            }
            Process.Start(new ProcessStartInfo(path, "--data-dir \"" + root + "\"" + (minimized ? " --minimized" : "")) { UseShellExecute = false, CreateNoWindow = true });
            return 0;
        }
    }
}
