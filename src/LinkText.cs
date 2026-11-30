using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ClipboardPlusPlus
{
    internal static class LinkText
    {
        // Match explicit addresses before bare domains, so a URL's path or query is never split into links.
        private static readonly Regex Candidates = new Regex(
            @"(?<![\p{L}\p{N}_@/\\.-])(?:(?:https?|ftp)://|mailto:)[^\s<>""'`，。；！？、（）【】《》「」『』]+" +
            @"|(?<![\p{L}\p{N}_@:/\\.-])(?:[\p{L}\p{N}](?:[\p{L}\p{N}-]{0,61}[\p{L}\p{N}])?\.)+(?:xn--[a-z0-9-]{2,59}|[a-z]{2,63}|中国|公司|网络)(?![\p{L}\p{N}_-])(?::[0-9]{1,5})?(?:[/?#][^\s<>""'`，。；！？、（）【】《》「」『』]*)?",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));
        // Without a scheme, use common web suffixes to avoid treating filenames such as report.pdf as URLs.
        private static readonly HashSet<string> WebSuffixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "com", "net", "org", "edu", "gov", "mil", "int", "biz", "info", "name", "pro", "aero", "coop", "museum",
            "app", "dev", "xyz", "top", "site", "online", "tech", "store", "shop", "cloud", "club", "live", "blog",
            "news", "today", "world", "space", "website", "link", "email", "digital", "network", "software", "academy",
            "company", "agency", "solutions", "services", "support", "tools", "wiki", "mobi", "travel", "art", "design",
            "中国", "公司", "网络"
        };

        internal static string[] Extract(string text, int limit = int.MaxValue)
        {
            if (string.IsNullOrWhiteSpace(text) || limit <= 0 || text.Length > ClipboardService.MaxTextLength) return new string[0];
            var result = new List<string>(); var seen = new HashSet<string>(StringComparer.Ordinal);
            string trimmed = text.Trim();
            try
            {
                for (var match = Candidates.Match(text); match.Success; match = match.NextMatch())
                {
                    string candidate = match.Value;
                    // An address copied on its own may legitimately end in query/path punctuation.
                    if (!string.Equals(trimmed, candidate, StringComparison.Ordinal)) candidate = TrimEnding(candidate);
                    bool explicitScheme = candidate.IndexOf("://", StringComparison.Ordinal) >= 0 || candidate.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);
                    Uri uri;
                    if (!Uri.TryCreate(explicitScheme ? candidate : "https://" + candidate, UriKind.Absolute, out uri)) continue;
                    if (uri.Scheme != "http" && uri.Scheme != "https" && uri.Scheme != "ftp" && uri.Scheme != "mailto") continue;
                    if (uri.Scheme == "mailto") { if (candidate.Length <= 7) continue; }
                    else if (string.IsNullOrEmpty(uri.Host) || uri.HostNameType == UriHostNameType.Unknown) continue;
                    if (!explicitScheme)
                    {
                        string suffix = uri.IdnHost.Split('.').Last();
                        if (!(suffix.Length == 2 && suffix.All(c => c >= 'a' && c <= 'z')) && !suffix.StartsWith("xn--", StringComparison.OrdinalIgnoreCase) && !WebSuffixes.Contains(suffix)) continue;
                    }
                    // Uri normalizes scheme/host and supplies HTTPS for bare domains. Original clipboard text stays intact.
                    if (seen.Add(uri.AbsoluteUri)) result.Add(uri.AbsoluteUri);
                    if (result.Count >= limit) break;
                }
            }
            catch (RegexMatchTimeoutException) { }
            return result.ToArray();
        }

        private static string TrimEnding(string value)
        {
            value = value.TrimEnd('.', ',', ';', ':', '!', '?');
            // Preserve balanced parentheses in URLs such as Wikipedia titles; discard prose wrappers.
            if (value.Length == 0 || ")]}".IndexOf(value[value.Length - 1]) < 0) return value;
            int round = 0, square = 0, curly = 0;
            foreach (char c in value)
            {
                if (c == ')') round++; else if (c == '(') round--;
                else if (c == ']') square++; else if (c == '[') square--;
                else if (c == '}') curly++; else if (c == '{') curly--;
            }
            int length = value.Length;
            while (length > 0)
            {
                char end = value[length - 1];
                if (end == ')' && round > 0) round--;
                else if (end == ']' && square > 0) square--;
                else if (end == '}' && curly > 0) curly--;
                else if (".,;:!?".IndexOf(end) < 0) break;
                length--;
            }
            return value.Substring(0, length);
        }
    }
}
