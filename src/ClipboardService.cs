using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    public sealed class CapturePayload
    {
        public string Kind;
        public string Text;
        public string[] Paths;
        public BitmapSource Image;
        public DateTime Time;
    }
    public static class ClipboardService
    {
        public const int MaxTextLength = 1000000;
        public const long MaxPixels = 20000000;
        public const int MaxImageBytes = 25 * 1024 * 1024;
        public static CapturePayload Read(IDataObject data)
        {
            if (data == null) return null;
            // Ignore our own copies and honor the same privacy hints as the native agent.
            if (data.GetDataPresent(ClipboardWriter.InternalFormat, false)) return null;
            if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing", false) || data.GetDataPresent("Clipboard Viewer Ignore", false)) return null;
            if (data.GetDataPresent("CanIncludeInClipboardHistory", false))
            {
                var flag = data.GetData("CanIncludeInClipboardHistory", false) as Stream; var value = new byte[4];
                if (flag == null || flag.Length < 4 || flag.Read(value, 0, 4) != 4 || BitConverter.ToUInt32(value, 0) == 0) return null;
            }
            if (data.GetDataPresent("FileDrop"))
            {
                var paths = data.GetData("FileDrop") as string[];
                if (paths != null && paths.Length > 0)
                {
                    if (paths.Length > 1000) throw new InvalidDataException("文件数量超过 1,000 个，已跳过。 ");
                    paths = paths.Where(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathRooted(p)).ToArray();
                    if (paths.Length > 0) return new CapturePayload { Kind = "File", Paths = paths, Time = DateTime.Now };
                }
            }
            BitmapSource bitmap = null;
            if (data.GetDataPresent("PNG", false))
            {
                var png = data.GetData("PNG", false) as Stream;
                if (png != null && png.CanSeek)
                {
                    if (png.Length > MaxImageBytes) throw new InvalidDataException("图片超过 25 MB，已跳过。");
                    png.Position = 0;
                    bitmap = BitmapFrame.Create(png, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
                }
            }
            if (bitmap == null && data.GetDataPresent(DataFormats.Bitmap)) bitmap = data.GetData(DataFormats.Bitmap) as BitmapSource;
            if (bitmap != null)
            {
                if ((long)bitmap.PixelWidth * bitmap.PixelHeight > MaxPixels) throw new InvalidDataException("图片超过 2,000 万像素，已跳过。");
                // Detach from the clipboard's shared native memory before dispatching to a worker.
                var copy = new WriteableBitmap(bitmap); copy.Freeze();
                return new CapturePayload { Kind = "Image", Image = copy, Time = DateTime.Now };
            }
            var text = data.GetData(DataFormats.UnicodeText) as string;
            if (text == null && data.GetDataPresent(DataFormats.Text)) text = data.GetData(DataFormats.Text) as string;
            if (string.IsNullOrEmpty(text)) return null;
            if (text.Length > MaxTextLength) throw new InvalidDataException("文本超过 100 万字符，已跳过。");
            return ReadText(text, DateTime.Now);
        }
        internal static CapturePayload ReadText(string text, DateTime time)
        {
            var paths = FilePathText.Parse(text);
            return new CapturePayload { Kind = paths != null ? "File" : IsLink(text) ? "Link" : "Text", Text = text, Paths = paths, Time = time };
        }
        internal static void ReclassifyText(ClipEntry entry)
        {
            if (entry.Kind != "Text" && entry.Kind != "Link") return;
            var paths = FilePathText.Parse(entry.Text);
            if (paths != null) { entry.Kind = "File"; entry.Paths = paths; }
            else if (entry.Kind == "Text" && IsLink(entry.Text)) entry.Kind = "Link";
            else return;
            var bytes = ContentBytes(entry); entry.Bytes = bytes.LongLength;
            using (var hash = SHA256.Create()) entry.Fingerprint = BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "");
        }
        private static byte[] ContentBytes(ClipEntry entry)
        {
            string content = entry.Kind == "File" ? (entry.IsPathText ? "Text\0" + entry.Text : string.Join("\0", entry.Paths)) : entry.Text;
            return Encoding.UTF8.GetBytes(entry.Kind + "\0" + content);
        }
        public static bool IsLink(string text)
        {
            return LinkText.Extract(text, 1).Length > 0;
        }
        public static ClipEntry Materialize(CapturePayload payload)
        {
            if (payload == null) return null;
            var entry = new ClipEntry { Id = Guid.NewGuid().ToString("N"), Kind = payload.Kind, Text = payload.Text, Paths = payload.Paths, CopiedAt = payload.Time };
            byte[] bytes;
            if (payload.Kind == "Image")
            {
                using (var stream = new MemoryStream())
                {
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(payload.Image)); encoder.Save(stream);
                    if (stream.Length > MaxImageBytes) throw new InvalidDataException("编码后的图片超过 25 MB，已跳过。");
                    bytes = stream.ToArray();
                }
                entry.Width = payload.Image.PixelWidth; entry.Height = payload.Image.PixelHeight;
                entry.ImageFile = "images/" + entry.Id + ".png";
                entry.ThumbnailFile = "images/" + entry.Id + "-thumb.png";
                double scale = Math.Min(1.0, 640.0 / Math.Max(entry.Width, entry.Height));
                var thumb = new TransformedBitmap(payload.Image, new ScaleTransform(scale, scale)); thumb.Freeze();
                byte[] thumbnail;
                using (var stream = new MemoryStream())
                {
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(thumb)); encoder.Save(stream); thumbnail = stream.ToArray();
                }
                lock (Store.DiskGate)
                {
                    Store.PendingImages.Add(Store.Resolve(entry.ImageFile)); Store.PendingImages.Add(Store.Resolve(entry.ThumbnailFile));
                    try { File.WriteAllBytes(Store.Resolve(entry.ImageFile), bytes); File.WriteAllBytes(Store.Resolve(entry.ThumbnailFile), thumbnail); }
                    catch { DiscardImages(entry); throw; }
                }
                entry.Bytes = bytes.LongLength + thumbnail.LongLength;
            }
            else
            {
                bytes = ContentBytes(entry);
                entry.Bytes = bytes.LongLength;
            }
            using (var hash = SHA256.Create()) entry.Fingerprint = BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "");
            entry.ClassifyFileDrop();
            return entry;
        }
        public static bool Matches(ClipEntry entry, string kind, bool favorites, string query)
        { return Matches(entry, kind, favorites, new SearchPattern(query, false)); }
        internal static bool Matches(ClipEntry entry, string kind, bool favorites, SearchPattern pattern)
        {
            if ((kind == "Notes" ? !entry.HasNote : kind != "All" && entry.Category != kind) || favorites && !entry.Favorite) return false;
            if (pattern.Error != null) return false;
            if (pattern.IsEmpty) return true;
            string needle = pattern.Query;
            // Searching each field avoids building a copy of every record's text per keystroke. Only a query
            // containing a line break could match across fields, so that rare case keeps the joined search.
            if (!pattern.IsRegex && needle.IndexOf('\n') >= 0)
            {
                var searchable = (entry.Text ?? "") + "\n" + (entry.Paths == null ? "" : string.Join("\n", entry.Paths)) + "\n" + entry.Title + "\n" + (entry.Note ?? "");
                return searchable.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            return pattern.IsMatch(entry.Text) || entry.Paths != null && entry.Paths.Any(path => pattern.IsMatch(path)) || pattern.IsMatch(entry.Title) || pattern.IsMatch(entry.Note);
        }
        public static void DiscardImages(ClipEntry entry)
        {
            if (entry == null || entry.Kind != "Image") return;
            lock (Store.DiskGate)
            {
                foreach (var relative in new[] { entry.ImageFile, entry.ThumbnailFile })
                {
                    var path = Store.Resolve(relative); if (path == null) continue;
                    Store.PendingImages.Remove(path); try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
                }
            }
        }
    }
}
