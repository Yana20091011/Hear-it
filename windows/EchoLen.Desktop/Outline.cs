using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using EchoLen.Logic;

namespace EchoLen.Desktop
{
    internal sealed class Outline : Window
    {
        IntPtr handle;
        public Outline()
        {
            Title = "EchoLen reading outline";
            WindowStyle = WindowStyle.None; AllowsTransparency = true;
            Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false;
            Width = Height = 1; ResizeMode = ResizeMode.NoResize; Topmost = true; IsHitTestVisible = false;
            Content = new System.Windows.Controls.Border { Background = new SolidColorBrush(Color.FromRgb(111, 222, 244)) };
            SourceInitialized += (s, e) =>
            {
                handle = new WindowInteropHelper(this).Handle;
                var style = GetWindowLong(handle, -20);
                SetWindowLong(handle, -20, new IntPtr(style.ToInt64() | 0x20 | 0x80 | 0x08000000));
            };
        }
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLong(IntPtr h, int index, IntPtr value);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int x1, int y1, int x2, int y2);
        [DllImport("gdi32.dll")] static extern int CombineRgn(IntPtr dest, IntPtr outer, IntPtr inner, int mode);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);

        public void Mark(Target target)
        {
            if (target == null || target.Width < 1 || target.Height < 1) { Hide(); return; }
            const int edge = 3;
            int left = (int)Math.Floor(target.X), top = (int)Math.Floor(target.Y);
            int width = (int)Math.Ceiling(target.Right) - left + edge * 2;
            int height = (int)Math.Ceiling(target.Bottom) - top + edge * 2;
            // The entire clickable rectangle is a physical hole in our HWND.
            var outer = CreateRectRgn(0, 0, width, height);
            var inner = CreateRectRgn(edge, edge, width - edge, height - edge);
            try
            {
                if (outer == IntPtr.Zero || inner == IntPtr.Zero || CombineRgn(outer, outer, inner, 4) == 0)
                { Hide(); return; }
                if (handle == IntPtr.Zero) new WindowInteropHelper(this).EnsureHandle();
                if (SetWindowRgn(handle, outer, false) == 0) { Hide(); return; }
                outer = IntPtr.Zero; // Windows owns the installed region.
                if (!IsVisible) Show();
                Native.SetWindowPos(handle, new IntPtr(-1), left - edge, top - edge, width, height, 0x10 | 0x40);
            }
            finally
            {
                if (inner != IntPtr.Zero) DeleteObject(inner);
                if (outer != IntPtr.Zero) DeleteObject(outer);
            }
        }
    }
}
