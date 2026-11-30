using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private async Task VerifyIndependentNotes(string output, Action<string, bool> assert)
        {
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); search.Clear();
            var originals = entries.ToArray();
            var image = originals.First(e => e.Kind == "Image");
            var fixtures = new[] {
                new ClipEntry { Id = "notes-text", Kind = "Text", Text = "独立备注文本", CopiedAt = DateTime.Now },
                new ClipEntry { Id = "notes-link", Kind = "Link", Text = "https://example.com/independent-notes", CopiedAt = DateTime.Now.AddSeconds(-1) },
                new ClipEntry { Id = "notes-image", Kind = "Image", ImageFile = image.ImageFile, ThumbnailFile = image.ThumbnailFile, Width = image.Width, Height = image.Height, CopiedAt = DateTime.Now.AddSeconds(-2) },
                new ClipEntry { Id = "notes-file", Kind = "File", Paths = new[] { Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "使用说明.md") }, CopiedAt = DateTime.Now.AddSeconds(-3) },
                new ClipEntry { Id = "notes-favorite-only", Kind = "Text", Text = "只收藏，不备注", Favorite = true, CopiedAt = DateTime.Now.AddSeconds(-4) },
                new ClipEntry { Id = "notes-ordinary", Kind = "Text", Text = "既不收藏，也不备注", CopiedAt = DateTime.Now.AddSeconds(-5) } };
            foreach (var fixture in fixtures) entries.Insert(0, fixture);
            RefreshUi(); list.SelectedItem = fixtures[0];
            assert("普通记录详情直接提供备注且不显示收藏置顶", Get<Button>("NoteButton").IsVisible && Get<Button>("PinButton").Visibility == Visibility.Collapsed && !fixtures[0].Favorite);
            int favoritesBefore = entries.Count(e => e.Favorite);
            TestNoteDialog("项目说明\n待核实", true, Path.Combine(output, "直接添加备注.png"));
            assert("直接备注不改变收藏及原始内容", fixtures[0].HasNote && !fixtures[0].Favorite && fixtures[0].Text == "独立备注文本" && entries.Count(e => e.Favorite) == favoritesBefore && Get<Border>("DetailNoteBorder").IsVisible);
            TestNoteDialog("取消的修改", false);
            assert("取消编辑保留独立备注", fixtures[0].Note == "项目说明\n待核实" && !fixtures[0].Favorite);
            foreach (var fixture in fixtures.Skip(1).Take(3))
            {
                PrepareEntryContextMenu(fixture);
                assert(fixture.Kind + "未收藏记录右键可添加备注", (string)EntryAction("Note").Header == "添加备注");
                TestNoteDialog(fixture.Kind == "Link" ? "接口资料" : fixture.Kind == "Image" ? "设计素材" : "本地说明文档", true, null,
                    () => EntryAction("Note").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
                assert(fixture.Kind + "备注保存且保持未收藏", fixture.HasNote && !fixture.Favorite);
            }
            list.SelectedItem = fixtures[1]; ToggleFavorite();
            assert("收藏不会新增或更改备注", fixtures[1].Favorite && fixtures[1].Note == "接口资料" && !fixtures[4].HasNote);
            Get<Button>("NavNotes").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("备注页收录所有类型并独立于收藏筛选", filter == "Notes" && !favorites && list.Items.Count == 4 && fixtures.Take(4).All(f => list.Items.Contains(f)) && !list.Items.Contains(fixtures[4]) && !list.Items.Contains(fixtures[5]) && Get<TextBlock>("CountNotes").Text == "4");
            list.SelectedItem = fixtures[0]; list.ScrollIntoView(fixtures[0]); await Task.Delay(100); window.UpdateLayout();
            toastTimer.Stop(); Get<Border>("ToastBorder").Visibility = Visibility.Collapsed;
            Screenshot(Path.Combine(output, "备注标签页.png"));
            search.Text = "待核实"; await Task.Delay(220);
            assert("备注页按备注关键词搜索", list.Items.Count == 1 && list.Items[0] == fixtures[0]);
            search.Text = "使用说明"; await Task.Delay(220);
            assert("备注页仍支持文件名搜索", list.Items.Count == 1 && list.Items[0] == fixtures[3]);
            search.Clear(); await Task.Delay(180);
            list.SelectedItem = fixtures[1]; ToggleFavorite();
            assert("取消收藏保留备注和备注页归属", !fixtures[1].Favorite && fixtures[1].HasNote && list.Items.Contains(fixtures[1]) && Get<TextBlock>("CountNotes").Text == "4");
            list.SelectedItem = fixtures[0]; ToggleFavorite(); TestNoteDialog("   \n", true);
            assert("移除备注不取消收藏并更新备注页计数", fixtures[0].Favorite && !fixtures[0].HasNote && !list.Items.Contains(fixtures[0]) && Get<TextBlock>("CountNotes").Text == "3");
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); search.Text = "设计素材"; await Task.Delay(220);
            assert("全部记录可搜索未收藏记录的备注", list.Items.Count == 1 && list.Items[0] == fixtures[2]);
            search.Clear(); await Task.Delay(180);
            saveTimer.Stop(); SaveNow(); await saveTail;
            var loaded = store.Load();
            assert("备注与收藏独立状态保存后可重新读取", loaded.Entries.Single(e => e.Id == fixtures[0].Id).Favorite && !loaded.Entries.Single(e => e.Id == fixtures[0].Id).HasNote && !loaded.Entries.Single(e => e.Id == fixtures[1].Id).Favorite && loaded.Entries.Single(e => e.Id == fixtures[1].Id).Note == "接口资料");
            list.SelectedItem = fixtures[1];
            TestNoticeDialog("删除备注记录", dialog => ((Button)dialog.FindName("NoticeCancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), DeleteSelected);
            assert("未收藏的备注记录删除时同样确认，取消会保留", entries.Contains(fixtures[1]) && fixtures[1].HasNote);
            var favoriteFlags = originals.ToDictionary(e => e.Id, e => e.Favorite);
            foreach (var original in originals) original.Favorite = true;
            TestNoticeDialog("清空历史", dialog => ((Button)dialog.FindName("NoticeAcceptButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), ClearHistory);
            assert("清空只删除普通历史，独立备注和收藏均保留", !entries.Contains(fixtures[5]) && fixtures.Take(5).All(f => entries.Contains(f)));
            foreach (var original in originals) { original.Favorite = favoriteFlags[original.Id]; original.Refresh(); }
            foreach (var fixture in fixtures) entries.Remove(fixture);
            view.Refresh(); Get<Button>("NavNotes").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("无备注时显示独立空状态", list.Items.Count == 0 && Get<TextBlock>("EmptyTitle").Text == "暂无备注" && Get<TextBlock>("CountNotes").Text == "0");
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); RefreshUi(); RefreshDetails(); QueueSave(true);
        }
    }
}
