using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    internal static class AgentIntegrationTest
    {
        private static void Assert(bool ok, string name, StringBuilder report) { if (!ok) throw new Exception(name); report.AppendLine("PASS " + name); }
        private static bool Wait(Func<bool> ready, int seconds)
        {
            var watch = Stopwatch.StartNew(); while (watch.Elapsed.TotalSeconds < seconds) { if (ready()) return true; Thread.Sleep(50); } return false;
        }
        private static bool Saved(Store store, string root, Func<AppState, bool> matches)
        {
            try { return StageProcessor.Files(root).Length == 0 && matches(store.Load()); }
            catch (IOException) { return false; }
        }

        private static byte[] Png(BitmapSource bitmap)
        {
            using (var stream = new MemoryStream())
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                encoder.Save(stream);
                return stream.ToArray();
            }
        }

        internal static void WriteStage(string root, uint kind, byte[] bytes, int index)
        {
            string pending = Path.Combine(root, "pending"); Directory.CreateDirectory(pending);
            using (var file = File.Create(Path.Combine(pending, DateTime.UtcNow.AddSeconds(index).ToFileTimeUtc().ToString("x16") + "-test.clip"))) using (var writer = new BinaryWriter(file))
            { writer.Write(0x32505043U); writer.Write(kind); writer.Write(DateTime.UtcNow.ToFileTimeUtc()); writer.Write((uint)bytes.Length); writer.Write(bytes); }
        }
        internal static int Run(string root)
        {
            Directory.CreateDirectory(root); var report = new StringBuilder(); Process agent = null; IntPtr window = IntPtr.Zero;
            try
            {
                if (AgentBridge.Handle != IntPtr.Zero) throw new Exception("已有原生后台在运行，请退出该实例后再运行隔离测试。");
                var store = new Store(root); var state = new AppState();
                for (int i = 0; i < 500; i++) state.Entries.Add(new ClipEntry { Id = "existing-" + i, Kind = "Text", Text = "原有历史 " + i, CopiedAt = DateTime.Now.AddMinutes(-i - 1), Bytes = 64, Favorite = i == 499 });
                store.Save(state);
                new HotkeySettings { Modifiers = 3, Key = 0x86 }.Save(root);
                var executable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ClipboardAgent.exe");
                agent = Process.Start(new ProcessStartInfo(executable, "--minimized --data-dir \"" + root + "\"") { UseShellExecute = false, CreateNoWindow = true });
                Assert(Wait(() => AgentBridge.Handle != IntPtr.Zero, 5), "原生后台启动", report);
                Assert((AgentBridge.State & 3) == 3, "系统监听和自定义快捷键注册", report);
                Thread.Sleep(500); agent.Refresh(); report.AppendLine("Resident working-set bytes before UI: " + agent.WorkingSet64); report.AppendLine("Resident private bytes: " + agent.PrivateMemorySize64);
                Assert(agent.WorkingSet64 < 20 * 1048576, "500 条已存历史，后台工作集低于 20 MiB", report);
                Assert(AgentBridge.TryHotkey(6, 0x85), "原生快捷键改绑 Ctrl+Shift+F22", report);
                Assert(!AgentBridge.TryHotkey(0, 0x41) && (AgentBridge.State & 2) != 0, "无修饰键的快捷键被拒绝并保留原绑定", report);
                Native.RegisterHotKey(IntPtr.Zero, 9876, 3 | 0x4000, 0x84);
                try { Assert(!AgentBridge.TryHotkey(3, 0x84) && (AgentBridge.State & 2) != 0, "快捷键占用冲突时回滚原绑定", report); }
                finally { Native.UnregisterHotKey(IntPtr.Zero, 9876); }
                Assert(AgentBridge.TryHotkey(3, 0x86), "恢复自定义快捷键", report);
                new HotkeySettings { Modifiers = 3, Key = 0x86, Paused = true }.Save(root); AgentBridge.Command(AgentBridge.Reload, IntPtr.Zero, IntPtr.Zero);
                Assert((AgentBridge.State & 4) != 0, "原生后台同步暂停设置", report);
                new HotkeySettings { Modifiers = 3, Key = 0x86 }.Save(root); AgentBridge.Command(AgentBridge.Reload, IntPtr.Zero, IntPtr.Zero);
                new HotkeySettings { Modifiers = 3, Key = 0x86, MaxItems = 150 }.Save(root); AgentBridge.Command(AgentBridge.Reload, IntPtr.Zero, IntPtr.Zero);
                for (int i = 0; i < 165; i++) WriteStage(root, 1, Encoding.Unicode.GetBytes("容量测试 " + i), i);
                AgentBridge.Command(AgentBridge.Stages, IntPtr.Zero, IntPtr.Zero);
                Assert(Wait(() => Saved(store, root, history => history.Entries.Count == 150
                    && history.Entries.Any(e => e.Text == "容量测试 164")
                    && !history.Entries.Any(e => e.Text == "容量测试 0")
                    && history.Entries.Any(e => e.Id == "existing-499" && e.Favorite)), 15)
                    && AgentBridge.UiPid == 0, "主界面关闭时跨批次整理，遵守容量限制并保留收藏", report);
                new HotkeySettings { Modifiers = 3, Key = 0x86 }.Save(root); AgentBridge.Command(AgentBridge.Reload, IntPtr.Zero, IntPtr.Zero);
                WriteStage(root, 1, Encoding.Unicode.GetBytes("队列测试文本"), 1);
                var testFile = Path.Combine(root, "文件复制测试.txt"); File.WriteAllText(testFile, "fixture");
                WriteStage(root, 2, Encoding.Unicode.GetBytes(testFile + "\0\0"), 2);
                var bitmap = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0,0,0,0, 20,80,30,255, 10,20,30,255, 0,0,0,0 }, 8); bitmap.Freeze();
                WriteStage(root, 4, Png(bitmap), 3);
                AgentBridge.Command(AgentBridge.Stages, IntPtr.Zero, IntPtr.Zero);
                Assert(Wait(() => Saved(store, root, history => history.Entries.Count == 153
                    && history.Entries.Any(e => e.Text == "队列测试文本")
                    && history.Entries.Any(e => e.Kind == "File")
                    && history.Entries.Any(e => e.Kind == "Image" && File.Exists(Store.Resolve(e.ThumbnailFile)))), 10)
                    && AgentBridge.UiPid == 0, "托盘后台保存文本、文件、PNG 与缩略图，成功后删除暂存", report);
                Assert(Wait(() => AgentBridge.StageWorkerPid == 0, 5), "整理完成后工作进程退出", report);

                const int width = 1440, height = 900;
                var pixels = new byte[width * height * 4];
                new Random(7).NextBytes(pixels);
                var large = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
                WriteStage(root, 4, Png(large), 0);
                for (int i = 1; i <= 10; i++) WriteStage(root, 1, Encoding.Unicode.GetBytes("交接记录 " + i), i);
                AgentBridge.Command(AgentBridge.Stages, IntPtr.Zero, IntPtr.Zero);
                Assert(Wait(() => AgentBridge.StageWorkerPid > 0, 5), "检测到已启动的后台批次", report);
                Native.PostMessage(AgentBridge.Handle, Native.ShowMessage, IntPtr.Zero, IntPtr.Zero);
                Assert(Wait(() => AgentBridge.Editor != IntPtr.Zero, 5) && AgentBridge.StageWorkerPid == 0, "整理期间唤出，工作进程交接后打开主界面", report);
                int uiPid = AgentBridge.UiPid;
                Assert(Wait(() => Saved(store, root, history => history.Entries.Count == 164
                    && history.Entries.Any(e => e.Width == width && e.Height == height)
                    && history.Entries.Count(e => e.Kind == "Text" && e.Text.StartsWith("交接记录 ")) == 10), 15),
                    "交接时的图片和文本完整保存", report);
                Native.EnumWindows(delegate(IntPtr handle, IntPtr unused) { var title = new StringBuilder(256); Native.GetWindowText(handle, title, title.Capacity); if (title.ToString() == "Clipboard++") { window = handle; return false; } return true; }, IntPtr.Zero);
                Assert(window != IntPtr.Zero, "找到已打开的主界面", report);
                Native.PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
                Assert(Wait(() => AgentBridge.UiPid == 0, 10), "关闭主界面后 WPF 进程退出", report);
                Assert(Wait(() => { try { Process.GetProcessById(uiPid); return false; } catch (ArgumentException) { return true; } }, 3), "操作系统已回收界面进程", report);
                WriteStage(root, 1, Encoding.Unicode.GetBytes("关闭后继续整理"), 20);
                AgentBridge.Command(AgentBridge.Stages, IntPtr.Zero, IntPtr.Zero);
                Assert(Wait(() => Saved(store, root, history => history.Entries.Any(e => e.Text == "关闭后继续整理")), 10)
                    && AgentBridge.UiPid == 0, "主界面关闭后自动恢复托盘整理", report);
                Assert(Wait(() => AgentBridge.StageWorkerPid == 0, 5), "托盘空闲时无整理进程", report);
                Thread.Sleep(400); agent.Refresh(); report.AppendLine("Resident working-set bytes after UI closed: " + agent.WorkingSet64);
                Assert(agent.WorkingSet64 < 20 * 1048576, "关闭主界面后后台总工作集低于 20 MiB", report);
                for (int i = 0; i < 3; i++)
                {
                    Native.PostMessage(AgentBridge.Handle, Native.ShowMessage, IntPtr.Zero, IntPtr.Zero);
                    Assert(Wait(() => AgentBridge.Editor != IntPtr.Zero, 5), "重复打开主界面 " + (i + 1), report);
                    Native.PostMessage(AgentBridge.Editor, 0x0010, IntPtr.Zero, IntPtr.Zero);
                    Assert(Wait(() => AgentBridge.UiPid == 0, 8), "重复关闭回收界面进程 " + (i + 1), report);
                }
                agent.Refresh(); report.AppendLine("Resident working-set bytes after 3 more UI cycles: " + agent.WorkingSet64);
                Assert(store.Load().Entries.Count == 165 && store.Load().Entries.Any(e => e.Text == "队列测试文本"), "快速关闭主界面后原有历史与新记录仍完整", report);
                Assert(agent.WorkingSet64 < 20 * 1048576, "多次打开关闭后仍低于 20 MiB", report);
                var cpu = agent.TotalProcessorTime; Thread.Sleep(2000); agent.Refresh(); report.AppendLine("Idle CPU delta ms / 2000 ms: " + (agent.TotalProcessorTime - cpu).TotalMilliseconds.ToString("0.00"));
                AgentBridge.Notify(AgentBridge.Stop); Assert(agent.WaitForExit(5000), "托盘退出控制停止原生后台", report);
                File.WriteAllText(Path.Combine(root, "agent-test-results.txt"), report.ToString(), Encoding.UTF8); return 0;
            }
            catch (Exception ex) { report.AppendLine("FAIL " + ex); File.WriteAllText(Path.Combine(root, "agent-test-results.txt"), report.ToString(), Encoding.UTF8); return 1; }
            finally { if (agent != null) { if (!agent.HasExited) { AgentBridge.Notify(AgentBridge.Stop); if (!agent.WaitForExit(5000)) agent.Kill(); } agent.Dispose(); } }
        }
    }
}
