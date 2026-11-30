using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    // Colors for UI built in code; PopupTheme.xaml holds the same palette for XAML. Notebook text colors are
    // document content and deliberately stay outside this palette so existing notes keep their colors.
    internal static class Theme
    {
        public const string Ink = "#2B241E", Ink2 = "#5F554B", Ink3 = "#968A7C", Ink4 = "#BDB2A3", Glyph = "#8C7F70";
        public const string Linen = "#F1EBE0", Paper = "#FAF7F1", Sheet = "#FFFDF8", Line = "#ECE5D9", Line2 = "#DCD2C2";
        public const string Accent = "#C8602F", AccentPressed = "#B04F22", AccentSoft = "#F7E6DA", AccentLine = "#EFCDB8", Hover = "#F3ECE1";
        public const string Gold = "#D49A1E", Danger = "#B83A2E", Ok = "#6E8B3D", Paused = "#C9A24A";
        public const string NoteBackground = "#FFF4D9", NoteBorder = "#EEDDB0", NoteForeground = "#6F5320";

        // Groups get a color by creation order; there is no color setting, so the order is the identity.
        private static readonly string[] groupColors = { "#C8602F", "#7C8A4C", "#5A7391", "#8A6D9E", "#B8862B", "#4E8A84", "#B5627A", "#8B6B4E" };
        public static string GroupColor(int index) { return groupColors[((index % groupColors.Length) + groupColors.Length) % groupColors.Length]; }

        public static SolidColorBrush Brush(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); brush.Freeze(); return brush;
        }

        // A faint paper grain tiled over the linen frame. Generated once so the program needs no image asset.
        public static Brush CreateGrain()
        {
            const int size = 96;
            var pixels = new byte[size * size * 4];
            var random = new Random(20261114);
            for (int i = 0; i < size * size; i++)
            {
                int alpha = random.Next(0, 18);
                pixels[i * 4] = 18; pixels[i * 4 + 1] = 48; pixels[i * 4 + 2] = 70; pixels[i * 4 + 3] = (byte)alpha;
            }
            var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4); bitmap.Freeze();
            var brush = new ImageBrush(bitmap) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, size, size), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
            brush.Freeze(); return brush;
        }
    }
}
