using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private async Task VerifyNotebookLayout(string output, Action<string, bool> assert)
        {
            var original = state.Notebooks.Select(n => n.Clone()).ToArray(); string originalId = state.ActiveNotebookId;
            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var note = NotebookState.Create("选中文字，格式工具就在手边。\r\n\r\n专注记录，让编辑区留给内容。\r\n下方是一张白色背景图片，边框帮助区分内容与页面。"); note.Name = "本周工作记录";
            var other = NotebookState.Create("另一篇内容"); other.Name = "项目资料";
            LoadNotebooks(new[] { note, other }, note.Id); note = ActiveNotebook; other = state.Notebooks.Single(n => n.Id == other.Id);
            toastTimer.Stop(); Get<Border>("ToastBorder").Visibility = Visibility.Collapsed;
            window.Activate(); window.UpdateLayout(); var editor = RichEditor;
            var toolbar = Get<WrapPanel>("NotebookToolbar");
            var sheet = Get<Border>("NotebookSheet");
            assert("索引位于纸页左侧且常用操作在纸页内", Get<ListBox>("NotebookList").TranslatePoint(new Point(Get<ListBox>("NotebookList").ActualWidth, 0), window).X < sheet.TranslatePoint(new Point(), window).X && sheet.IsAncestorOf(toolbar) && toolbar.Children.OfType<Button>().Count(b => b.Visibility == Visibility.Visible) == 6 && toolbar.Children.Contains(notebookButtons["Checklist"]));
            var title = Get<TextBlock>("NotebookDocumentTitle");
            assert("当前记事本名称显示在顶部左侧，操作控件集中右侧",
                title.IsVisible && title.Text == note.Title &&
                title.TranslatePoint(new Point(title.ActualWidth, 0), sheet).X <= toolbar.TranslatePoint(new Point(), sheet).X &&
                sheet.ActualWidth - toolbar.TranslatePoint(new Point(toolbar.ActualWidth, 0), sheet).X <= 10);
            var notebookList = Get<ListBox>("NotebookList");
            var row = (ListBoxItem)notebookList.ItemContainerGenerator.ContainerFromItem(note);
            assert("左侧记事本项增加点击高度且上下留白可点击",
                row.ActualHeight >= 31 && ItemsControl.ContainerFromElement(notebookList,
                    window.InputHitTest(row.TranslatePoint(new Point(8, row.ActualHeight - 4), window)) as DependencyObject) == row);
            assert("剪切复制与格式颜色高亮仅属于选区浮条", notebookSelectionTools.Children.Count == 5 && notebookSelectionTools.Children[0] == notebookButtons["Cut"] &&
                notebookSelectionTools.Children[1] == notebookButtons["Copy"] && !toolbar.Children.Contains(notebookButtons["Color"]) && !notebookSelectionPopup.IsOpen);
            editor.Focus(); editor.Select(0, 4); await Task.Delay(220); window.UpdateLayout();
            assert("选中文字自动显示浮条且保持选区", notebookSelectionPopup.IsOpen && editor.SelectedText == "选中文字" && editor.IsKeyboardFocusWithin);
            var floating = (FrameworkElement)notebookSelectionPopup.Child;
            var bounds = NotebookPopupRectInEditor(floating);
            assert("顶部选区浮条不覆盖选中文字", !bounds.IntersectsWith(NotebookSelectionBounds()) && NotebookPopupAvailableBounds().Contains(bounds));
            ScreenshotNotebookSelection(Path.Combine(output, "选中文字-浮动工具栏.png"));
            notebookButtons["Color"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(100); notebookFeatureMenu.UpdateLayout();
            Rect menuRect = NotebookPopupRectInEditor(notebookFeatureMenu);
            File.AppendAllText(Path.Combine(output, "layout-diagnostics.txt"), "Color request=" + notebookSelectionMenuRequested + " actual=" + menuRect + " selection=" + NotebookSelectionBounds() + " open=" + notebookFeatureMenu.IsOpen + " text=" + editor.SelectedText + "\r\n");
            assert("展开颜色菜单不遮挡选区且原文仍选中", notebookFeatureMenu.IsOpen && !menuRect.IntersectsWith(NotebookSelectionBounds()) && editor.SelectedText == "选中文字");
            ScreenshotNotebookSelection(Path.Combine(output, "文字颜色-避开选区.png"));
            notebookFeatureMenu.Items.OfType<MenuItem>().First(i => (string)i.Header == "蓝色").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            assert("浮条菜单颜色应用于原选区", editor.SelectedText == "选中文字" && ((SolidColorBrush)editor.Selection.GetPropertyValue(TextElement.ForegroundProperty)).Color.ToString() == "#FF245FC5");
            editor.Select(0, 0); await Task.Delay(220);
            assert("取消选区后收起格式工具", !notebookSelectionPopup.IsOpen);
            var query = Get<TextBox>("NotebookSearch"); query.Focus(); query.Text = "编辑区"; await Task.Delay(220);
            assert("全文搜索命中不弹出编辑浮条", editor.SelectedText == "编辑区" && !notebookSelectionPopup.IsOpen); query.Clear();
            editor.Focus(); editor.Select(0, 4); await Task.Delay(220);
            var source = PresentationSource.FromVisual(window);
            var escape = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent }; OnKey(editor, escape);
            assert("Esc先关闭浮条并保留窗口与选区", escape.Handled && !notebookSelectionPopup.IsOpen && window.IsVisible && editor.SelectedText == "选中文字");
            // Cut and copy: toolbar, menu and Ctrl+X share one path that writes all formats at once and cuts as one undo step.
            // These write the clipboard, so they run only where it is private to the test (a non-interactive window station);
            // the regular run never touches the user's clipboard. A clipboard that cannot be opened fails the checks, not the run.
            if (PrivateClipboard()) { await VerifyNotebookCut(editor, assert); await VerifyNotebookImageCut(assert); }
            editor.Select(0, 5); await Task.Delay(220); SelectNotebook(other, true);
            assert("切换笔记关闭浮条和菜单", !notebookSelectionPopup.IsOpen && !notebookFeatureMenu.IsOpen && editor.Text == other.Text); SelectNotebook(note, true);
            foreach (var viewport in new[] { new Rect(-245, -230, 964, 644), new Rect(-245, -230, 1104, 744) })
            foreach (var selection in new[] { new Rect(0, 0, 50, 20), new Rect(0, 350, 80, 20), new Rect(0, 0, 675, 390), new Rect(550, 20, 120, 20) })
            foreach (var size in new[] { new Size(246, 42), new Size(208, 308) })
            {
                var point = ChooseNotebookPopupPosition(size, selection, viewport); var rect = new Rect(point, size);
                assert("浮条与菜单在边缘及跨行选区均避让 " + selection + " / " + size + " / " + viewport.Width, viewport.Contains(rect) && !rect.IntersectsWith(selection));
            }
            // Large selections exercise the real menu's fallback beside the editor, not over text.
            editor.Text = string.Join("\r\n", Enumerable.Range(1, 35).Select(i => "第 " + i + " 行，测试多行选区与菜单位置。"));
            editor.Focus(); editor.SelectAll(); await Task.Delay(220); window.UpdateLayout();
            notebookButtons["Format"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(100); notebookFeatureMenu.UpdateLayout();
            File.AppendAllText(Path.Combine(output, "layout-diagnostics.txt"), "Format request=" + notebookSelectionMenuRequested + " actual=" + NotebookPopupRectInEditor(notebookFeatureMenu) + " selection=" + NotebookSelectionBounds() + " available=" + NotebookPopupAvailableBounds() + " open=" + notebookFeatureMenu.IsOpen + "\r\n");
            assert("实际多行选区菜单移至侧边且不遮挡文字", notebookFeatureMenu.IsOpen && !NotebookPopupRectInEditor(notebookFeatureMenu).IntersectsWith(NotebookSelectionBounds()));
            ScreenshotNotebookSelection(Path.Combine(output, "多行选区-菜单避让.png")); CloseNotebookSelectionTools();
            editor.Text = "本周工作记录\r\n选中文字后，格式、颜色与高亮才出现。\r\n清单、插入和整理操作已移至顶部。\r\n\r\n图片预览";
            editor.CaretPosition = editor.Document.ContentEnd;
            var visual = new DrawingVisual(); using (var dc = visual.RenderOpen()) { dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 420, 160)); dc.DrawRoundedRectangle(Color("#EAF1ED"), null, new Rect(26, 26, 368, 108), 8, 8); }
            var white = new RenderTargetBitmap(420, 160, 96, 96, PixelFormats.Pbgra32); white.Render(visual); white.Freeze(); editor.InsertImage(white); editor.ScrollToHome(); editor.Select(0, 0); FlushNotebook(); string file = note.RichFile;
            await Task.Delay(120); window.UpdateLayout();
            var layer = AdornerLayer.GetAdornerLayer(editor);
            assert("图片边框位于独立显示层且不改变图像结构", layer != null && (layer.GetAdorners(editor) ?? new Adorner[0]).OfType<NotebookImageOutline>().Any() && FindNotebookImages(editor.Document).Count() == 1);
            assert("显示边框不产生正文修改或改写格式文件", !notebookRichDirty && note.RichFile == file && File.Exists(Store.Resolve(file)));
            SelectNotebook(other); SelectNotebook(note); editor.ScrollToHome(); await Task.Delay(120); window.UpdateLayout();
            assert("旧笔记图片重载后仍有显示边框且图片像素不变", (AdornerLayer.GetAdornerLayer(editor).GetAdorners(editor) ?? new Adorner[0]).OfType<NotebookImageOutline>().Any() && ((BitmapSource)FindNotebookImages(editor.Document).Single().Source).PixelWidth == 420);
            toastTimer.Stop(); Get<Border>("ToastBorder").Visibility = Visibility.Collapsed; saveTimer.Stop(); SaveNow(); await saveTail; await Task.Delay(40);
            Screenshot(Path.Combine(output, "记事本布局-普通窗口.png"));
            window.Width = 980; window.Height = 660; window.UpdateLayout();
            File.AppendAllText(Path.Combine(output, "layout-diagnostics.txt"), "Editor height=" + editor.ActualHeight + " titlewidth=" + Get<TextBlock>("NotebookDocumentTitle").ActualWidth + "\r\n");
            assert("最小窗口工具栏位于纸页内且保留编辑空间", editor.ActualHeight >= 340 &&
                toolbar.Children.OfType<Button>().All(b => b.TranslatePoint(new Point(b.ActualWidth, 0), sheet).X <= sheet.ActualWidth));
            assert("工具栏单行且与标题居中对齐", toolbar.ActualHeight <= 28 &&
                Math.Abs(toolbar.TranslatePoint(new Point(0, toolbar.ActualHeight / 2), sheet).Y - title.TranslatePoint(new Point(0, title.ActualHeight / 2), sheet).Y) < 1);
            string shortName = note.Name;
            note.Name = new string('长', 80); note.Refresh(); RefreshNotebookStatus(); window.UpdateLayout();
            assert("最小窗口长名称保留查看全文提示且避让右侧操作",
                title.Text == note.Name && (string)title.ToolTip == note.Name && title.ActualWidth > 80 &&
                title.TranslatePoint(new Point(title.ActualWidth, 0), sheet).X <= toolbar.TranslatePoint(new Point(), sheet).X);
            note.Name = shortName; note.Refresh(); RefreshNotebookStatus(); window.UpdateLayout();
            editor.Focus(); query.Clear(); await Task.Delay(50); RefreshNotebookSearchWidth(); window.UpdateLayout();
            var searchSurface = Get<Border>("NotebookSearchSurface");
            assert("记事本搜索在标题栏且窄窗口仍完整显示", Get<Border>("TitleBar").IsAncestorOf(searchSurface) && searchSurface.IsVisible && !Get<Border>("HistorySearchSurface").IsVisible && Get<Grid>("NotebookSearchInput").Visibility == Visibility.Visible && searchSurface.ActualWidth >= 300);
            Get<Button>("NotebookSearchToggle").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(50); window.UpdateLayout();
            assert("点击搜索图标聚焦输入框", query.IsKeyboardFocusWithin);
            query.Text = "图片"; editor.Focus(); await Task.Delay(50); assert("有搜索词时输入框保持可见", Get<Grid>("NotebookSearchInput").Visibility == Visibility.Visible); query.Clear(); editor.Focus(); await Task.Delay(50); RefreshNotebookSearchWidth();
            editor.Text = "[2026-10-26 18:33:09]"; editor.Select(0, editor.Text.Length); editor.AddChecklist();
            assert("清单把整段变为一行独立组件", editor.Text == "○ [2026-10-26 18:33:09]" && editor.Document.Blocks.Count == 1 && editor.ChecklistBlocks.Count == 1);
            editor.ToggleChecklist(editor.ChecklistBlocks.Single());
            assert("勾选整项并保留时间文字", editor.Text == "◉ [2026-10-26 18:33:09]");
            editor.ChecklistToParagraph(editor.ChecklistBlocks.Single());
            assert("转为普通段落只保留文字", editor.Text == "[2026-10-26 18:33:09]" && editor.ChecklistBlocks.Count == 0);
            ApplicationCommands.Undo.Execute(null, editor); assert("撤销恢复已完成的清单组件", editor.Text == "◉ [2026-10-26 18:33:09]" && editor.ChecklistBlocks.Count == 1);
            editor.Text = "[2026-10-26 18:33:09]\r\n继续整理项目资料"; editor.Select(0, editor.Text.Length); editor.AddChecklist(); editor.ToggleChecklist(editor.ChecklistBlocks.First());
            editor.Select(0, 0); editor.ScrollToHome(); await Task.Delay(80); CloseNotebookSelectionTools(); toastTimer.Stop(); Get<Border>("ToastBorder").Visibility = Visibility.Collapsed;
            Screenshot(Path.Combine(output, "紧凑顶部与圆形清单.png"));
            Screenshot(Path.Combine(output, "记事本布局-最小窗口.png"));
            editor.Focus(); editor.Select(0, 6); await Task.Delay(220); ScreenshotNotebookSelection(Path.Combine(output, "记事本布局-最小窗口选区.png"));
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert("离开记事本不残留浮动工具", !notebookSelectionPopup.IsOpen && !notebookFeatureMenu.IsOpen);
            window.Width = 1120; window.Height = 760; CloseNotebookSelectionTools(); LoadNotebooks(original, originalId); QueueSave(true);
        }
        private Rect NotebookPopupRectInEditor(FrameworkElement control)
        {
            var screen = control.PointToScreen(new Point()); var point = RichEditor.PointFromScreen(screen);
            return new Rect(point, new Size(control.ActualWidth, control.ActualHeight));
        }
        private void ScreenshotNotebookSelection(string path)
        {
            window.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32); bitmap.Render(window);
            var overlay = new DrawingVisual(); using (var dc = overlay.RenderOpen())
            {
                foreach (var element in new FrameworkElement[] { notebookSelectionPopup.IsOpen ? (FrameworkElement)notebookSelectionPopup.Child : null, notebookFeatureMenu != null && notebookFeatureMenu.IsOpen ? notebookFeatureMenu : null })
                {
                    if (element == null || element.ActualWidth <= 0 || element.ActualHeight <= 0) continue;
                    var image = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32); image.Render(element);
                    var position = window.PointFromScreen(element.PointToScreen(new Point())); dc.DrawImage(image, new Rect(position, new Size(element.ActualWidth, element.ActualHeight)));
                }
            }
            bitmap.Render(overlay); using (var stream = File.Create(path)) { var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); png.Save(stream); }
        }
    }
}
