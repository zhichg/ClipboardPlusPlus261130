using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    [DataContract]
    internal sealed class WindowGeometry
    {
        [DataMember] public double Left;
        [DataMember] public double Top;
        [DataMember] public double Width;
        [DataMember] public double Height;
        [DataMember] public bool Maximized;

        internal bool Valid
        {
            get { return Finite(Left) && Finite(Top) && Finite(Width) && Finite(Height) && Math.Abs(Left) <= 1000000 && Math.Abs(Top) <= 1000000 && Width > 0 && Width <= 100000 && Height > 0 && Height <= 100000; }
        }
        private static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }
    }

    // Kept separate from history so geometry is available before the first frame,
    // including when history is still loading or cannot be read.
    internal sealed class WindowPlacement
    {
        private readonly Window window;
        private readonly string path;
        private readonly DispatcherTimer timer;
        private readonly Action<string> reportError;
        private WindowState lastVisibleState = WindowState.Normal;
        private bool ready;
        internal string SaveError { get; private set; }

        internal WindowPlacement(Window window, string root, Action<string> reportError = null)
        {
            this.window = window; path = Path.Combine(root, "window.json");
            this.reportError = reportError;
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            timer.Tick += delegate { Save(); };
            window.SourceInitialized += delegate { Restore(); };
            window.Loaded += delegate { ready = true; QueueSave(); };
            window.LocationChanged += delegate { QueueSave(); };
            window.SizeChanged += delegate { QueueSave(); };
            window.StateChanged += delegate
            {
                if (window.WindowState != WindowState.Minimized) lastVisibleState = window.WindowState;
                QueueSave();
            };
        }

        internal static WindowGeometry Read(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    if (stream.Length > 4096) return null;
                    var value = (WindowGeometry)new DataContractJsonSerializer(typeof(WindowGeometry)).ReadObject(stream);
                    return value != null && value.Valid ? value : null;
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (SerializationException) { return null; }
        }

        internal static Rect Fit(Rect bounds, Rect work, double minWidth, double minHeight)
        {
            double width = Math.Min(work.Width, Math.Max(minWidth, bounds.Width));
            double height = Math.Min(work.Height, Math.Max(minHeight, bounds.Height));
            return new Rect(Math.Max(work.Left, Math.Min(bounds.Left, work.Right - width)),
                Math.Max(work.Top, Math.Min(bounds.Top, work.Bottom - height)), width, height);
        }

        private void Restore()
        {
            var value = Read(path); if (value == null) return;
            var bounds = new Rect(value.Left, value.Top, value.Width, value.Height);
            var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            var scale = source.CompositionTarget.TransformToDevice;
            var pixels = new Native.Rect { Left = (int)Math.Round(bounds.Left * scale.M11), Top = (int)Math.Round(bounds.Top * scale.M22), Right = (int)Math.Round(bounds.Right * scale.M11), Bottom = (int)Math.Round(bounds.Bottom * scale.M22) };
            var monitor = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
            if (Native.GetMonitorInfo(Native.MonitorFromRect(ref pixels, 2), ref monitor))
            {
                var work = new Rect(monitor.Work.Left / scale.M11, monitor.Work.Top / scale.M22,
                    (monitor.Work.Right - monitor.Work.Left) / scale.M11, (monitor.Work.Bottom - monitor.Work.Top) / scale.M22);
                bounds = Fit(bounds, work, window.MinWidth, window.MinHeight);
                window.MinWidth = Math.Min(window.MinWidth, work.Width);
                window.MinHeight = Math.Min(window.MinHeight, work.Height);
            }
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Width = bounds.Width; window.Height = bounds.Height;
            window.Left = bounds.Left; window.Top = bounds.Top;
            lastVisibleState = value.Maximized ? WindowState.Maximized : WindowState.Normal;
            window.WindowState = lastVisibleState;
        }

        private void QueueSave() { if (ready && window.IsVisible) { timer.Stop(); timer.Start(); } }

        internal void Save()
        {
            timer.Stop(); if (!ready) return;
            Rect bounds = window.WindowState == WindowState.Normal
                ? new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight) : window.RestoreBounds;
            if (bounds.IsEmpty) return;
            var value = new WindowGeometry { Left = bounds.Left, Top = bounds.Top, Width = bounds.Width, Height = bounds.Height, Maximized = lastVisibleState == WindowState.Maximized };
            if (!value.Valid) return;
            try
            {
                string temporary = path + ".tmp";
                using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(WindowGeometry)).WriteObject(stream, value); stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
                SaveError = null;
            }
            catch (IOException ex) { Failed(ex.Message); }
            catch (UnauthorizedAccessException ex) { Failed(ex.Message); }
        }

        private void Failed(string message)
        {
            bool changed = SaveError != message; SaveError = message;
            if (changed && reportError != null) reportError(message);
        }

        internal void RestoreFromMinimized()
        {
            if (window.WindowState == WindowState.Minimized) window.WindowState = lastVisibleState;
        }
    }
}
