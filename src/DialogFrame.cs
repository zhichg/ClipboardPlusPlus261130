using System;
using System.Windows;
using System.Windows.Interop;

namespace ClipboardPlusPlus
{
    // Dialogs are borderless transparent windows, which Windows gives no sizing border and maximizes over the taskbar, and
    // WPF's corner grip only works in another resize mode. A resizable dialog answers for its edges itself, so they and
    // the grip can be dragged like any window's.
    internal static class DialogFrame
    {
        private const double Edge = 6, Corner = 18;
        // Hit-test codes of WM_NCHITTEST.
        internal const int Left = 10, Right = 11, Top = 12, TopLeft = 13, TopRight = 14, Bottom = 15, BottomLeft = 16, BottomRight = 17;

        internal static void Attach(Window dialog)
        {
            dialog.ResizeMode = ResizeMode.CanResize;
            dialog.SourceInitialized += delegate
            {
                var source = HwndSource.FromHwnd(new WindowInteropHelper(dialog).Handle);
                source.AddHook(delegate(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam, ref bool handled)
                {
                    if (message != 0x0024 && message != 0x0084 || source.CompositionTarget == null) return IntPtr.Zero;
                    var scale = source.CompositionTarget.TransformToDevice;
                    if (message == 0x0024) // WM_GETMINMAXINFO
                    {
                        if (Native.LimitSize(hwnd, lparam, (int)Math.Ceiling(dialog.MinWidth * scale.M11), (int)Math.Ceiling(dialog.MinHeight * scale.M22))) handled = true;
                        return IntPtr.Zero;
                    }
                    Native.Rect bounds;
                    if (dialog.WindowState != WindowState.Normal || !Native.GetWindowRect(hwnd, out bounds)) return IntPtr.Zero;
                    // The pointer comes in screen pixels, negative on a monitor left of or above the main one.
                    int packed = unchecked((int)lparam.ToInt64()), x = unchecked((short)packed), y = unchecked((short)(packed >> 16));
                    int hit = HitTest((x - bounds.Left) / scale.M11, (y - bounds.Top) / scale.M22, (bounds.Right - bounds.Left) / scale.M11, (bounds.Bottom - bounds.Top) / scale.M22);
                    if (hit != 0) handled = true;
                    return new IntPtr(hit);
                });
            };
        }

        // The edge or corner at a point of the window, or 0 inside it. The last stretch of two meeting edges is their corner,
        // and the bottom right corner includes the grip drawn there.
        internal static int HitTest(double x, double y, double width, double height)
        {
            if (x < 0 || y < 0 || x >= width || y >= height) return 0;
            int column = x < Corner ? -1 : x >= width - Corner ? 1 : 0, row = y < Corner ? -1 : y >= height - Corner ? 1 : 0;
            bool edge = x < Edge || y < Edge || x >= width - Edge || y >= height - Edge;
            if (!edge) return column > 0 && row > 0 ? BottomRight : 0;
            if (row < 0) return column < 0 ? TopLeft : column > 0 ? TopRight : Top;
            if (row > 0) return column < 0 ? BottomLeft : column > 0 ? BottomRight : Bottom;
            return column < 0 ? Left : Right;
        }
    }
}
