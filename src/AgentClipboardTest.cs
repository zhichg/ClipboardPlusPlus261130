using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    // Exercises the native agent's real clipboard path without touching the user's clipboard: the agent and a
    // helper process run inside a private window station, and every window station has its own clipboard.
    internal static class AgentClipboardTest
    {
        private const string ReportName = "agent-clipboard-test-results.txt", HelperReportName = "agent-clipboard-helper.txt";
        private const string ImagesName = "agent-clipboard-images.txt", AgentPidName = "agent.pid", FixtureName = "fixture.png";
        private const uint UnicodeText = 13, DibFormat = 8;
        // 3 × 2 test image as RGB, row-major from the top: red, green, blue / white, black, gray.
        private static readonly byte[][] Colors = { new byte[] { 255, 0, 0 }, new byte[] { 0, 255, 0 }, new byte[] { 0, 0, 255 }, new byte[] { 255, 255, 255 }, new byte[] { 0, 0, 0 }, new byte[] { 128, 128, 128 } };

        internal static int Run(string root)
        {
            Directory.CreateDirectory(root);
            var report = new StringBuilder(); IntPtr original = IntPtr.Zero, station = IntPtr.Zero, desktop = IntPtr.Zero;
            try
            {
                foreach (var name in new[] { ReportName, HelperReportName, ImagesName, AgentPidName, FixtureName }) { var path = Path.Combine(root, name); if (File.Exists(path)) File.Delete(path); }
                if (AgentBridge.Handle != IntPtr.Zero || MutexExists(@"Local\ClipboardPlusPlus.Native.v2")) throw new Exception("已有原生后台在运行，请退出该实例后再运行隔离测试。");
                File.WriteAllBytes(Path.Combine(root, FixtureName), FixturePng());
                uint userClipboard = Native.GetClipboardSequenceNumber();
                // A normal user may not name a window station; a null name gives one per logon session
                // (as browser sandboxes use). Its clipboard is still separate from the interactive WinSta0.
                original = GetProcessWindowStation();
                station = CreateWindowStation(null, 0, 0x37F, IntPtr.Zero); // WINSTA_ALL_ACCESS
                if (station == IntPtr.Zero) throw new Exception("无法创建隔离窗口站（错误 " + Marshal.GetLastWin32Error() + "）");
                string stationName = ObjectName(station), desktopName = "ClipboardPlusPlusTest" + Process.GetCurrentProcess().Id;
                if (!SetProcessWindowStation(station)) throw new Exception("无法切换到隔离窗口站（错误 " + Marshal.GetLastWin32Error() + "）");
                try { desktop = CreateDesktop(desktopName, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero); } // GENERIC_ALL
                finally { SetProcessWindowStation(original); }
                if (desktop == IntPtr.Zero) throw new Exception("无法创建隔离桌面（错误 " + Marshal.GetLastWin32Error() + "）");
                report.AppendLine("INFO 隔离窗口站 " + stationName + "\\" + desktopName);
                string exe = typeof(AgentClipboardTest).Assembly.Location;
                uint code = RunOnDesktop(exe, "--agent-clipboard-helper --data-dir \"" + root + "\"", stationName + "\\" + desktopName, root, 180000);
                var helperReport = Path.Combine(root, HelperReportName);
                if (File.Exists(helperReport)) report.Append(File.ReadAllText(helperReport, Encoding.UTF8));
                Assert(code == 0, "隔离窗口站中的剪贴板测试完成（退出码 " + code + "）", report);
                VerifyImages(root, report);
                Assert(Native.GetClipboardSequenceNumber() == userClipboard, "测试期间用户剪贴板未被修改", report);
                File.WriteAllText(Path.Combine(root, ReportName), report.ToString(), Encoding.UTF8); return 0;
            }
            catch (Exception ex) { report.AppendLine("FAIL " + ex.Message); File.WriteAllText(Path.Combine(root, ReportName), report.ToString(), Encoding.UTF8); return 1; }
            finally
            {
                if (desktop != IntPtr.Zero) CloseDesktop(desktop);
                if (station != IntPtr.Zero) CloseWindowStation(station);
            }
        }

        // Runs inside the private window station without showing a UI.
        internal static int Helper(string root)
        {
            var report = new StringBuilder(); var images = new StringBuilder(); Process agent = null; IntPtr owner = IntPtr.Zero;
            try
            {
                string pending = Path.Combine(root, "pending"); Directory.CreateDirectory(pending);
                foreach (var file in Directory.GetFiles(pending)) File.Delete(file);
                new HotkeySettings { Modifiers = 3, Key = 0x86 }.Save(root);
                owner = CreateWindowEx(0, "STATIC", "", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); // HWND_MESSAGE
                Assert(owner != IntPtr.Zero, "隔离桌面中创建剪贴板所有者窗口", report);
                agent = Process.Start(new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ClipboardAgent.exe"), "--minimized --data-dir \"" + root + "\"") { UseShellExecute = false, CreateNoWindow = true });
                File.WriteAllText(Path.Combine(root, AgentPidName), agent.Id.ToString());
                Assert(Wait(() => AgentBridge.Handle != IntPtr.Zero, 5) && (AgentBridge.State & 1) != 0, "隔离窗口站中的后台已注册剪贴板监听", report);
                VerifyHistoryCopies(owner, root, report);
                // Claim the pending queue as an editor would so raw stage files stay available for codec assertions.
                Assert(AgentBridge.Command(AgentBridge.Attach, owner, IntPtr.Zero), "隔离测试接管原始暂存以检查格式", report);

                Expect(owner, pending, report, "普通文本照常记录", 1, 1, Text("普通文本"));
                Expect(owner, pending, report, "带 ExcludeClipboardContentFromMonitorProcessing 的文本不记录", 0, 0, Text("隐私一"), Marker("ExcludeClipboardContentFromMonitorProcessing", new byte[] { 0 }));
                Expect(owner, pending, report, "带 Clipboard Viewer Ignore 的文本不记录", 0, 0, Text("隐私二"), Marker("Clipboard Viewer Ignore", new byte[] { 0 }));
                Expect(owner, pending, report, "CanIncludeInClipboardHistory = 0 的文本不记录", 0, 0, Text("隐私三"), Marker("CanIncludeInClipboardHistory", BitConverter.GetBytes(0u)));
                Expect(owner, pending, report, "CanIncludeInClipboardHistory = 1 的文本照常记录", 1, 1, Text("允许记录"), Marker("CanIncludeInClipboardHistory", BitConverter.GetBytes(1u)));
                Expect(owner, pending, report, "本程序写回的内容不重复记录", 0, 0, Text("内部复制"), Marker("ClipboardPlusPlus.Internal", BitConverter.GetBytes(1)));
                Expect(owner, pending, report, "带排除标记的图片不启动采集", 0, 0, Bitmap(TestDib(32)), Marker("ExcludeClipboardContentFromMonitorProcessing", new byte[] { 0 }));
                Expect(owner, pending, report, "CanIncludeInClipboardHistory = 0 的图片不记录", 0, 0, Bitmap(TestDib(32)), Marker("CanIncludeInClipboardHistory", BitConverter.GetBytes(0u)));
                foreach (int bits in new[] { 32, 24, 8 })
                {
                    var staged = Expect(owner, pending, report, bits + " 位 DIB 在采集进程中转为 PNG 暂存", 1, 4, Bitmap(TestDib(bits)));
                    if (staged.Length == 1) images.AppendLine((bits == 8 ? "indexed8" : "rgb" + bits) + "=" + staged[0]);
                }
                var png = Expect(owner, pending, report, "来源自带的 PNG 格式按原样暂存", 1, 4, new KeyValuePair<uint, byte[]>(NativeFileClipboard.RegisterClipboardFormat("PNG"), File.ReadAllBytes(Path.Combine(root, FixtureName))));
                if (png.Length == 1) images.AppendLine("png=" + png[0]);
                var large = ScreenshotDib(1920, 1080); var watch = Stopwatch.StartNew();
                var screenshot = Expect(owner, pending, report, "1920×1080 截图类 DIB 转为 PNG 暂存", 1, 4, Bitmap(large));
                if (screenshot.Length == 1)
                    report.AppendLine("INFO 1920×1080 DIB " + (large.Length / 1048576.0).ToString("0.0") + " MB → PNG 暂存 " + (new FileInfo(screenshot[0]).Length / 1024.0).ToString("0") + " KB，复制到暂存落盘约 " + watch.ElapsedMilliseconds + " ms（含采集进程启动）");

                AgentBridge.Notify(AgentBridge.Stop);
                Assert(agent.WaitForExit(5000), "隔离窗口站中的后台按指令退出", report);
            }
            catch (Exception ex) { report.AppendLine("FAIL " + ex.Message); }
            finally
            {
                if (agent != null) { try { if (!agent.HasExited) agent.Kill(); } catch (InvalidOperationException) { } agent.Dispose(); }
                if (owner != IntPtr.Zero) DestroyWindow(owner);
                File.WriteAllText(Path.Combine(root, ImagesName), images.ToString(), Encoding.UTF8);
                File.WriteAllText(Path.Combine(root, HelperReportName), report.ToString(), Encoding.UTF8);
            }
            return report.ToString().Contains("FAIL ") ? 1 : 0;
        }

        private static void VerifyHistoryCopies(IntPtr owner, string root, StringBuilder report)
        {
            const string value = "从历史复制\r\n第二行 😀";
            using (var locked = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            {
                var blocker = Task.Run(delegate
                {
                    if (!NativeFileClipboard.OpenClipboard(IntPtr.Zero)) throw new Exception("无法占用隔离剪贴板");
                    try { locked.Set(); release.Wait(); }
                    finally { NativeFileClipboard.CloseClipboard(); }
                });
                try
                {
                    Assert(locked.Wait(2000), "另一线程占用隔离剪贴板", report);
                    Assert(!RunWriter(() => ClipboardWriter.WriteText(owner, value, CancellationToken.None)), "持续占用时复制在有限时间内返回", report);
                    using (var timer = new Timer(delegate { release.Set(); }, null, 150, Timeout.Infinite))
                        Assert(RunWriter(() => ClipboardWriter.WriteText(owner, value, CancellationToken.None)), "短暂占用释放后自动完成复制", report);
                }
                finally { release.Set(); blocker.GetAwaiter().GetResult(); }
            }
            Assert(NativeFileClipboard.OpenClipboard(owner), "读取从历史复制的内容", report);
            try
            {
                var text = NativeFileClipboard.GetClipboardData(UnicodeText);
                var pointer = NativeFileClipboard.GlobalLock(text);
                try { Assert(pointer != IntPtr.Zero && Marshal.PtrToStringUni(pointer) == value, "复制的 Unicode 文本、换行和表情完整", report); }
                finally { if (pointer != IntPtr.Zero) NativeFileClipboard.GlobalUnlock(text); }
                Assert(NativeFileClipboard.GetClipboardData(NativeFileClipboard.RegisterClipboardFormat(ClipboardWriter.InternalFormat)) != IntPtr.Zero, "写入历史去重标记", report);
            }
            finally { NativeFileClipboard.CloseClipboard(); }

            string image = Path.Combine(root, FixtureName);
            Assert(RunWriter(() => ClipboardWriter.WriteImage(owner, image, CancellationToken.None)), "复制历史图片成功", report);
            var bitmap = System.Windows.Clipboard.GetImage(); string alpha;
            Assert(bitmap != null && bitmap.PixelWidth == 3 && bitmap.PixelHeight == 2 && MatchesColors(bitmap, out alpha), "系统位图可粘贴且尺寸、颜色正确", report);
            var png = System.Windows.Clipboard.GetData("PNG") as Stream;
            using (png)
            using (var readback = new MemoryStream())
            {
                Assert(png != null, "图片支持 PNG 粘贴", report);
                png.CopyTo(readback);
                Assert(readback.ToArray().SequenceEqual(File.ReadAllBytes(image)), "PNG 字节原样保留", report);
            }

            var temporaryOwner = CreateWindowEx(0, "STATIC", "", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            Assert(temporaryOwner != IntPtr.Zero, "创建复制后立即关闭的窗口", report);
            try
            {
                Assert(RunWriter(() => ClipboardWriter.WriteFiles(temporaryOwner, new[] { image, root }, CancellationToken.None)), "复制历史文件和文件夹成功", report);
            }
            finally { DestroyWindow(temporaryOwner); }
            var files = System.Windows.Clipboard.GetFileDropList();
            Assert(files.Cast<string>().SequenceEqual(new[] { image, root }), "关闭复制窗口后系统仍可读取文件和文件夹路径", report);
            Assert(Directory.GetFiles(Path.Combine(root, "pending"), "*.clip").Length == 0, "后台不重复记录从历史复制的内容", report);
        }

        private static bool RunWriter(Func<bool> write)
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            var frame = new DispatcherFrame();
            var task = Task.Run(write);
            task.ContinueWith(_ => dispatcher.BeginInvoke(new Action(() => frame.Continue = false)));
            Dispatcher.PushFrame(frame);
            return task.GetAwaiter().GetResult();
        }

        private static string[] Expect(IntPtr owner, string pending, StringBuilder report, string name, int count, uint kind, params KeyValuePair<uint, byte[]>[] formats)
        {
            WaitForReaders();
            var before = new HashSet<string>(Directory.GetFiles(pending, "*.clip"), StringComparer.OrdinalIgnoreCase);
            SetClipboard(owner, formats);
            string[] fresh = new string[0];
            if (count == 0) Thread.Sleep(1500);
            else Wait(() => (fresh = Added(pending, before)).Length >= count, 15);
            WaitForReaders(); fresh = Added(pending, before);
            bool ok = fresh.Length == count && fresh.All(path => StageKind(path) == kind);
            report.AppendLine((ok ? "PASS " : "FAIL ") + name + (ok ? "" : "（新增 " + fresh.Length + " 条，类型 " + string.Join(",", fresh.Select(path => StageKind(path).ToString()).ToArray()) + "）"));
            return fresh;
        }
        private static string[] Added(string pending, HashSet<string> before)
        {
            return Directory.GetFiles(pending, "*.clip").Where(path => !before.Contains(path)).OrderBy(path => path, StringComparer.Ordinal).ToArray();
        }
        // The resident agent starts a short-lived reader per image; wait until only the resident one remains.
        private static void WaitForReaders()
        {
            Wait(delegate { var running = Process.GetProcessesByName("ClipboardAgent"); foreach (var process in running) process.Dispose(); return running.Length <= 1; }, 15);
        }
        private static uint StageKind(string path)
        {
            using (var reader = new BinaryReader(File.OpenRead(path))) return reader.ReadUInt32() == 0x32505043 ? reader.ReadUInt32() : 0;
        }
        private static void SetClipboard(IntPtr owner, KeyValuePair<uint, byte[]>[] formats)
        {
            bool opened = false;
            for (int attempt = 0; attempt < 40 && !opened; attempt++) { opened = NativeFileClipboard.OpenClipboard(owner); if (!opened) Thread.Sleep(25); }
            if (!opened) throw new Exception("无法打开隔离剪贴板");
            try
            {
                if (!NativeFileClipboard.EmptyClipboard()) throw new Exception("无法清空隔离剪贴板");
                foreach (var format in formats)
                {
                    var memory = NativeFileClipboard.Allocate(format.Value);
                    if (NativeFileClipboard.SetClipboardData(format.Key, memory) == IntPtr.Zero) { GlobalFree(memory); throw new Exception("无法写入隔离剪贴板格式 " + format.Key); }
                }
            }
            finally { NativeFileClipboard.CloseClipboard(); }
        }
        private static KeyValuePair<uint, byte[]> Text(string value) { return new KeyValuePair<uint, byte[]>(UnicodeText, Encoding.Unicode.GetBytes(value + "\0")); }
        private static KeyValuePair<uint, byte[]> Marker(string name, byte[] value) { return new KeyValuePair<uint, byte[]>(NativeFileClipboard.RegisterClipboardFormat(name), value); }
        private static KeyValuePair<uint, byte[]> Bitmap(byte[] dib) { return new KeyValuePair<uint, byte[]>(DibFormat, dib); }

        // Bottom-up BI_RGB DIB of the 3 × 2 test colors; 8-bit uses a 256-entry palette.
        private static byte[] TestDib(int bits)
        {
            int stride = (3 * bits + 31) / 32 * 4;
            var pixels = new byte[stride * 2]; var palette = new byte[bits == 8 ? 256 * 4 : 0];
            for (int index = 0; index < Colors.Length; index++)
            {
                int x = index % 3, row = (1 - index / 3) * stride;
                if (bits == 8) { pixels[row + x] = (byte)index; palette[index * 4] = Colors[index][2]; palette[index * 4 + 1] = Colors[index][1]; palette[index * 4 + 2] = Colors[index][0]; }
                else { int at = row + x * bits / 8; pixels[at] = Colors[index][2]; pixels[at + 1] = Colors[index][1]; pixels[at + 2] = Colors[index][0]; }
            }
            return Join(Header(3, 2, bits, pixels.Length), palette, pixels);
        }
        // Flat UI regions plus noisy "text" rows; noise compresses worse than real glyphs, so the ratio is conservative.
        private static byte[] ScreenshotDib(int width, int height)
        {
            int stride = width * 4; var pixels = new byte[stride * height]; var random = new Random(7);
            for (int y = 0; y < height; y++)
            {
                bool textRow = y > 120 && y % 24 >= 6 && y % 24 < 18;
                for (int x = 0; x < width; x++)
                {
                    byte value = y < 48 ? (byte)0xE4 : x < 260 ? (byte)0xFA : textRow && x % 300 < 240 && random.Next(3) == 0 ? (byte)0x35 : (byte)0xF3;
                    int at = (height - 1 - y) * stride + x * 4; pixels[at] = value; pixels[at + 1] = value; pixels[at + 2] = value;
                }
            }
            return Join(Header(width, height, 32, pixels.Length), pixels);
        }
        private static byte[] Header(int width, int height, int bits, int imageBytes)
        {
            var header = new byte[40];
            Buffer.BlockCopy(BitConverter.GetBytes(40), 0, header, 0, 4); Buffer.BlockCopy(BitConverter.GetBytes(width), 0, header, 4, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(height), 0, header, 8, 4); Buffer.BlockCopy(BitConverter.GetBytes((short)1), 0, header, 12, 2);
            Buffer.BlockCopy(BitConverter.GetBytes((short)bits), 0, header, 14, 2); Buffer.BlockCopy(BitConverter.GetBytes(imageBytes), 0, header, 20, 4);
            return header;
        }
        private static byte[] Join(params byte[][] parts)
        {
            var result = new byte[parts.Sum(part => part.Length)]; int offset = 0;
            foreach (var part in parts) { Buffer.BlockCopy(part, 0, result, offset, part.Length); offset += part.Length; }
            return result;
        }
        private static byte[] FixturePng()
        {
            var pixels = new byte[3 * 2 * 4];
            for (int index = 0; index < Colors.Length; index++) { pixels[index * 4] = Colors[index][2]; pixels[index * 4 + 1] = Colors[index][1]; pixels[index * 4 + 2] = Colors[index][0]; pixels[index * 4 + 3] = 255; }
            var bitmap = BitmapSource.Create(3, 2, 96, 96, PixelFormats.Bgra32, null, pixels, 12); bitmap.Freeze();
            using (var stream = new MemoryStream()) { var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); encoder.Save(stream); return stream.ToArray(); }
        }
        // Runs on the normal desktop: the UI's own stage reader must accept every staged image with exact colors.
        private static void VerifyImages(string root, StringBuilder report)
        {
            var staged = File.ReadAllLines(Path.Combine(root, ImagesName), Encoding.UTF8).Select(line => line.Split(new[] { '=' }, 2)).Where(parts => parts.Length == 2).ToDictionary(parts => parts[0], parts => parts[1]);
            new Store(root);
            foreach (var name in new[] { "rgb32", "rgb24", "indexed8", "png" })
            {
                string path; bool ok = staged.TryGetValue(name, out path) && File.Exists(path); string alpha = "";
                if (ok)
                {
                    var payload = StageProcessor.Read(path);
                    ok = payload.Kind == "Image" && payload.Image.PixelWidth == 3 && payload.Image.PixelHeight == 2 && MatchesColors(payload.Image, out alpha);
                    if (ok) { var entry = ClipboardService.Materialize(payload); ok = entry.Width == 3 && entry.Height == 2 && File.Exists(Store.Resolve(entry.ImageFile)); ClipboardService.DiscardImages(entry); }
                }
                Assert(ok, "界面读取 " + name + " 暂存并保持像素颜色", report);
                report.AppendLine("INFO " + name + " 解码格式 " + (ok ? StageProcessor.Read(path).Image.Format.ToString() : "-") + "，透明度 " + alpha);
            }
        }
        private static bool MatchesColors(BitmapSource image, out string alpha)
        {
            var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0); var pixels = new byte[3 * 2 * 4]; converted.CopyPixels(pixels, 12, 0);
            alpha = string.Join("/", Enumerable.Range(0, 6).Select(index => pixels[index * 4 + 3].ToString()).ToArray());
            for (int index = 0; index < Colors.Length; index++)
                if (pixels[index * 4 + 2] != Colors[index][0] || pixels[index * 4 + 1] != Colors[index][1] || pixels[index * 4] != Colors[index][2]) return false;
            return true;
        }

        private static uint RunOnDesktop(string exe, string arguments, string desktop, string root, uint timeout)
        {
            var startup = new StartupInfo { cb = Marshal.SizeOf(typeof(StartupInfo)), lpDesktop = desktop };
            ProcessInformation information;
            if (!CreateProcess(exe, new StringBuilder("\"" + exe + "\" " + arguments), IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, Path.GetDirectoryName(exe), ref startup, out information))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "无法在隔离桌面启动测试进程");
            CloseHandle(information.hThread);
            try
            {
                bool finished = WaitForSingleObject(information.hProcess, timeout) == 0;
                if (!finished) TerminateProcess(information.hProcess, 2);
                KillAgent(root);
                if (!finished) throw new TimeoutException("隔离测试进程超时");
                uint code; GetExitCodeProcess(information.hProcess, out code); return code;
            }
            finally { CloseHandle(information.hProcess); }
        }
        // Never leave a test agent behind: it would hold the real agent's single-instance mutex.
        private static void KillAgent(string root)
        {
            var path = Path.Combine(root, AgentPidName); int pid;
            if (!File.Exists(path) || !int.TryParse(File.ReadAllText(path).Trim(), out pid)) return;
            try
            {
                using (var agent = Process.GetProcessById(pid))
                    if (!agent.HasExited && agent.ProcessName.Equals("ClipboardAgent", StringComparison.OrdinalIgnoreCase)) { agent.Kill(); agent.WaitForExit(3000); }
            }
            catch (ArgumentException) { } catch (InvalidOperationException) { } catch (Win32Exception) { }
        }
        private static string ObjectName(IntPtr handle)
        {
            var buffer = new byte[1024]; int needed;
            if (!GetUserObjectInformation(handle, 2, buffer, buffer.Length, out needed)) throw new Exception("无法读取窗口站名称（错误 " + Marshal.GetLastWin32Error() + "）"); // UOI_NAME
            return Encoding.Unicode.GetString(buffer, 0, Math.Max(0, needed)).TrimEnd('\0');
        }
        private static bool MutexExists(string name)
        {
            var handle = OpenMutex(0x00100000, false, name); // SYNCHRONIZE
            if (handle == IntPtr.Zero) return false;
            CloseHandle(handle); return true;
        }
        private static bool Wait(Func<bool> ready, int seconds)
        {
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < seconds) { if (ready()) return true; Thread.Sleep(50); }
            return ready();
        }
        private static void Assert(bool ok, string name, StringBuilder report) { if (!ok) throw new Exception(name); report.AppendLine("PASS " + name); }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct StartupInfo
        {
            public int cb; public string lpReserved; public string lpDesktop; public string lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessInformation { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateProcess(string application, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles, uint flags, IntPtr environment, string directory, ref StartupInfo startup, out ProcessInformation information);
        [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr process, out uint code);
        [DllImport("kernel32.dll")] private static extern bool TerminateProcess(IntPtr process, uint code);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr memory);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern IntPtr OpenMutex(uint access, bool inherit, string name);
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowStation(string name, uint flags, uint access, IntPtr attributes);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr GetProcessWindowStation();
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SetProcessWindowStation(IntPtr station);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseWindowStation(IntPtr station);
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr attributes);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool GetUserObjectInformation(IntPtr handle, int index, byte[] information, int length, out int needed);
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(int exStyle, string className, string title, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
    }
}
