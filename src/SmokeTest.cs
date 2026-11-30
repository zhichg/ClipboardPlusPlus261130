using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        public void SeedPreview()
        {
            entries.Clear();
            DateTime now = DateTime.Today.AddHours(14).AddMinutes(32);
            entries.Add(new ClipEntry { Id = "demo-note", Kind = "Text", Text = "关于下一次灵感\n\n把零散的想法收集起来，\n让每一次复制都有迹可循。\n\n• 简洁，让内容成为主角\n• 轻盈，安静地在后台陪伴\n• 本地保存，随时带走\n\n好的工具，是少一点打扰，\n多一点恰到好处。", Favorite = true, CopiedAt = now, Bytes = 360 });
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush((System.Windows.Media.Color)ColorConverter.ConvertFromString("#D7E6DD"), (System.Windows.Media.Color)ColorConverter.ConvertFromString("#F3E7D3"), 35), null, new Rect(0, 0, 960, 600));
                dc.DrawEllipse(Color("#F7F0D9"), null, new Point(714, 140), 63, 63);
                var back = new StreamGeometry(); using (var c = back.Open()) { c.BeginFigure(new Point(0, 405), true, true); c.BezierTo(new Point(200, 210), new Point(280, 250), new Point(470, 395), true, false); c.BezierTo(new Point(650, 490), new Point(755, 285), new Point(960, 300), true, false); c.LineTo(new Point(960, 600), true, false); c.LineTo(new Point(0, 600), true, false); } dc.DrawGeometry(Color("#92B3A1"), null, back);
                var front = new StreamGeometry(); using (var c = front.Open()) { c.BeginFigure(new Point(0, 500), true, true); c.BezierTo(new Point(190, 350), new Point(350, 400), new Point(520, 510), true, false); c.BezierTo(new Point(680, 610), new Point(810, 400), new Point(960, 445), true, false); c.LineTo(new Point(960, 600), true, false); c.LineTo(new Point(0, 600), true, false); } dc.DrawGeometry(Color("#547D67"), null, front);
            }
            var bitmap = new RenderTargetBitmap(960, 600, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual); bitmap.Freeze();
            var image = ClipboardService.Materialize(new CapturePayload { Kind = "Image", Image = bitmap, Time = now.AddMinutes(-3) }); entries.Add(image);
            entries.Add(new ClipEntry { Id = "demo-link", Kind = "Link", Text = "https://learn.microsoft.com/zh-cn/windows/", CopiedAt = now.AddMinutes(-7), Bytes = 52 });
            entries.Add(new ClipEntry { Id = "demo-file", Kind = "File", Paths = new[] { Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "使用说明.md"), Path.Combine(Store.Root, "图片素材.png") }, CopiedAt = now.AddMinutes(-12), Bytes = 200 });
            entries.Add(new ClipEntry { Id = "demo-task", Kind = "Text", Text = "今天的小计划\n整理项目资料 / 记录新想法 / 给工作留一点空白", CopiedAt = now.AddMinutes(-18), Bytes = 120 });
            entries.Add(new ClipEntry { Id = "demo-email", Kind = "Text", Text = "你好，附件是整理好的项目资料，请查收。\n如有需要调整的地方，随时联系我。", CopiedAt = now.AddMinutes(-25), Favorite = true, Bytes = 160 });
            RefreshUi(); list.SelectedIndex = 0;
        }
        private void Screenshot(string path)
        {
            ScreenshotWindow(window, path);
        }
        private void ScreenshotWindow(Window target, string path)
        {
            ScreenshotElement(target, path);
        }
        private void ScreenshotElement(FrameworkElement target, string path)
        {
            target.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)target.ActualWidth, (int)target.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            if (target is Window)
            {
                var backdrop = new DrawingVisual();
                using (var drawing = backdrop.RenderOpen()) drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, target.ActualWidth, target.ActualHeight));
                bmp.Render(backdrop);
            }
            bmp.Render(target);
            using (var stream = File.Create(path)) { var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bmp)); encoder.Save(stream); }
        }
        public void StartSmokeTest(string basePath)
        {
            string output = Path.GetFullPath(Path.Combine(Store.Root, "..")); Directory.CreateDirectory(output);
            window.Dispatcher.BeginInvoke(new Action(async delegate
            {
                var report = new StringBuilder(); bool success = true;
                Action<string, bool> assert = (name, ok) => { report.AppendLine((ok ? "PASS " : "FAIL ") + name); if (!ok) success = false; };
                Native.Point originalPointer;
                bool pointerSaved = GetGalleryTestCursor(out originalPointer);
                try
                {
                    await Task.Delay(500);
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "--link-recognition-test") >= 0)
                    {
                        await VerifyLinkRecognition(output, assert);
                        File.WriteAllText(Path.Combine(output, "ui-test-results.txt"), report.ToString(), Encoding.UTF8);
                        File.WriteAllText(Path.Combine(output, "ui-test-status.txt"), success ? "PASS" : "FAIL");
                        exitCode = success ? 0 : 1; Exit(); return;
                    }
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "--regex-search-test") >= 0)
                    {
                        await VerifyRegexSearch(output, assert);
                        File.WriteAllText(Path.Combine(output, "ui-test-results.txt"), report.ToString(), Encoding.UTF8);
                        File.WriteAllText(Path.Combine(output, "ui-test-status.txt"), success ? "PASS" : "FAIL");
                        exitCode = success ? 0 : 1; Exit(); return;
                    }
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "--workspace-memory-test") >= 0)
                    {
                        await VerifyWorkspaceMemory(output, assert);
                        File.WriteAllText(Path.Combine(output, "ui-test-results.txt"), report.ToString(), Encoding.UTF8);
                        File.WriteAllText(Path.Combine(output, "ui-test-status.txt"), success ? "PASS" : "FAIL");
                        exitCode = success ? 0 : 1; Exit(); return;
                    }
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "--smart-convert-test") >= 0)
                    {
                        await VerifySmartConvert(output, assert);
                        File.WriteAllText(Path.Combine(output, "ui-test-results.txt"), report.ToString(), Encoding.UTF8);
                        File.WriteAllText(Path.Combine(output, "ui-test-status.txt"), success ? "PASS" : "FAIL");
                        exitCode = success ? 0 : 1; Exit(); return;
                    }
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "--notebook-view-test") >= 0)
                    {
                        await VerifyNotebookQuotes(output, assert);
                        await VerifyPictureWindow(output, assert);
                        await VerifyNotebookOpening(output, assert);
                        if (reportNotebookOpening != null) report.AppendLine("INFO " + reportNotebookOpening);
                        File.WriteAllText(Path.Combine(output, "ui-test-results.txt"), report.ToString(), Encoding.UTF8);
                        File.WriteAllText(Path.Combine(output, "ui-test-status.txt"), success ? "PASS" : "FAIL");
                        exitCode = success ? 0 : 1; Exit(); return;
                    }
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "--checklist-edge-test") >= 0)
                    {
                        await VerifyChecklistClickAway(output, assert);
                        await VerifyChecklistBodyLines(output, assert);
                        File.WriteAllText(Path.Combine(output, "ui-test-results.txt"), report.ToString(), Encoding.UTF8);
                        File.WriteAllText(Path.Combine(output, "ui-test-status.txt"), success ? "PASS" : "FAIL");
                        exitCode = success ? 0 : 1; Exit(); return;
                    }
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "--checklist-test") >= 0)
                    {
                        await VerifyNotebookChecklist(output, assert);
                        await VerifyChecklistClickAway(output, assert);
                        await VerifyChecklistBodyLines(output, assert);
                        await VerifyNotebookTodos(output, assert);
                        File.WriteAllText(Path.Combine(output, "ui-test-results.txt"), report.ToString(), Encoding.UTF8);
                        File.WriteAllText(Path.Combine(output, "ui-test-status.txt"), success ? "PASS" : "FAIL");
                        exitCode = success ? 0 : 1; Exit(); return;
                    }
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "--notebook-todo-test") >= 0)
                    {
                        await VerifyNotebookTodos(output, assert);
                        File.WriteAllText(Path.Combine(output, "ui-test-results.txt"), report.ToString(), Encoding.UTF8);
                        File.WriteAllText(Path.Combine(output, "ui-test-status.txt"), success ? "PASS" : "FAIL");
                        exitCode = success ? 0 : 1; Exit(); return;
                    }
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "--notebook-search-test") >= 0)
                    {
                        await VerifyNotebookSearch(output, assert);
                        File.WriteAllText(Path.Combine(output, "ui-test-results.txt"), report.ToString(), Encoding.UTF8);
                        File.WriteAllText(Path.Combine(output, "ui-test-status.txt"), success ? "PASS" : "FAIL");
                        exitCode = success ? 0 : 1; Exit(); return;
                    }
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "--book-layout") >= 0)
                    {
                        VerifyBookLayout(output, assert);
                        File.WriteAllText(Path.Combine(output, "book-ui-results.txt"), report.ToString(), Encoding.UTF8);
                        exitCode = success ? 0 : 1; Exit(); return;
                    }
                    assert("主窗口加载并显示 6 条示例记录", window.IsVisible && list.Items.Count == 6 && window.ActualWidth >= 980);
                    assert("首次启动历史窗口焦点可直接使用类型快捷键", list.IsKeyboardFocusWithin);
                    Screenshot(Path.Combine(output, "主界面.png"));
                    var listTypeBar = TypeBarLayout();
                    Get<Button>("NavImage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(150); window.UpdateLayout();
                    assert("图片筛选铺满内容区并移除右侧预览", list.Items.Count == 1 && Selected.Kind == "Image" &&
                        !Get<Border>("DetailWorkspace").IsVisible && Get<Image>("DetailImage").Source == null && Grid.GetColumnSpan(Get<Grid>("HistoryWorkspace")) == 2);
                    assert("切换到图片网格后顶部类型标签与清空按钮的大小位置不变", SameTypeBarLayout(listTypeBar, TypeBarLayout()));
                    Screenshot(Path.Combine(output, "图片筛选.png"));
                    var bitmapEntry = Selected;
                    var path = Path.Combine(Store.Root, "复制的图片.PNG");
                    File.Copy(bitmapEntry.ImagePath, path, true);
                    var data = new DataObject(); data.SetData(DataFormats.FileDrop, new[] { path });
                    var imageFile = ClipboardService.Materialize(ClipboardService.Read(data));
                    entries.Add(imageFile); RefreshUi(); list.SelectedItem = imageFile;
                    window.UpdateLayout();
                    var fileCard = list.ItemContainerGenerator.ContainerFromItem(imageFile) as FrameworkElement;
                    await MoveGalleryTestCursor(fileCard, new Point(fileCard.ActualWidth / 2, fileCard.ActualHeight / 2));
                    for (int attempt = 0; attempt < 40 && imageFile.Thumbnail == null; attempt++) await Task.Delay(50);
                    window.UpdateLayout();
                    assert("复制的图片文件进入图片标签，计数同步并显示原路径", list.Items.Count == 2 && Selected == imageFile
                        && Get<TextBlock>("CountImage").Text == "2" && Get<TextBlock>("CountFile").Text == "1"
                        && Get<TextBlock>("DetailKind").Text == "图片" && Get<StackPanel>("FilePanel").Children.Count == 1);
                    assert("图片文件使用图库缩略图、原始尺寸和文件大小", VisualChild<Image>(fileCard) != null && VisualChild<Image>(fileCard).Source != null
                        && imageFile.ImageMeta == bitmapEntry.ImageMeta && imageFile.ImageSize == ClipEntry.FormatBytes(new FileInfo(path).Length));
                    PrepareEntryContextMenu(imageFile);
                    assert("图片文件通过右键查看原图并保留文件拖放", EntryAction("Preview") != null &&
                        EntryAction("Preview").IsEnabled && EntryDragData(imageFile).GetFileDropList()[0] == path);
                    Screenshot(Path.Combine(output, "复制的图片文件.png"));
                    hoverEntry = imageFile; await ShowHoverPreview();
                    assert("复制的图片文件支持悬停预览", hoverPopup.IsOpen && hoverImage.Source != null && hoverMeta.Text.Contains(bitmapEntry.ImageMeta));
                    EndImageHover();
                    EntryAction("Preview").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    Window filePreview = null;
                    for (int attempt = 0; attempt < 40 && filePreview == null; attempt++)
                    {
                        await Task.Delay(50);
                        filePreview = app.Windows.Cast<Window>().FirstOrDefault(w => w.Title.StartsWith("快速查看") && w.IsVisible);
                    }
                    var original = VisualChild<Image>(filePreview);
                    assert("复制的图片文件在原图窗口按原始分辨率打开", original != null && original.Source is BitmapSource
                        && ((BitmapSource)original.Source).PixelWidth == bitmapEntry.Width && ((BitmapSource)original.Source).PixelHeight == bitmapEntry.Height);
                    if (filePreview != null) filePreview.Close();
                    File.Delete(path);
                    Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    list.SelectedItem = bitmapEntry; list.SelectedItem = imageFile;
                    for (int attempt = 0; attempt < 40 && Get<Grid>("ImagePanel").Visibility == Visibility.Visible; attempt++) await Task.Delay(50);
                    assert("原图片文件缺失时保留路径并显示无法读取", Get<TextBlock>("DetailMeta").Text == "图片文件已丢失或无法读取"
                        && !Get<Button>("PreviewButton").IsEnabled && Get<ScrollViewer>("FileScroll").IsVisible);
                    entries.Remove(imageFile); RefreshUi(); list.SelectedItem = bitmapEntry;
                    await MoveGalleryTestCursor(Get<Border>("TitleBar"), new Point(20, 20));
                    PreviewImage(); await Task.Delay(250);
                    var quickView = app.Windows.Cast<Window>().FirstOrDefault(w => w.Title.StartsWith("快速查看"));
                    assert("图片快速查看成功打开", quickView != null && quickView.IsVisible);
                    if (quickView != null)
                    {
                        assert("图片预览默认最大化", quickView.WindowState == WindowState.Maximized);
                        var monitor = new Native.MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MonitorInfo)) };
                        bool hasMonitor = Native.GetMonitorInfo(Native.MonitorFromWindow(new WindowInteropHelper(quickView).Handle, 2), ref monitor);
                        var topLeft = quickView.PointToScreen(new Point());
                        var bottomRight = quickView.PointToScreen(new Point(quickView.ActualWidth, quickView.ActualHeight));
                        assert("图片预览最大化匹配当前屏幕工作区并留出任务栏", hasMonitor && Math.Abs(topLeft.X - monitor.Work.Left) <= 1 && Math.Abs(topLeft.Y - monitor.Work.Top) <= 1 && Math.Abs(bottomRight.X - monitor.Work.Right) <= 1 && Math.Abs(bottomRight.Y - monitor.Work.Bottom) <= 1);
                        assert("最大化保留标题栏并隐藏尺寸调整柄", ((FrameworkElement)quickView.Template.FindName("DialogTitleBar", quickView)).IsVisible && !((FrameworkElement)quickView.Template.FindName("DialogResizeGrip", quickView)).IsVisible);
                        assert("图片预览圆角无黑边且缩放后更新裁切", HasCleanPopupCorners(quickView));
                        ScreenshotWindow(quickView, Path.Combine(output, "图片快速查看-最大化.png"));
                        quickView.WindowState = WindowState.Normal; await Task.Delay(100); quickView.UpdateLayout();
                        assert("图片预览可以还原为普通窗口", quickView.WindowState == WindowState.Normal && Math.Abs(quickView.ActualWidth - 880) <= 1 && Math.Abs(quickView.ActualHeight - 630) <= 1);
                        quickView.Width += 40; quickView.Height += 20; quickView.UpdateLayout();
                        assert("图片预览改变尺寸后四角仍透明", HasCleanPopupCorners(quickView));
                        ScreenshotWindow(quickView, Path.Combine(output, "图片快速查看.png")); quickView.Close();
                    }
                    Get<Button>("NavFile").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(150);
                    assert("文件筛选含存在和失效路径", list.Items.Count == 1 && Get<StackPanel>("FilePanel").Children.Count == 2);
                    Screenshot(Path.Combine(output, "文件筛选.png"));
                    await VerifyFilePathText(output, assert);
                    Get<Button>("NavFavorites").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); assert("收藏筛选", list.Items.Count == 2);
                    await VerifyFavoriteFeatures(output, assert);
                    await VerifyEntryContextMenu(output, assert);
                    await VerifyIndependentNotes(output, assert);
                    await VerifyGroups(output, assert);
                    await VerifyGroupDragDrop(output, assert);
                    VerifyImageDragDrop(output, assert);
                    await VerifyNotebook(output, assert);
                    await VerifyMultipleNotebooks(output, assert);
                    await VerifyNotebookTabs(output, assert);
                    await VerifyNotebookOrder(output, assert);
                    await VerifyNotebookSearch(output, assert);
                    await VerifyNotebookTodos(output, assert);
                    await VerifySmartConvert(output, assert);
                    await VerifyNotebookQuotes(output, assert);
                    await VerifyWorkspaceMemory(output, assert);
                    await VerifyRegexSearch(output, assert);
                    VerifyNotebookFolders(assert);
                    await VerifyNotebookTimestamp(output, assert);
                    await VerifyRichNotebooks(output, assert);
                    await VerifyPictureWindow(output, assert);
                    await VerifyNotebookOpening(output, assert);
                    if (reportNotebookOpening != null) report.AppendLine("INFO " + reportNotebookOpening);
                    await VerifyNotebookChecklist(output, assert);
                    await VerifyChecklistClickAway(output, assert);
                    await VerifyChecklistBodyLines(output, assert);
                    await VerifyNotebookLayout(output, assert);
                    await VerifyNotebookFontSize(output, assert);
                    await VerifyNotebookTypingCost(output, assert);
                    if (reportNotebookTyping != null) report.AppendLine("INFO " + reportNotebookTyping);
                    await VerifyPopupTheme(output, assert);
                    await VerifyRedesign(output, assert);
                    Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); search.Text = "小计划"; await Task.Delay(250);
                    assert("中文搜索", list.Items.Count == 1 && ((ClipEntry)list.Items[0]).Id == "demo-task");
                    search.Clear(); await Task.Delay(200);
                    list.SelectedItem = entries.First(e => e.Id == "demo-task");
                    ToggleFavorite(); assert("收藏操作同步列表", Selected.Favorite && Get<TextBlock>("CountFavorites").Text == "3");
                    ToggleFavorite(); DeleteSelected(); assert("删除更新计数", entries.Count == 5 && !entries.Any(e => e.Id == "demo-task"));
                    await Task.Delay(100); window.UpdateLayout();
                    assert("侧栏底部只保留设置入口并显示唤出快捷键", window.FindName("PauseButton") == null && window.FindName("HotkeyHint") == null && Get<Button>("SettingsButton").ActualHeight <= 40 && Get<TextBlock>("SettingsHotkey").Text.Length > 0);
                    Screenshot(Path.Combine(output, "精简侧栏.png"));
                    TestNotebookNameDialog(dialog =>
                    {
                        ((Button)dialog.FindName("SettingsRecordButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        assert("设置暂停记录并更新状态", state.Paused && ((TextBlock)dialog.FindName("SettingsRecordSummary")).Text.StartsWith("已暂停"));
                    }, ShowSettings, "偏好设置");
                    Screenshot(Path.Combine(output, "暂停记录.png"));
                    Get<Button>("ResumeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); window.UpdateLayout();
                    assert("提示条一键恢复记录", !state.Paused && !Get<Border>("PausedBanner").IsVisible);
                    bool registered = Native.AddClipboardFormatListener(hwnd); assert("系统监听注册成功", registered); if (registered) assert("系统监听注销成功", Native.RemoveClipboardFormatListener(hwnd));
                    Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); search.Clear(); window.Width = 980; window.Height = 660; await Task.Delay(200); Screenshot(Path.Combine(output, "最小窗口.png"));
                    var settingsPosition = Get<Button>("SettingsButton").TranslatePoint(new Point(0, 0), window);
                    assert("最小窗口可完整显示设置按钮", settingsPosition.Y + Get<Button>("SettingsButton").ActualHeight <= window.ActualHeight);
                    window.Width = 1120; window.Height = 760; await Task.Delay(200);
                    bool preferencesFit = false;
                    int originalMaxItems = state.MaxItems, originalMaxMegabytes = state.MaxMegabytes;
                    var dialogTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                    dialogTimer.Tick += delegate
                    {
                        var preferences = app.Windows.Cast<Window>().FirstOrDefault(w => w.Title == "偏好设置");
                        if (preferences == null) return;
                        dialogTimer.Stop(); preferences.UpdateLayout();
                        assert("设置窗口四角透明且无黑色边块", HasCleanPopupCorners(preferences));
                        preferencesFit = new[] { "SettingsShortcut", "SettingsAutoStart", "SettingsImageHover", "SettingsMaxItems", "SettingsMaxMegabytes", "SettingsFolderButton", "SettingsSaveButton", "SettingsCancelButton", "SettingsExitButton" }.All(name =>
                        {
                            var control = preferences.FindName(name) as FrameworkElement;
                            if (control == null || !control.IsVisible) return false;
                            var position = control.TranslatePoint(new Point(0, 0), preferences);
                            return position.X >= 0 && position.Y >= 0 && position.X + control.ActualWidth <= preferences.ActualWidth && position.Y + control.ActualHeight <= preferences.ActualHeight;
                        });
                        ScreenshotWindow(preferences, Path.Combine(output, "偏好设置.png"));
                        assert("预览中的开机自启默认关闭且不可修改", ((CheckBox)preferences.FindName("SettingsAutoStart")).IsChecked == false && !((CheckBox)preferences.FindName("SettingsAutoStart")).IsEnabled);
                        ((TextBox)preferences.FindName("SettingsMaxItems")).Text = "700";
                        ((TextBox)preferences.FindName("SettingsMaxMegabytes")).Text = "140";
                        ((CheckBox)preferences.FindName("SettingsImageHover")).IsChecked = false;
                        ((Button)preferences.FindName("SettingsCancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    };
                    dialogTimer.Start();
                    Get<Button>("SettingsButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                    assert("设置按钮直接打开设置且窗口布局完整", preferencesFit);
                    assert("取消设置不改变原有容量", state.MaxItems == originalMaxItems && state.MaxMegabytes == originalMaxMegabytes);
                    assert("取消设置不改变图片悬停预览", hotkey.ImageHoverEnabled);
                    var saveDialogTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                    saveDialogTimer.Tick += delegate
                    {
                        var preferences = app.Windows.Cast<Window>().FirstOrDefault(w => w.Title == "偏好设置");
                        if (preferences == null) return;
                        saveDialogTimer.Stop();
                        ((TextBox)preferences.FindName("SettingsMaxItems")).Text = "600";
                        ((TextBox)preferences.FindName("SettingsMaxMegabytes")).Text = "120";
                        ((CheckBox)preferences.FindName("SettingsImageHover")).IsChecked = false;
                        ((Button)preferences.FindName("SettingsSaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    };
                    saveDialogTimer.Start(); ShowSettings();
                    var savedPreferences = HotkeySettings.Load(Store.Root);
                    assert("设置页保存容量并持久化", state.MaxItems == 600 && state.MaxMegabytes == 120 && savedPreferences.MaxItems == 600 && savedPreferences.MaxMegabytes == 120);
                    assert("设置页关闭图片悬停预览并持久化", !hotkey.ImageHoverEnabled && !savedPreferences.ImageHoverEnabled && !hoverPopup.IsOpen);
                    hotkey.ImageHoverEnabled = true; hotkey.Save(Store.Root);
                    bool shortcutApplied = ApplyHotkey(6, 0x4B); RefreshUi();
                    assert("快捷键设置更新并同步侧栏提示", shortcutApplied && HotkeySettings.Load(Store.Root).Key == 0x4B && HotkeySettings.Load(Store.Root).Modifiers == 6 && Get<TextBlock>("SettingsHotkey").Text.Contains("Ctrl + Shift + K"));
                    var originalEntries = entries.ToArray(); entries.Clear();
                    for (int i = 0; i < 500; i++) entries.Add(new ClipEntry { Id = "bulk-" + i, Kind = "Text", Text = "批量历史记录 " + i + "\n用于验证列表虚拟化。", CopiedAt = DateTime.Now, Bytes = 64 });
                    list.SelectedIndex = 0; await Task.Delay(150); window.UpdateLayout();
                    assert("500 条历史使用虚拟列表", list.Items.Count == 500 && list.ItemContainerGenerator.ContainerFromIndex(499) == null);
                    entries.Clear(); foreach (var value in originalEntries) entries.Add(value); RefreshUi();
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "--gallery-test") >= 0) await VerifyImageGallery(output, assert);
                    saveTimer.Stop(); SaveNow(); await saveTail; assert("界面修改成功落盘", LastSaveError == null && store.Load().Entries.Count == 5);
                    var process = Process.GetCurrentProcess(); process.Refresh(); report.AppendLine("界面测试时工作集：" + ClipEntry.FormatBytes(process.WorkingSet64));
                    Hide(); GC.Collect(); GC.WaitForPendingFinalizers(); await Task.Delay(1000); process.Refresh(); report.AppendLine("隔离预览收起后工作集：" + ClipEntry.FormatBytes(process.WorkingSet64));
                }
                catch (Exception ex) { success = false; report.AppendLine("FAIL " + ex); }
                finally { if (pointerSaved) assert("界面测试完成后恢复鼠标原位", SetGalleryTestCursor(originalPointer.X, originalPointer.Y)); }
                if (privateClipboardSkipReason != null) report.AppendLine("SKIP " + privateClipboardSkipReason);
                File.WriteAllText(Path.Combine(output, "ui-test-results.txt"), report.ToString(), Encoding.UTF8);
                File.WriteAllText(Path.Combine(output, "ui-test-status.txt"), success ? "PASS" : "FAIL");
                exitCode = success ? 0 : 1;
                Exit();
            }), DispatcherPriority.ApplicationIdle);
        }
    }
}
