using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    public static class SelfTests
    {
        public static int Run(string root)
        {
            Directory.CreateDirectory(root);
            var report = new StringBuilder(); int passed = 0, failed = 0;
            Action<string, Action> check = (name, action) => { try { action(); report.AppendLine("PASS " + name); passed++; } catch (Exception ex) { report.AppendLine("FAIL " + name + ": " + ex.Message); failed++; } };
            var store = new Store(root);
            check("归档保留正文、历史版本和原文件夹，已有笔记仍可打开", delegate
            {
                var note = NotebookState.Create("归档前的正文");
                note.FolderId = "work"; note.Archived = true;
                note.RichFile = Store.SaveNotebookPackage(new byte[] { 1, 2, 3 });
                note.Versions = new List<NotebookVersion> { new NotebookVersion { Text = "旧版", SavedAt = DateTime.Now } };
                var appState = new AppState { Notebooks = new List<NotebookEntry> { note }, NotebookFolders = new List<NotebookFolder> {
                    new NotebookFolder { Id = "work", Name = "工作" }, new NotebookFolder { Id = "empty", Name = "未开始" } },
                    NotebookScope = "work", ActiveNotebookId = note.Id };
                store.Save(appState, true);
                var archived = store.Load();
                Assert(archived.Notebooks.Count == 1 && archived.NotebookFolders.Count == 2 && archived.ActiveNotebookId == null && archived.NotebookScope == "work");
                var entry = archived.Notebooks.Single();
                Assert(entry.Archived && entry.FolderId == "work" && entry.Text == note.Text &&
                    entry.Versions.Single().Text == "旧版" && File.Exists(Store.Resolve(entry.RichFile)));
                Assert(NotebookState.InScope(entry, NotebookState.Archive) && !NotebookState.InScope(entry, null));
                archived.NotebookScope = NotebookState.Archive;
                store.Save(archived);
                Assert(store.Load().ActiveNotebookId == note.Id);
                entry.Archived = false; archived.NotebookScope = "work";
                store.Save(archived); var restored = store.Load();
                Assert(restored.ActiveNotebookId == note.Id && restored.Notebooks.Single().FolderId == "work");
                restored.NotebookFolders.Clear();
                store.Save(restored); var again = store.Load();
                Assert(again.NotebookFolders.Count == 0 && again.Notebooks.Single().FolderId == null && NotebookState.InScope(again.Notebooks.Single(), NotebookState.Unfiled));
            });
            check("图片悬停预览开关默认开启并兼容旧设置", delegate
            {
                string settingsRoot = Path.Combine(root, "hover-preferences"); Directory.CreateDirectory(settingsRoot);
                Assert(HotkeySettings.Load(settingsRoot).ImageHoverEnabled);
                File.WriteAllText(Path.Combine(settingsRoot, "agent.ini"), "[Agent]\r\nMaxItems=600\r\n");
                Assert(HotkeySettings.Load(settingsRoot).ImageHoverEnabled);
            });
            check("图片悬停预览开关可持久化关闭和重新开启", delegate
            {
                string settingsRoot = Path.Combine(root, "hover-preferences");
                var settings = HotkeySettings.Load(settingsRoot); settings.ImageHoverEnabled = false; settings.Save(settingsRoot);
                var loaded = HotkeySettings.Load(settingsRoot); Assert(!loaded.ImageHoverEnabled && loaded.MaxItems == 600);
                loaded.Key = 0x4B; loaded.Save(settingsRoot); Assert(!HotkeySettings.Load(settingsRoot).ImageHoverEnabled);
                loaded.ImageHoverEnabled = true; loaded.Save(settingsRoot); Assert(HotkeySettings.Load(settingsRoot).ImageHoverEnabled);
            });
            FilePathTextTest.Run(store, check);
            LinkTextTest.Run(store, root, check);
            check("旧版历史缺少分组字段时正常读取", delegate
            {
                File.WriteAllText(Path.Combine(root, "history.json"), "{\"Entries\":[],\"MaxItems\":500,\"MaxMegabytes\":100,\"Paused\":false}");
                var old = store.Load(); Assert(old.Groups != null && old.Groups.Count == 0 && old.Entries.Count == 0 && old.NotebookText == "");
            });
            check("记事本正文独立于历史清理并完整保存换行", delegate
            {
                var value = new AppState { NotebookText = "中文记事\r\n\r\n第二行 🙂\t缩进", Entries = new List<ClipEntry> { new ClipEntry { Id = "trim-note", Kind = "Text", Text = "可清理历史", Bytes = 1048576 } } };
                Store.Trim(value.Entries, 0, 0); store.Save(value, true);
                var loaded = store.Load(); Assert(loaded.Entries.Count == 0 && loaded.NotebookText == value.NotebookText);
                AgentIntegrationTest.WriteStage(root, 1, Encoding.Unicode.GetBytes("后台新记录"), 1);
                Assert(StageProcessor.Run(root) == 0 && store.Load().NotebookText == value.NotebookText && store.Load().Entries.Count == 1);
                store.Save(new AppState { NotebookText = "" }, true); Assert(store.Load().NotebookText == "");
            });
            check("旧版单篇记事本迁移且重复读取不增加副本", delegate
            {
                const string legacy = "旧版记事本\r\n\r\n正文 🙂\t缩进";
                store.Save(new AppState { NotebookText = legacy }, true);
                var migrated = store.Load();
                Assert(migrated.Notebooks.Count == 1 && migrated.Notebooks[0].Text == legacy && migrated.ActiveNotebookId == migrated.Notebooks[0].Id);
                string id = migrated.ActiveNotebookId; store.Save(migrated);
                var reloaded = store.Load(); Assert(reloaded.Notebooks.Count == 1 && reloaded.ActiveNotebookId == id && reloaded.NotebookText == legacy);
            });
            check("多篇记事本与上次打开项持久化，快照不共享可变对象", delegate
            {
                var first = NotebookState.Create("项目计划\n第一篇正文"); first.UpdatedAt = DateTime.Now;
                var second = NotebookState.Create("生活记录\n第二篇正文"); second.UpdatedAt = DateTime.Now.AddDays(-1);
                var value = new AppState { Notebooks = new List<NotebookEntry> { first, second }, ActiveNotebookId = second.Id, NotebookText = "旧镜像" };
                store.Save(value, true); var read = store.Load();
                Assert(read.Notebooks.Count == 2 && read.ActiveNotebookId == second.Id && read.NotebookText == second.Text && read.Notebooks.Single(n => n.Id == first.Id).Text == first.Text);
                var snapshot = second.Clone(); second.Text = "更改后的内容"; Assert(snapshot.Text == "生活记录\n第二篇正文");
                Assert(first.Title == "项目计划" && first.Preview == "第一篇正文"); first.Text = "新的标题\n更新正文";
                Assert(first.Title == "新的标题" && first.Preview == "更新正文");
            });
            check("自定义记事本名称独立于正文并持久化", delegate
            {
                var note = NotebookState.Create("正文第一行\n正文第二行"); note.Name = "工作资料";
                note.Text = "修改过的正文\n新内容"; Assert(note.Title == "工作资料");
                var clone = note.Clone(); note.Name = "另一个名称"; Assert(clone.Name == "工作资料" && clone.Title == "工作资料");
                store.Save(new AppState { Notebooks = new List<NotebookEntry> { clone }, ActiveNotebookId = clone.Id }, true);
                var read = store.Load(); Assert(read.Notebooks.Single().Name == "工作资料" && read.Notebooks.Single().Text == clone.Text && read.ActiveNotebookId == clone.Id);
                clone.Name = null; Assert(clone.Title == "修改过的正文");
            });
            check("旧版记事本顺序迁移保持原先创建顺序", delegate
            {
                var early = NotebookState.Create("旧正文甲"); early.Name = "甲"; early.CreatedAt = DateTime.Now.AddDays(-2);
                var later = NotebookState.Create("旧正文乙"); later.Name = "乙"; later.CreatedAt = DateTime.Now.AddDays(-1);
                var value = new AppState { Notebooks = new List<NotebookEntry> { later, early }, ActiveNotebookId = later.Id };
                NotebookState.Normalize(value);
                Assert(value.Notebooks[0] == early && value.Notebooks[1] == later && value.ActiveNotebookId == later.Id && value.NotebookText == later.Text && value.Notebooks.Select(n => n.Order.Value).SequenceEqual(new[] { 0, 1 }));
                NotebookState.Normalize(value); Assert(value.Notebooks[0] == early && early.Name == "甲" && early.Text == "旧正文甲");
            });
            check("自定义顺序持久化且后台合并和恢复不打乱顺序", delegate
            {
                var first = NotebookState.Create("工作正文"); first.Name = "工作";
                var second = NotebookState.Create("学习正文"); var third = NotebookState.Create("想法正文");
                var value = new AppState { Notebooks = new List<NotebookEntry> { first, second, third }, ActiveNotebookId = first.Id };
                NotebookState.Normalize(value); var time = third.UpdatedAt;
                Assert(NotebookState.Move(value.Notebooks, third, 0) && value.Notebooks[0] == third && value.ActiveNotebookId == first.Id && third.UpdatedAt == time);
                var expected = value.Notebooks.Select(n => n.Id).ToArray(); var clone = third.Clone(); third.Order = 99; Assert(clone.Order == 0); third.Order = 0;
                store.Save(value, true); var read = store.Load();
                Assert(expected.SequenceEqual(read.Notebooks.Select(n => n.Id)) && read.ActiveNotebookId == first.Id && read.Notebooks.Single(n => n.Id == first.Id).Name == "工作" && read.Notebooks.Single(n => n.Id == first.Id).Text == first.Text);
                AgentIntegrationTest.WriteStage(root, 1, Encoding.Unicode.GetBytes("排序后的后台记录"), 1);
                Assert(StageProcessor.Run(root) == 0); read = store.Load(); Assert(expected.SequenceEqual(read.Notebooks.Select(n => n.Id)));
                store.Save(read, true); File.WriteAllText(Path.Combine(root, "history.json"), "broken-order");
                Assert(expected.SequenceEqual(store.Load().Notebooks.Select(n => n.Id)));
            });
            check("无效或原位排序请求不改动任何记事本", delegate
            {
                var first = NotebookState.Create("第一篇"); var second = NotebookState.Create("第二篇");
                var value = new AppState { Notebooks = new List<NotebookEntry> { first, second }, ActiveNotebookId = second.Id }; NotebookState.Normalize(value);
                Assert(!NotebookState.Move(value.Notebooks, first, -1) && !NotebookState.Move(value.Notebooks, first, 3) && !NotebookState.Move(value.Notebooks, first.Clone(), 2) && !NotebookState.Move(value.Notebooks, first, 0) && !NotebookState.Move(value.Notebooks, first, 1));
                Assert(value.Notebooks[0] == first && value.Notebooks[1] == second && value.ActiveNotebookId == second.Id && first.Text == "第一篇" && first.Order == 0 && second.Order == 1);
            });
            check("重复缺失和异常顺序值恢复时保留所有记事本", delegate
            {
                var first = NotebookState.Create("甲"); first.Order = 4; var second = NotebookState.Create("乙"); second.Order = 4; var third = NotebookState.Create("丙");
                var value = new AppState { Notebooks = new List<NotebookEntry> { first, second, third }, ActiveNotebookId = second.Id }; NotebookState.Normalize(value);
                Assert(value.Notebooks.Count == 3 && value.Notebooks.Select(n => n.Order.Value).SequenceEqual(new[] { 0, 1, 2 }) && value.Notebooks.Select(n => n.Text).OrderBy(s => s).SequenceEqual(new[] { "甲", "乙", "丙" }.OrderBy(s => s)));
                var expected = value.Notebooks.Select(n => n.Id).ToArray(); NotebookState.Normalize(value); Assert(expected.SequenceEqual(value.Notebooks.Select(n => n.Id)) && value.ActiveNotebookId == second.Id);
            });
            check("无效记事本标识和上次打开项恢复时保留全部正文", delegate
            {
                var value = new AppState { ActiveNotebookId = "missing", Notebooks = new List<NotebookEntry> {
                    new NotebookEntry { Id = "same", Text = "甲", UpdatedAt = DateTime.Now.AddDays(-1) },
                    new NotebookEntry { Id = "same", Text = "乙", UpdatedAt = DateTime.Now },
                    new NotebookEntry { Text = "丙" }, null } };
                NotebookState.Normalize(value);
                Assert(value.Notebooks.Count == 3 && value.Notebooks.Select(n => n.Id).Distinct().Count() == 3 && value.Notebooks.Any(n => n.Text == "甲") && value.Notebooks.Any(n => n.Text == "乙") && value.Notebooks.Any(n => n.Text == "丙") && value.Notebooks.Any(n => n.Id == value.ActiveNotebookId));
                var ids = value.Notebooks.Select(n => n.Id).ToArray(); NotebookState.Normalize(value); Assert(ids.SequenceEqual(value.Notebooks.Select(n => n.Id)));
            });
            check("后台合并和损坏恢复保留多篇记事本及上次打开项", delegate
            {
                var first = NotebookState.Create("多篇甲\n完整正文"); var second = NotebookState.Create("多篇乙\n另一个正文");
                var value = new AppState { Notebooks = new List<NotebookEntry> { first, second }, ActiveNotebookId = first.Id };
                store.Save(value, true);
                AgentIntegrationTest.WriteStage(root, 1, Encoding.Unicode.GetBytes("多篇笔记期间的新复制"), 1);
                Assert(StageProcessor.Run(root) == 0);
                var read = store.Load(); Assert(read.Notebooks.Count == 2 && read.ActiveNotebookId == first.Id && read.Notebooks.Single(n => n.Id == second.Id).Text == second.Text);
                store.Save(read, true); File.WriteAllText(Path.Combine(root, "history.json"), "broken-notebooks");
                var recovered = store.Load(); Assert(recovered.Notebooks.Count == 2 && recovered.ActiveNotebookId == first.Id && recovered.Notebooks.Single(n => n.Id == second.Id).Text == second.Text);
            });
            check("分组及归属保存读取并清理无效引用", delegate
            {
                var value = new AppState { Groups = new List<ClipGroup> { new ClipGroup { Id = "work", Name = "工作资料" } }, Entries = new List<ClipEntry> {
                    new ClipEntry { Id = "grouped", Kind = "Text", GroupId = "work", Text = "内容" },
                    new ClipEntry { Id = "orphan", Kind = "Link", GroupId = "missing", Text = "https://example.com" } } };
                store.Save(value); var loaded = store.Load();
                Assert(loaded.Groups.Single().Name == "工作资料" && loaded.Entries.First(e => e.Id == "grouped").GroupId == "work" && loaded.Entries.First(e => e.Id == "orphan").GroupId == null);
                var copy = value.Groups[0].Clone(); copy.Name = "快照副本"; Assert(value.Groups[0].Name == "工作资料");
                var items = new List<ClipEntry> { value.Entries[0] };
                value.Entries[0].Fingerprint = "group-fingerprint";
                StageProcessor.Accept(items, new ClipEntry { Kind = "Text", Fingerprint = "group-fingerprint", CopiedAt = DateTime.Now });
                Assert(items.Count == 1 && items[0].GroupId == "work");
            });
            check("后台整理重载后保留超限分组记录并清理普通记录", delegate
            {
                string stageRoot = Path.Combine(root, "group-retention-stages");
                try
                {
                    var stageStore = new Store(stageRoot);
                    var grouped = Enumerable.Range(0, 51).Select(i => new ClipEntry { Id = "retained-" + i, Kind = "Text", Text = "分组内容" + i, GroupId = "work", Bytes = 1048576, CopiedAt = DateTime.Now.AddDays(-1) }).ToList();
                    stageStore.Save(new AppState { Entries = grouped, Groups = new List<ClipGroup> { new ClipGroup { Id = "work", Name = "工作资料" } }, MaxItems = 50, MaxMegabytes = 20 }, true);
                    new HotkeySettings { MaxItems = 50, MaxMegabytes = 20 }.Save(stageRoot);
                    AgentIntegrationTest.WriteStage(stageRoot, 1, Encoding.Unicode.GetBytes("超限时的新普通记录"), 1);
                    Assert(StageProcessor.Run(stageRoot) == 0);
                    var loaded = stageStore.Load();
                    Assert(loaded.Entries.Count == 51 && loaded.Entries.All(e => e.GroupId == "work") && grouped.All(e => loaded.Entries.Any(saved => saved.Id == e.Id)));
                    loaded.Groups.Clear(); stageStore.Save(loaded, true); loaded = stageStore.Load();
                    Assert(loaded.Entries.All(e => e.GroupId == null));
                    Store.Trim(loaded.Entries, 50, 20); Assert(loaded.Entries.Count == 20);
                }
                finally { new Store(root); }
            });
            check("自定义快捷键、暂停与容量设置持久化", delegate { var config = new HotkeySettings { Modifiers = 6, Key = 0x4B, Paused = true, MaxItems = 300, MaxMegabytes = 60 }; config.Save(root); var read = HotkeySettings.Load(root); Assert(read.Modifiers == 6 && read.Key == 0x4B && read.Paused && read.MaxItems == 300 && read.MaxMegabytes == 60 && read.Label == "Ctrl + Shift + K"); });
            check("快捷键校验和数字显示", delegate { Assert(!HotkeySettings.Valid(0, 0x41) && !HotkeySettings.Valid(4, 0x41) && HotkeySettings.Valid(3, 0x31) && HotkeySettings.Valid(2, 0x87)); Assert(new HotkeySettings { Modifiers = 2, Key = 0x31 }.Label == "Ctrl + 1"); });
            check("原生后台队列保留文本、文件和时间", delegate
            {
                AgentIntegrationTest.WriteStage(root, 1, Encoding.Unicode.GetBytes("暂存文本\r\n第二行"), 1);
                AgentIntegrationTest.WriteStage(root, 2, Encoding.Unicode.GetBytes(Path.Combine(root, "file.txt") + "\0\0"), 2);
                var files = StageProcessor.Files(root); var text = StageProcessor.Read(files[0]); var path = StageProcessor.Read(files[1]);
                Assert(text.Kind == "Text" && text.Text == "暂存文本\r\n第二行" && (DateTime.Now - text.Time).TotalSeconds < 5 && path.Kind == "File" && path.Paths.Length == 1);
                foreach (var file in files) File.Delete(file);
            });
            check("旧版历史缺少备注与置顶字段仍可读取", delegate
            {
                File.WriteAllText(Path.Combine(root, "history.json"), "{\"Entries\":[{\"Id\":\"legacy\",\"Kind\":\"Text\",\"Text\":\"旧收藏\",\"Favorite\":true}],\"MaxItems\":500,\"MaxMegabytes\":100}");
                var entry = store.Load().Entries.Single(); Assert(entry.Favorite && !entry.Pinned && !entry.HasNote && entry.Note == null);
            });
            ClipEntry image = null;
            check("纯文本与换行完整保留", delegate { var d = new DataObject(); d.SetText("中文\r\n第二行 🙂"); var p = ClipboardService.Read(d); Assert(p.Kind == "Text" && p.Text == "中文\r\n第二行 🙂"); });
            check("HTTPS、FTP、mailto 链接分类", delegate { foreach (var value in new[] { "https://example.com/a?q=你好", "ftp://example.com/file", "mailto:hello@example.com" }) Assert(ClipboardService.IsLink(value)); });
            check("普通文本及非网页协议不识别为链接", delegate { foreach (var value in new[] { "没有网址的普通说明", "javascript:alert(1)", "file:///C:/Windows" }) Assert(!ClipboardService.IsLink(value)); });
            check("空数据对象不产生历史", delegate { Assert(ClipboardService.Read(new DataObject()) == null); });
            check("隐私排除标记被尊重", delegate { var d = new DataObject(); d.SetText("secret"); d.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[] { 1 })); Assert(ClipboardService.Read(d) == null); });
            check("Clipboard Viewer Ignore 与 CanIncludeInClipboardHistory 隐私标记", delegate
            {
                var ignore = new DataObject(); ignore.SetText("secret"); ignore.SetData("Clipboard Viewer Ignore", new MemoryStream(new byte[] { 0 })); Assert(ClipboardService.Read(ignore) == null);
                var optOut = new DataObject(); optOut.SetText("secret"); optOut.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0u))); Assert(ClipboardService.Read(optOut) == null);
                var allowed = new DataObject(); allowed.SetText("visible"); allowed.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(1u))); Assert(ClipboardService.Read(allowed).Text == "visible");
            });
            check("超限文本被拒绝", delegate { var d = new DataObject(); d.SetText(new string('a', ClipboardService.MaxTextLength + 1)); ExpectInvalid(() => ClipboardService.Read(d)); });
            check("文件优先于文本，路径完整", delegate { var d = new DataObject(); d.SetData("FileDrop", new[] { Path.Combine(root, "不存在.txt"), root }); d.SetText("文件说明"); var p = ClipboardService.Read(d); Assert(p.Kind == "File" && p.Paths.Length == 2); });
            check("图片文件按扩展名归类并保留原文件路径", delegate
            {
                var png = Path.Combine(root, "设计图.PNG");
                var jpg = Path.Combine(root, "照片.jpg");
                var folder = Directory.CreateDirectory(Path.Combine(root, "目录.png")).FullName;
                var data = new DataObject(); data.SetData(DataFormats.FileDrop, new[] { png, jpg });
                var entry = ClipboardService.Materialize(ClipboardService.Read(data));
                Assert(entry.Kind == "File" && entry.Category == "Image" && entry.KindLabel == "图片" && entry.Paths.SequenceEqual(new[] { png, jpg }));
                Assert(ClipboardService.Matches(entry, "Image", false, "设计图") && !ClipboardService.Matches(entry, "File", false, ""));
                foreach (var paths in new[] { new[] { folder }, new[] { png, Path.Combine(root, "说明.txt") } })
                {
                    data.SetData(DataFormats.FileDrop, paths);
                    Assert(ClipboardService.Materialize(ClipboardService.Read(data)).Category == "File");
                }
                Assert(ClipboardService.Materialize(ClipboardService.ReadText(png, DateTime.Now)).Category == "File");
            });
            check("旧图片文件历史与后台文件队列归入图片并保留收藏备注", delegate
            {
                var path = Path.Combine(root, "原图.webp");
                var stage = new CapturePayload { Kind = "File", Paths = new[] { path }, Time = DateTime.Now };
                var old = ClipboardService.Materialize(stage);
                old.Favorite = true; old.Note = "原图备注";
                store.Save(new AppState { Entries = new List<ClipEntry> { old } }, true);
                Assert(store.Load().Entries.Single().Category == "Image");
                AgentIntegrationTest.WriteStage(root, 2, Encoding.Unicode.GetBytes(path + "\0\0"), 1);
                Assert(StageProcessor.Run(root) == 0);
                var loaded = store.Load().Entries.Single();
                Assert(loaded.Id == old.Id && loaded.Category == "Image" && loaded.Paths.Single() == path && loaded.Favorite && loaded.Note == old.Note);
            });
            check("无效的相对文件路径被跳过", delegate { var d = new DataObject(); d.SetData("FileDrop", new[] { "relative.txt" }); Assert(ClipboardService.Read(d) == null); });
            check("一千个以上文件被拒绝", delegate { var d = new DataObject(); d.SetData("FileDrop", Enumerable.Repeat(root, 1001).ToArray()); ExpectInvalid(() => ClipboardService.Read(d)); });
            check("透明图片保存、原图及缩略图可读", delegate
            {
                var pixels = new byte[] { 10, 20, 30, 255, 0, 0, 0, 0 };
                var bitmap = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 8); bitmap.Freeze();
                var d = new DataObject(); d.SetImage(bitmap); image = ClipboardService.Materialize(ClipboardService.Read(d));
                var read = ClipEntry.ReadBitmap(Store.Resolve(image.ImageFile), 0); Assert(read != null && read.PixelWidth == 2 && image.Width == 2 && File.Exists(Store.Resolve(image.ThumbnailFile)));
                var converted = new FormatConvertedBitmap(read, PixelFormats.Bgra32, null, 0); var result = new byte[8]; converted.CopyPixels(result, 8, 0); Assert(result[3] == 255 && result[7] == 0);
            });
            check("PNG 剪贴板流被识别", delegate { var d = new DataObject(); d.SetData("PNG", new MemoryStream(File.ReadAllBytes(Store.Resolve(image.ImageFile)))); var p = ClipboardService.Read(d); Assert(p.Kind == "Image" && p.Image.PixelWidth == 2); });
            check("细长图片缩略图不被放大解码", delegate
            {
                var bitmap = BitmapSource.Create(2, 4000, 96, 96, PixelFormats.Bgra32, null, new byte[2 * 4000 * 4], 8); bitmap.Freeze();
                var value = ClipboardService.Materialize(new CapturePayload { Kind = "Image", Image = bitmap, Time = DateTime.Now });
                var thumb = ClipEntry.ReadBitmap(Store.Resolve(value.ThumbnailFile), 0); Assert(thumb.PixelWidth <= 640 && thumb.PixelHeight <= 640);
                var detail = ClipEntry.ReadBitmap(Store.Resolve(value.ImageFile), 0, 600); Assert(detail.PixelHeight <= 600 && detail.PixelWidth <= 2);
                ClipboardService.DiscardImages(value);
            });
            check("重复内容具有一致指纹", delegate { var p = new CapturePayload { Kind = "Text", Text = "same", Time = DateTime.Now }; Assert(ClipboardService.Materialize(p).Fingerprint == ClipboardService.Materialize(p).Fingerprint); p.Text = "different"; Assert(ClipboardService.Materialize(p).Fingerprint != ClipboardService.Materialize(new CapturePayload { Kind = "Text", Text = "same" }).Fingerprint); });
            check("列表标题与摘要只读开头且与原算法逐字一致", delegate
            {
                Func<string, string> oldTitle = text => { var value = text.Replace("\r", "").Split('\n').FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? "空白文本"; return value.Length > 140 ? value.Substring(0, 140) + "…" : value; };
                Func<string, string> oldSummary = text => { var value = text.Replace("\r", "").Replace("\n", "  "); return value.Length > 260 ? value.Substring(0, 260) + "…" : value; };
                var samples = new List<string> { "", "\n", " \r\n\t\n", "a", "\r\n\r\n  标题 \r\n第二行", "x\ry\nz", new string('长', 139) + "\r", new string('长', 140), new string('长', 141), new string('\n', 300), "  \n" + new string('a', 500) };
                var random = new Random(3); const string alphabet = "ab \t\r\n中文。";
                for (int i = 0; i < 400; i++) { var chars = new char[random.Next(0, 700)]; for (int j = 0; j < chars.Length; j++) chars[j] = alphabet[random.Next(alphabet.Length)]; samples.Add(new string(chars)); }
                foreach (var text in samples) Assert(ClipEntry.FirstLine(text, 140) == oldTitle(text) && ClipEntry.Flatten(text, 260) == oldSummary(text));
                var huge = new ClipEntry { Kind = "Text", Text = "首行\r\n" + new string('x', ClipboardService.MaxTextLength - 10) };
                Assert(huge.Title == "首行" && huge.Summary.Length == 261 && huge.Summary.EndsWith("…"));
            });
            check("悬停预览直接解码缩略图，旧的小缩略图回退原图", delegate
            {
                var pixels = new byte[1200 * 800 * 4]; for (int i = 0; i < pixels.Length; i += 4) { pixels[i] = (byte)(i / 4 % 1200 / 5); pixels[i + 3] = 255; }
                var bitmap = BitmapSource.Create(1200, 800, 96, 96, PixelFormats.Bgra32, null, pixels, 1200 * 4); bitmap.Freeze();
                var entry = ClipboardService.Materialize(new CapturePayload { Kind = "Image", Image = bitmap, Time = DateTime.Now });
                try
                {
                    string original = Store.Resolve(entry.ImageFile), moved = original + ".moved";
                    File.Move(original, moved);
                    var fromThumbnail = ImageCache.Read(entry, 480, true).GetAwaiter().GetResult();
                    Assert(fromThumbnail != null && fromThumbnail.Bitmap.PixelWidth == 480 && fromThumbnail.Width == 1200 && ImageCache.Read(entry, 480).GetAwaiter().GetResult() == null);
                    File.Move(moved, original);
                    using (var stream = File.Create(Store.Resolve(entry.ThumbnailFile))) { var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(new TransformedBitmap(bitmap, new ScaleTransform(200.0 / 1200, 200.0 / 1200)))); encoder.Save(stream); }
                    var fromOriginal = ImageCache.Read(entry, 480, true).GetAwaiter().GetResult();
                    Assert(fromOriginal != null && fromOriginal.Bitmap.PixelWidth == 480);
                }
                finally { ClipboardService.DiscardImages(entry); }
            });
            check("逐字段搜索与原拼接搜索结果一致", delegate
            {
                Func<ClipEntry, string, bool> oldMatches = (e, q) => ((e.Text ?? "") + "\n" + (e.Paths == null ? "" : string.Join("\n", e.Paths)) + "\n" + e.Title + "\n" + (e.Note ?? "")).IndexOf(q.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
                var random = new Random(5); const string alphabet = "aB 中文\r\n.\\:", pathAlphabet = "aB 中文._-\\";
                Func<int, string> words = max => { var chars = new char[random.Next(0, max)]; for (int j = 0; j < chars.Length; j++) chars[j] = alphabet[random.Next(alphabet.Length)]; return new string(chars); };
                Func<int, string> pathPart = max => { var chars = new char[random.Next(1, max)]; for (int j = 0; j < chars.Length; j++) chars[j] = pathAlphabet[random.Next(pathAlphabet.Length)]; return new string(chars); };
                for (int i = 0; i < 300; i++)
                {
                    var entry = i % 3 == 0 ? new ClipEntry { Kind = "File", Paths = new[] { @"D:\" + pathPart(12), @"E:\" + pathPart(12) }, Note = i % 2 == 0 ? words(10) : null }
                        : i % 3 == 1 ? new ClipEntry { Kind = "Image", Width = random.Next(1, 3000), Height = random.Next(1, 3000), Note = words(8) }
                        : new ClipEntry { Kind = "Text", Text = words(60), Note = i % 2 == 0 ? words(10) : null };
                    string joined = (entry.Text ?? "") + "\n" + (entry.Paths == null ? "" : string.Join("\n", entry.Paths)) + "\n" + entry.Title + "\n" + (entry.Note ?? "");
                    for (int q = 0; q < 12; q++)
                    {
                        int start = random.Next(joined.Length), length = random.Next(1, 7);
                        string query = q % 3 == 0 ? words(4) : joined.Substring(start, Math.Min(length, joined.Length - start));
                        if (string.IsNullOrWhiteSpace(query)) continue;
                        Assert(ClipboardService.Matches(entry, "All", false, query) == oldMatches(entry, query));
                    }
                }
            });
            check("过滤分类、收藏与大小写搜索", delegate { var e = new ClipEntry { Kind = "Link", Text = "https://EXAMPLE.com/path", Favorite = true }; Assert(ClipboardService.Matches(e, "Link", true, "example")); Assert(!ClipboardService.Matches(e, "Text", false, "")); e.Favorite = false; Assert(!ClipboardService.Matches(e, "All", true, "")); });
            check("文件名可搜索", delegate { var e = new ClipEntry { Kind = "File", Paths = new[] { Path.Combine(root, "项目方案.docx") } }; Assert(ClipboardService.Matches(e, "File", false, "方案")); });
            check("备注独立于收藏并支持中文及大小写搜索", delegate
            {
                var entry = new ClipEntry { Kind = "Text", Text = "原始内容", Favorite = true, Note = "服务器 SSH\n部署用途" };
                Assert(ClipboardService.Matches(entry, "All", true, "部署") && ClipboardService.Matches(entry, "All", true, "ssh") && entry.HasNote && entry.Text == "原始内容");
                entry.Favorite = false; Assert(entry.HasNote && entry.IsProtected && ClipboardService.Matches(entry, "All", false, "部署") && ClipboardService.Matches(entry, "Notes", false, "ssh"));
                entry.Note = " \r\n"; Assert(!entry.HasNote && !entry.IsProtected && !ClipboardService.Matches(entry, "Notes", false, ""));
                entry.Favorite = true; Assert(!entry.HasNote && entry.IsProtected && !ClipboardService.Matches(entry, "Notes", false, ""));
            });
            check("容量清理保留未收藏但有备注的记录", delegate
            {
                var noted = new ClipEntry { Id = "noted", Kind = "Text", Note = "保留说明", Bytes = 4 * 1048576 };
                var favorite = new ClipEntry { Id = "starred", Kind = "Text", Favorite = true, Bytes = 4 * 1048576 };
                var items = new List<ClipEntry> { new ClipEntry { Id = "ordinary", Bytes = 100 }, noted, favorite };
                Store.Trim(items, 1, 1); Assert(items.Count == 2 && items.Contains(noted) && items.Contains(favorite));
                noted.Note = ""; Store.Trim(items, 1, 1); Assert(items.Count == 1 && items[0] == favorite);
            });
            check("数量清理保留所有类型的分组记录并先删除最早普通记录", delegate
            {
                var grouped = new[] { "Text", "Link", "Image", "File" }.Select(kind => new ClipEntry { Id = "group-" + kind, Kind = kind, GroupId = "work", Bytes = 100 }).ToList();
                var newest = new ClipEntry { Id = "ordinary-new", Bytes = 100 };
                var oldest = new ClipEntry { Id = "ordinary-old", Bytes = 100 };
                var items = new List<ClipEntry> { newest, oldest }; items.AddRange(grouped);
                Store.Trim(items, 5, 100);
                Assert(items.Count == 5 && items.Contains(newest) && !items.Contains(oldest) && grouped.All(items.Contains));
                Store.Trim(items, 1, 100);
                Assert(items.Count == 4 && grouped.All(items.Contains));
            });
            check("容量清理允许分组记录超限，移出分组后按收藏备注保护", delegate
            {
                var grouped = new ClipEntry { Id = "group-large", GroupId = "work", Bytes = 4 * 1048576 };
                var items = new List<ClipEntry> { new ClipEntry { Id = "ordinary", Bytes = 100 }, grouped };
                Store.Trim(items, 500, 1); Assert(items.Count == 1 && items[0] == grouped);
                grouped.GroupId = null; grouped.Favorite = true;
                Store.Trim(items, 500, 1); Assert(items.Contains(grouped));
                grouped.Favorite = false; grouped.Note = "保留";
                Store.Trim(items, 500, 1); Assert(items.Contains(grouped));
                grouped.Note = "";
                Store.Trim(items, 500, 1); Assert(items.Count == 0);
                items.Add(new ClipEntry { Id = "blank-group", GroupId = " \t", Bytes = 4 * 1048576 });
                Store.Trim(items, 500, 1); Assert(items.Count == 0);
            });
            check("备注与收藏四种组合持久化及后台去重保持独立", delegate
            {
                var values = new List<ClipEntry> {
                    new ClipEntry { Id = "neither", Kind = "Text", Text = "普通内容", Fingerprint = "neither" },
                    new ClipEntry { Id = "note-only", Kind = "Text", Text = "备注内容", Note = "独立备注", Fingerprint = "note-only" },
                    new ClipEntry { Id = "favorite-only", Kind = "Text", Favorite = true },
                    new ClipEntry { Id = "both", Kind = "Text", Favorite = true, Note = "同时存在" } };
                store.Save(new AppState { Entries = values }, true); var loaded = store.Load();
                Assert(!loaded.Entries.Single(e => e.Id == "neither").IsProtected);
                Assert(loaded.Entries.Single(e => e.Id == "note-only").HasNote && !loaded.Entries.Single(e => e.Id == "note-only").Favorite);
                Assert(!loaded.Entries.Single(e => e.Id == "favorite-only").HasNote && loaded.Entries.Single(e => e.Id == "favorite-only").Favorite);
                Assert(loaded.Entries.Single(e => e.Id == "both").HasNote && loaded.Entries.Single(e => e.Id == "both").Favorite);
                StageProcessor.Accept(loaded.Entries, new ClipEntry { Kind = "Text", Fingerprint = "note-only", CopiedAt = DateTime.Now });
                Assert(loaded.Entries.Count == 4 && loaded.Entries[0].Note == "独立备注" && !loaded.Entries[0].Favorite);
            });
            check("后台重复复制保留备注置顶且不回退较新的复制时间", delegate
            {
                var time = DateTime.Now;
                var entry = new ClipEntry { Id = "favorite", Kind = "Text", Text = "内容", Fingerprint = "same", Favorite = true, Pinned = true, Note = "备注", CopiedAt = time };
                var items = new List<ClipEntry> { entry };
                StageProcessor.Accept(items, new ClipEntry { Kind = "Text", Fingerprint = "same", CopiedAt = time.AddMinutes(-5) });
                Assert(items.Count == 1 && items[0] == entry && entry.CopiedAt == time && entry.Note == "备注" && entry.Pinned && entry.Favorite);
                StageProcessor.Accept(items, new ClipEntry { Kind = "Text", Fingerprint = "same", CopiedAt = time.AddMinutes(5) });
                Assert(items.Count == 1 && entry.CopiedAt == time.AddMinutes(5) && entry.Note == "备注" && entry.Pinned);
            });
            check("数量清理优先保留收藏", delegate { var items = new List<ClipEntry> { new ClipEntry { Id = "new" }, new ClipEntry { Id = "old", Favorite = true } }; Store.Trim(items, 1, 100); Assert(items.Count == 1 && items[0].Id == "old"); });
            check("容量清理与收藏超限", delegate { var items = new List<ClipEntry> { new ClipEntry { Id = "new", Bytes = 3 * 1048576 }, new ClipEntry { Id = "old", Bytes = 1048576 } }; Store.Trim(items, 500, 3); Assert(items.Count == 1 && items[0].Id == "new"); items[0].Favorite = true; Store.Trim(items, 500, 1); Assert(items.Count == 1); });
            check("保存及加载文本、收藏、暂停、复制时间", delegate
            {
                var value = new ClipEntry { Id = "persist", Kind = "Text", Text = "保存测试\r\n中文", Favorite = true, Pinned = true, Note = "常用命令\n第二行备注", CopiedAt = new DateTime(2026, 10, 9, 12, 34, 56), Bytes = 40 };
                store.Save(new AppState { Entries = new List<ClipEntry> { value, image }, Paused = true });
                var loaded = store.Load(); Assert(loaded.Entries.Count == 2 && loaded.Paused && loaded.Entries.First(e => e.Id == "persist").Favorite && loaded.Entries.First(e => e.Id == "persist").Text == value.Text && loaded.Entries.First(e => e.Id == "persist").CopiedAt == value.CopiedAt);
                Assert(loaded.Entries.First(e => e.Id == "persist").Note == value.Note && loaded.Entries.First(e => e.Id == "persist").Pinned);
            });
            check("原子保存保留恢复备份和引用图片", delegate { store.Save(new AppState()); Assert(File.Exists(Path.Combine(root, "history.json.bak")) && File.Exists(Store.Resolve(image.ImageFile))); Assert(!File.Exists(Path.Combine(root, "history.json.tmp"))); });
            check("损坏历史从备份恢复且保留损坏文件", delegate { File.WriteAllText(Path.Combine(root, "history.json"), "broken-json"); var recovered = store.Load(); Assert(recovered.Entries.Count == 2 && !string.IsNullOrEmpty(store.Notice)); Assert(Directory.GetFiles(root, "history.damaged-*.json").Length > 0); });
            check("显式删除刷新备份并清理原图", delegate { store.Save(new AppState(), true); Assert(!File.Exists(Store.Resolve(image.ImageFile)) && !File.Exists(Store.Resolve(image.ThumbnailFile))); File.WriteAllText(Path.Combine(root, "history.json"), "broken-again"); Assert(store.Load().Entries.Count == 0); });
            check("图片引用不能越过数据目录", delegate { Assert(Store.Resolve("../outside.png") == null && Store.Resolve(Path.Combine(root, "absolute.png")) == null && Store.Resolve("images/safe.png") != null); });
            check("两份历史均损坏时保留文件并返回空历史", delegate { File.WriteAllText(Path.Combine(root, "history.json"), "broken"); File.WriteAllText(Path.Combine(root, "history.json.bak"), "broken"); Assert(store.Load().Entries.Count == 0 && !string.IsNullOrEmpty(store.Notice)); });
            report.AppendLine("结果：" + passed + " 通过，" + failed + " 失败。");
            File.WriteAllText(Path.Combine(root, "self-test-results.txt"), report.ToString(), Encoding.UTF8);
            return failed == 0 ? 0 : 1;
        }
        private static void Assert(bool condition) { if (!condition) throw new InvalidOperationException("断言失败"); }
        private static void ExpectInvalid(Action action) { try { action(); } catch (InvalidDataException) { return; } throw new Exception("预期拒绝超限数据"); }
    }
}
