using System.Runtime.InteropServices;
using System.Text;

namespace MiniRec.Native;

internal static class Win32Interop
{
    public const uint WDA_NONE = 0x00000000;
    public const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN = 0x0008;
    public const uint MOD_NOREPEAT = 0x4000;

    public const int WM_HOTKEY = 0x0312;

    public const int WH_KEYBOARD_LL = 13;
    public const int WH_MOUSE_LL = 14;
    public const uint WM_QUIT = 0x0012;
    public const uint PM_NOREMOVE = 0x0000;
    public const int WM_KEYDOWN = 0x0100;
    public const int WM_KEYUP = 0x0101;
    public const int WM_SYSKEYDOWN = 0x0104;
    public const int WM_SYSKEYUP = 0x0105;
    public const int WM_LBUTTONDOWN = 0x0201;
    public const int WM_LBUTTONUP = 0x0202;
    public const int WM_RBUTTONDOWN = 0x0204;
    public const int WM_RBUTTONUP = 0x0205;
    public const int WM_MBUTTONDOWN = 0x0207;
    public const int WM_MBUTTONUP = 0x0208;
    public const int WM_MOUSEWHEEL = 0x020A;

    public const int SM_CXSCREEN = 0;
    public const int SM_CYSCREEN = 1;
    public const int SM_XVIRTUALSCREEN = 76;
    public const int SM_YVIRTUALSCREEN = 77;
    public const int SM_CXVIRTUALSCREEN = 78;
    public const int SM_CYVIRTUALSCREEN = 79;

    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_SHOWWINDOW = 0x0040;

    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const long WS_DISABLED = 0x08000000L;
    private const long ES_PASSWORD = 0x0020L;
    private const long WS_CAPTION = 0x00C00000L;
    private const long WS_THICKFRAME = 0x00040000L;
    private const long WS_EX_TRANSPARENT = 0x00000020L;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_LAYERED = 0x00080000L;
    private const long WS_EX_NOACTIVATE = 0x08000000L;
    private const uint LWA_ALPHA = 0x00000002u;

    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const int DWMWA_CLOAKED = 14;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    public const uint SRCCOPY = 0x00CC0020u;
    public const uint CAPTUREBLT = 0x40000000u;
    public const uint CURSOR_SHOWING = 0x00000001u;
    public const uint DI_NORMAL = 0x0003u;

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CURSORINFO
    {
        public uint cbSize;
        public uint flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    public const uint INPUT_MOUSE = 0;
    public const uint MOUSEEVENTF_WHEEL = 0x0800;

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        // Pad to 32 bytes (size of KEYBDINPUT/HARDWAREINPUT on 64-bit)
        [FieldOffset(24)] public long _pad;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT
    {
        public uint type;
        public INPUTUNION u;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public UIntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
        public uint lPrivate;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GUITHREADINFO
    {
        public uint cbSize;
        public uint flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public RECT rcCaret;
    }

    public delegate IntPtr LowLevelHookProc(int nCode, IntPtr wParam, IntPtr lParam);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint pcrKey, out byte pbAlpha, out uint pdwFlags);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern IntPtr CreateDIBSection(
        IntPtr hdc,
        [In] ref BITMAPINFO pbmi,
        uint usage,
        out IntPtr ppvBits,
        IntPtr hSection,
        uint offset);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern bool DeleteObject(IntPtr ho);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern bool BitBlt(
        IntPtr hdc,
        int x,
        int y,
        int cx,
        int cy,
        IntPtr hdcSrc,
        int x1,
        int y1,
        uint rop);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetCursorInfo(ref CURSORINFO pci);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool DrawIconEx(
        IntPtr hdc,
        int xLeft,
        int yTop,
        IntPtr hIcon,
        int cxWidth,
        int cyWidth,
        uint istepIfAniCur,
        IntPtr hbrFlickerFreeDraw,
        uint diFlags);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool AttachConsole(int dwProcessId);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelHookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    public static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool PostThreadMessage(uint idThread, uint Msg, UIntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    public static extern short GetKeyState(int nVirtKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

    internal static bool IsPasswordEditWindow(string className, long style) =>
        (style & ES_PASSWORD) != 0 &&
        (string.Equals(className, "Edit", StringComparison.OrdinalIgnoreCase) ||
         className.Contains("RichEdit", StringComparison.OrdinalIgnoreCase));

    public static bool IsFocusedWindowPasswordEdit()
    {
        var info = new GUITHREADINFO { cbSize = (uint)Marshal.SizeOf<GUITHREADINFO>() };
        if (!GetGUIThreadInfo(0, ref info) || info.hwndFocus == IntPtr.Zero)
        {
            return false;
        }

        var classNameBuilder = new StringBuilder(64);
        if (GetClassName(info.hwndFocus, classNameBuilder, classNameBuilder.Capacity) <= 0)
        {
            return false;
        }

        long style = GetWindowLongAuto(info.hwndFocus, GWL_STYLE);
        return IsPasswordEditWindow(classNameBuilder.ToString(), style);
    }

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, [In] INPUT[] pInputs, int cbSize);

    public static void SendVerticalMouseWheel(int wheelDelta)
    {
        var inputs = new INPUT[]
        {
            new()
            {
                type = INPUT_MOUSE,
                u = new INPUTUNION
                {
                    mi = new MOUSEINPUT
                    {
                        mouseData = unchecked((uint)wheelDelta),
                        dwFlags = MOUSEEVENTF_WHEEL
                    }
                }
            }
        };
        _ = SendInput(1, inputs, Marshal.SizeOf<INPUT>());
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int X,
        int Y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    public static (int X, int Y, int Width, int Height) GetVirtualScreenBounds() =>
        (GetSystemMetrics(SM_XVIRTUALSCREEN),
         GetSystemMetrics(SM_YVIRTUALSCREEN),
         GetSystemMetrics(SM_CXVIRTUALSCREEN),
         GetSystemMetrics(SM_CYVIRTUALSCREEN));

    public static (int Width, int Height) GetPrimaryScreenSize() =>
        (GetSystemMetrics(SM_CXSCREEN), GetSystemMetrics(SM_CYSCREEN));

    public static void MakeClickThroughToolWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;

        long exStyle = IntPtr.Size == 8
            ? GetWindowLongPtr64(hwnd, GWL_EXSTYLE).ToInt64()
            : GetWindowLong32(hwnd, GWL_EXSTYLE);

        long updated = exStyle | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;

        if (IntPtr.Size == 8)
        {
            SetWindowLongPtr64(hwnd, GWL_EXSTYLE, new IntPtr(updated));
        }
        else
        {
            SetWindowLong32(hwnd, GWL_EXSTYLE, unchecked((int)updated));
        }
    }

    public static bool ExcludeFromCapture(IntPtr hwnd) => SetCaptureExclusion(hwnd, exclude: true);

    public static bool SetCaptureExclusion(IntPtr hwnd, bool exclude)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }
        return SetWindowDisplayAffinity(hwnd, exclude ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
    }

    public static List<(int X, int Y, int Width, int Height)> EnumerateVisibleWindowRects(int excludeProcessId) =>
        EnumerateVisibleWindowsWithHwnd(excludeProcessId)
            .Select(w => (w.X, w.Y, w.Width, w.Height))
            .ToList();

    public static bool TryGetWindowClientRect(IntPtr hwnd, out RECT screenRect)
    {
        screenRect = default;
        if (hwnd == IntPtr.Zero || !GetClientRect(hwnd, out RECT client))
        {
            return false;
        }

        if (client.Right <= client.Left || client.Bottom <= client.Top)
        {
            return false;
        }

        var tl = new POINT { X = client.Left, Y = client.Top };
        var br = new POINT { X = client.Right, Y = client.Bottom };
        if (!ClientToScreen(hwnd, ref tl) || !ClientToScreen(hwnd, ref br))
        {
            return false;
        }

        screenRect = new RECT
        {
            Left = tl.X,
            Top = tl.Y,
            Right = br.X,
            Bottom = br.Y
        };
        return screenRect.Right > screenRect.Left && screenRect.Bottom > screenRect.Top;
    }

    public static List<(int X, int Y, int Width, int Height)> EnumerateVisibleChildWindowRects(
        IntPtr parentHwnd,
        int minWidth = 48,
        int minHeight = 36,
        int maxCount = 64)
    {
        var results = new List<(int X, int Y, int Width, int Height)>();
        if (parentHwnd == IntPtr.Zero || maxCount <= 0)
        {
            return results;
        }

        EnumChildWindows(parentHwnd, (child, _) =>
        {
            if (!IsWindowVisible(child))
            {
                return true;
            }

            long style = GetWindowLongAuto(child, GWL_STYLE);
            if ((style & WS_DISABLED) != 0)
            {
                return true;
            }

            long exStyle = GetWindowLongAuto(child, GWL_EXSTYLE);
            if ((exStyle & WS_EX_TRANSPARENT) != 0)
            {
                return true;
            }

            if (GetWindowRect(child, out RECT rect))
            {
                int w = rect.Right - rect.Left;
                int h = rect.Bottom - rect.Top;
                if (w >= minWidth && h >= minHeight)
                {
                    results.Add((rect.Left, rect.Top, w, h));
                }
            }

            return results.Count < maxCount;
        }, IntPtr.Zero);

        return results;
    }

    internal static bool ShouldIncludeWindowInSnap(
        string className,
        long style,
        long exStyle,
        int titleLength,
        bool hasLayeredAlpha,
        byte layeredAlpha,
        int width,
        int height,
        int virtualWidth,
        int virtualHeight)
    {
        if (width < 32 || height < 32) return false;

        // 过滤禁用窗、鼠标穿透覆盖层（如远程控制/录屏/护眼/阴影 Overlay）
        if ((style & WS_DISABLED) != 0) return false;
        if ((exStyle & WS_EX_TRANSPARENT) != 0) return false;

        // 过滤完全或几乎不可见的透明分层窗
        if ((exStyle & WS_EX_LAYERED) != 0 && hasLayeredAlpha && layeredAlpha <= 15) return false;

        // 过滤常见系统桌面/任务栏/透明输入壳类
        if (className is
            "Progman" or
            "WorkerW" or
            "Shell_TrayWnd" or
            "Shell_SecondaryTrayWnd" or
            "Windows.UI.Core.CoreWindow" or
            "EdgeUiInputTopWndClass" or
            "EdgeUiInputWndClass" or
            "DummyDwmListenerWindow" or
            "NarratorHelperWindow" or
            "ForegroundStaging" or
            "ApplicationManager_DesktopShellWindow" or
            "MultitaskingViewFrame" or
            "Xaml_WindowedPopupClass" or
            "tooltips_class32")
        {
            return false;
        }

        // 无标题的 ToolWindow / NoActivate 浮窗通常是阴影壳、输入法或第三方透明覆盖层
        if (titleLength == 0 && ((exStyle & WS_EX_TOOLWINDOW) != 0 || (exStyle & WS_EX_NOACTIVATE) != 0))
        {
            return false;
        }

        // 无标题且无常规窗口边框的全屏覆盖壳（避免把桌面底层所有真实窗口遮死）
        bool coversNearlyFullScreen = virtualWidth > 0 && virtualHeight > 0 &&
                                      width >= virtualWidth - 8 && height >= virtualHeight - 8;
        if (coversNearlyFullScreen && titleLength == 0 && (style & (WS_CAPTION | WS_THICKFRAME)) == 0)
        {
            return false;
        }

        return true;
    }

    private static long GetWindowLongAuto(IntPtr hwnd, int index) =>
        IntPtr.Size == 8
            ? GetWindowLongPtr64(hwnd, index).ToInt64()
            : GetWindowLong32(hwnd, index);

    public static List<(IntPtr Hwnd, int X, int Y, int Width, int Height)> EnumerateVisibleWindowsWithHwnd(int excludeProcessId)
    {
        var results = new List<(IntPtr Hwnd, int X, int Y, int Width, int Height)>();
        (int vx, int vy, int vw, int vh) = GetVirtualScreenBounds();
        int vRight = vx + vw;
        int vBottom = vy + vh;

        EnumWindows((hwnd, lParam) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd))
            {
                return true;
            }

            _ = GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == (uint)excludeProcessId)
            {
                return true;
            }

            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            {
                return true;
            }

            var classNameBuilder = new StringBuilder(128);
            string cls = GetClassName(hwnd, classNameBuilder, classNameBuilder.Capacity) > 0
                ? classNameBuilder.ToString()
                : string.Empty;

            long style = GetWindowLongAuto(hwnd, GWL_STYLE);
            long exStyle = GetWindowLongAuto(hwnd, GWL_EXSTYLE);
            int titleLen = GetWindowTextLength(hwnd);

            bool hasLayeredAlpha = false;
            byte layeredAlpha = 255;
            if ((exStyle & WS_EX_LAYERED) != 0 &&
                GetLayeredWindowAttributes(hwnd, out _, out byte alpha, out uint flags) &&
                (flags & LWA_ALPHA) != 0)
            {
                hasLayeredAlpha = true;
                layeredAlpha = alpha;
            }

            RECT rect;
            if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf<RECT>()) != 0)
            {
                if (!GetWindowRect(hwnd, out rect))
                {
                    return true;
                }
            }

            int left = Math.Max(vx, rect.Left);
            int top = Math.Max(vy, rect.Top);
            int right = Math.Min(vRight, rect.Right);
            int bottom = Math.Min(vBottom, rect.Bottom);

            int width = right - left;
            int height = bottom - top;
            if (ShouldIncludeWindowInSnap(cls, style, exStyle, titleLen, hasLayeredAlpha, layeredAlpha, width, height, vw, vh))
            {
                results.Add((hwnd, left, top, width, height));
            }

            return true;
        }, IntPtr.Zero);

        return results;
    }
}
