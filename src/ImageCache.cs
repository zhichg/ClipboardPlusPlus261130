using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    // UI-only, bounded cache. No image decoder or cache is loaded by the native agent.
    internal static class ImageCache
    {
        internal sealed class Preview
        {
            internal readonly BitmapImage Bitmap;
            internal readonly int Width, Height;
            internal readonly long Bytes;
            internal string Dimensions { get { return Width + " × " + Height; } }
            internal Preview(BitmapImage bitmap, int width, int height, long bytes)
            {
                Bitmap = bitmap; Width = width; Height = height; Bytes = bytes;
            }
        }
        private sealed class Item
        {
            internal Preview Image;
            internal long Used, Bytes;
            internal bool Loading = true;
            internal readonly HashSet<Action> Changed = new HashSet<Action>();
        }
        private static readonly object Gate = new object();
        private static readonly SemaphoreSlim Decoders = new SemaphoreSlim(2);
        private static readonly Dictionary<string, Item> Items = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
        private static long clock;
        private const long Budget = 32 * 1024 * 1024;
        internal static Preview Thumbnail(ClipEntry entry, Action changed)
        {
            string original = entry.ImagePath;
            string thumbnail = entry.IsImageFile ? null : Store.Resolve(entry.ThumbnailFile);
            string key = original ?? thumbnail; if (key == null) return null;
            Item item; bool start = false;
            lock (Gate)
            {
                if (!Items.TryGetValue(key, out item)) { item = new Item(); Items[key] = item; start = true; }
                item.Used = ++clock;
                if (item.Loading) item.Changed.Add(changed);
            }
            if (start) Task.Run(async delegate
            {
                await Decoders.WaitAsync();
                try
                {
                    if (entry.IsImageFile)
                    {
                        Publish(item, ReadFile(original, 640), true);
                        return;
                    }
                    var image = ClipEntry.ReadBitmap(thumbnail, 0);
                    if (image != null) Publish(item, new Preview(image, entry.Width, entry.Height, entry.Bytes), false);
                    int target = Math.Min(640, Math.Max(entry.Width, entry.Height));
                    if (image == null || Math.Max(image.PixelWidth, image.PixelHeight) < target)
                    {
                        var larger = ReadStored(entry, 640);
                        if (larger != null) image = larger;
                    }
                    Publish(item, image == null ? null : new Preview(image, entry.Width, entry.Height, entry.Bytes), true);
                }
                catch { Publish(item, null, true); }
                finally { Decoders.Release(); }
            });
            lock (Gate) return item.Image;
        }
        private static void Publish(Item item, Preview image, bool finished)
        {
            Action[] callbacks;
            lock (Gate)
            {
                item.Image = image; item.Bytes = image == null ? 0 : (long)image.Bitmap.PixelWidth * image.Bitmap.PixelHeight * 4;
                item.Loading = !finished; item.Used = ++clock; callbacks = item.Changed.ToArray();
                if (finished) item.Changed.Clear();
                long bytes = Items.Values.Sum(value => value.Bytes);
                foreach (var pair in Items.Where(pair => !pair.Value.Loading && pair.Value != item).OrderBy(pair => pair.Value.Used).ToArray())
                {
                    if (bytes <= Budget) break;
                    bytes -= pair.Value.Bytes; Items.Remove(pair.Key);
                }
            }
            foreach (var callback in callbacks) callback();
        }
        // allowThumbnail uses the on-disk thumbnail only when it meets the requested pixel dimensions.
        internal static async Task<Preview> Read(ClipEntry entry, int edge, bool allowThumbnail = false)
        {
            await Decoders.WaitAsync();
            try
            {
                return await Task.Run(() =>
                {
                    if (entry.IsImageFile) return ReadFile(entry.ImagePath, edge);
                    var bitmap = (allowThumbnail ? ReadThumbnail(entry, edge) : null) ?? ReadStored(entry, edge);
                    return bitmap == null ? null : new Preview(bitmap, entry.Width, entry.Height, entry.Bytes);
                });
            }
            finally { Decoders.Release(); }
        }
        // Returns null when the thumbnail is missing or smaller than the requested size (older, smaller thumbnails).
        private static BitmapImage ReadThumbnail(ClipEntry entry, int edge)
        {
            string path = Store.Resolve(entry.ThumbnailFile);
            if (edge <= 0 || path == null || !File.Exists(path)) return null;
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                    int width = frame.PixelWidth, height = frame.PixelHeight;
                    if (Math.Max(width, height) < Math.Min(edge, Math.Max(entry.Width, entry.Height))) return null;
                    stream.Position = 0;
                    return width >= height ? ClipEntry.ReadBitmap(stream, Math.Min(edge, width), 0) : ClipEntry.ReadBitmap(stream, 0, Math.Min(edge, height));
                }
            }
            catch { return null; }
        }
        private static BitmapImage ReadStored(ClipEntry entry, int edge)
        {
            if (edge <= 0) return ClipEntry.ReadBitmap(entry.ImagePath, 0);
            return entry.Width >= entry.Height
                ? ClipEntry.ReadBitmap(entry.ImagePath, Math.Min(edge, Math.Max(1, entry.Width)))
                : ClipEntry.ReadBitmap(entry.ImagePath, 0, Math.Min(edge, Math.Max(1, entry.Height)));
        }
        private static Preview ReadFile(string path, int edge)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                    int width = frame.PixelWidth, height = frame.PixelHeight;
                    int longest = Math.Max(width, height);
                    long pixels = (long)width * height;
                    // Limit memory for originals larger than the clipboard's image budget.
                    int limit = pixels > ClipboardService.MaxPixels
                        ? Math.Max(1, (int)(longest * Math.Sqrt((double)ClipboardService.MaxPixels / pixels))) : longest;
                    int target = edge > 0 ? Math.Min(edge, limit) : limit;
                    stream.Position = 0;
                    var bitmap = ClipEntry.ReadBitmap(stream, target < longest && width >= height ? target : 0,
                        target < longest && width < height ? target : 0);
                    return new Preview(bitmap, width, height, stream.Length);
                }
            }
            catch { return null; }
        }
    }
}
