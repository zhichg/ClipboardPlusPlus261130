using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    internal static class StageProcessor
    {
        internal static string[] Files(string root)
        {
            string path = Path.Combine(root, "pending"); Directory.CreateDirectory(path);
            return Directory.GetFiles(path, "*.clip").OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal).ToArray();
        }
        internal static CapturePayload Read(string path)
        {
            using (var file = File.OpenRead(path)) using (var reader = new BinaryReader(file))
            {
                if (file.Length < 20 || reader.ReadUInt32() != 0x32505043) throw new InvalidDataException("待处理记录格式无效。");
                uint kind = reader.ReadUInt32(); long copied = reader.ReadInt64(); uint length = reader.ReadUInt32();
                if (length > 85 * 1048576 || file.Length != length + 20L) throw new InvalidDataException("待处理记录长度无效。");
                DateTime time;
                try { time = DateTime.FromFileTimeUtc(copied).ToLocalTime(); }
                catch (ArgumentOutOfRangeException ex) { throw new InvalidDataException("待处理记录时间无效。", ex); }
                var bytes = reader.ReadBytes((int)length);
                if (kind == 1)
                {
                    var text = Encoding.Unicode.GetString(bytes); if (text.Length > ClipboardService.MaxTextLength) throw new InvalidDataException("文本超过容量限制。");
                    return ClipboardService.ReadText(text, time);
                }
                if (kind == 2)
                {
                    var paths = Encoding.Unicode.GetString(bytes).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
                    if (paths.Length == 0 || paths.Length > 1000 || paths.Any(p => !Path.IsPathRooted(p))) throw new InvalidDataException("文件列表无效。");
                    return new CapturePayload { Kind = "File", Paths = paths, Time = time };
                }
                if (kind != 3 && kind != 4) throw new InvalidDataException("记录类型无效。");
                if (kind == 4 && bytes.Length > ClipboardService.MaxImageBytes) throw new InvalidDataException("PNG 超过容量限制。");
                try
                {
                    using (var imageStream = kind == 3 ? WrapDib(bytes) : new MemoryStream(bytes))
                    {
                        var image = BitmapFrame.Create(imageStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
                        if ((long)image.PixelWidth * image.PixelHeight > ClipboardService.MaxPixels) throw new InvalidDataException("图片超过像素限制。");
                        var copy = new WriteableBitmap(image); copy.Freeze();
                        return new CapturePayload { Kind = "Image", Image = copy, Time = time };
                    }
                }
                catch (FileFormatException ex) { throw new InvalidDataException("暂存图片格式无效。", ex); }
                catch (NotSupportedException ex) { throw new InvalidDataException("暂存图片格式不受支持。", ex); }
            }
        }
        private static MemoryStream WrapDib(byte[] dib)
        {
            if (dib.Length < 40) throw new InvalidDataException("DIB 图片头不完整。");
            uint header = BitConverter.ToUInt32(dib, 0), colors = BitConverter.ToUInt32(dib, 32);
            ushort bpp = BitConverter.ToUInt16(dib, 14); uint compression = BitConverter.ToUInt32(dib, 16);
            if (header < 40 || header > dib.Length) throw new InvalidDataException("DIB 图片头无效。");
            if (bpp <= 8 && colors == 0) colors = 1U << bpp;
            long offset = header + colors * 4L + (header == 40 && compression == 3 ? 12 : header == 40 && compression == 6 ? 16 : 0);
            if (offset > dib.Length) throw new InvalidDataException("DIB 调色板无效。");
            var stream = new MemoryStream(dib.Length + 14);
            var writer = new BinaryWriter(stream); writer.Write((ushort)0x4D42); writer.Write(dib.Length + 14); writer.Write(0); writer.Write((uint)(offset + 14)); writer.Write(dib); stream.Position = 0; return stream;
        }
        internal static void Accept(List<ClipEntry> entries, ClipEntry fresh)
        {
            var duplicate = entries.FirstOrDefault(e => e.Kind == fresh.Kind && e.Fingerprint == fresh.Fingerprint);
            if (duplicate != null) { ClipboardService.DiscardImages(fresh); entries.Remove(duplicate); if (fresh.CopiedAt > duplicate.CopiedAt) duplicate.CopiedAt = fresh.CopiedAt; entries.Insert(0, duplicate); }
            else entries.Insert(0, fresh);
        }
        internal static int Run(string root, string yieldEvent = null)
        {
            try
            {
                using (var yield = yieldEvent == null ? null : EventWaitHandle.OpenExisting(yieldEvent, System.Security.AccessControl.EventWaitHandleRights.Synchronize))
                using (var writer = new Store.HistoryWriter(root))
                    return ProcessBatch(root, yield);
            }
            catch (Exception ex)
            {
                ReportError(root, ex.ToString());
                return 1;
            }
        }

        private static int ProcessBatch(string root, EventWaitHandle yield)
        {
            if (yield != null && yield.WaitOne(0)) return 0;
            var paths = Files(root);
            if (paths.Length == 0) return 0;
            var store = new Store(root);
            var state = store.Load();
            var done = new List<string>();
            bool failed = false;
            var elapsed = Stopwatch.StartNew();
            // Cap tray batches by count and elapsed time. The manual processor can still drain the whole queue.
            foreach (var path in paths.Take(yield == null ? paths.Length : 64))
            {
                if (yield != null && (yield.WaitOne(0) || (done.Count > 0 && elapsed.ElapsedMilliseconds >= 1000))) break;
                try
                {
                    try { Accept(state.Entries, ClipboardService.Materialize(Read(path))); }
                    catch (InvalidDataException ex)
                    {
                        File.Move(path, path + ".rejected");
                        ReportError(root, ex.Message);
                        continue;
                    }
                    done.Add(path);
                }
                catch (Exception ex)
                {
                    ReportError(root, ex.ToString());
                    failed = true;
                }
            }
            if (done.Count == 0) return failed ? 1 : 0;

            var settings = HotkeySettings.Load(root);
            if (File.Exists(Path.Combine(root, "agent.ini")))
            {
                state.MaxItems = settings.MaxItems;
                state.MaxMegabytes = settings.MaxMegabytes;
            }
            state.Paused = settings.Paused;
            state.Entries = state.Entries.OrderByDescending(entry => entry.CopiedAt).ToList();
            Store.Trim(state.Entries, state.MaxItems, state.MaxMegabytes);
            // Remove protection for freshly-created images evicted before their first save.
            lock (Store.DiskGate)
            {
                var retained = new HashSet<string>(state.Entries.Where(e => e.Kind == "Image").SelectMany(e => new[] { Store.Resolve(e.ImageFile), Store.Resolve(e.ThumbnailFile) }));
                Store.PendingImages.RemoveWhere(p => !retained.Contains(p));
            }
            store.Save(state);
            foreach (var path in done) File.Delete(path);
            return failed ? 1 : 0;
        }

        private static void ReportError(string root, string message)
        {
            try { File.WriteAllText(Path.Combine(root, "last-error.txt"), message); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
