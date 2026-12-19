using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace EchoLen.Desktop
{
    internal static class Native
    {
        public delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
        [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct KeyData { public uint Key, Scan, Flags, Time; public UIntPtr Extra; }
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int type, HookProc callback, IntPtr module, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        public static bool MouseButtonDown() => (GetAsyncKeyState(1) & 0x8000) != 0 || (GetAsyncKeyState(2) & 0x8000) != 0;
        public static bool SameSpot(Point a, Point b) => Math.Abs(a.X - b.X) <= 5 && Math.Abs(a.Y - b.Y) <= 5;
        public static bool OwnWindow(IntPtr window)
        {
            uint pid; GetWindowThreadProcessId(window, out pid);
            return pid == (uint)Process.GetCurrentProcess().Id;
        }

        internal sealed class Keyboard : IDisposable
        {
            readonly HookProc callback;
            readonly Func<int, bool> shouldCapture;
            readonly Action<int> keyPressed;
            readonly HashSet<int> captured = new HashSet<int>();
            IntPtr hook;
            public Keyboard(Func<int, bool> shouldCapture, Action<int> keyPressed)
            {
                this.shouldCapture = shouldCapture; this.keyPressed = keyPressed;
                callback = OnKey;
                hook = SetWindowsHookEx(13, callback, GetModuleHandle(null), 0);
                if (hook == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            }
            IntPtr OnKey(int code, IntPtr message, IntPtr data)
            {
                if (code < 0) return CallNextHookEx(hook, code, message, data);
                try
                {
                    var input = Marshal.PtrToStructure<KeyData>(data);
                    // Pass synthetic input and all modified shortcuts unchanged.
                    if ((input.Flags & 0x10) != 0) return CallNextHookEx(hook, code, message, data);
                    int key = (int)input.Key, kind = message.ToInt32();
                    if (kind == 0x101 || kind == 0x105)
                    {
                        if (captured.Remove(key)) return new IntPtr(1);
                    }
                    else if (kind == 0x100 || kind == 0x104)
                    {
                        if (captured.Contains(key)) return new IntPtr(1); // One move per physical press.
                        bool modified = Down(0x10) || Down(0x11) || Down(0x12) || Down(0x5b) || Down(0x5c);
                        if (!modified && shouldCapture(key))
                        {
                            captured.Add(key);
                            keyPressed(key); // Enqueues UI work only; never calls automation here.
                            return new IntPtr(1);
                        }
                    }
                }
                catch { /* Fail open: keyboard must remain usable. */ }
                return CallNextHookEx(hook, code, message, data);
            }
            static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
            public void Dispose() { if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook); hook = IntPtr.Zero; captured.Clear(); }
        }
    }
}
