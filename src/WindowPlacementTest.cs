using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    internal static class WindowPlacementTest
    {
        internal static int Run(string root)
        {
            Directory.CreateDirectory(root);
            var report = new StringBuilder(); int failed = 0;
            Action<string, bool> assert = (name, ok) => { report.AppendLine((ok ? "PASS " : "FAIL ") + name); if (!ok) failed++; };
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(new Uri("src/PopupTheme.xaml", UriKind.Relative)));
            app.Dispatcher.BeginInvoke(new Action(async delegate
            {
                try
                {
                    string path = Path.Combine(root, "window.json");
                    if (File.Exists(path)) File.Delete(path);
                    assert("旧数据无窗口配置正常使用默认值", WindowPlacement.Read(path) == null);
                    File.WriteAllText(path, "broken");
                    assert("损坏窗口配置忽略并回退默认值", WindowPlacement.Read(path) == null);
                    File.WriteAllText(path, "{\"Left\":10,\"Top\":20,\"Width\":-1,\"Height\":760}");
                    assert("非法窗口尺寸不参与恢复", WindowPlacement.Read(path) == null); File.Delete(path);
                    var work = new Rect(-1920, 40, 1920, 1040);
                    assert("保留副屏负坐标与任务栏工作区", WindowPlacement.Fit(new Rect(-1800, 100, 1100, 700), work, 980, 660) == new Rect(-1800, 100, 1100, 700));
                    assert("已移除屏幕的位置回到可见区域", work.Contains(WindowPlacement.Fit(new Rect(8000, -8000, 1100, 700), work, 980, 660)));
                    assert("分辨率缩小后窗口尺寸适应屏幕", WindowPlacement.Fit(new Rect(100, 100, 2000, 1400), new Rect(0, 0, 800, 600), 980, 660) == new Rect(0, 0, 800, 600));

                    var first = UiLoader.Load("MainWindow.xaml"); var placement = new WindowPlacement(first, root);
                    first.Show(); await Task.Delay(100);
                    first.Width = 1000; first.Height = 680; first.Left = 80; first.Top = 90;
                    await Task.Delay(450);
                    var saved = WindowPlacement.Read(path);
                    assert("移动缩放后自动保存无需关闭", saved != null && Near(saved.Left, first.Left) && Near(saved.Top, first.Top) && Near(saved.Width, first.ActualWidth) && Near(saved.Height, first.ActualHeight));
                    var expected = new Rect(saved.Left, saved.Top, saved.Width, saved.Height);
                    first.Close();
                    var second = UiLoader.Load("MainWindow.xaml"); var secondPlacement = new WindowPlacement(second, root);
                    second.Show(); await Task.Delay(100);
                    assert("重新创建界面恢复位置和大小", Near(second.Left, expected.Left) && Near(second.Top, expected.Top) && Near(second.ActualWidth, expected.Width) && Near(second.ActualHeight, expected.Height));
                    second.WindowState = WindowState.Maximized; await Task.Delay(100); secondPlacement.Save();
                    saved = WindowPlacement.Read(path);
                    assert("最大化保存状态及普通窗口尺寸", saved.Maximized && Near(saved.Width, expected.Width) && Near(saved.Height, expected.Height));
                    second.WindowState = WindowState.Minimized; await Task.Delay(100); secondPlacement.Save();
                    saved = WindowPlacement.Read(path);
                    assert("最小化不覆盖最大化状态和普通尺寸", saved.Maximized && Near(saved.Width, expected.Width) && Near(saved.Left, expected.Left));
                    second.Close();

                    var store = new Store(root); var third = UiLoader.Load("MainWindow.xaml");
                    new MainController(app, third, store, new AppState(), true);
                    third.Show(); await Task.Delay(100);
                    assert("新界面启动恢复最大化", third.WindowState == WindowState.Maximized);
                    Native.RequestForegroundShow(new WindowInteropHelper(third).Handle, IntPtr.Zero); await Task.Delay(100);
                    assert("重复唤出不取消最大化", third.WindowState == WindowState.Maximized);
                    third.WindowState = WindowState.Minimized; await Task.Delay(100);
                    Native.RequestForegroundShow(new WindowInteropHelper(third).Handle, IntPtr.Zero); await Task.Delay(100);
                    assert("最小化后唤出恢复原最大化状态", third.WindowState == WindowState.Maximized);
                    third.WindowState = WindowState.Normal; await Task.Delay(100);
                    assert("最大化还原保留原位置和大小", Near(third.Left, expected.Left) && Near(third.Top, expected.Top) && Near(third.ActualWidth, expected.Width) && Near(third.ActualHeight, expected.Height));
                    third.Close(); await Task.Delay(100);
                    Native.RequestForegroundShow(new WindowInteropHelper(third).Handle, IntPtr.Zero); await Task.Delay(100);
                    assert("收起再唤出保持窗口尺寸与位置", third.IsVisible && Near(third.Left, expected.Left) && Near(third.ActualWidth, expected.Width));
                }
                catch (Exception ex) { report.AppendLine("FAIL " + ex); failed++; }
                File.WriteAllText(Path.Combine(root, "window-test-results.txt"), report.ToString(), Encoding.UTF8);
                app.Shutdown(failed == 0 ? 0 : 1);
            }), DispatcherPriority.ApplicationIdle);
            return app.Run();
        }
        private static bool Near(double a, double b) { return Math.Abs(a - b) < 2; }
    }
}
