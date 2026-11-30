using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    internal static class ClipboardWriter
    {
        internal const string InternalFormat = "ClipboardPlusPlus.Internal";
        private const uint UnicodeText = 13, Dib = 8;
        private const int BitmapFileHeaderSize = 14;
        private static readonly object WriteGate = new object();

        private sealed class Format
        {
            internal readonly uint Id;
            internal readonly byte[] Bytes;
            internal readonly int Offset;
            internal readonly bool Optional;
            internal IntPtr Memory;

            internal Format(uint id, byte[] bytes, int offset = 0, bool optional = false)
            {
                Id = id;
                Bytes = bytes;
                Offset = offset;
                Optional = optional;
            }
        }

        internal static bool WriteText(IntPtr owner, string text, CancellationToken cancellation)
        {
            return Write(owner, cancellation, new Format(UnicodeText, Encoding.Unicode.GetBytes(text + "\0")));
        }

        internal static bool WriteFiles(IntPtr owner, string[] paths, CancellationToken cancellation)
        {
            var drop = NativeFileClipboard.BuildDrop(paths);
            var shell = NativeFileClipboard.BuildShellIds(paths);
            return Write(owner, cancellation,
                new Format(NativeFileClipboard.FileDrop, drop),
                new Format(NativeFileClipboard.RegisterClipboardFormat("Preferred DropEffect"), BitConverter.GetBytes(1)),
                new Format(NativeFileClipboard.RegisterClipboardFormat("Shell IDList Array"), shell, optional: true));
        }

        internal static bool WriteImage(IntPtr owner, string path, CancellationToken cancellation)
        {
            byte[] png = File.ReadAllBytes(path);
            cancellation.ThrowIfCancellationRequested();
            using (var stream = new MemoryStream(png, false))
            {
                var image = ClipEntry.ReadBitmap(stream, 0, 0);
                return Write(owner, cancellation, ImageFormats(image, png));
            }
        }

        // PNG preserves transparency. A standard DIB also supports bitmap-only consumers.
        private static Format[] ImageFormats(BitmapSource image, byte[] png)
        {
            if (png == null)
            {
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
                using (var stream = new MemoryStream()) { encoder.Save(stream); png = stream.ToArray(); }
            }
            var bitmap = new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
            var bmpEncoder = new BmpBitmapEncoder();
            bmpEncoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var bmp = new MemoryStream())
            {
                bmpEncoder.Save(bmp);
                return new[] { new Format(NativeFileClipboard.RegisterClipboardFormat("PNG"), png), new Format(Dib, bmp.ToArray(), BitmapFileHeaderSize) };
            }
        }

        // Notebook cut and copy: the formats WPF's own text editor offers (Unicode text, RTF, XAML, XAML package, and
        // an image for a lone selected picture), all rendered up front and published in one cycle. Unlike history
        // copies these carry no internal marker, so the history records them like any other copy, as before.
        // Runs on the UI thread: the selection must be cut only after the write succeeded.
        internal static bool WriteRichText(IntPtr owner, string text, byte[] rtf, byte[] xaml, byte[] xamlPackage, BitmapSource image)
        {
            var formats = new List<Format> { new Format(UnicodeText, Encoding.Unicode.GetBytes(text + "\0")) };
            // WPF reads RTF as text in the ANSI code page and XAML as UTF-8, both NUL-terminated; the package is raw bytes.
            if (rtf != null) formats.Add(new Format(NativeFileClipboard.RegisterClipboardFormat("Rich Text Format"), Encoding.Default.GetBytes(Decode(rtf) + "\0"), optional: true));
            if (xaml != null) formats.Add(new Format(NativeFileClipboard.RegisterClipboardFormat("Xaml"), Encoding.UTF8.GetBytes(Decode(xaml) + "\0"), optional: true));
            if (xamlPackage != null) formats.Add(new Format(NativeFileClipboard.RegisterClipboardFormat("XamlPackage"), xamlPackage, optional: true));
            if (image != null) formats.AddRange(ImageFormats(image, null));
            return Write(owner, CancellationToken.None, false, formats.ToArray());
        }

        private static string Decode(byte[] bytes)
        {
            using (var reader = new StreamReader(new MemoryStream(bytes, false), Encoding.UTF8, true)) return reader.ReadToEnd();
        }

        private static bool Write(IntPtr owner, CancellationToken cancellation, params Format[] formats)
        {
            return Write(owner, cancellation, true, formats);
        }

        // History copies run on a worker so waiting for another clipboard owner never blocks the window.
        // Publish all formats in one open/close cycle, with no delayed rendering or disk I/O.
        private static bool Write(IntPtr owner, CancellationToken cancellation, bool markInternal, params Format[] formats)
        {
            if (owner == IntPtr.Zero) throw new InvalidOperationException("剪贴板写入需要有效窗口句柄。");
            var marker = markInternal ? new Format(NativeFileClipboard.RegisterClipboardFormat(InternalFormat), BitConverter.GetBytes(1)) : null;
            try
            {
                cancellation.ThrowIfCancellationRequested();
                foreach (var format in formats)
                {
                    if (format.Optional && (format.Id == 0 || format.Bytes == null)) continue;
                    if (format.Id == 0) throw new IOException("无法注册剪贴板格式。");
                    format.Memory = NativeFileClipboard.Allocate(format.Bytes, format.Offset);
                }
                if (marker != null && marker.Id == 0) throw new IOException("无法注册剪贴板格式。");
                if (marker != null) marker.Memory = NativeFileClipboard.Allocate(marker.Bytes);
                lock (WriteGate)
                {
                    var wait = Stopwatch.StartNew();
                    do
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (NativeFileClipboard.OpenClipboard(owner))
                        {
                            try
                            {
                                cancellation.ThrowIfCancellationRequested();
                                if (!NativeFileClipboard.EmptyClipboard()) throw new IOException("无法准备剪贴板。");
                                if (marker != null) Publish(marker);
                                foreach (var format in formats) Publish(format);
                                return true;
                            }
                            finally { NativeFileClipboard.CloseClipboard(); }
                        }
                        cancellation.WaitHandle.WaitOne(25);
                    }
                    while (wait.ElapsedMilliseconds < 600);
                    return false;
                }
            }
            finally
            {
                foreach (var format in formats)
                    if (format.Memory != IntPtr.Zero) NativeFileClipboard.GlobalFree(format.Memory);
                if (marker != null && marker.Memory != IntPtr.Zero) NativeFileClipboard.GlobalFree(marker.Memory);
            }
        }

        private static void Publish(Format format)
        {
            if (format.Memory == IntPtr.Zero) return;
            if (NativeFileClipboard.SetClipboardData(format.Id, format.Memory) != IntPtr.Zero)
                format.Memory = IntPtr.Zero; // Ownership transferred to Windows.
            else if (!format.Optional) throw new IOException("无法写入剪贴板数据。");
        }
    }
}
