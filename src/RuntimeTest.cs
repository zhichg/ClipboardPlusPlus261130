using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        public void StartRuntimeTest()
        {
            window.Dispatcher.BeginInvoke(new Action(async delegate
            {
                var report = new StringBuilder();
                try
                {
                    await Task.Delay(2000);
                    var process = Process.GetCurrentProcess(); process.Refresh();
                    var cpuBefore = process.TotalProcessorTime;
                    var clock = Stopwatch.StartNew();
                    await Task.Delay(5000);
                    clock.Stop(); process.Refresh();
                    report.AppendLine("OS: " + Environment.OSVersion);
                    report.AppendLine("64-bit process: " + Environment.Is64BitProcess);
                    report.AppendLine("Clipboard listener: " + recording);
                    report.AppendLine("Hotkey registered: " + hotkeyRegistered);
                    report.AppendLine("Tray visible: " + tray.Visible);
                    report.AppendLine("Hidden window: " + !window.IsVisible);
                    report.AppendLine("History entries: " + entries.Count);
                    report.AppendLine("Working set bytes: " + process.WorkingSet64);
                    report.AppendLine("Private bytes: " + process.PrivateMemorySize64);
                    report.AppendLine("Idle CPU ms / " + clock.ElapsedMilliseconds + " ms: " + (process.TotalProcessorTime - cpuBefore).TotalMilliseconds.ToString("0.00"));
                    report.AppendLine("Measured without forced GC or working-set trimming.");
                    Show(); await Task.Delay(2000); Hide(); await Task.Delay(1000); process.Refresh();
                    report.AppendLine("Working set after opening and closing UI bytes: " + process.WorkingSet64);
                    File.WriteAllText(Path.Combine(Store.Root, "runtime-test-results.txt"), report.ToString(), Encoding.UTF8);
                }
                catch (Exception ex) { exitCode = 1; File.WriteAllText(Path.Combine(Store.Root, "runtime-test-results.txt"), "FAIL " + ex); }
                Exit();
            }), DispatcherPriority.ApplicationIdle);
        }
    }
}
