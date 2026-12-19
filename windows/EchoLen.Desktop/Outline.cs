using System;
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
            Title = "EchoLen reading outline"; AllowsTransparency = true; WindowStyle = WindowStyle.None;
            Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false;
            ResizeMode = ResizeMode.NoResize; Topmost = true; IsHitTestVisible = false;
            Content = new System.Windows.Controls.Border { BorderBrush = new SolidColorBrush(Color.FromRgb(111, 222, 244)), BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(4) };
            SourceInitialized += (s, e) =>
            {
                handle = new WindowInteropHelper(this).Handle;
                // Transparent to mouse input, never takes focus, excluded from task switching.
                var style = GetWindowLong(handle, -20);
                SetWindowLong(handle, -20, new IntPtr(style.ToInt64() | 0x20 | 0x80 | 0x08000000));
            };
        }
        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLong(IntPtr h, int index);
        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLong(IntPtr h, int index, IntPtr value);
        public void Mark(Target target)
        {
            if (target == null || target.Width < 1 || target.Height < 1) { Hide(); return; }
            if (!IsVisible) Show();
            Native.SetWindowPos(handle, new IntPtr(-1), (int)target.X, (int)target.Y,
                Math.Max(6, (int)target.Width), Math.Max(6, (int)target.Height), 0x10 | 0x40);
        }
    }
}
