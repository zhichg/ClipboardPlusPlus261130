using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private SearchPattern historyPattern, notebookPattern;
        private SearchPattern HistorySearchPattern { get { return GetSearchPattern(false); } }
        private SearchPattern NotebookSearchPattern { get { return GetSearchPattern(true); } }
        private SearchPattern GetSearchPattern(bool notebook)
        {
            string input = notebook ? Get<TextBox>("NotebookSearch").Text : search.Text;
            var previous = notebook ? notebookPattern : historyPattern;
            if (previous != null && previous.Input == input && previous.IsRegex == state.RegexSearch) return previous;
            var pattern = new SearchPattern(input, state.RegexSearch);
            pattern.Failed += delegate
            {
                window.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (notebook) { if (notebookPattern == pattern) SearchNotebooks(); }
                    else if (historyPattern == pattern) ApplyHistorySearch();
                }), DispatcherPriority.Background);
            };
            if (notebook) notebookPattern = pattern; else historyPattern = pattern;
            return pattern;
        }
        private void InitializeRegexSearch()
        {
            Get<Button>("HistoryRegexToggle").Click += delegate { ToggleRegexSearch(); };
            Get<Button>("NotebookRegexToggle").Click += delegate { ToggleRegexSearch(); };
            RefreshRegexControls();
        }
        private void ToggleRegexSearch()
        {
            state.RegexSearch = !state.RegexSearch;
            historyPattern = notebookPattern = null;
            ApplyHistorySearch(); SearchNotebooks(); RefreshRegexControls(); QueueSave();
        }
        private void ApplyHistorySearch()
        {
            searchTimer.Stop();
            HighlightedText.SetPattern(list, HistorySearchPattern); HighlightedText.SetQuery(list, search.Text);
            ReleaseListPositions(); view.Refresh(); RefreshUi();
        }
        private void RefreshRegexControls()
        {
            foreach (var name in new[] { "HistoryRegexToggle", "NotebookRegexToggle" })
            {
                var button = Get<Button>(name);
                button.IsEnabled = !loadingHistory && !historyLoadFailed;
                button.Background = state.RegexSearch ? Color("#F7E6DA") : Brushes.Transparent;
                button.Foreground = Color(state.RegexSearch ? "#C8602F" : "#968A7C");
                button.ToolTip = state.RegexSearch ? "正则搜索已开启，点击恢复普通搜索。支持 \\d+、A|B、(?m)^行首" : "启用正则表达式搜索（.*）";
                System.Windows.Automation.AutomationProperties.SetItemStatus(button, state.RegexSearch ? "已开启" : "已关闭");
            }
            Get<TextBox>("SearchBox").ToolTip = HistorySearchPattern.Error;
            Get<TextBox>("NotebookSearch").ToolTip = NotebookSearchPattern.Error;
        }
    }
}
