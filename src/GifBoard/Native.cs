using System.Runtime.InteropServices;

static class Native
{
    public const int WM_HOTKEY = 0x0312;
    public const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    // --- text caret of another app ---
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref Point p);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern bool LogicalToPhysicalPointForPerMonitorDPI(IntPtr hwnd, ref Point p);
    [DllImport("oleacc.dll")]
    static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint objId, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object? obj);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)]
    struct GUITHREADINFO { public int cbSize; public uint flags; public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret; public RECT rcCaret; }

    /// Screen rectangle of the text caret in <paramref name="window"/>'s thread, or null.
    /// Win32 caret first (classic apps), then the MSAA caret object, which Chromium/Electron (Teams, Signal) and
    /// Office expose for screen magnifiers. Not UI Automation: it can switch Chromium into its slow accessibility mode.
    /// shortcut: WinUI apps (Windows 11 Notepad) expose the caret only via UIA, so the palette opens at the mouse there; add a UIA path for non-Chromium windows if users ask.
    public static Rectangle? CaretRect(IntPtr window)
    {
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        // a hung app would block the WM_GETOBJECT round-trip below, and GifBoard's UI with it
        // shortcut: an app that hangs between this check and accLocation still stalls us; move MSAA off the UI thread if that is ever seen
        if (window == IntPtr.Zero || IsHungAppWindow(window) || !GetGUIThreadInfo(GetWindowThreadProcessId(window, out _), ref info)) return null;
        if (info.hwndCaret != IntPtr.Zero && info.rcCaret.B > info.rcCaret.T)
        {
            // rcCaret is in the caret window's own (maybe DPI-virtualized) units: map it in that window's DPI context, then to physical pixels
            Point a = new(info.rcCaret.L, info.rcCaret.T), b = new(info.rcCaret.R, info.rcCaret.B);
            var old = SetThreadDpiAwarenessContext(GetWindowDpiAwarenessContext(info.hwndCaret));
            bool ok = ClientToScreen(info.hwndCaret, ref a) && ClientToScreen(info.hwndCaret, ref b);
            SetThreadDpiAwarenessContext(old);
            if (ok)
            {
                LogicalToPhysicalPointForPerMonitorDPI(info.hwndCaret, ref a);
                LogicalToPhysicalPointForPerMonitorDPI(info.hwndCaret, ref b);
                return Rectangle.FromLTRB(a.X, a.Y, Math.Max(a.X + 1, b.X), Math.Max(a.Y + 1, b.Y));
            }
        }
        var focus = info.hwndFocus != IntPtr.Zero ? info.hwndFocus : window;
        var iid = typeof(Accessibility.IAccessible).GUID;
        try
        {
            if (AccessibleObjectFromWindow(focus, 0xFFFFFFF8 /* OBJID_CARET */, ref iid, out var obj) == 0 && obj is Accessibility.IAccessible acc)
            {
                acc.accLocation(out int x, out int y, out int w, out int h, 0 /* CHILDID_SELF */);
                if (h > 0 && (x != 0 || y != 0)) return new Rectangle(x, y, Math.Max(1, w), h);
            }
        }
        catch (Exception) { } // best effort: interop maps the app's error HRESULTs to many exception types; the mouse fallback covers it
        return null;
    }
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);

    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr hwnd, string app, string? idList);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
    public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_BORDER_COLOR = 34, DWMWCP_ROUND = 2;
    public const int LVM_SETICONSPACING = 0x1000 + 53;

    public static INPUT Key(ushort vk, bool up) => new()
    { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? 2u : 0u } } };

    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public InputUnion u; }
    // union sized by MOUSEINPUT (the largest member) so Marshal.SizeOf<INPUT> matches Win32 (40 B on x64)
    [StructLayout(LayoutKind.Explicit)] public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
}
