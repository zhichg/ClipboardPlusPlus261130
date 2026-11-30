using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;

namespace ClipboardPlusPlus
{
    // Checks the "warm paper" layout: collections in the sidebar, type tabs above the list, day groups,
    // search highlighting, the reading-mode bar and the table submenu.
    public sealed partial class MainController
    {
        // Window-space bounds of the type tabs and the clear button.
        private Rect[] TypeBarLayout()
        {
            window.UpdateLayout();
            return typeTabs.Cast<FrameworkElement>().Concat(new FrameworkElement[] { Get<Button>("ClearButton") })
                .Select(e => new Rect(e.TranslatePoint(new Point(), window), new Size(e.ActualWidth, e.ActualHeight))).ToArray();
        }
        private static bool SameTypeBarLayout(Rect[] before, Rect[] after)
        {
            return before.Length == after.Length && before.Zip(after, (a, b) => Math.Abs(a.X - b.X) <= 0.5 && Math.Abs(a.Y - b.Y) <= 0.5 &&
                Math.Abs(a.Width - b.Width) <= 0.5 && Math.Abs(a.Height - b.Height) <= 0.5).All(same => same);
        }
        private TextBlock RowPart(ClipEntry entry, string name)
        {
            list.ScrollIntoView(entry); window.UpdateLayout();
            var container = list.ItemContainerGenerator.ContainerFromItem(entry) as FrameworkElement;
            var presenter = container == null ? null : VisualChild<ContentPresenter>(container);
            return presenter == null ? null : presenter.ContentTemplate.FindName(name, presenter) as TextBlock;
        }

        private async Task VerifyRedesign(string output, Action<string, bool> assert)
        {
            var sampleGroup = SaveGroup("tmp", null);
            search.Clear(); await Task.Delay(220);
            Show(); window.UpdateLayout();
            var categories = new[] { "All", "Image", "Text", "Link", "File" };
            var presentation = PresentationSource.FromVisual(window);
            Func<Key, KeyEventArgs> press = key =>
            {
                var args = new KeyEventArgs(Keyboard.PrimaryDevice, presentation, Environment.TickCount, key)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                OnKey(window, args);
                return args;
            };
            assert("唤出历史后焦点可直接使用类型快捷键", list.IsKeyboardFocusWithin);
            for (int i = 0; i < categories.Length; i++)
            {
                var key = press(Key.D1 + i);
                var digit = typeTabs[i].Template.FindName("TypeShortcutDigit", typeTabs[i]) as TextBlock;
                assert("类型筛选顺序、提示与数字键一致 " + (i + 1),
                    key.Handled && typeFilter == categories[i] && NavState.GetIsActive(typeTabs[i]) && digit != null && digit.Text == (i + 1).ToString());
            }
            assert("数字小键盘可切换图片筛选", press(Key.NumPad2).Handled && typeFilter == "Image");
            search.Focus();
            assert("搜索输入获焦时让数字通过", search.IsKeyboardFocused && !press(Key.D3).Handled && typeFilter == "Image");
            assert("0 不触发类型筛选", !press(Key.D0).Handled && typeFilter == "Image");
            list.Focus(); press(Key.D1); window.UpdateLayout();
            var sidebarRows = new[] { "NavAll", "NavFavorites", "NavNotes", "NavNotebook" }.Select(name => Get<Button>(name))
                .Concat(groupNavigation).ToArray();
            Func<Button, string, bool> hasClickablePadding = (button, borderName) =>
            {
                var border = (Border)button.Template.FindName(borderName, button);
                var point = button.TranslatePoint(new Point(5, 5), window);
                return border.Background != null &&
                    FindAncestor<Button>(window.InputHitTest(point) as DependencyObject) == button;
            };
            assert("历史和各分支均有独立点击区域", sidebarRows.All(button => button.ActualHeight >= 24 && button.IsVisible));
            assert("顶部类型标签同高且留白可点击", typeTabs.All(button => button.ActualHeight == typeTabs[0].ActualHeight && hasClickablePadding(button, "TypeTabBorder")));
            window.Width = window.MinWidth; window.Height = window.MinHeight;
            var allCount = Get<TextBlock>("CountTypeAll");
            var actualCount = allCount.Text;
            allCount.Text = "9999";
            var tabPanel = Get<Panel>("HistoryTypeTabs");
            window.UpdateLayout();
            assert("最小窗口筛选按钮能完整显示四位数计数",
                allCount.TranslatePoint(new Point(allCount.ActualWidth, 0), typeTabs[0]).X <= typeTabs[0].ActualWidth - 1);
            assert("最小窗口的筛选按钮均完整显示且避开清空按钮",
                tabPanel.ActualHeight >= typeTabs[0].ActualHeight &&
                typeTabs.All(button => button.TranslatePoint(new Point(button.ActualWidth, button.ActualHeight), tabPanel).X <= tabPanel.ActualWidth + 1 &&
                    button.TranslatePoint(new Point(0, button.ActualHeight), tabPanel).Y <= tabPanel.ActualHeight + 1) &&
                tabPanel.TranslatePoint(new Point(tabPanel.ActualWidth, 0), window).X <= Get<Button>("ClearButton").TranslatePoint(new Point(), window).X + 1);
            allCount.Text = actualCount; window.UpdateLayout();
            var narrowList = TypeBarLayout(); press(Key.D2); var narrowGallery = TypeBarLayout(); press(Key.D1);
            assert("最小窗口切换到图片网格时顶部类型标签与清空按钮的大小位置不变",
                typeFilter == "All" && SameTypeBarLayout(narrowList, narrowGallery));
            Screenshot(Path.Combine(output, "历史筛选-最小窗口.png"));
            window.Width = 1120; window.Height = 760; window.UpdateLayout();
            Get<Button>("NavFavorites").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            int favoriteTexts = entries.Count(e => e.Favorite && e.Category == "Text");
            Get<Button>("NavText").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); window.UpdateLayout();
            assert("收藏内再按类型筛选且侧栏选择保留", favoriteTexts > 0 && list.Items.Count == favoriteTexts && list.Items.Cast<ClipEntry>().All(e => e.Favorite && e.Category == "Text")
                && NavState.GetIsActive(Get<Button>("NavFavorites")) && NavState.GetIsActive(Get<Button>("NavText")) && !NavState.GetIsActive(Get<Button>("TypeAll"))
                && Get<TextBlock>("CountText").Text == favoriteTexts.ToString() && Get<TextBlock>("CountTypeAll").Text == entries.Count(e => e.Favorite).ToString());
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); window.UpdateLayout();
            assert("切换侧栏范围后类型回到全部", typeFilter == "All" && NavState.GetIsActive(Get<Button>("TypeAll")) && NavState.GetIsActive(Get<Button>("NavAll")) && list.Items.Count == entries.Count);
            var groups = view.Groups;
            assert("历史按天分段", groups != null && groups.Count > 0 && groups.Cast<CollectionViewGroup>().All(g => g.Name is DayGroup));
            var multiLine = entries.FirstOrDefault(e => e.Kind == "Text" && (e.Text ?? "").Trim().Contains('\n'));
            if (multiLine != null)
            {
                var summary = RowPart(multiLine, "RowSummary");
                assert("文本记录第二行接着标题往下显示", summary != null && !summary.Text.StartsWith(multiLine.Title, StringComparison.Ordinal));
            }
            var target = entries.First(e => e.Kind == "Text" && e.Title.Length >= 2);
            string word = target.Title.Substring(0, 2);
            search.Text = word; await Task.Delay(260); window.UpdateLayout();
            var title = RowPart(target, "RowTitle");
            assert("搜索结果高亮匹配文字并显示结果数", title != null && title.Inlines.OfType<Run>().Any(r => r.Background != null && string.Equals(r.Text, word, StringComparison.OrdinalIgnoreCase))
                && Get<TextBlock>("SearchResultCount").IsVisible && Get<TextBlock>("SearchResultCount").Text.StartsWith(list.Items.Count.ToString("N0"), StringComparison.Ordinal));
            var glyph = RowPart(target, "RowGlyph");
            assert("搜索高亮不影响普通标签", glyph != null && glyph.Text == target.Glyph);
            Screenshot(Path.Combine(output, "搜索高亮.png"));
            search.Clear(); await Task.Delay(260); window.UpdateLayout();
            assert("清除搜索后标题恢复普通文字", title.Inlines.OfType<Run>().All(r => r.Background == null) && !Get<TextBlock>("SearchResultCount").IsVisible);

            Get<Button>("NavNotebook").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); window.UpdateLayout();
            assert("记事本页标题栏改为记事本搜索", Get<Border>("NotebookSearchSurface").IsVisible && !Get<Border>("HistorySearchSurface").IsVisible);
            Screenshot(Path.Combine(output, "记事本-侧栏等大按钮.png"));
            notebookReading = true; RefreshNotebookReading(); RefreshNotebookFeatureStatus(); window.UpdateLayout();
            assert("折叠阅读显示提示条", Get<Border>("NotebookReadingBar").IsVisible && Get<ScrollViewer>("NotebookReading").IsVisible);
            Screenshot(Path.Combine(output, "折叠阅读.png"));
            Get<Button>("NotebookReadingExit").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            assert("提示条返回编辑", !notebookReading && !Get<Border>("NotebookReadingBar").IsVisible && RichEditor.IsVisible);
            ShowNotebookInsert();
            var table = notebookFeatureMenu.Items.OfType<MenuItem>().FirstOrDefault(i => (string)i.Header == "表格操作");
            assert("插入菜单含表格操作子菜单与代码块", table != null && table.Items.OfType<MenuItem>().Count() == 5 &&
                notebookFeatureMenu.Items.OfType<MenuItem>().Any(i => (string)i.Header == "代码块") && !notebookFeatureMenu.Items.OfType<MenuItem>().Any(i => (string)i.Header == "在表格中添加一行"));
            notebookFeatureMenu.IsOpen = false;
            Get<Button>("NavAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); window.UpdateLayout();
            assert("返回历史后搜索框切回历史", Get<Border>("HistorySearchSurface").IsVisible && !Get<Border>("NotebookSearchSurface").IsVisible);
            RemoveGroup(sampleGroup);
        }
    }
}
