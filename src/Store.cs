using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace ClipboardPlusPlus
{
    public sealed class Store
    {
        public static string Root;
        internal static readonly object DiskGate = new object();
        internal static readonly HashSet<string> PendingImages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> PendingNotebooks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public string Notice;

        // Hold for the entire load/edit/save lifetime so the tray worker and UI cannot overwrite each other.
        internal sealed class HistoryWriter : IDisposable
        {
            private readonly Mutex mutex;

            internal HistoryWriter(string root)
            {
                string key = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
                using (var hash = SHA256.Create())
                    mutex = new Mutex(false, @"Local\ClipboardPlusPlus.History." + BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(key))));
                try { mutex.WaitOne(); }
                catch (AbandonedMutexException) { }
                catch { mutex.Dispose(); throw; }
            }

            public void Dispose()
            {
                mutex.ReleaseMutex();
                mutex.Dispose();
            }
        }

        public Store(string root)
        {
            Root = Path.GetFullPath(root);
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(Path.Combine(Root, "images"));
            // Fail early for read-only media instead of silently losing records.
            var probe = Path.Combine(Root, ".write-test");
            File.WriteAllText(probe, ""); File.Delete(probe);
        }
        public static string Resolve(string relative)
        {
            if (string.IsNullOrEmpty(relative) || Path.IsPathRooted(relative)) return null;
            var resolved = Path.GetFullPath(Path.Combine(Root, relative));
            return resolved.StartsWith(Root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? resolved : null;
        }
        public AppState Load()
        {
            string path = Path.Combine(Root, "history.json");
            if (!File.Exists(path)) return new AppState();
            try { return ReadHistory(path); }
            catch
            {
                var recovered = Path.Combine(Root, "history.damaged-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
                File.Copy(path, recovered, true);
                if (File.Exists(path + ".bak"))
                {
                    try { var state = ReadHistory(path + ".bak"); Notice = "历史文件损坏，已从备份恢复。损坏文件已保留。"; return state; }
                    catch { }
                }
                Notice = "历史文件无法读取，已保留损坏文件；当前从空历史开始。";
                return new AppState();
            }
        }
        private AppState ReadHistory(string path)
        {
            var state = Read(path);
            foreach (var entry in state.Entries) entry.ClassifyFileDrop();
            return state;
        }
        private AppState Read(string path)
        {
            using (var stream = File.OpenRead(path))
            {
                if (stream.Length > 128 * 1024 * 1024) throw new InvalidDataException("历史文件过大");
                var state = (AppState)new DataContractJsonSerializer(typeof(AppState)).ReadObject(stream);
                if (state == null || state.Entries == null) throw new InvalidDataException();
                NotebookState.Normalize(state);
                state.Groups = (state.Groups ?? new List<ClipGroup>()).Where(g => g != null && !string.IsNullOrWhiteSpace(g.Id) && !string.IsNullOrWhiteSpace(g.Name))
                    .GroupBy(g => g.Id).Select(g => g.First()).ToList();
                var groupIds = new HashSet<string>(state.Groups.Select(g => g.Id));
                state.MaxItems = Math.Max(50, Math.Min(5000, state.MaxItems));
                state.MaxMegabytes = Math.Max(20, Math.Min(2048, state.MaxMegabytes));
                state.Entries = state.Entries.Where(e => e != null && !string.IsNullOrEmpty(e.Id) && (e.Kind == "Text" || e.Kind == "Link" || e.Kind == "Image" || e.Kind == "File"))
                    .GroupBy(e => e.Id).Select(g => g.First()).OrderByDescending(e => e.CopiedAt).ToList();
                foreach (var entry in state.Entries)
                {
                    ClipboardService.ReclassifyText(entry);
                    if (entry.GroupId != null && !groupIds.Contains(entry.GroupId)) entry.GroupId = null;
                    if (entry.Kind == "Image" && (Resolve(entry.ImageFile) == null || Resolve(entry.ThumbnailFile) == null)) throw new InvalidDataException("无效的图片路径");
                }
                return state;
            }
        }
        public void Save(AppState state) { Save(state, false); }
        public static string SaveNotebookPackage(byte[] bytes)
        {
            if (bytes.Length > 32 * 1024 * 1024) throw new IOException("这篇记事本的图片内容超过 32 MB，请减少图片后保存");
            return SaveNotebookBytes(bytes, ".xamlpack");
        }
        private static string SaveNotebookBytes(byte[] bytes, string extension)
        {
            string hash;
            using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            string relative = "notebooks/" + hash + extension;
            lock (DiskGate)
            {
                Directory.CreateDirectory(Path.Combine(Root, "notebooks"));
                string path = Resolve(relative);
                if (!File.Exists(path))
                {
                    string temp = path + ".tmp";
                    using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None)) { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
                    File.Move(temp, path);
                }
                PendingNotebooks.Add(path);
            }
            return relative;
        }
        public void Save(AppState state, bool purgeBackup)
        {
            lock (DiskGate)
            {
            string path = Path.Combine(Root, "history.json"), temp = path + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                new DataContractJsonSerializer(typeof(AppState)).WriteObject(stream, state);
                if (stream.Length > 128 * 1024 * 1024) throw new IOException("本地记录超过 128 MB，请导出并整理部分记事本后重试");
                stream.Flush(true);
            }
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
            else File.Move(temp, path);
            if (purgeBackup) File.Copy(path, path + ".bak", true);
            foreach (var e in state.Entries) { if (e.ImageFile != null) PendingImages.Remove(Resolve(e.ImageFile)); if (e.ThumbnailFile != null) PendingImages.Remove(Resolve(e.ThumbnailFile)); }
            CleanImages(state);
            CleanNotebooks(state);
            }
        }
        private static IEnumerable<string> NotebookFiles(AppState state)
        {
            foreach (var note in (state.Notebooks ?? new List<NotebookEntry>()).Concat(state.DeletedNotebooks ?? new List<NotebookEntry>()))
            {
                if (!string.IsNullOrEmpty(note.RichFile)) yield return Resolve(note.RichFile);
                foreach (var version in note.Versions ?? new List<NotebookVersion>()) if (!string.IsNullOrEmpty(version.RichFile)) yield return Resolve(version.RichFile);
            }
        }
        private void CleanNotebooks(AppState state)
        {
            string directory = Path.Combine(Root, "notebooks"); if (!Directory.Exists(directory)) return;
            var alive = new HashSet<string>(NotebookFiles(state), StringComparer.OrdinalIgnoreCase);
            foreach (var file in alive) PendingNotebooks.Remove(file);
            try { string backup = Path.Combine(Root, "history.json.bak"); if (File.Exists(backup)) alive.UnionWith(NotebookFiles(Read(backup))); } catch { return; }
            foreach (string file in Directory.GetFiles(directory).Where(f => f.EndsWith(".xamlpack", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".md", StringComparison.OrdinalIgnoreCase)))
                if (!alive.Contains(file) && !PendingNotebooks.Contains(file)) try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        public static void Trim(List<ClipEntry> entries, int maxItems, int maxMegabytes)
        {
            long total = entries.Sum(e => e.Bytes);
            long budget = (long)maxMegabytes * 1024 * 1024;
            for (int i = entries.Count - 1; i >= 0 && (entries.Count > maxItems || total > budget); i--)
            {
                if (entries[i].IsProtected || !string.IsNullOrWhiteSpace(entries[i].GroupId)) continue;
                total -= entries[i].Bytes;
                entries.RemoveAt(i);
            }
        }
        public void CleanImages(AppState state)
        {
            // Keep images referenced by the last-good backup, too.
            var alive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<AppState> add = s => { foreach (var e in s.Entries) { if (e.ImageFile != null) alive.Add(Resolve(e.ImageFile)); if (e.ThumbnailFile != null) alive.Add(Resolve(e.ThumbnailFile)); } };
            add(state);
            try { string backup = Path.Combine(Root, "history.json.bak"); if (File.Exists(backup)) add(Read(backup)); }
            catch { return; }
            foreach (var file in Directory.GetFiles(Path.Combine(Root, "images"), "*.png"))
                if (!alive.Contains(file) && !PendingImages.Contains(file)) try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
