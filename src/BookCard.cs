using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    // Only the edges come from the reference artwork. The paper interior and
    // its native controls can grow with the number of groups and notebooks.
    public sealed class BookCard : Border
    {
        private static readonly BitmapSource[,] edges = LoadEdges();
        private static BitmapSource[,] LoadEdges()
        {
            var bitmap = new BitmapImage(new Uri("pack://application:,,,/src/BookAssets/frame.png"));
            int[] x = { 0, 15, 16, 31 }, y = { 0, 16, 17, 35 };
            var pieces = new BitmapSource[3,3];
            for (int col = 0; col < 3; col++)
                for (int row = 0; row < 3; row++)
                {
                    if (row == 1 && col == 1) continue;
                    var crop = new CroppedBitmap(bitmap, new Int32Rect(x[col], y[row], x[col+1]-x[col], y[row+1]-y[row]));
                    crop.Freeze(); pieces[col,row] = crop;
                }
            return pieces;
        }
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            if (ActualWidth < 20 || ActualHeight < 24) return;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(60, 247, 207, 160)), null, new Rect(0,0,ActualWidth,ActualHeight), 8, 8);
            double[] x = { 0, 10, ActualWidth-10, ActualWidth }, y = { 0, 11, ActualHeight-12, ActualHeight };
            for (int col = 0; col < 3; col++)
                for (int row = 0; row < 3; row++)
                    if (edges[col,row] != null) dc.DrawImage(edges[col,row], new Rect(x[col], y[row], x[col+1]-x[col], y[row+1]-y[row]));
        }
    }
}
