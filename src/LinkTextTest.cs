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
    internal static class LinkTextTest
    {
        private static void Assert(bool value) { if (!value) throw new InvalidOperationException("链接识别断言失败"); }
        internal static void Run(Store store, string root, Action<string, Action> check)
        {
            check("裸域名、端口、子域名及带说明的内容识别为链接并保留原文", delegate
            {
                foreach (string text in new[] { "www.example.com", "example.com", "example.com:8443/path?q=1#part", "docs.example.co.uk/a", "参考：https://example.com", "访问 example.com，查看详情", "说明\r\nhttps://example.com\r\n第二行", "例子：例子.中国" })
                {
                    var payload = ClipboardService.ReadText(text, DateTime.Now);
                    Assert(payload.Kind == "Link" && payload.Text == text && LinkText.Extract(text).Length == 1);
                    Assert(ClipboardService.Materialize(payload).Text == text);
                }
                Assert(LinkText.Extract("example.com").Single() == "https://example.com/");
            });
            check("多网址按原文顺序提取并去重，保持路径大小写", delegate
            {
                string text = "参考：https://example.com/A?q=1\r\nwww.example.org/b\nhttps://EXAMPLE.com/A?q=1\nhttps://example.com/a?q=1";
                Assert(ClipboardService.ReadText(text, DateTime.Now).Kind == "Link");
                Assert(LinkText.Extract(text).SequenceEqual(new[] { "https://example.com/A?q=1", "https://www.example.org/b", "https://example.com/a?q=1" }));
            });
            check("提取网址排除句末标点和外层括号，保留路径中的成对括号", delegate
            {
                foreach (string text in new[] { "参考：https://example.com/a。", "<https://example.com/a>", "(https://example.com/a).", "[示例](https://example.com/a)" })
                    Assert(LinkText.Extract(text).Single() == "https://example.com/a");
                Assert(LinkText.Extract("参考 (https://example.com/a_(b)).").Single() == "https://example.com/a_(b)");
                Assert(LinkText.Extract("https://example.com/a%20b?q=x%2Cy&v=1#part").Single() == "https://example.com/a%20b?q=x%2Cy&v=1#part");
                foreach (string url in new[] { "https://example.com/path,", "https://example.com/path?", "https://example.com/?q=1!" })
                    Assert(LinkText.Extract(url).Single() == url);
            });
            check("邮件地址、文件名、普通文字与不支持的协议不会误判为网页链接", delegate
            {
                foreach (string text in new[] { "hello@example.com", "report.pdf", "readme.txt", "photo.png", "v1.2.3", "普通说明", "javascript:alert(1)", "file:///C:/folder/example.com", @"C:\folder\example.com", "example.com:99999", "https://" })
                    Assert(!ClipboardService.IsLink(text));
                Assert(ClipboardService.ReadText(@"D:\资料\example.com", DateTime.Now).Kind == "File");
                Assert(ClipboardService.IsLink("邮件：mailto:hello@example.com"));
                Assert(ClipboardService.IsLink("下载：ftp://example.com/file"));
            });
            check("旧文本历史重新分类保留标识、原文、时间、收藏、置顶、备注和分组且去重一致", delegate
            {
                const string text = "参考：example.com\r\nhttps://example.org";
                var time = new DateTime(2026, 11, 27, 12, 34, 56);
                var old = ClipboardService.Materialize(new CapturePayload { Kind = "Text", Text = text, Time = time });
                old.Favorite = true; old.Pinned = true; old.Note = "资料"; old.GroupId = "links";
                store.Save(new AppState { Entries = new List<ClipEntry> { old }, Groups = new List<ClipGroup> { new ClipGroup { Id = "links", Name = "资料" } } }, true);
                var loaded = store.Load(); var entry = loaded.Entries.Single();
                Assert(entry.Kind == "Link" && entry.Id == old.Id && entry.Text == text && entry.CopiedAt == time && entry.Favorite && entry.Pinned && entry.Note == old.Note && entry.GroupId == old.GroupId);
                var fresh = ClipboardService.Materialize(ClipboardService.ReadText(text, DateTime.Now));
                Assert(entry.Fingerprint == fresh.Fingerprint && entry.Bytes == fresh.Bytes);
                StageProcessor.Accept(loaded.Entries, fresh);
                Assert(loaded.Entries.Count == 1 && loaded.Entries[0].Id == old.Id && loaded.Entries[0].Note == "资料");
                Assert(entry.RowSummary == "链接 · example.com");
            });
            check("后台采集带说明和多个网址时使用同一识别规则并保存原文", delegate
            {
                const string text = "参考：https://example.com\r\nexample.org";
                store.Save(new AppState(), true);
                AgentIntegrationTest.WriteStage(root, 1, Encoding.Unicode.GetBytes(text), 1);
                Assert(StageProcessor.Run(root) == 0);
                var entry = store.Load().Entries.Single();
                Assert(entry.Kind == "Link" && entry.Text == text && LinkText.Extract(entry.Text).Length == 2);
            });
            check("链接识别处理长文本并支持只取第一个网址", delegate
            {
                Assert(!ClipboardService.IsLink(new string('a', ClipboardService.MaxTextLength)));
                Assert(LinkText.Extract("example.com\nexample.org", 1).Single() == "https://example.com/");
                Assert(LinkText.Extract("参考：https://example.com/a" + new string(')', 10000)).Single() == "https://example.com/a");
            });
        }
    }

    public sealed partial class MainController
    {
        private async Task VerifyLinkRecognition(string output, Action<string, bool> assert)
        {
            var originals = entries.ToArray();
            string[] texts = { "www.example.com", "example.com", "参考：https://example.com", "参考：https://example.com/a\r\nwww.example.org/b\nhttps://example.net/c" };
            var fixtures = texts.Select(text => ClipboardService.Materialize(ClipboardService.ReadText(text, DateTime.Now))).ToArray();
            foreach (var entry in fixtures) entries.Add(entry);
            try
            {
                Get<Button>("NavLink").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                view.Refresh(); RefreshUi();
                assert("链接分类包含裸域名、说明文字和多网址记录", fixtures.All(e => e.Kind == "Link" && list.Items.Contains(e)));
                foreach (var entry in fixtures)
                {
                    list.SelectedItem = entry; RefreshDetails(); window.UpdateLayout();
                    assert("链接详情保留原文：" + entry.Text.Split('\n')[0], Get<TextBox>("DetailText").Text == entry.Text && Get<Button>("OpenLinkButton").IsVisible);
                }
                OpenLink(); await Task.Delay(150);
                assert("多个网址打开时列出三个可选目标", linkPicker != null && linkPicker.IsOpen && linkPicker.Items.Count == 3);
                assert("多网址目标为规范化后的单个地址", linkPicker.Items.Cast<MenuItem>().Select(item => (string)item.ToolTip).SequenceEqual(new[] { "https://example.com/a", "https://www.example.org/b", "https://example.net/c" }));
                Screenshot(Path.Combine(output, "link-details.png"));
                ScreenshotElement(linkPicker, Path.Combine(output, "link-picker.png"));
                list.SelectedItem = fixtures[0]; RefreshDetails();
                assert("切换记录关闭网址选择菜单", !linkPicker.IsOpen);
            }
            finally
            {
                if (linkPicker != null) linkPicker.IsOpen = false;
                foreach (var entry in fixtures) entries.Remove(entry);
                Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (originals.Length > 0) list.SelectedItem = originals[0];
                RefreshUi(); RefreshDetails();
            }
        }
    }
}
