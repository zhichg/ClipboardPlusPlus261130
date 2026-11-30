param([string]$PreviewDirectory)
# Draws the Clipboard++ icon (terracotta tile, stacked cream sheets, dark clip) with WPF and writes
# src\app.ico (16-256 px) and src\paused.ico (16-48 px, muted, for the tray while recording is paused).
# Sizes below 32 px use separate pixel-snapped layouts so the tray icon stays sharp.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Add-Type -ReferencedAssemblies PresentationCore, PresentationFramework, WindowsBase, System.Xaml -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

public static class IconArt
{
    static Color C(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
    static Brush B(string hex) { var b = new SolidColorBrush(C(hex)); b.Freeze(); return b; }
    static Brush B(string hex, double opacity) { var b = new SolidColorBrush(C(hex)) { Opacity = opacity }; b.Freeze(); return b; }

    sealed class Palette { public string Top, Bottom, Edge, Back, Paper, Shadow, Clip, Slot, Line; }
    static readonly Palette Live = new Palette { Top = "#DB7642", Bottom = "#B9531F", Edge = "#8A3915", Back = "#F3DDC6", Paper = "#FFF8EF", Shadow = "#6E2A0E", Clip = "#5A240E", Slot = "#9C4A26", Line = "#E3A07A" };
    static readonly Palette Muted = new Palette { Top = "#A79C91", Bottom = "#857A70", Edge = "#5E554D", Back = "#E6DED5", Paper = "#FAF6F1", Shadow = "#3A332D", Clip = "#4A423B", Slot = "#7C7168", Line = "#C9BEB2" };

    // Snaps a coordinate from the 256-unit design space to whole pixels of the target size.
    static double S(double v, int size) { return Math.Round(v * size / 256.0, MidpointRounding.AwayFromZero); }
    static Rect R(double x, double y, double w, double h, int size) { double x0 = S(x, size), y0 = S(y, size); return new Rect(x0, y0, Math.Max(1, S(x + w, size) - x0), Math.Max(1, S(y + h, size) - y0)); }

    public static BitmapSource Render(int size, bool paused)
    {
        var p = paused ? Muted : Live;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            double k = size / 256.0;
            bool small = size < 32;
            // Tile: fills the canvas at small sizes, keeps a margin and a rim at large sizes.
            Rect tile = small ? new Rect(0, 0, size, size) : new Rect(12 * k, 12 * k, 232 * k, 232 * k);
            double radius = small ? Math.Max(2.5, size * 0.21) : 54 * k;
            var fill = new LinearGradientBrush(C(p.Top), C(p.Bottom), 90); fill.Freeze();
            dc.DrawRoundedRectangle(fill, null, tile, radius, radius);
            if (!small)
            {
                double edge = Math.Max(1, 2.2 * k);
                dc.DrawRoundedRectangle(null, new Pen(B(p.Edge, 0.55), edge), Inset(tile, edge / 2), radius, radius);
                var rim = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(90, 255, 255, 255), 0), new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.45) }, 90); rim.Freeze();
                double width = Math.Max(1, 3 * k);
                dc.DrawRoundedRectangle(null, new Pen(rim, width), Inset(tile, edge + width / 2), radius - edge, radius - edge);
            }
            Rect back, front, clip; double sheet;
            if (size <= 16) { back = new Rect(6, 3, 7, 8); front = new Rect(4, 5, 7, 9); clip = new Rect(6, 4, 3, 2); sheet = 1; }
            else if (size <= 20) { back = new Rect(8, 3, 8, 11); front = new Rect(5, 6, 9, 11); clip = new Rect(7, 5, 5, 2); sheet = 1; }
            else if (size <= 24) { back = new Rect(9, 4, 10, 12); front = new Rect(6, 7, 11, 13); clip = new Rect(9, 6, 5, 3); sheet = 1.5; }
            else { back = R(97, 44, 100, 134, size); front = R(61, 66, 116, 150, size); clip = R(95, 50, 48, 30, size); sheet = 13 * k; }
            dc.DrawRoundedRectangle(B(p.Back), null, back, sheet, sheet);
            if (!small) { var shadow = front; shadow.Offset(0, Math.Max(1, S(6, size))); dc.DrawRoundedRectangle(B(p.Shadow, 0.24), null, shadow, sheet, sheet); }
            dc.DrawRoundedRectangle(B(p.Paper), null, front, sheet, sheet);
            // Text lines on the front sheet; fewer as the icon shrinks.
            var lines = new List<Rect>();
            if (size <= 16) { lines.Add(new Rect(5, 8, 4, 1)); lines.Add(new Rect(5, 10, 3, 1)); }
            else if (size <= 20) { lines.Add(new Rect(7, 10, 5, 1)); lines.Add(new Rect(7, 12, 4, 1)); lines.Add(new Rect(7, 14, 3, 1)); }
            else if (size <= 24) { lines.Add(new Rect(8, 12, 7, 1)); lines.Add(new Rect(8, 14, 5, 1)); lines.Add(new Rect(8, 16, 4, 1)); }
            else
            {
                int count = size >= 40 ? 3 : 2;
                double[] widths = { 68, 56, 40 }, tops = { 112, 138, 164 };
                for (int i = 0; i < count; i++) lines.Add(R(85, tops[i], widths[i], 11, size));
            }
            foreach (var line in lines) { double r = small ? 0 : line.Height / 2; dc.DrawRoundedRectangle(B(p.Line), null, line, r, r); }
            double clipRadius = small ? 0.8 : 10 * k;
            dc.DrawRoundedRectangle(B(p.Clip), null, clip, clipRadius, clipRadius);
            if (size >= 48) { var slot = R(110, 58, 18, 8, size); dc.DrawRoundedRectangle(B(p.Slot), null, slot, slot.Height / 2, slot.Height / 2); }
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual); bitmap.Freeze();
        return bitmap;
    }

    static Rect Inset(Rect r, double d) { return new Rect(r.X + d, r.Y + d, Math.Max(0, r.Width - 2 * d), Math.Max(0, r.Height - 2 * d)); }

    static byte[] Png(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(source));
        using (var stream = new MemoryStream()) { encoder.Save(stream); return stream.ToArray(); }
    }

    // 32-bit DIB entry with straight alpha and an AND mask, the most compatible form for small icon sizes.
    static byte[] Dib(BitmapSource source)
    {
        int w = source.PixelWidth, h = source.PixelHeight;
        var straight = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[w * h * 4]; straight.CopyPixels(pixels, w * 4, 0);
        int maskStride = ((w + 31) / 32) * 4;
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(40); writer.Write(w); writer.Write(h * 2); writer.Write((short)1); writer.Write((short)32);
            writer.Write(0); writer.Write(w * h * 4 + maskStride * h); writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0);
            for (int y = h - 1; y >= 0; y--) writer.Write(pixels, y * w * 4, w * 4);
            for (int y = h - 1; y >= 0; y--)
            {
                var row = new byte[maskStride];
                for (int x = 0; x < w; x++) if (pixels[(y * w + x) * 4 + 3] == 0) row[x / 8] |= (byte)(0x80 >> (x % 8));
                writer.Write(row);
            }
            return stream.ToArray();
        }
    }

    public static void WriteIco(string path, int[] sizes, bool paused)
    {
        var images = new List<byte[]>();
        foreach (int size in sizes) images.Add(size >= 64 ? Png(Render(size, paused)) : Dib(Render(size, paused)));
        using (var stream = File.Create(path))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write((short)0); writer.Write((short)1); writer.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                writer.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); writer.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                writer.Write((byte)0); writer.Write((byte)0); writer.Write((short)1); writer.Write((short)32);
                writer.Write(images[i].Length); writer.Write(offset); offset += images[i].Length;
            }
            foreach (var image in images) writer.Write(image);
        }
    }

    // Preview: every size at 1x on dark and light taskbars, plus 8x enlargements of the small layouts.
    public static void WritePreview(string path)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(B("#EDE6DA"), null, new Rect(0, 0, 1240, 760));
            var face = new Typeface("Microsoft YaHei UI");
            Action<string, double, double> label = (text, x, y) => dc.DrawText(new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, 13, B("#5F554B"), 1.0), new Point(x, y));
            foreach (bool paused in new[] { false, true })
            {
                double top = paused ? 440 : 24;
                label(paused ? "暂停记录时（托盘）" : "正常", 24, top);
                double x = 24;
                foreach (int size in new[] { 256, 128, 64, 48 }) { if (paused && size > 48) continue; dc.DrawImage(Render(size, paused), new Rect(x, top + 28, size, size)); x += size + 20; }
                double strip = top + (paused ? 100 : 316);
                dc.DrawRectangle(B("#202020"), null, new Rect(24, strip, 300, 44)); dc.DrawRectangle(B("#F0F0F0"), null, new Rect(340, strip, 300, 44));
                x = 40;
                foreach (int size in new[] { 16, 20, 24, 32 }) { dc.DrawImage(Render(size, paused), new Rect(x, strip + 22 - size / 2, size, size)); dc.DrawImage(Render(size, paused), new Rect(x + 316, strip + 22 - size / 2, size, size)); x += size + 26; }
                label("深色任务栏 16 / 20 / 24 / 32", 24, strip + 48); label("浅色任务栏", 340, strip + 48);
                var zoom = new DrawingGroup(); RenderOptions.SetBitmapScalingMode(zoom, BitmapScalingMode.NearestNeighbor);
                using (var z = zoom.Open()) { double zx = 0; foreach (int size in new[] { 16, 20, 24 }) { z.DrawImage(Render(size, paused), new Rect(zx, 0, size * 8, size * 8)); zx += size * 8 + 24; } }
                dc.PushTransform(new TranslateTransform(660, top + 28)); dc.DrawDrawing(zoom); dc.Pop();
                label("16 / 20 / 24 px 放大 8 倍", 660, top + 4);
            }
        }
        var bitmap = new RenderTargetBitmap(1240, 760, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
        File.WriteAllBytes(path, Png(bitmap));
    }
}
'@
[IconArt]::WriteIco((Join-Path $root 'src\app.ico'), [int[]](16, 20, 24, 32, 40, 48, 64, 128, 256), $false)
[IconArt]::WriteIco((Join-Path $root 'src\paused.ico'), [int[]](16, 20, 24, 32, 40, 48), $true)
if ($PreviewDirectory) { New-Item -ItemType Directory -Force -Path $PreviewDirectory | Out-Null; [IconArt]::WritePreview((Join-Path $PreviewDirectory '图标预览.png')) }
foreach ($name in 'app.ico', 'paused.ico') { '{0}  {1:N0} bytes' -f $name, (Get-Item -LiteralPath (Join-Path $root ('src\' + $name))).Length }
