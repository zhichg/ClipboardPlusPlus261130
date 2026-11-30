using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private string ProbeArgument(string name)
        {
            var args = Environment.GetCommandLineArgs(); int index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : "";
        }
        internal void StartWorkspaceRestartProbe()
        {
            window.Dispatcher.BeginInvoke(new Action(async delegate
            {
                var report = new StringBuilder(); bool success = true;
                Action<string, bool> check = (name, ok) => { report.AppendLine((ok ? "PASS " : "FAIL ") + name); success &= ok; };
                try
                {
                    await historyLoadTask; await Task.Delay(100); window.UpdateLayout();
                    string page = ProbeArgument("--expected-view"), kind = ProbeArgument("--expected-type");
                    check("真实重启后恢复页面", !loadingHistory && !historyLoadFailed && CollectionTag() == page);
                    string regexMode = ProbeArgument("--expected-regex");
                    if (regexMode.Length > 0) check("真实重启后恢复正则开关偏好及按钮状态", state.RegexSearch == (regexMode == "yes") &&
                        System.Windows.Automation.AutomationProperties.GetItemStatus(Get<Button>("HistoryRegexToggle")) == (state.RegexSearch ? "已开启" : "已关闭"));
                    if (page == "Notebook")
                    {
                        check("真实重启后恢复指定记事本", ActiveNotebook != null && ActiveNotebook.Id == ProbeArgument("--expected-note") && Get<TextBlock>("NotebookDocumentTitle").Text == ActiveNotebook.Title);
                        check("真实重启后恢复该篇折叠阅读状态", notebookReading == (ProbeArgument("--expected-preview") == "yes") && Get<ScrollViewer>("NotebookReading").IsVisible == notebookReading && RichEditor.IsVisible != notebookReading);
                    }
                    else
                    {
                        check("真实重启后恢复历史类型", typeFilter == kind);
                        check("真实重启后恢复图库布局", ((string)list.Tag == "Gallery") == (kind == "Image") && Get<Border>("DetailWorkspace").IsVisible == (kind != "Image"));
                    }
                    Screenshot(Path.Combine(Store.Root, "重启恢复.png"));
                }
                catch (Exception ex) { success = false; report.AppendLine("FAIL " + ex); }
                File.WriteAllText(Path.Combine(Store.Root, "workspace-probe-results.txt"), report.ToString(), Encoding.UTF8);
                exitCode = success ? 0 : 1; Exit(false);
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        private async Task VerifyWorkspaceRestart(string output, string name, string page, string kind, string noteId, bool reading, Action<string, bool> assert)
        {
            string root = Path.Combine(output, name); Directory.CreateDirectory(root);
            var snapshot = Snapshot();
            foreach (var image in snapshot.Entries.SelectMany(entry => new[] { entry.ImageFile, entry.ThumbnailFile }).Where(path => path != null).Distinct())
            {
                string source = Store.Resolve(image); if (source == null || !File.Exists(source)) continue;
                string destination = Path.Combine(root, image); Directory.CreateDirectory(Path.GetDirectoryName(destination)); File.Copy(source, destination, true);
            }
            using (var file = File.Create(Path.Combine(root, "history.json"))) new DataContractJsonSerializer(typeof(AppState)).WriteObject(file, snapshot);
            string args = "--ui --workspace-restart-probe --no-jit-profile --data-dir \"" + root + "\" --expected-view \"" + page + "\" --expected-type " + kind + " --expected-note " + (noteId ?? "none") + " --expected-preview " + (reading ? "yes" : "no") + " --expected-regex " + (snapshot.RegexSearch ? "yes" : "no");
            using (var process = Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, args) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden }))
            {
                bool exited = await Task.Run(() => process.WaitForExit(15000));
                if (!exited) process.Kill();
                string report = Path.Combine(root, "workspace-probe-results.txt");
                assert(name + "：新进程实际启动并恢复保存状态", exited && process.ExitCode == 0 && File.Exists(report) && !File.ReadAllText(report).Contains("FAIL"));
            }
        }

        private async Task VerifyWorkspaceMemory(string output, Action<string, bool> assert)
        {
            var originals = state.Notebooks.Select(note => note.Clone()).ToArray(); string originalId = state.ActiveNotebookId;
            string oldPage = CollectionTag(), oldType = typeFilter;
            var first = NotebookState.Create("记事本 A\r\n\r\n这篇保持折叠阅读。"); first.Name = "记事本 A";
            var second = NotebookState.Create("记事本 B\r\n\r\n这篇保持编辑。"); second.Name = "记事本 B";
            LoadNotebooks(new[] { first, second }, first.Id);
            first = ActiveNotebook; second = state.Notebooks.Single(note => note.Id == second.Id);
            Navigate(Get<Button>("NavNotebook"), new RoutedEventArgs());
            DateTime edited = first.UpdatedAt; long revision = notebookRevision;
            notebookReading = true; RefreshNotebookReading(); RefreshNotebookFeatureStatus();
            assert("折叠阅读偏好按篇保存且不修改笔记内容时间", first.PreviewMode && first.UpdatedAt == edited && notebookRevision == revision);
            SelectNotebook(second);
            assert("不同笔记分别保持编辑或折叠阅读", !notebookReading && !second.PreviewMode && first.PreviewMode);
            SelectNotebook(first);
            assert("返回记事本A自动恢复折叠阅读", notebookReading && state.ActiveNotebookId == first.Id);
            Screenshot(Path.Combine(output, "按篇恢复折叠阅读.png"));
            saveTimer.Stop(); SaveNow(); await saveTail;
            var saved = store.Load();
            assert("页面和每篇折叠阅读偏好随历史数据落盘", saved.LastView == "Notebook" && saved.ActiveNotebookId == first.Id && saved.Notebooks.Single(note => note.Id == first.Id).PreviewMode && !saved.Notebooks.Single(note => note.Id == second.Id).PreviewMode);
            await VerifyWorkspaceRestart(output, "重启记事本A折叠阅读", "Notebook", "All", first.Id, true, assert);
            SelectNotebook(second);
            await VerifyWorkspaceRestart(output, "重启记事本B编辑", "Notebook", "All", second.Id, false, assert);
            Navigate(Get<Button>("NavAll"), new RoutedEventArgs()); Navigate(Get<Button>("NavImage"), new RoutedEventArgs());
            assert("切换到历史图片后记录页面和图片类型", state.LastView == "All" && state.LastHistoryType == "Image" && !notebookActive);
            await VerifyWorkspaceRestart(output, "重启历史图片", "All", "Image", null, false, assert);
            Navigate(Get<Button>("NavFavorites"), new RoutedEventArgs()); Navigate(Get<Button>("NavText"), new RoutedEventArgs());
            await VerifyWorkspaceRestart(output, "重启收藏文本", "Favorites", "Text", null, false, assert);
            state.LastView = "Group:missing-group"; state.LastHistoryType = "invalid-kind"; RestoreWorkspaceState();
            assert("已删除分组和未知类型安全恢复到全部历史", !notebookActive && selectedGroupId == null && !favorites && filter == "All" && typeFilter == "All");
            LoadNotebooks(originals, originalId); state.LastView = oldPage; state.LastHistoryType = oldType; RestoreWorkspaceState(); QueueSave(true);
        }
    }
}
