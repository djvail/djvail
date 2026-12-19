using System.Runtime.InteropServices;

namespace VailITNotes.UI;

/// <summary>The few Win32 calls WinForms does not wrap.</summary>
internal static partial class Native
{
    public const int WM_KEYDOWN = 0x0100;
    public const int WM_SYSKEYDOWN = 0x0104;
    public const int WM_CHAR = 0x0102;
    public const int WM_MOUSEMOVE = 0x0200;
    public const int WM_LBUTTONDOWN = 0x0201;
    public const int WM_RBUTTONDOWN = 0x0204;
    public const int WM_MBUTTONDOWN = 0x0207;
    public const int WM_MOUSEWHEEL = 0x020A;
    public const int WM_NCLBUTTONDOWN = 0x00A1;
    public const int WM_HOTKEY = 0x0312;
    public const int WM_SETREDRAW = 0x000B;

    public const int EM_SETTABSTOPS = 0x00CB;
    public const int EM_GETFIRSTVISIBLELINE = 0x00CE;
    public const int LVM_GETHEADER = 0x101F;

    public const int MOD_ALT = 0x0001;
    public const int MOD_CONTROL = 0x0002;
    public const int MOD_SHIFT = 0x0004;
    public const int MOD_NOREPEAT = 0x4000;

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterHotKey(IntPtr hWnd, int id, int fsModifiers, int vk);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterHotKey(IntPtr hWnd, int id);

    [LibraryImport("user32.dll")]
    public static partial IntPtr SendMessageW(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    public static partial IntPtr SendMessageW(IntPtr hWnd, int msg, IntPtr wParam, ref int lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll", EntryPoint = "WindowFromPoint")]
    private static partial IntPtr WindowFromPointNative(POINT p);

    public static IntPtr WindowFromPoint(Point p) => WindowFromPointNative(new POINT { X = p.X, Y = p.Y });

    [LibraryImport("uxtheme.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SetWindowTheme(IntPtr hWnd, string? subAppName, string? subIdList);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static void UseDarkTitleBar(IntPtr hwnd, bool dark)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
            return;
        int value = dark ? 1 : 0;
        int attr = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18985)
            ? DWMWA_USE_IMMERSIVE_DARK_MODE
            : DWMWA_USE_IMMERSIVE_DARK_MODE_OLD;
        _ = DwmSetWindowAttribute(hwnd, attr, ref value, sizeof(int));
    }

    /// <summary>Gives scroll bars and list views the dark (or normal) Explorer look.</summary>
    public static void UseDarkControlTheme(IntPtr hwnd, bool dark, string darkTheme = "DarkMode_Explorer")
    {
        if (hwnd == IntPtr.Zero)
            return;
        try
        {
            _ = SetWindowTheme(hwnd, dark ? darkTheme : "Explorer", null);
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    public static void SetRedraw(Control c, bool on) =>
        SendMessageW(c.Handle, WM_SETREDRAW, on ? 1 : 0, IntPtr.Zero);

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlashWindowEx(ref FLASHWINFO info);

    /// <summary>Flashes the taskbar button until the window is brought forward.</summary>
    public static void FlashWindow(IntPtr hwnd)
    {
        const uint FLASHW_TRAY = 2, FLASHW_TIMERNOFG = 12;
        var info = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = hwnd,
            dwFlags = FLASHW_TRAY | FLASHW_TIMERNOFG,
            uCount = 3,
        };
        try
        {
            _ = FlashWindowEx(ref info);
        }
        catch (EntryPointNotFoundException)
        {
        }
    }
}
