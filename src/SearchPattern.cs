using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Diagnostics;

namespace ClipboardPlusPlus
{
    internal struct SearchHit
    {
        internal readonly int Index, Length;
        internal SearchHit(int index, int length) { Index = index; Length = length; }
    }
    internal sealed class SearchPattern
    {
        internal readonly string Input, Query;
        internal readonly bool IsRegex;
        private readonly Regex expression;
        internal string Error { get; private set; }
        internal bool IsEmpty { get { return Query.Length == 0; } }
        internal event Action Failed;
        internal SearchPattern(string input, bool regex)
        {
            Input = input ?? ""; Query = regex ? Input : Input.Trim(); IsRegex = regex;
            if (!regex || IsEmpty) return;
            try { expression = new Regex(Query, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(75)); }
            catch (ArgumentException ex) { Error = "正则表达式无效：" + ex.Message; }
        }
        private void TimedOut()
        {
            if (Error != null) return;
            Error = "正则匹配超时，请简化表达式";
            if (Failed != null) Failed();
        }
        internal bool IsMatch(string text)
        {
            if (Error != null) return false;
            if (IsEmpty) return true;
            if (text == null) return false;
            if (!IsRegex) return text.IndexOf(Query, StringComparison.OrdinalIgnoreCase) >= 0;
            try { return expression.IsMatch(text.Replace("\r\n", "\n")); }
            catch (RegexMatchTimeoutException) { TimedOut(); return false; }
        }
        internal SearchHit? Find(string text)
        {
            if (Error != null || IsEmpty || text == null) return null;
            if (!IsRegex)
            {
                int index = text.IndexOf(Query, StringComparison.OrdinalIgnoreCase);
                return index < 0 ? (SearchHit?)null : new SearchHit(index, Query.Length);
            }
            try
            {
                string normalized = text.Replace("\r\n", "\n"); var hit = expression.Match(normalized);
                if (!hit.Success) return null;
                int raw = 0, logical = 0;
                int start = MapIndex(text, hit.Index, ref raw, ref logical);
                return new SearchHit(start, MapIndex(text, hit.Index + hit.Length, ref raw, ref logical) - start);
            }
            catch (RegexMatchTimeoutException) { TimedOut(); return null; }
        }
        internal List<SearchHit> FindAll(string text)
        {
            var hits = new List<SearchHit>();
            if (Error != null || IsEmpty || text == null) return hits;
            if (!IsRegex)
            {
                for (int i = text.IndexOf(Query, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(Query, i + Query.Length, StringComparison.OrdinalIgnoreCase)) hits.Add(new SearchHit(i, Query.Length));
                return hits;
            }
            try
            {
                string normalized = text.Replace("\r\n", "\n"); int raw = 0, logical = 0, iterations = 0;
                var elapsed = Stopwatch.StartNew();
                for (var match = expression.Match(normalized); match.Success; match = match.NextMatch())
                {
                    if ((++iterations & 127) == 0 && elapsed.ElapsedMilliseconds > 250)
                    { hits.Clear(); TimedOut(); return hits; }
                    // NextMatch advances correctly after zero-width matches; they filter documents but
                    // have no characters to highlight.
                    if (match.Length == 0) continue;
                    int start = MapIndex(text, match.Index, ref raw, ref logical);
                    hits.Add(new SearchHit(start, MapIndex(text, match.Index + match.Length, ref raw, ref logical) - start));
                }
            }
            catch (RegexMatchTimeoutException) { hits.Clear(); TimedOut(); }
            return hits;
        }
        private static int MapIndex(string text, int target, ref int raw, ref int logical)
        {
            while (logical < target && raw < text.Length)
            {
                if (text[raw] == '\r' && raw + 1 < text.Length && text[raw + 1] == '\n') raw++;
                raw++; logical++;
            }
            return raw;
        }
    }
}
