using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private void TestNoteDialog(string text, bool save, string screenshot = null, Action open = null)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            timer.Tick += delegate
            {
                var dialog = app.Windows.Cast<Window>().FirstOrDefault(w => w.Title == "添加备注" || w.Title == "编辑备注");
                if (dialog == null) return;
                timer.Stop();
                ((TextBox)dialog.FindName("NoteEditor")).Text = text;
                if (screenshot != null) ScreenshotWindow(dialog, screenshot);
                ((Button)dialog.FindName(save ? "NoteSaveButton" : "NoteCancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            timer.Start();
            if (open == null) Get<Button>("NoteButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); else open();
            timer.Stop();
        }
        private async Task VerifyFavoriteFeatures(string output, Action<string, bool> assert)
        {
            var email = entries.First(e => e.Id == "demo-email");
            var note = entries.First(e => e.Id == "demo-note");
            var originalEmailTime = email.CopiedAt; var originalNoteTime = note.CopiedAt;
            email.CopiedAt = DateTime.Now.AddDays(-2); note.CopiedAt = DateTime.Now.AddDays(-1); view.Refresh();
            list.SelectedItem = email;
            assert("收藏详情显示备注与置顶入口", Get<StackPanel>("EntryTools").IsVisible && Get<Button>("NoteButton").IsVisible && Get<Button>("PinButton").IsVisible);
            string text = "常用回复\n发送资料前确认附件";
            TestNoteDialog(text, true, Path.Combine(output, "备注编辑.png"));
            assert("多行备注保存并同步详情与列表绑定", email.Note == text && email.HasNote && email.NotePreview.Contains("确认附件") && Get<TextBlock>("DetailNote").Text == text && Get<Border>("DetailNoteBorder").IsVisible);
            TestNoteDialog("取消的内容", false);
            assert("取消编辑保留原备注", email.Note == text);
            search.Text = "确认附件"; await Task.Delay(220);
            assert("备注关键词可筛选收藏", list.Items.Count == 1 && list.Items[0] == email);
            search.Clear(); await Task.Delay(220); list.SelectedItem = email;
            Get<Button>("PinButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("较旧收藏置顶后排在首位且保持选中", email.Pinned && list.Items[0] == email && Selected == email && Get<TextBlock>("PinLabel").Text == "取消置顶");
            list.SelectedItem = note; int notePosition = list.Items.IndexOf(note); RecordSuccessfulCopy(note);
            assert("重新复制更新详情时间、留在原位且置顶优先", email == list.Items[0] && list.Items.IndexOf(note) == notePosition && Selected == note && (DateTime.Now - note.CopiedAt).TotalSeconds < 2 && Get<TextBlock>("DetailTime").Text == note.FullTime);
            list.SelectedItem = email;
            window.UpdateLayout(); Screenshot(Path.Combine(output, "收藏备注与置顶.png"));
            saveTimer.Stop(); SaveNow(); await saveTail;
            var restored = store.Load().Entries.First(e => e.Id == email.Id);
            assert("备注置顶与最近复制时间重新加载后保留", LastSaveError == null && restored.Note == text && restored.Pinned && Math.Abs((store.Load().Entries.First(e => e.Id == note.Id).CopiedAt - note.CopiedAt).TotalMilliseconds) < 1);
            Get<Button>("PinButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("取消置顶后恢复最近复制排序", !email.Pinned && list.Items[0] == note && Selected == email);
            email.Pinned = true; note.Pinned = true; view.Refresh();
            assert("多条置顶按最近复制时间排序", list.Items[0] == note);
            list.SelectedItem = email; ToggleFavorite();
            assert("取消收藏同步取消置顶", !email.Favorite && !email.Pinned && !list.Items.Contains(email));
            email.Favorite = true; note.Pinned = false; view.Refresh(); list.SelectedItem = email; RefreshUi(); RefreshDetails();
            assert("重新收藏保留已有备注", email.Note == text && email.HasNote);
            window.Width = 980; window.Height = 660; await Task.Delay(100); window.UpdateLayout();
            var copy = Get<Button>("CopyButton"); var pin = Get<Button>("PinButton"); var edit = Get<Button>("NoteButton");
            assert("最小窗口下备注置顶和复制按钮布局完整", new[] { copy, pin, edit }.All(button =>
            {
                var position = button.TranslatePoint(new Point(), window);
                return button.IsVisible && position.X >= 0 && position.Y >= 0 && position.X + button.ActualWidth <= window.ActualWidth && position.Y + button.ActualHeight <= window.ActualHeight;
            }));
            Screenshot(Path.Combine(output, "收藏最小窗口.png"));
            var titleBar = Get<Border>("TitleBar");
            assert("整条标题栏空白含左右留白均能命中拖动区域", new[] { 10.0, window.ActualWidth / 2, window.ActualWidth - 145 }.All(x =>
            {
                var hit = window.InputHitTest(new Point(x, 24)) as DependencyObject;
                return hit != null && (hit == titleBar || titleBar.IsAncestorOf(hit)) && FindAncestor<Button>(hit) == null;
            }));
            foreach (var name in new[] { "MinimizeButton", "MaximizeButton", "CloseButton" })
            {
                var button = Get<Button>(name); var position = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), window);
                assert(name + "保持独立按钮命中", FindAncestor<Button>(window.InputHitTest(position) as DependencyObject) == button);
            }
            TestNoteDialog("", true);
            assert("留空保存可删除备注并收起展示", !email.HasNote && Get<Border>("DetailNoteBorder").Visibility == Visibility.Collapsed);
            var picture = entries.First(entry => entry.Kind == "Image");
            picture.Favorite = true; picture.Note = "图片收藏备注"; picture.Pinned = true; picture.Refresh(); view.Refresh();
            list.SelectedItem = picture; list.ScrollIntoView(picture); await Task.Delay(100); window.UpdateLayout();
            var pictureContainer = list.ItemContainerGenerator.ContainerFromItem(picture) as FrameworkElement;
            var presenter = VisualChild<ContentPresenter>(pictureContainer);
            var pictureNote = presenter.ContentTemplate.FindName("PictureNote", presenter) as Border;
            assert("收藏图片显示备注与置顶并同步详情", pictureNote.IsVisible && picture.PinGlyph.Length > 0 && Get<TextBlock>("DetailNote").Text == picture.Note);
            Get<Button>("NavImage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(100); window.UpdateLayout();
            pictureContainer = list.ItemContainerGenerator.ContainerFromItem(picture) as FrameworkElement;
            presenter = VisualChild<ContentPresenter>(pictureContainer);
            // Gallery tiles use their own template, which has no row note at all.
            pictureNote = presenter.ContentTemplate.FindName("PictureNote", presenter) as Border;
            assert("图片网格保持固定卡片高度不挤压图片", (pictureNote == null || !pictureNote.IsVisible) && Get<TextBlock>("DetailNote").Text == picture.Note);
            picture.Favorite = false; picture.Pinned = false; picture.Note = null; picture.Refresh(); RefreshUi();
            window.Width = 1120; window.Height = 760;
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var originalTimes = entries.ToDictionary(entry => entry.Id, entry => entry.CopiedAt);
            // Distinct times make the expected order independent of how the view orders equal keys.
            var yesterday = DateTime.Now.AddDays(-1); int age = 0;
            foreach (var entry in entries) { entry.CopiedAt = yesterday.AddMinutes(-age++); entry.Refresh(); }
            view.Refresh();
            var copied = new List<ClipEntry>();
            foreach (string kind in new[] { "Text", "Link", "Image", "File" })
            {
                var entry = entries.First(e => e.Kind == kind); int position = list.Items.IndexOf(entry);
                list.SelectedItem = entry; RecordSuccessfulCopy(entry); copied.Add(entry);
                assert(kind + "复制成功后更新时间、留在原位且不增加重复条目", list.Items.IndexOf(entry) == position && Selected == entry && entries.Count == 6 && entry.CopiedAt >= DateTime.Now.AddSeconds(-2) && entry.ListedAt <= yesterday && Get<TextBlock>("DetailTime").Text == entry.FullTime);
            }
            var positions = copied.ToDictionary(entry => entry, entry => list.Items.IndexOf(entry));
            view.Refresh();
            assert("收藏、备注等刷新列表时刚复制的记录不跳动", copied.All(entry => list.Items.IndexOf(entry) == positions[entry]));
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("切换列表后刚复制的记录排到最前", new HashSet<object>(list.Items.Cast<object>().Take(copied.Count)).SetEquals(copied) && copied.All(entry => entry.ListedAt == entry.CopiedAt));
            var oldest = (ClipEntry)list.Items[list.Items.Count - 1]; await Task.Delay(40);
            list.SelectedItem = oldest; RecordSuccessfulCopy(oldest);
            assert("复制最末尾的记录后仍在末尾", list.Items[list.Items.Count - 1] == oldest);
            search.Text = "x"; search.Clear(); await Task.Delay(220);
            assert("修改搜索后刚复制的记录排到最前", list.Items[0] == oldest);
            // Trimming goes by copy time: a record copied again keeps its place in the collection but is not the oldest.
            var stale = new ClipEntry { Id = "trim-stale", Kind = "Text", Text = "容量清理：较早复制", CopiedAt = DateTime.Now.AddDays(-3), Bytes = 1 };
            var recopied = new ClipEntry { Id = "trim-recopied", Kind = "Text", Text = "容量清理：重新复制", CopiedAt = DateTime.Now.AddDays(-4), Bytes = 1 };
            entries.Add(stale); entries.Add(recopied); list.SelectedItem = recopied; RecordSuccessfulCopy(recopied);
            int maxItems = state.MaxItems; state.MaxItems = entries.Count - 1; TrimEntries(); state.MaxItems = maxItems;
            assert("容量清理按复制时间移除最早的记录", entries.Contains(recopied) && !entries.Contains(stale));
            entries.Remove(recopied); RefreshUi();
            var file = entries.First(e => e.Kind == "File"); var paths = file.Paths; var fileTime = file.CopiedAt;
            file.Paths = new[] { Path.Combine(Store.Root, "missing-copy-test-file") }; list.SelectedItem = file; CopySelected(false);
            assert("文件复制失败不更新时间", file.CopiedAt == fileTime);
            file.Paths = paths;
            foreach (var entry in entries) { entry.CopiedAt = originalTimes[entry.Id]; entry.Refresh(); }
            email.CopiedAt = originalEmailTime; note.CopiedAt = originalNoteTime;
            ReleaseListPositions(); email.Refresh(); note.Refresh(); view.Refresh(); RefreshUi(); RefreshDetails();
        }
    }
}
