using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ClipboardPlusPlus
{
    internal static class FilePathTextTest
    {
        private static void Assert(bool value) { if (!value) throw new InvalidOperationException("路径识别断言失败"); }
        private static CapturePayload Read(string text) { var data = new DataObject(); data.SetText(text); return ClipboardService.Read(data); }
        internal static void Run(Store store, Action<string, Action> check)
        {
            check("文件夹及文件绝对路径归入文件且无需原路径存在", delegate
            {
                foreach (var text in new[] { @"D:\0-Programs\OBS-261025", @"Z:\离线目录\中文 😀.txt", @"C:\", @"c:/Program Files/软件/", @"\\server\share\文件夹", @"\\server\share", @"\\?\C:\长路径\文件.txt", @"\\?\UNC\server\share\目录" })
                {
                    var payload = Read(text); var entry = ClipboardService.Materialize(payload);
                    Assert(payload.Kind == "File" && payload.Paths.Length == 1 && payload.Text == text && entry.IsPathText && !string.IsNullOrEmpty(entry.Title));
                    Assert(ClipboardService.Matches(entry, "File", false, "") && !ClipboardService.Matches(entry, "Text", false, ""));
                }
            });
            check("复制为路径的引号及多行路径保留原文并解析全部项目", delegate
            {
                const string text = "  \"D:\\资料 文件夹\\\"\r\n\r\n'D:\\中文 😀.txt'\nC:/Windows\n";
                var payload = Read(text);
                Assert(payload.Kind == "File" && payload.Text == text && payload.Paths.SequenceEqual(new[] { "D:\\资料 文件夹\\", "D:\\中文 😀.txt", @"C:\Windows" }));
                var entry = ClipboardService.Materialize(payload); Assert(entry.Title.Contains("等 3 个项目") && ClipboardService.Matches(entry, "File", false, "资料 文件夹"));
            });
            check("file URI 解析本地及网络路径并保留编码原文", delegate
            {
                foreach (var pair in new[] { new[] { "file:///C:/Program%20Files/app.txt", @"C:\Program Files\app.txt" }, new[] { "file://server/share/folder", @"\\server\share\folder" } })
                {
                    var payload = Read(pair[0]); Assert(payload.Kind == "File" && payload.Text == pair[0] && payload.Paths.Single() == pair[1]);
                }
            });
            check("普通文本代码混合说明相对路径及无效路径不误归类", delegate
            {
                foreach (var text in new[] { "普通文字", "请打开 D:\\资料", "D:\\资料\r\n这是说明", "relative.txt", @".\folder", @"C:relative", @"\folder", @"\\server", @"\\server\\folder", @"\\.\device", @"C:\bad|name", @"C:\*.txt", @"C:\folder\t:code", "C:\\bad\tname", "C:\\bad\0name", "\"C:\\未闭合", "file:///C:/folder?q=1", "file:///C:/folder#fragment", "javascript:alert(1)", "var path = \"C:\\folder\";" })
                {
                    var payload = Read(text); Assert(payload.Kind == "Text" && payload.Text == text && payload.Paths == null);
                }
                foreach (var text in new[] { "https://example.com/a", "ftp://example.com/file", "mailto:user@example.com", "D:\\资料\nhttps://example.com" }) Assert(Read(text).Kind == "Link");
            });
            check("一千条路径文本识别且超限原文完整保留", delegate
            {
                Assert(Read(string.Join("\n", Enumerable.Repeat(@"C:\folder", 1000))).Paths.Length == 1000);
                var text = string.Join("\n", Enumerable.Repeat(@"C:\folder", 1001)); var payload = Read(text);
                Assert(payload.Kind == "Text" && payload.Text == text && payload.Paths == null);
            });
            check("原生文件复制优先于路径文本且复制语义独立去重", delegate
            {
                const string text = @"D:\0-Programs\OBS-261025";
                var data = new DataObject(); data.SetData("FileDrop", new[] { text }); data.SetText(text);
                var native = ClipboardService.Materialize(ClipboardService.Read(data)); var path = ClipboardService.Materialize(Read(text));
                Assert(native.Kind == "File" && !native.IsPathText && path.IsPathText && native.Fingerprint != path.Fingerprint);
                var entries = new List<ClipEntry> { native, path }; path.Favorite = true; path.Note = "备注";
                StageProcessor.Accept(entries, ClipboardService.Materialize(Read(text)));
                Assert(entries.Count == 2 && entries[0] == path && path.Favorite && path.Note == "备注");
            });
            check("历史路径自动迁移并保留标识时间收藏置顶备注分组和复制原文", delegate
            {
                const string text = "\"D:\\0-Programs\\OBS-261025\"\r\n"; var time = DateTime.Now.AddDays(-3);
                time = new DateTime(time.Ticks - time.Ticks % TimeSpan.TicksPerMillisecond, time.Kind);
                var old = new ClipEntry { Id = "legacy-path", Kind = "Text", Text = text, CopiedAt = time, Favorite = true, Pinned = true, Note = "我的目录", GroupId = "paths", Fingerprint = "old-hash", Bytes = 1 };
                store.Save(new AppState { Groups = new List<ClipGroup> { new ClipGroup { Id = "paths", Name = "路径" } }, Entries = new List<ClipEntry> { old } }, true);
                var loaded = store.Load(); var entry = loaded.Entries.Single(); var fresh = ClipboardService.Materialize(Read(text));
                Assert(entry.Kind == "File" && entry.IsPathText && entry.Text == text && entry.Paths.Single() == @"D:\0-Programs\OBS-261025");
                Assert(entry.Id == old.Id && entry.CopiedAt == time && entry.Favorite && entry.Pinned && entry.Note == old.Note && entry.GroupId == old.GroupId && entry.Bytes == fresh.Bytes && entry.Fingerprint == fresh.Fingerprint);
                StageProcessor.Accept(loaded.Entries, fresh); Assert(loaded.Entries.Count == 1 && loaded.Entries[0].Id == old.Id && loaded.Entries[0].Favorite);
                store.Save(loaded, true); entry = store.Load().Entries.Single(); Assert(entry.IsPathText && entry.Text == text && entry.Fingerprint == fresh.Fingerprint);
            });
            check("后台文本队列与直接采集使用同一路径分类并保留复制时间", delegate
            {
                const string text = @"D:\0-Programs\OBS-261025";
                store.Save(new AppState(), true);
                AgentIntegrationTest.WriteStage(Store.Root, 1, Encoding.Unicode.GetBytes(text), 1);
                var file = StageProcessor.Files(Store.Root).Single(); var payload = StageProcessor.Read(file);
                Assert(payload.Kind == "File" && payload.Text == text && payload.Paths.Single() == text && (DateTime.Now - payload.Time).TotalSeconds < 5);
                Assert(StageProcessor.Run(Store.Root) == 0 && StageProcessor.Files(Store.Root).Length == 0);
                var entry = store.Load().Entries.Single(); Assert(entry.IsPathText && entry.Text == text && entry.Fingerprint == ClipboardService.Materialize(Read(text)).Fingerprint);
            });
        }
    }

    public sealed partial class MainController
    {
        // Each listed path is a card: extension badge plus a column with name, full path and reveal button.
        private IEnumerable<StackPanel> FilePathCards()
        {
            return Get<StackPanel>("FilePanel").Children.OfType<Border>().Select(card => ((Grid)card.Child).Children.OfType<StackPanel>().Single());
        }
        private async Task VerifyFilePathText(string output, Action<string, bool> assert)
        {
            var originals = entries.ToArray(); var originalSelected = Selected;
            var path = ClipboardService.Materialize(ClipboardService.ReadText(@"D:\0-Programs\OBS-261025", DateTime.Now));
            var root = ClipboardService.Materialize(ClipboardService.ReadText(@"C:\", DateTime.Now));
            try
            {
                entries.Add(path); entries.Add(root); RefreshUi();
                Get<Button>("NavFile").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); list.SelectedItem = path;
                await Task.Delay(100);
                assert("文件标签收录路径文本和直接复制的文件并同步计数", list.Items.Count == 3 && Get<TextBlock>("CountFile").Text == "3" && Get<TextBlock>("CountText").Text == originals.Count(e => e.Kind == "Text").ToString());
                var panel = FilePathCards().Single();
                assert("文件夹路径显示名称完整路径及路径文本说明", Get<TextBlock>("DetailKind").Text == "文件" && panel.Children.OfType<TextBlock>().Single().Text == "OBS-261025" && panel.Children.OfType<TextBox>().Single().Text == path.Text && Get<TextBlock>("DetailMeta").Text.Contains("路径文本"));
                assert("路径文本可复制且详情使用文件路径面板", Get<Button>("CopyButton").IsEnabled && Get<ScrollViewer>("FileScroll").Visibility == Visibility.Visible && Get<TextBox>("DetailText").Visibility == Visibility.Collapsed);
                Screenshot(Path.Combine(output, "文件夹路径识别.png"));
                search.Text = "OBS-261025"; await Task.Delay(250);
                assert("文件标签支持搜索文件夹路径", list.Items.Count == 1 && Selected == path);
                search.Clear(); await Task.Delay(250); list.SelectedItem = root;
                assert("盘符根目录在列表和详情中显示有效标题", root.Title == @"C:\" && FilePathCards().Single().Children.OfType<TextBlock>().Single().Text == @"C:\");
                Get<Button>("NavText").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                assert("路径记录从文本标签中排除", list.Items.Count == originals.Count(e => e.Kind == "Text") && !list.Items.Contains(path));
            }
            finally
            {
                search.Clear(); entries.Clear(); foreach (var entry in originals) entries.Add(entry);
                Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); list.SelectedItem = originalSelected; RefreshUi();
            }
        }
    }
}
