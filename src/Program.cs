using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Reflection;
using System.Windows.Markup;
using System.Windows.Interop;
using System.Runtime.Versioning;
using System.Threading.Tasks;

[assembly: AssemblyTitle("Clipboard++")]
[assembly: AssemblyDescription("轻量便携历史剪贴板")]
[assembly: AssemblyVersion("2.1.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.6.2", FrameworkDisplayName = ".NET Framework 4.6.2")]

namespace ClipboardPlusPlus
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            StartupTiming.Begin(args);
            bool test = Array.IndexOf(args, "--self-test") >= 0;
            bool smoke = Array.IndexOf(args, "--smoke-test") >= 0;
            bool demo = Array.IndexOf(args, "--demo") >= 0;
            bool windowTest = Array.IndexOf(args, "--window-test") >= 0;
            bool runtimeTest = Array.IndexOf(args, "--runtime-test") >= 0;
            bool agentTest = runtimeTest || Array.IndexOf(args, "--agent-test") >= 0;
            bool clipboardTest = Array.IndexOf(args, "--clipboard-test") >= 0;
            bool fixture = Array.IndexOf(args, "--startup-fixture") >= 0;
            bool workspaceProbe = Array.IndexOf(args, "--workspace-restart-probe") >= 0;
            bool agentClipboardTest = Array.IndexOf(args, "--agent-clipboard-test") >= 0;
            bool agentClipboardHelper = Array.IndexOf(args, "--agent-clipboard-helper") >= 0;
            string basePath = AppDomain.CurrentDomain.BaseDirectory;
            // Test and fixture modes rewrite their data folder, so without --data-dir they never default to data\.
            string folder = test ? "test-data" : windowTest ? "window-test-data" : smoke || demo ? "preview-data"
                : agentTest ? "agent-test-data" : clipboardTest ? "clipboard-test-data" : fixture ? "startup-fixture-data"
                : agentClipboardTest || agentClipboardHelper ? "agent-clipboard-test-data" : workspaceProbe ? "workspace-probe-data" : "data";
            string root = Path.Combine(basePath, folder);
            int rootIndex = Array.IndexOf(args, "--data-dir");
            if (rootIndex >= 0 && rootIndex + 1 < args.Length) root = Path.GetFullPath(args[rootIndex + 1]);
            bool running = false;
            try
            {
                if (test) return SelfTests.Run(root);
                if (windowTest) return WindowPlacementTest.Run(root);
                if (fixture) return StartupFixture.Run(root);
                if (agentTest) return AgentIntegrationTest.Run(root);
                if (clipboardTest) return ClipboardIntegrationTest.Run(root);
                // The helper runs on an invisible desktop and must never show a message box.
                if (agentClipboardHelper) return AgentClipboardTest.Helper(root);
                if (agentClipboardTest) return AgentClipboardTest.Run(root);
                if (Array.IndexOf(args, "--stop-agent") >= 0) { AgentBridge.Notify(AgentBridge.Stop); return 0; }
                if (Array.IndexOf(args, "--process-stages") >= 0)
                {
                    int yieldIndex = Array.IndexOf(args, "--yield-event");
                    string yieldEvent = yieldIndex >= 0 && yieldIndex + 1 < args.Length ? args[yieldIndex + 1] : null;
                    return StageProcessor.Run(root, yieldEvent);
                }
                if (Array.IndexOf(args, "--ui") < 0 && !smoke && !demo && !runtimeTest) return AgentBridge.Launch(root, Array.IndexOf(args, "--minimized") >= 0);
                // Every hotkey press starts a fresh UI process: record which methods get JIT-compiled and let the
                // runtime compile them on spare cores next time. The small profile lives in the data folder.
                if (!smoke && !demo && Array.IndexOf(args, "--no-jit-profile") < 0)
                {
                    try { Directory.CreateDirectory(root); System.Runtime.ProfileOptimization.SetProfileRoot(root); System.Runtime.ProfileOptimization.StartProfile("ui-startup.jitprofile"); }
                    catch (Exception) { }
                }
                // Static content needs no GPU animation; software mode reduced memory in Win10 tests.
                if (Array.IndexOf(args, "--hardware-render") < 0) System.Windows.Media.RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
                bool first;
                using (var mutex = new Mutex(true, workspaceProbe ? "Local\\ClipboardPlusPlus.WorkspaceProbe" : smoke || demo ? "Local\\ClipboardPlusPlus.Preview" : "Local\\ClipboardPlusPlus.Main", out first))
                {
                    if (!first) { Native.ActivateExisting(); return 0; }
                    using (var writer = new Store.HistoryWriter(root))
                    {
                        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                        app.Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(new Uri("src/PopupTheme.xaml", UriKind.Relative)));
                        app.Resources["Grain"] = Theme.CreateGrain();
                        StartupTiming.Mark("application-created");
                        var store = new Store(root);
                        // Overlap JSON deserialization with XAML parsing. Image cleanup already runs after saving.
                        var stateTask = Task.Run(() => store.Load());
                        var window = UiLoader.Load("MainWindow.xaml");
                        StartupTiming.Mark("xaml-ready");
                        bool deferHistory = !smoke && !demo;
                        var state = deferHistory ? new AppState() : stateTask.GetAwaiter().GetResult();
                        var controller = new MainController(app, window, store, state, smoke || demo, Array.IndexOf(args, "--ui") >= 0, deferHistory);
                        if (deferHistory) controller.BeginLoadHistory(stateTask);
                        StartupTiming.Mark("controller-ready");
                        int foreground = Array.IndexOf(args, "--foreground-hwnd"); long previous;
                        if (foreground >= 0 && foreground + 1 < args.Length && long.TryParse(args[foreground + 1], out previous)) controller.SetPreviousWindow(new IntPtr(previous));
                        app.MainWindow = window;
                        if (smoke || demo) controller.SeedPreview();
                        if (!runtimeTest && Array.IndexOf(args, "--minimized") < 0) window.Show();
                        else { new WindowInteropHelper(window).EnsureHandle(); }
                        if (smoke) controller.StartSmokeTest(basePath);
                        if (workspaceProbe) controller.StartWorkspaceRestartProbe();
                        if (runtimeTest) controller.StartRuntimeTest();
                        running = true;
                        int code = app.Run(); mutex.ReleaseMutex(); return code;
                    }
                }
            }
            catch (Exception ex)
            {
                if (test || smoke || workspaceProbe || agentClipboardTest || agentClipboardHelper) { try { Directory.CreateDirectory(root); File.WriteAllText(Path.Combine(root, "failure.txt"), ex.ToString()); } catch { } return 1; }
                if (running)
                {
                    // An error while the window was in use, not a failed start: say so and keep the details for diagnosis.
                    string log = Path.Combine(root, "crash.log");
                    try { Directory.CreateDirectory(root); File.AppendAllText(log, "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + ex + "\r\n\r\n"); } catch { log = null; }
                    MessageBox.Show("程序运行时出错，已关闭：\n" + ex.Message + (log == null ? "" : "\n\n详细信息已记录在：\n" + log), "Clipboard++", MessageBoxButton.OK, MessageBoxImage.Error);
                    return 1;
                }
                MessageBox.Show("程序无法启动：\n" + ex.Message + "\n\n请将整个文件夹放到可写入的位置后重试。", "Clipboard++", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }
    }
}
