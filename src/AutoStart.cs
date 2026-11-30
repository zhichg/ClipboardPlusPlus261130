using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace ClipboardPlusPlus
{
    internal sealed class AutoStart
    {
        private const string OwnershipMarker = "Clipboard++ managed automatic startup v1";
        private readonly string executablePath, dataRoot, startupFolder, linkPath, workingDirectory, arguments;

        internal AutoStart(string executablePath, string dataRoot, string startupFolder = null)
        {
            this.executablePath = FullPath(executablePath, "程序路径");
            this.dataRoot = FullPath(dataRoot, "数据目录");
            this.startupFolder = FullPath(startupFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.Startup), "启动目录");
            if (!string.Equals(Path.GetExtension(this.executablePath), ".exe", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("程序路径必须指向 .exe 文件。", "executablePath");
            workingDirectory = Path.GetDirectoryName(this.executablePath);
            arguments = "--minimized --data-dir " + QuoteArgument(this.dataRoot);
            linkPath = Path.Combine(this.startupFolder, "Clipboard++.lnk");
        }

        internal bool IsEnabled
        {
            get
            {
                try
                {
                    var current = ReadEntry();
                    if (current == null) return false;
                    RequireOwnership(current);
                    return Matches(current);
                }
                catch (Exception ex) { throw ReadableFailure("读取", ex); }
            }
        }

        internal void SetEnabled(bool enabled)
        {
            try
            {
                var current = ReadEntry();
                if (current != null) RequireOwnership(current);
                if (!enabled)
                {
                    if (current == null) return;
                    File.Delete(linkPath);
                    if (File.Exists(linkPath) || Directory.Exists(linkPath))
                        throw new IOException("启动快捷方式未能删除，请检查目录权限。");
                    return;
                }
                if (current != null && Matches(current)) return;
                if (!File.Exists(executablePath)) throw new FileNotFoundException("找不到要自动启动的程序，请检查程序文件是否完整。", executablePath);
                Directory.CreateDirectory(startupFolder);
                WriteEntry();
                var saved = ReadEntry();
                if (saved == null || !Owns(saved) || !Matches(saved))
                    throw new IOException("启动快捷方式写入后校验失败，开机自启未确认成功。");
            }
            catch (Exception ex) { throw ReadableFailure(enabled ? "启用" : "关闭", ex); }
        }

        private sealed class Entry
        {
            internal string Target, Arguments, WorkingDirectory, Description, Icon;
        }

        private Entry ReadEntry()
        {
            if (Directory.Exists(linkPath)) throw new IOException("启动目录已有同名文件夹 Clipboard++.lnk，请先处理该冲突。");
            if (!File.Exists(linkPath)) return null;
            object shell = null, shortcut = null;
            try
            {
                shell = CreateShell(); shortcut = Invoke(shell, "CreateShortcut", BindingFlags.InvokeMethod, linkPath);
                return new Entry {
                    Target = Read(shortcut, "TargetPath"), Arguments = Read(shortcut, "Arguments"),
                    WorkingDirectory = Read(shortcut, "WorkingDirectory"), Description = Read(shortcut, "Description"),
                    Icon = Read(shortcut, "IconLocation")
                };
            }
            finally { Release(shortcut); Release(shell); }
        }

        private void WriteEntry()
        {
            // Recheck ownership immediately before writing; unrelated same-name
            // startup entries must never be overwritten or deleted.
            var latest = ReadEntry();
            if (latest != null) RequireOwnership(latest);
            object shell = null, shortcut = null;
            try
            {
                shell = CreateShell(); shortcut = Invoke(shell, "CreateShortcut", BindingFlags.InvokeMethod, linkPath);
                Write(shortcut, "TargetPath", executablePath); Write(shortcut, "Arguments", arguments);
                Write(shortcut, "WorkingDirectory", workingDirectory); Write(shortcut, "IconLocation", executablePath + ",0");
                Write(shortcut, "Description", OwnershipMarker); Invoke(shortcut, "Save", BindingFlags.InvokeMethod);
            }
            finally { Release(shortcut); Release(shell); }
        }

        private bool Owns(Entry entry)
        {
            if (!string.Equals(entry.Description, OwnershipMarker, StringComparison.Ordinal)) return false;
            if (SamePath(entry.Target, executablePath)) return true;
            // The marker identifies entries created by this feature. A matching
            // executable name additionally permits an explicitly enabled move.
            try { return string.Equals(Path.GetFileName(entry.Target), Path.GetFileName(executablePath), StringComparison.OrdinalIgnoreCase); }
            catch (ArgumentException) { return false; }
        }

        private void RequireOwnership(Entry entry)
        {
            if (!Owns(entry)) throw new InvalidOperationException("启动目录已有其他程序或手工创建的 Clipboard++.lnk，为保护该条目未作修改。请先重命名或移走它后重试。");
        }

        private bool Matches(Entry entry)
        {
            return SamePath(entry.Target, executablePath) &&
                string.Equals(entry.Arguments, arguments, StringComparison.Ordinal) &&
                SamePath(entry.WorkingDirectory, workingDirectory) && SameIcon(entry.Icon);
        }

        private bool SameIcon(string icon)
        {
            if (icon != null && icon.EndsWith(",0", StringComparison.Ordinal)) icon = icon.Substring(0, icon.Length - 2);
            return SamePath(icon, executablePath);
        }

        private static bool SamePath(string first, string second)
        {
            if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second)) return false;
            try { return string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase); }
            catch (ArgumentException) { return false; }
            catch (NotSupportedException) { return false; }
            catch (PathTooLongException) { return false; }
        }

        private static string FullPath(string value, string label)
        {
            if (string.IsNullOrWhiteSpace(value) || !Path.IsPathRooted(value)) throw new ArgumentException(label + "不能为空，并且必须是绝对路径。");
            try { return Path.GetFullPath(value); }
            catch (Exception ex) { throw new ArgumentException(label + "无效：" + ex.Message, ex); }
        }

        private static string QuoteArgument(string value)
        {
            var result = new StringBuilder("\""); int slashes = 0;
            foreach (char character in value)
            {
                if (character == '\\') { ++slashes; continue; }
                if (character == '"') { result.Append('\\', slashes * 2 + 1); result.Append('"'); }
                else { result.Append('\\', slashes); result.Append(character); }
                slashes = 0;
            }
            result.Append('\\', slashes * 2); result.Append('"'); return result.ToString();
        }

        private static object CreateShell()
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) throw new InvalidOperationException("Windows 快捷方式组件 WScript.Shell 不可用。");
            return Activator.CreateInstance(type);
        }
        private static object Invoke(object target, string name, BindingFlags operation, params object[] arguments)
        {
            return target.GetType().InvokeMember(name, operation, null, target, arguments);
        }
        private static string Read(object target, string name) { return Convert.ToString(Invoke(target, name, BindingFlags.GetProperty)); }
        private static void Write(object target, string name, string value) { Invoke(target, name, BindingFlags.SetProperty, value); }
        private static void Release(object value) { if (value != null && Marshal.IsComObject(value)) Marshal.FinalReleaseComObject(value); }
        private static Exception ReadableFailure(string operation, Exception ex)
        {
            while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
            return new InvalidOperationException("无法" + operation + "开机自启：" + ex.Message, ex);
        }
    }
}
