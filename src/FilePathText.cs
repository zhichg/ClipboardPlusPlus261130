using System;
using System.Collections.Generic;
using System.IO;

namespace ClipboardPlusPlus
{
    internal static class FilePathText
    {
        // Classify by syntax only: a missing drive or offline share must not block capture.
        internal static string[] Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > ClipboardService.MaxTextLength) return null;
            var paths = new List<string>();
            using (var reader = new StringReader(text))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var path = ParseLine(line);
                    // Mixed prose and paths stays text; never discard part of the clipboard.
                    if (path == null || paths.Count == 1000) return null;
                    paths.Add(path);
                }
            }
            return paths.Count == 0 ? null : paths.ToArray();
        }
        private static string ParseLine(string line)
        {
            string path = line.Trim();
            if (path.Length >= 2 && (path[0] == '"' && path[path.Length - 1] == '"' || path[0] == '\'' && path[path.Length - 1] == '\''))
                path = path.Substring(1, path.Length - 2);
            if (path.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                Uri uri;
                if (!Uri.TryCreate(path, UriKind.Absolute, out uri) || !uri.IsFile || uri.Query.Length > 0 || uri.Fragment.Length > 0) return null;
                path = uri.LocalPath;
            }
            path = path.Replace('/', '\\');
            string value = path;
            if (value.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) value = @"\\" + value.Substring(8);
            else if (value.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                value = value.Substring(4);
                if (!IsDrivePath(value)) return null;
            }
            int start;
            if (IsDrivePath(value)) start = 3;
            else if (value.StartsWith(@"\\", StringComparison.Ordinal))
            {
                int separator = value.IndexOf('\\', 2);
                if (separator <= 2 || separator == value.Length - 1 || value[separator + 1] == '\\') return null;
                string host = value.Substring(2, separator - 2);
                if (host == "." || host == ".." || host.IndexOf(' ') >= 0) return null;
                start = 2;
            }
            else return null;
            for (int i = start; i < value.Length; i++)
                if (char.IsControl(value[i]) || "<>:\"|?*".IndexOf(value[i]) >= 0) return null;
            return path;
        }
        private static bool IsDrivePath(string path)
        {
            return path.Length >= 3 && (path[0] >= 'A' && path[0] <= 'Z' || path[0] >= 'a' && path[0] <= 'z') && path[1] == ':' && path[2] == '\\';
        }
        internal static string Name(string path)
        {
            var trimmed = path.TrimEnd('\\', '/');
            var name = Path.GetFileName(trimmed);
            return string.IsNullOrEmpty(name) ? path : name;
        }
    }
}
