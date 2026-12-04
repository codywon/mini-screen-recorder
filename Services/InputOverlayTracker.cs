using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using MiniRec.Native;
using Automation = System.Windows.Automation;

namespace MiniRec.Services;

internal enum MouseClickButton
{
    Left,
    Right,
    Middle
}

internal enum MouseHudAction
{
    None,
    LeftClick,
    RightClick,
    MiddleClick,
    WheelUp,
    WheelDown
}

internal readonly record struct MouseRipple(
    int ScreenX,
    int ScreenY,
    MouseClickButton Button,
    long StartMs,
    long DurationMs,
    bool IsRelease);

internal readonly record struct ActiveMouseHold(MouseClickButton Button, long StartMs);

internal sealed record KeystrokeHudItem(
    string[] KeyCaps,
    bool IsTextRun,
    int RepeatCount,
    long CreatedMs,
    long LastUpdatedMs,
    float Opacity,
    MouseHudAction MouseAction = MouseHudAction.None);

internal sealed record InputOverlaySnapshot(
    bool ShowMouseClicks,
    ActiveMouseHold? HeldButton,
    IReadOnlyList<MouseRipple> Ripples,
    IReadOnlyList<KeystrokeHudItem> Keystrokes,
    long NowMs,
    KeystrokeHudPosition KeystrokePosition = KeystrokeHudPosition.BottomRight);

internal sealed class InputOverlayState
{
    public const long RippleDurationMs = 520;
    public const long ReleaseRippleDurationMs = 260;
    public const long DragThresholdHoldMs = 220;
    public const long KeyHoldMs = 1400;
    public const long KeyFadeMs = 320;
    public const long RepeatFoldWindowMs = 1200;
    public const long TextRunMergeWindowMs = 900;
    public const int MaxTextRunChars = 20;
    public const int MaxVisibleKeystrokes = 3;
    public const int MaxActiveRipples = 12;

    private sealed class MutableKeyEntry
    {
        public string CanonicalKey { get; set; } = string.Empty;
        public string[] KeyCaps { get; set; } = [];
        public bool IsTextRun { get; set; }
        public MouseHudAction MouseAction { get; set; }
        public int RepeatCount { get; set; } = 1;
        public long CreatedMs { get; init; }
        public long LastUpdatedMs { get; set; }
    }

    private readonly RecordingInputOverlayOptions _options;
    private readonly List<MouseRipple> _ripples = [];
    private readonly List<MutableKeyEntry> _keyEntries = [];
    private readonly HashSet<uint> _pressedKeys = [];
    private ActiveMouseHold? _heldButton;

    public InputOverlayState(RecordingInputOverlayOptions options)
    {
        _options = options;
    }

    public void OnMouseButtonDown(MouseClickButton button, int screenX, int screenY, long nowMs, uint modifiers = 0)
    {
        if (_options.ShowMouseClicks)
        {
            _heldButton = new ActiveMouseHold(button, nowMs);
            AddRipple(new MouseRipple(screenX, screenY, button, nowMs, RippleDurationMs, IsRelease: false));
        }

        if (_options.KeystrokeMode != KeystrokeDisplayMode.Off)
        {
            MouseHudAction action = button switch
            {
                MouseClickButton.Right => MouseHudAction.RightClick,
                MouseClickButton.Middle => MouseHudAction.MiddleClick,
                _ => MouseHudAction.LeftClick
            };
            RecordMouseHudAction(action, modifiers, nowMs);
        }
    }

    public void OnMouseWheel(int delta, uint modifiers, long nowMs)
    {
        if (_options.KeystrokeMode == KeystrokeDisplayMode.Off || delta == 0) return;

        RecordMouseHudAction(delta > 0 ? MouseHudAction.WheelUp : MouseHudAction.WheelDown, modifiers, nowMs);
    }

    private void RecordMouseHudAction(MouseHudAction action, uint modifiers, long nowMs)
    {
        var caps = BuildModifierCaps(modifiers);
        caps.Add(action switch
        {
            MouseHudAction.RightClick => "右键",
            MouseHudAction.MiddleClick => "中键",
            MouseHudAction.WheelUp => "滚轮 ↑",
            MouseHudAction.WheelDown => "滚轮 ↓",
            _ => "左键"
        });
        AppendDiscreteEntry([.. caps], nowMs, action);
    }

    public void OnMouseButtonUp(MouseClickButton button, int screenX, int screenY, long nowMs)
    {
        if (!_options.ShowMouseClicks) return;

        if (_heldButton is { } held && held.Button == button)
        {
            _heldButton = null;
            if (nowMs - held.StartMs >= DragThresholdHoldMs)
            {
                AddRipple(new MouseRipple(screenX, screenY, button, nowMs, ReleaseRippleDurationMs, IsRelease: true));
            }
        }
    }

    public void OnKeyDown(uint vk, uint modifiers, long nowMs, bool isPasswordFocused = false, bool capsLock = false)
    {
        if (_options.KeystrokeMode == KeystrokeDisplayMode.Off) return;
        if (IsPureModifierKey(vk)) return;

        // 过滤按住不放产生的 OS 自动连发，避免单键刷屏
        if (!_pressedKeys.Add(vk)) return;

        // 自动过滤 MiniRec 自身的停止录屏快捷键
        if (_options.StopRecordVirtualKey != 0 &&
            modifiers == _options.StopRecordModifiers &&
            vk == _options.StopRecordVirtualKey)
        {
            return;
        }

        bool hasComboMod = (modifiers & (Win32Interop.MOD_CONTROL | Win32Interop.MOD_ALT | Win32Interop.MOD_WIN)) != 0;
        bool isSpecial = IsSpecialOrFunctionKey(vk);

        if (_options.KeystrokeMode == KeystrokeDisplayMode.ShortcutsOnly && !hasComboMod && !isSpecial)
        {
            return;
        }

        if (_options.KeystrokeMode == KeystrokeDisplayMode.AllKeys &&
            !hasComboMod &&
            !isSpecial &&
            TryFormatPrintableKey(vk, (modifiers & Win32Interop.MOD_SHIFT) != 0, capsLock, out string printable))
        {
            string charToken = isPasswordFocused ? "•" : printable;
            if (_keyEntries.Count > 0 &&
                _keyEntries[^1].IsTextRun &&
                nowMs - _keyEntries[^1].LastUpdatedMs <= TextRunMergeWindowMs)
            {
                string existing = _keyEntries[^1].KeyCaps[0];
                bool scrolled = existing.StartsWith('…');
                string raw = scrolled ? existing[1..] + charToken : existing + charToken;
                _keyEntries[^1].KeyCaps = [scrolled || raw.Length > MaxTextRunChars ? "…" + raw[^(MaxTextRunChars - 1)..] : raw];
                _keyEntries[^1].LastUpdatedMs = nowMs;
                return;
            }

            AppendKeyEntry(new MutableKeyEntry
            {
                CanonicalKey = "__TEXT__",
                KeyCaps = [charToken],
                IsTextRun = true,
                RepeatCount = 1,
                CreatedMs = nowMs,
                LastUpdatedMs = nowMs
            });
            return;
        }

        var caps = BuildModifierCaps(modifiers);
        caps.Add(FormatDiscreteKeyCap(vk));
        AppendDiscreteEntry([.. caps], nowMs);
    }

    private static List<string> BuildModifierCaps(uint modifiers)
    {
        var caps = new List<string>(5);
        if ((modifiers & Win32Interop.MOD_CONTROL) != 0) caps.Add("Ctrl");
        if ((modifiers & Win32Interop.MOD_ALT) != 0) caps.Add("Alt");
        if ((modifiers & Win32Interop.MOD_SHIFT) != 0) caps.Add("Shift");
        if ((modifiers & Win32Interop.MOD_WIN) != 0) caps.Add("Win");
        return caps;
    }

    private void AppendDiscreteEntry(string[] caps, long nowMs, MouseHudAction mouseAction = MouseHudAction.None)
    {
        string canonical = string.Join("+", caps);
        if (_keyEntries.Count > 0 &&
            !_keyEntries[^1].IsTextRun &&
            _keyEntries[^1].CanonicalKey == canonical &&
            nowMs - _keyEntries[^1].LastUpdatedMs <= RepeatFoldWindowMs)
        {
            _keyEntries[^1].RepeatCount++;
            _keyEntries[^1].LastUpdatedMs = nowMs;
            return;
        }

        AppendKeyEntry(new MutableKeyEntry
        {
            CanonicalKey = canonical,
            KeyCaps = caps,
            IsTextRun = false,
            MouseAction = mouseAction,
            RepeatCount = 1,
            CreatedMs = nowMs,
            LastUpdatedMs = nowMs
        });
    }

    public void OnKeyUp(uint vk)
    {
        _pressedKeys.Remove(vk);
    }

    public void ReconcilePhysicalKeyStates(Func<int, bool> isKeyDown)
    {
        if (_heldButton is { } held)
        {
            int btnVk = held.Button switch
            {
                MouseClickButton.Right => 0x02,
                MouseClickButton.Middle => 0x04,
                _ => 0x01
            };
            if (!isKeyDown(btnVk))
            {
                _heldButton = null;
            }
        }

        if (_pressedKeys.Count > 0)
        {
            _pressedKeys.RemoveWhere(vk => !isKeyDown((int)vk));
        }
    }

    public InputOverlaySnapshot CaptureSnapshot(long nowMs)
    {
        for (int i = _ripples.Count - 1; i >= 0; i--)
        {
            if (nowMs - _ripples[i].StartMs >= _ripples[i].DurationMs)
            {
                _ripples.RemoveAt(i);
            }
        }

        for (int i = _keyEntries.Count - 1; i >= 0; i--)
        {
            if (nowMs - _keyEntries[i].LastUpdatedMs >= KeyHoldMs + KeyFadeMs)
            {
                _keyEntries.RemoveAt(i);
            }
        }

        MouseRipple[] ripplesCopy = _ripples.Count > 0 ? [.. _ripples] : [];
        var keystrokesCopy = new List<KeystrokeHudItem>(_keyEntries.Count);
        foreach (MutableKeyEntry entry in _keyEntries)
        {
            long ageIn = Math.Max(0, nowMs - entry.CreatedMs);
            float fadeIn = ageIn < 100 ? Math.Clamp(ageIn / 100f, 0.25f, 1f) : 1f;

            long sinceUpdate = Math.Max(0, nowMs - entry.LastUpdatedMs);
            float fadeOut = sinceUpdate > KeyHoldMs
                ? Math.Clamp(1f - (sinceUpdate - KeyHoldMs) / (float)KeyFadeMs, 0f, 1f)
                : 1f;

            float opacity = Math.Min(fadeIn, fadeOut);
            if (opacity > 0.01f)
            {
                keystrokesCopy.Add(new KeystrokeHudItem(
                    entry.KeyCaps,
                    entry.IsTextRun,
                    entry.RepeatCount,
                    entry.CreatedMs,
                    entry.LastUpdatedMs,
                    opacity,
                    entry.MouseAction));
            }
        }

        return new InputOverlaySnapshot(
            _options.ShowMouseClicks,
            _heldButton,
            ripplesCopy,
            keystrokesCopy,
            nowMs,
            _options.KeystrokePosition);
    }

    private void AddRipple(MouseRipple ripple)
    {
        while (_ripples.Count >= MaxActiveRipples)
        {
            _ripples.RemoveAt(0);
        }
        _ripples.Add(ripple);
    }

    private void AppendKeyEntry(MutableKeyEntry entry)
    {
        while (_keyEntries.Count >= MaxVisibleKeystrokes)
        {
            _keyEntries.RemoveAt(0);
        }
        _keyEntries.Add(entry);
    }

    private static bool IsPureModifierKey(uint vk) => vk is
        0x10 or 0xA0 or 0xA1 or // Shift
        0x11 or 0xA2 or 0xA3 or // Ctrl
        0x12 or 0xA4 or 0xA5 or // Alt
        0x5B or 0x5C or         // Win
        0x14;                   // CapsLock

    private static bool IsSpecialOrFunctionKey(uint vk) =>
        (vk is >= 0x70 and <= 0x87) || // F1-F24
        vk is
            0x0D or // Enter
            0x1B or // Esc
            0x09 or // Tab
            0x08 or // Backspace
            0x2E or // Delete
            0x2D or // Insert
            0x24 or // Home
            0x23 or // End
            0x21 or // PageUp
            0x22 or // PageDown
            0x25 or 0x26 or 0x27 or 0x28 or // Arrows
            0x2C;   // PrintScreen

    private static string FormatDiscreteKeyCap(uint vk) => vk switch
    {
        0x0D => "↵",
        0x08 => "⌫",
        0x09 => "Tab",
        0x1B => "Esc",
        0x20 => "Space",
        0x2E => "Del",
        0x2D => "Ins",
        0x21 => "PgUp",
        0x22 => "PgDn",
        0x25 => "←",
        0x26 => "↑",
        0x27 => "→",
        0x28 => "↓",
        0x2C => "PrtSc",
        >= 0x60 and <= 0x69 => $"Num{vk - 0x60}",
        0x6A => "Num*",
        0x6B => "Num+",
        0x6D => "Num-",
        0x6E => "Num.",
        0x6F => "Num/",
        _ => HotkeyFormatter.FormatVirtualKey(vk)
    };

    private static bool TryFormatPrintableKey(uint vk, bool shift, bool capsLock, out string text)
    {
        if (vk is >= 0x41 and <= 0x5A)
        {
            bool upper = shift ^ capsLock;
            char ch = (char)(upper ? vk : vk + 32);
            text = ch.ToString();
            return true;
        }
        if (vk is >= 0x30 and <= 0x39)
        {
            if (shift)
            {
                text = vk switch
                {
                    0x31 => "!",
                    0x32 => "@",
                    0x33 => "#",
                    0x34 => "$",
                    0x35 => "%",
                    0x36 => "^",
                    0x37 => "&",
                    0x38 => "*",
                    0x39 => "(",
                    0x30 => ")",
                    _ => ((char)vk).ToString()
                };
            }
            else
            {
                text = ((char)vk).ToString();
            }
            return true;
        }
        if (vk is >= 0x60 and <= 0x69)
        {
            text = ((char)('0' + (vk - 0x60))).ToString();
            return true;
        }

        text = vk switch
        {
            0x20 => " ",
            0xC0 => shift ? "~" : "`",
            0xBD => shift ? "_" : "-",
            0xBB => shift ? "+" : "=",
            0xDB => shift ? "{" : "[",
            0xDD => shift ? "}" : "]",
            0xDC => shift ? "|" : "\\",
            0xBA => shift ? ":" : ";",
            0xDE => shift ? "\"" : "'",
            0xBC => shift ? "<" : ",",
            0xBE => shift ? ">" : ".",
            0xBF => shift ? "?" : "/",
            0x6A => "*",
            0x6B => "+",
            0x6D => "-",
            0x6E => ".",
            0x6F => "/",
            _ => string.Empty
        };
        return text.Length > 0;
    }
}

internal sealed class InputOverlayTracker : IDisposable
{
    private enum RawEventKind
    {
        MouseDown,
        MouseUp,
        MouseWheel,
        KeyDown,
        KeyUp
    }

    private readonly record struct RawInputEvent(
        RawEventKind Kind,
        MouseClickButton MouseButton,
        int ScreenX,
        int ScreenY,
        int WheelDelta,
        uint VirtualKey,
        uint Modifiers,
        bool CapsLock,
        long TimestampMs);

    private readonly RecordingInputOverlayOptions _options;
    private readonly InputOverlayState _state;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly ConcurrentQueue<RawInputEvent> _rawQueue = new();
    private readonly ManualResetEventSlim _hookReady = new(false);

    private Win32Interop.LowLevelHookProc? _mouseProc;
    private Win32Interop.LowLevelHookProc? _keyboardProc;
    private IntPtr _mouseHook = IntPtr.Zero;
    private IntPtr _keyboardHook = IntPtr.Zero;
    private Thread? _hookThread;
    private volatile uint _hookThreadId;
    private volatile bool _isPasswordFocused;
    private long _lastPasswordProbeMs = -1000;
    private int _passwordProbeRunning;
    private volatile bool _disposed;

    public InputOverlayTracker(RecordingInputOverlayOptions options)
    {
        _options = options;
        _state = new InputOverlayState(options);

        if (options.NeedsAnyOverlay)
        {
            _hookThread = new Thread(HookMessageLoop)
            {
                IsBackground = true,
                Name = "MiniRec_InputHook"
            };
            _hookThread.Start();
            _hookReady.Wait(1000);
        }
        else
        {
            _hookReady.Set();
        }
    }

    public InputOverlaySnapshot CaptureSnapshot()
    {
        long nowMs = _clock.ElapsedMilliseconds;

        if (_options.KeystrokeMode == KeystrokeDisplayMode.AllKeys)
        {
            TriggerPasswordProbe(nowMs, force: false);
        }

        while (_rawQueue.TryDequeue(out RawInputEvent ev))
        {
            switch (ev.Kind)
            {
                case RawEventKind.MouseDown:
                    _state.OnMouseButtonDown(ev.MouseButton, ev.ScreenX, ev.ScreenY, ev.TimestampMs, ev.Modifiers);
                    if (_options.KeystrokeMode == KeystrokeDisplayMode.AllKeys)
                    {
                        TriggerPasswordProbe(nowMs, force: true);
                    }
                    break;
                case RawEventKind.MouseUp:
                    _state.OnMouseButtonUp(ev.MouseButton, ev.ScreenX, ev.ScreenY, ev.TimestampMs);
                    break;
                case RawEventKind.MouseWheel:
                    _state.OnMouseWheel(ev.WheelDelta, ev.Modifiers, ev.TimestampMs);
                    break;
                case RawEventKind.KeyDown:
                    if (_options.KeystrokeMode == KeystrokeDisplayMode.AllKeys && ev.VirtualKey is 0x09 or 0x0D)
                    {
                        TriggerPasswordProbe(nowMs, force: true);
                    }
                    bool pwd = _options.KeystrokeMode == KeystrokeDisplayMode.AllKeys &&
                               (_isPasswordFocused || Win32Interop.IsFocusedWindowPasswordEdit());
                    _state.OnKeyDown(ev.VirtualKey, ev.Modifiers, ev.TimestampMs, pwd, ev.CapsLock);
                    break;
                case RawEventKind.KeyUp:
                    _state.OnKeyUp(ev.VirtualKey);
                    break;
            }
        }

        _state.ReconcilePhysicalKeyStates(vk => (Win32Interop.GetAsyncKeyState(vk) & 0x8000) != 0);

        return _state.CaptureSnapshot(nowMs);
    }

    private void TriggerPasswordProbe(long nowMs, bool force)
    {
        if (_disposed) return;
        if (!force && nowMs - _lastPasswordProbeMs < 320) return;
        if (Interlocked.CompareExchange(ref _passwordProbeRunning, 1, 0) != 0) return;

        _lastPasswordProbeMs = nowMs;
        _ = Task.Run(() =>
        {
            try
            {
                if (_disposed) return;
                var focused = Automation.AutomationElement.FocusedElement;
                _isPasswordFocused = focused is not null && focused.Current.IsPassword;
            }
            catch
            {
                _isPasswordFocused = false;
            }
            finally
            {
                Volatile.Write(ref _passwordProbeRunning, 0);
            }
        });
    }

    private void HookMessageLoop()
    {
        _hookThreadId = Win32Interop.GetCurrentThreadId();
        IntPtr moduleHandle = Win32Interop.GetModuleHandle(null);
        bool readySignaled = false;

        try
        {
            // Force message queue creation BEFORE signaling _hookReady so PostThreadMessage(WM_QUIT) never drops.
            Win32Interop.PeekMessage(out _, IntPtr.Zero, 0, 0, Win32Interop.PM_NOREMOVE);

            if (_options.NeedsMouseHook)
            {
                _mouseProc = MouseHookCallback;
                _mouseHook = Win32Interop.SetWindowsHookEx(Win32Interop.WH_MOUSE_LL, _mouseProc, moduleHandle, 0);
            }

            if (_options.NeedsKeyboardHook)
            {
                _keyboardProc = KeyboardHookCallback;
                _keyboardHook = Win32Interop.SetWindowsHookEx(Win32Interop.WH_KEYBOARD_LL, _keyboardProc, moduleHandle, 0);
            }

            readySignaled = true;
            _hookReady.Set();

            if (_disposed || (_mouseHook == IntPtr.Zero && _keyboardHook == IntPtr.Zero))
            {
                return;
            }

            while (!_disposed && Win32Interop.GetMessage(out _, IntPtr.Zero, 0, 0) > 0)
            {
                // Low-level hooks fire inside GetMessage message pump.
            }
        }
        finally
        {
            if (!readySignaled)
            {
                _hookReady.Set();
            }

            if (_mouseHook != IntPtr.Zero)
            {
                Win32Interop.UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
            }
            if (_keyboardHook != IntPtr.Zero)
            {
                Win32Interop.UnhookWindowsHookEx(_keyboardHook);
                _keyboardHook = IntPtr.Zero;
            }
            _mouseProc = null;
            _keyboardProc = null;
        }
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && lParam != IntPtr.Zero)
        {
            int msg = wParam.ToInt32();
            if (msg == Win32Interop.WM_MOUSEWHEEL)
            {
                var wheelInfo = Marshal.PtrToStructure<Win32Interop.MSLLHOOKSTRUCT>(lParam);
                int delta = unchecked((short)(wheelInfo.mouseData >> 16));
                if (delta != 0)
                {
                    _rawQueue.Enqueue(new RawInputEvent(
                        RawEventKind.MouseWheel,
                        MouseClickButton.Middle,
                        wheelInfo.pt.X,
                        wheelInfo.pt.Y,
                        delta,
                        0,
                        ReadCurrentModifiers(),
                        false,
                        _clock.ElapsedMilliseconds));
                }
                return Win32Interop.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
            }

            RawEventKind? kind = msg switch
            {
                Win32Interop.WM_LBUTTONDOWN or Win32Interop.WM_RBUTTONDOWN or Win32Interop.WM_MBUTTONDOWN => RawEventKind.MouseDown,
                Win32Interop.WM_LBUTTONUP or Win32Interop.WM_RBUTTONUP or Win32Interop.WM_MBUTTONUP => RawEventKind.MouseUp,
                _ => null
            };

            if (kind is not null)
            {
                MouseClickButton btn = msg switch
                {
                    Win32Interop.WM_RBUTTONDOWN or Win32Interop.WM_RBUTTONUP => MouseClickButton.Right,
                    Win32Interop.WM_MBUTTONDOWN or Win32Interop.WM_MBUTTONUP => MouseClickButton.Middle,
                    _ => MouseClickButton.Left
                };

                var info = Marshal.PtrToStructure<Win32Interop.MSLLHOOKSTRUCT>(lParam);
                uint mods = kind.Value == RawEventKind.MouseDown ? ReadCurrentModifiers() : 0;
                _rawQueue.Enqueue(new RawInputEvent(
                    kind.Value,
                    btn,
                    info.pt.X,
                    info.pt.Y,
                    0,
                    0,
                    mods,
                    false,
                    _clock.ElapsedMilliseconds));
            }
        }

        return Win32Interop.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && lParam != IntPtr.Zero)
        {
            int msg = wParam.ToInt32();
            bool isDown = msg is Win32Interop.WM_KEYDOWN or Win32Interop.WM_SYSKEYDOWN;
            bool isUp = msg is Win32Interop.WM_KEYUP or Win32Interop.WM_SYSKEYUP;

            if (isDown || isUp)
            {
                var info = Marshal.PtrToStructure<Win32Interop.KBDLLHOOKSTRUCT>(lParam);
                uint mods = isDown ? ReadCurrentModifiers() : 0;
                bool capsLock = isDown && (Win32Interop.GetKeyState(0x14) & 0x0001) != 0;
                _rawQueue.Enqueue(new RawInputEvent(
                    isDown ? RawEventKind.KeyDown : RawEventKind.KeyUp,
                    MouseClickButton.Left,
                    0,
                    0,
                    0,
                    info.vkCode,
                    mods,
                    capsLock,
                    _clock.ElapsedMilliseconds));
            }
        }

        return Win32Interop.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private static uint ReadCurrentModifiers()
    {
        uint mods = 0;
        if ((Win32Interop.GetAsyncKeyState(0x11) & 0x8000) != 0) mods |= Win32Interop.MOD_CONTROL;
        if ((Win32Interop.GetAsyncKeyState(0x12) & 0x8000) != 0) mods |= Win32Interop.MOD_ALT;
        if ((Win32Interop.GetAsyncKeyState(0x10) & 0x8000) != 0) mods |= Win32Interop.MOD_SHIFT;
        if ((Win32Interop.GetAsyncKeyState(0x5B) & 0x8000) != 0 ||
            (Win32Interop.GetAsyncKeyState(0x5C) & 0x8000) != 0)
        {
            mods |= Win32Interop.MOD_WIN;
        }
        return mods;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        uint tid = _hookThreadId;
        if (tid != 0)
        {
            Win32Interop.PostThreadMessage(tid, Win32Interop.WM_QUIT, UIntPtr.Zero, IntPtr.Zero);
        }

        bool exited = _hookThread is null || _hookThread.Join(1000);
        _hookThread = null;
        if (exited)
        {
            _hookReady.Dispose();
        }
    }
}
