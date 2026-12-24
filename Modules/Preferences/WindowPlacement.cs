using System;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Media;
using Screen = System.Windows.Forms.Screen;

namespace CorpChatApp.Modules.Preferences
{
    [DataContract]
    internal sealed class WindowPlacement
    {
        private WindowPlacement(Rect bounds, bool maximized)
        {
            Left = bounds.Left;
            Top = bounds.Top;
            Width = bounds.Width;
            Height = bounds.Height;
            Maximized = maximized;
        }

        [DataMember(Name = "left", Order = 0)]
        public double Left { get; private set; }

        [DataMember(Name = "top", Order = 1)]
        public double Top { get; private set; }

        [DataMember(Name = "width", Order = 2)]
        public double Width { get; private set; }

        [DataMember(Name = "height", Order = 3)]
        public double Height { get; private set; }

        [DataMember(Name = "maximized", Order = 4)]
        public bool Maximized { get; private set; }

        public Rect Bounds => new Rect(Left, Top, Width, Height);

        public static WindowPlacement Capture(Window window, bool wasMaximized = false)
        {
            Rect bounds = window.RestoreBounds;
            if (!IsUsable(bounds)) return null;

            bool maximized = window.WindowState == WindowState.Maximized ||
                (window.WindowState == WindowState.Minimized && wasMaximized);
            return new WindowPlacement(bounds, maximized);
        }

        public static void Restore(Window window, Rect bounds, bool maximized)
        {
            if (IsUsable(bounds) && IsOnScreen(window, bounds))
            {
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = bounds.Left;
                window.Top = bounds.Top;
                window.Width = Math.Max(window.MinWidth, bounds.Width);
                window.Height = Math.Max(window.MinHeight, bounds.Height);
            }

            if (maximized)
                window.WindowState = WindowState.Maximized;
        }

        private static bool IsUsable(Rect bounds)
        {
            return !bounds.IsEmpty && bounds.Width > 0 && bounds.Height > 0 &&
                IsFinite(bounds.Left) && IsFinite(bounds.Top) &&
                IsFinite(bounds.Right) && IsFinite(bounds.Bottom);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsOnScreen(Window window, Rect bounds)
        {
            if (bounds.Width > SystemParameters.VirtualScreenWidth || bounds.Height > SystemParameters.VirtualScreenHeight)
                return false;

            var dpi = VisualTreeHelper.GetDpi(window);
            var titleBar = new Rect(bounds.Left, bounds.Top, bounds.Width, Math.Min(32, bounds.Height));
            foreach (Screen screen in Screen.AllScreens)
            {
                var area = screen.WorkingArea;
                var workArea = new Rect(area.Left / dpi.DpiScaleX, area.Top / dpi.DpiScaleY,
                    area.Width / dpi.DpiScaleX, area.Height / dpi.DpiScaleY);
                Rect overlap = Rect.Intersect(titleBar, workArea);
                if (overlap.Width >= 80 && overlap.Height >= 16)
                    return true;
            }

            return false;
        }
    }
}
