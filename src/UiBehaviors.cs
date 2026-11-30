using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ClipboardPlusPlus
{
    // Marks the active sidebar row or type tab so the XAML styles can draw it.
    public static class NavState
    {
        public static readonly DependencyProperty IsActiveProperty = DependencyProperty.RegisterAttached("IsActive", typeof(bool), typeof(NavState), new FrameworkPropertyMetadata(false));
        public static bool GetIsActive(DependencyObject element) { return (bool)element.GetValue(IsActiveProperty); }
        public static void SetIsActive(DependencyObject element, bool value) { element.SetValue(IsActiveProperty, value); }
    }

    // Shows a TextBlock's text with every occurrence of the current search highlighted. The query is set once on
    // the list and inherited by every row, so typing updates the visible rows without rebuilding the list.
    public static class HighlightedText
    {
        private static readonly Brush Mark = Theme.Brush("#FAD98C");
        public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached("Text", typeof(string), typeof(HighlightedText), new PropertyMetadata(null, Changed));
        public static readonly DependencyProperty QueryProperty = DependencyProperty.RegisterAttached("Query", typeof(string), typeof(HighlightedText), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, Changed));
        internal static readonly DependencyProperty PatternProperty = DependencyProperty.RegisterAttached("Pattern", typeof(SearchPattern), typeof(HighlightedText), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, Changed));
        internal static readonly RoutedEvent PatternChangedEvent = EventManager.RegisterRoutedEvent("PatternChanged", RoutingStrategy.Direct, typeof(RoutedEventHandler), typeof(HighlightedText));
        internal static SearchPattern GetPattern(DependencyObject element) { return (SearchPattern)element.GetValue(PatternProperty); }
        internal static void SetPattern(DependencyObject element, SearchPattern pattern) { element.SetValue(PatternProperty, pattern); }
        public static string GetText(DependencyObject element) { return (string)element.GetValue(TextProperty); }
        public static void SetText(DependencyObject element, string value) { element.SetValue(TextProperty, value); }
        public static string GetQuery(DependencyObject element) { return (string)element.GetValue(QueryProperty); }
        public static void SetQuery(DependencyObject element, string value) { element.SetValue(QueryProperty, value); }
        // Set while the block shows highlight runs. Touching Inlines switches a TextBlock from its fast plain-string
        // layout to a full text container, so blocks without a match never touch them.
        private static readonly DependencyProperty HighlightedProperty = DependencyProperty.RegisterAttached("Highlighted", typeof(bool), typeof(HighlightedText), new PropertyMetadata(false));

        private static void Changed(DependencyObject element, DependencyPropertyChangedEventArgs e)
        {
            var input = element as System.Windows.Controls.TextBox;
            if (input != null && e.Property == PatternProperty) input.RaiseEvent(new RoutedEventArgs(PatternChangedEvent));
            // The query is inherited by every TextBlock under the list; only the ones that opted in by setting
            // HighlightedText.Text may be rewritten, otherwise ordinary bound labels would be cleared.
            // Template-set values are not local values, so ask where the Text value comes from.
            var block = element as TextBlock; if (block == null) return;
            if (e.Property != TextProperty && DependencyPropertyHelper.GetValueSource(block, TextProperty).BaseValueSource == BaseValueSource.Default) return;
            string text = GetText(block) ?? "", query = GetQuery(block) ?? "";
            var pattern = GetPattern(block); if (pattern == null || pattern.Input != query) pattern = new SearchPattern(query, false);
            var hits = pattern.FindAll(text);
            if (hits.Count == 0 && !(bool)block.GetValue(HighlightedProperty)) { block.Text = text; return; }
            block.Inlines.Clear();
            block.SetValue(HighlightedProperty, hits.Count > 0);
            if (hits.Count == 0) { block.Text = text; return; }
            int start = 0;
            foreach (var hit in hits)
            {
                if (hit.Index > start) block.Inlines.Add(new Run(text.Substring(start, hit.Index - start)));
                block.Inlines.Add(new Run(text.Substring(hit.Index, hit.Length)) { Background = Mark });
                start = hit.Index + hit.Length;
            }
            if (start < text.Length) block.Inlines.Add(new Run(text.Substring(start)));
        }
    }

    // Day headings for the history list: 置顶 (favorites only), 今天, 昨天, then dates.
    public sealed class DayGroup
    {
        public string Key { get; private set; }
        public string Label { get; private set; }
        public string Detail { get; private set; }
        public string Glyph { get; private set; }
        internal DayGroup(string key, string label, string detail, string glyph) { Key = key; Label = label; Detail = detail; Glyph = glyph; }
        public override bool Equals(object obj) { var other = obj as DayGroup; return other != null && other.Key == Key; }
        public override int GetHashCode() { return Key.GetHashCode(); }
        public override string ToString() { return Label; }
    }

    internal sealed class DayGroupDescription : GroupDescription
    {
        private static readonly string[] weekdays = { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };
        private readonly Func<bool> pinnedFirst;
        public DayGroupDescription(Func<bool> pinnedFirst) { this.pinnedFirst = pinnedFirst; }
        public override object GroupNameFromItem(object item, int level, CultureInfo culture)
        {
            var entry = item as ClipEntry; if (entry == null) return null;
            if (pinnedFirst() && entry.Favorite && entry.Pinned) return new DayGroup("pinned", "置顶", "", "");
            return For(entry.ListedAt, DateTime.Today);
        }
        internal static DayGroup For(DateTime time, DateTime today)
        {
            var day = time.Date; string week = weekdays[(int)day.DayOfWeek];
            string date = day.Year == today.Year ? day.ToString("M月d日") : day.ToString("yyyy年M月d日");
            if (day == today) return new DayGroup("d" + day.Ticks, "今天", date + " " + week, "");
            if (day == today.AddDays(-1)) return new DayGroup("d" + day.Ticks, "昨天", date + " " + week, "");
            return new DayGroup("d" + day.Ticks, date, week, "");
        }
    }
}
