using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using DeskPins.Core;

namespace DeskPins.App
{
    public sealed class WindowInfo
    {
        public IntPtr Handle;
        public string Title, Class;
        public Rect Bounds;
        public override string ToString() { return Title + "    [" + Class + "]"; }
    }
    public static class Native
    {
        public delegate bool EnumProc(IntPtr hwnd, IntPtr arg);
        public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
        public static List<WindowInfo> Windows(bool includeAll = false)
        {
            var result = new List<WindowInfo>();
            EnumWindows((h, p) => { if (!IsWindowVisible(h) || IsIconic(h)) return true; var title = new StringBuilder(2048); GetWindowText(h, title, title.Capacity); if (!includeAll && title.Length == 0) return true; var cls = new StringBuilder(256); GetClassName(h, cls, cls.Capacity); if (cls.ToString().StartsWith("HwndWrapper", StringComparison.Ordinal) && title.ToString().StartsWith("DeskPins", StringComparison.Ordinal)) return true; RECT r; GetWindowRect(h, out r); result.Add(new WindowInfo { Handle = h, Title = title.ToString(), Class = cls.ToString(), Bounds = new Rect(r.Left, r.Top, Math.Max(0, r.Right - r.Left), Math.Max(0, r.Bottom - r.Top)) }); return true; }, IntPtr.Zero);
            return result;
        }
        public static void SetGhost(Window window, bool ghost)
        {
            IntPtr h = new WindowInteropHelper(window).Handle; if (h == IntPtr.Zero) return;
            long style = GetWindowLongPtr(h, -20).ToInt64();
            long next = ghost ? (style | 0x20L) : (style & ~0x20L);
            if (next == style) return;
            SetWindowLongPtr(h, -20, new IntPtr(next));
            // 运行时切换 WS_EX_TRANSPARENT 后刷新窗口框架，确保鼠标命中测试立即采用新样式，避免点击被旧状态吞掉。
            SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020);
        }
        // 便签点击穿透按区域切换：光标在标题栏时保留窗口交互，位于正文或窗口外时透传到下层窗口。
        public static bool IsCursorOverTitleBar(Window window, double topDip)
        {
            POINT cursor;
            if (!GetCursorPos(out cursor)) return false;
            return IsTitleBarPoint(window, cursor.X, cursor.Y, topDip);
        }
        public static bool IsTitleBarPoint(Window window, int screenX, int screenY, double topDip)
        {
            IntPtr h = new WindowInteropHelper(window).Handle; if (h == IntPtr.Zero) return false;
            RECT rect;
            if (!GetWindowRect(h, out rect)) return false;
            double scale = 1d;
            var source = PresentationSource.FromVisual(window);
            if (source != null && source.CompositionTarget != null) scale = source.CompositionTarget.TransformToDevice.M11;
            return screenX >= rect.Left && screenX < rect.Right && screenY >= rect.Top && screenY < rect.Top + Math.Round(topDip * scale);
        }
        public static void ToolWindow(Window window) { var h = new WindowInteropHelper(window).Handle; long s = GetWindowLongPtr(h, -20).ToInt64(); SetWindowLongPtr(h, -20, new IntPtr((s | 0x80L) & ~0x40000L)); }
        public static void RaiseNoActivate(Window window)
        {
            var h = new WindowInteropHelper(window).Handle;
            if (h != IntPtr.Zero) SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0040);
        }
        public static void ActivateWindow(Window window)
        {
            if (window == null) return;
            var h = new WindowInteropHelper(window).Handle;
            if (h == IntPtr.Zero) return;
            if (IsIconic(h)) ShowWindow(h, 9); else ShowWindow(h, 5);
            if (SetForegroundWindow(h)) return;
            var foreground = GetForegroundWindow();
            uint foregroundThread = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, IntPtr.Zero);
            uint currentThread = GetCurrentThreadId();
            if (foregroundThread != 0 && foregroundThread != currentThread && AttachThreadInput(currentThread, foregroundThread, true))
            {
                try { ShowWindow(h, 5); BringWindowToTop(h); SetForegroundWindow(h); }
                finally { AttachThreadInput(currentThread, foregroundThread, false); }
                if (GetForegroundWindow() == h) return;
            }
            window.Activate();
        }
        public static bool RegisterHotkey(IntPtr h, int id, string gesture)
        {
            if (string.IsNullOrWhiteSpace(gesture)) return true;
            Key key; ModifierKeys modifiers;
            if (!Ui.TryParseGesture(gesture, out key, out modifiers)) return false;
            uint native = 0x4000;
            if ((modifiers & ModifierKeys.Alt) != 0) native |= 1;
            if ((modifiers & ModifierKeys.Control) != 0) native |= 2;
            if ((modifiers & ModifierKeys.Shift) != 0) native |= 4;
            if ((modifiers & ModifierKeys.Windows) != 0) native |= 8;
            return RegisterHotKey(h, id, native, (uint)KeyInterop.VirtualKeyFromKey(key));
        }
        public static IntPtr ForegroundWindowHandle { get { return GetForegroundWindow(); } }
        public static bool TryGetCursorPoint(out int x, out int y)
        {
            POINT point;
            bool ok = GetCursorPos(out point);
            x = point.X; y = point.Y;
            return ok;
        }
        public static bool TryGetCursorInWindow(Window window, out double x, out double y)
        {
            x = 0; y = 0;
            if (window == null) return false;
            IntPtr h = new WindowInteropHelper(window).Handle; if (h == IntPtr.Zero) return false;
            RECT rect; POINT point;
            if (!GetWindowRect(h, out rect) || !GetCursorPos(out point)) return false;
            double scale = 1d;
            var source = PresentationSource.FromVisual(window);
            if (source != null && source.CompositionTarget != null) scale = source.CompositionTarget.TransformToDevice.M11;
            if (scale <= 0) scale = 1d;
            double width = (rect.Right - rect.Left) / scale, height = (rect.Bottom - rect.Top) / scale;
            x = (point.X - rect.Left) / scale; y = (point.Y - rect.Top) / scale;
            return x >= 0 && y >= 0 && x < width && y < height;
        }
        public static bool IsOwnProcessWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            uint pid;
            GetWindowProcessId(hwnd, out pid);
            return pid != 0 && pid == GetCurrentProcessId();
        }
        public static Rect Clamp(Rect bounds)
        {
            var point = new System.Drawing.Point((int)(bounds.Left + bounds.Width / 2), (int)(bounds.Top + bounds.Height / 2)); var screen = System.Windows.Forms.Screen.FromPoint(point).WorkingArea;
            return new Rect(Math.Max(screen.Left, Math.Min(bounds.Left, screen.Right - Math.Min(bounds.Width, screen.Width))), Math.Max(screen.Top, Math.Min(bounds.Top, screen.Bottom - 24)), Math.Max(100, Math.Min(bounds.Width, screen.Width)), Math.Max(24, Math.Min(bounds.Height, screen.Height)));
        }
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc callback, IntPtr p);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder b, int count);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder b, int count);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT rect);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int command);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr processId);
        [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")] private static extern uint GetWindowProcessId(IntPtr h, out uint processId);
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint attach, uint attachTo, bool value);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr h);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int index, IntPtr value);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint key);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
    }
}
