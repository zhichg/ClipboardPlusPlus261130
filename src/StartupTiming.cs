using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace ClipboardPlusPlus
{
    internal static class StartupTiming
    {
        private static readonly Stopwatch Watch = new Stopwatch();
        private static readonly StringBuilder Marks = new StringBuilder();
        private static string path;
        internal static void Begin(string[] args)
        {
            int index = Array.IndexOf(args, "--startup-timing");
            if (index < 0 || index + 1 >= args.Length) return;
            path = Path.GetFullPath(args[index + 1]); Watch.Start(); Mark("managed-entry");
        }
        internal static void Mark(string name)
        {
            if (path == null) return;
            Marks.AppendLine(name + "=" + Watch.Elapsed.TotalMilliseconds.ToString("0.0"));
            if (name == "history-ready") { try { File.WriteAllText(path, Marks.ToString(), Encoding.UTF8); } catch { } }
        }
    }
}
