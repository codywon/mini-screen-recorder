using System.Windows.Interop;
using MiniRec.Native;
using MiniRec.Services;
using Wpf = System.Windows;
using Input = System.Windows.Input;
using Media = System.Windows.Media;

namespace MiniRec.Views;

public partial class HotkeySettingsWindow : Wpf.Window
{
    private enum CaptureTarget
    {
        None,
        Record,
        ToggleUi,
        Screenshot
    }

    private readonly Func<uint, uint, uint, uint, uint, uint, string?> _applyCallback;

    private CaptureTarget _capturing = CaptureTarget.None;
    private bool _recordConflict;
    private bool _toggleUiConflict;
    private bool _screenshotConflict;

    internal int SelectedFps { get; private set; }
    internal AudioCaptureMode SelectedAudioMode { get; private set; }
    internal bool ShowMouseCursor { get; private set; }
    internal bool ShowMouseClicks { get; private set; }
    internal KeystrokeDisplayMode KeystrokeMode { get; private set; }
    internal KeystrokeHudPosition SelectedKeystrokePosition { get; private set; }
    internal bool AutoStartEnabled { get; private set; }
    internal CloseButtonBehavior SelectedCloseBehavior { get; private set; }
    internal uint RecordModifiers { get; private set; }
    internal uint RecordVirtualKey { get; private set; }
    internal uint ToggleUiModifiers { get; private set; }
    internal uint ToggleUiVirtualKey { get; private set; }
    internal uint ScreenshotModifiers { get; private set; }
    internal uint ScreenshotVirtualKey { get; private set; }

    internal HotkeySettingsWindow(
        int fps,
        AudioCaptureMode audioMode,
        bool showMouseCursor,
        bool showMouseClicks,
        KeystrokeDisplayMode keystrokeMode,
        KeystrokeHudPosition keystrokePosition,
        bool autoStartEnabled,
        CloseButtonBehavior closeBehavior,
        uint recordModifiers,
        uint recordVirtualKey,
        uint toggleUiModifiers,
        uint toggleUiVirtualKey,
        uint screenshotModifiers,
        uint screenshotVirtualKey,
        Func<uint, uint, uint, uint, uint, uint, string?> applyCallback,
        bool recordHotkeyOk = true,
        bool toggleUiHotkeyOk = true,
        bool screenshotHotkeyOk = true)
    {
        InitializeComponent();

        SelectedFps = AppConfig.SupportedFps.Contains(fps) ? fps : 60;
        SelectedAudioMode = audioMode;
        ShowMouseCursor = showMouseCursor;
        ShowMouseClicks = showMouseClicks;
        KeystrokeMode = keystrokeMode;
        SelectedKeystrokePosition = keystrokePosition;
        AutoStartEnabled = autoStartEnabled;
        SelectedCloseBehavior = closeBehavior;
        RecordModifiers = recordModifiers;
        RecordVirtualKey = recordVirtualKey;
        ToggleUiModifiers = toggleUiModifiers;
        ToggleUiVirtualKey = toggleUiVirtualKey;
        ScreenshotModifiers = screenshotModifiers;
        ScreenshotVirtualKey = screenshotVirtualKey;
        _applyCallback = applyCallback;
        _recordConflict = !recordHotkeyOk;
        _toggleUiConflict = !toggleUiHotkeyOk;
        _screenshotConflict = !screenshotHotkeyOk;

        RefreshOverlayAndFpsUi();
        RefreshButtons();
        if (_recordConflict || _toggleUiConflict || _screenshotConflict)
        {
            SetHint("标红快捷键当前被其他程序占用，请点击重新设置", isError: true);
        }
    }

    private void RefreshOverlayAndFpsUi()
    {
        Fps15Btn.Tag = SelectedFps == 15 ? "Selected" : null;
        Fps24Btn.Tag = SelectedFps == 24 ? "Selected" : null;
        Fps30Btn.Tag = SelectedFps == 30 ? "Selected" : null;
        Fps60Btn.Tag = SelectedFps == 60 ? "Selected" : null;

        AudioNoneBtn.Tag = SelectedAudioMode == AudioCaptureMode.None ? "Selected" : null;
        AudioSysBtn.Tag = SelectedAudioMode == AudioCaptureMode.System ? "Selected" : null;
        AudioMicBtn.Tag = SelectedAudioMode == AudioCaptureMode.Microphone ? "Selected" : null;
        AudioBothBtn.Tag = SelectedAudioMode == AudioCaptureMode.Both ? "Selected" : null;

        ShowMouseCursorCheck.IsChecked = ShowMouseCursor;
        ShowMouseClicksCheck.IsChecked = ShowMouseClicks;

        KeyOffBtn.Tag = KeystrokeMode == KeystrokeDisplayMode.Off ? "Selected" : null;
        KeyShortcutsBtn.Tag = KeystrokeMode == KeystrokeDisplayMode.ShortcutsOnly ? "Selected" : null;
        KeyAllBtn.Tag = KeystrokeMode == KeystrokeDisplayMode.AllKeys ? "Selected" : null;

        bool keystrokeActive = KeystrokeMode != KeystrokeDisplayMode.Off;
        KeyPosRow.IsEnabled = keystrokeActive;
        KeyPosRow.Opacity = keystrokeActive ? 1.0 : 0.45;
        PosBottomRightBtn.Tag = SelectedKeystrokePosition == KeystrokeHudPosition.BottomRight ? "Selected" : null;
        PosBottomLeftBtn.Tag = SelectedKeystrokePosition == KeystrokeHudPosition.BottomLeft ? "Selected" : null;

        KeystrokeHintText.Text = KeystrokeMode switch
        {
            KeystrokeDisplayMode.ShortcutsOnly => "推荐：显示组合键、功能键与鼠标点击/滚轮（如 Ctrl+C、Ctrl+滚轮），不录普通打字",
            KeystrokeDisplayMode.AllKeys => "显示全部按键与鼠标点击/滚轮，输入焦点的密码框将自动遮蔽为 •",
            _ => "已关闭键盘输入显示"
        };

        AutoStartCheck.IsChecked = AutoStartEnabled;
        CloseAskBtn.Tag = SelectedCloseBehavior == CloseButtonBehavior.Ask ? "Selected" : null;
        CloseTrayBtn.Tag = SelectedCloseBehavior == CloseButtonBehavior.MinimizeToTray ? "Selected" : null;
        CloseExitBtn.Tag = SelectedCloseBehavior == CloseButtonBehavior.Exit ? "Selected" : null;
    }

    private void CancelHotkeyCapture()
    {
        if (_capturing != CaptureTarget.None)
        {
            _capturing = CaptureTarget.None;
            RefreshButtons();
        }
    }

    private void FpsBtn_Click(object sender, Wpf.RoutedEventArgs e)
    {
        CancelHotkeyCapture();
        if (ReferenceEquals(sender, Fps15Btn)) SelectedFps = 15;
        else if (ReferenceEquals(sender, Fps24Btn)) SelectedFps = 24;
        else if (ReferenceEquals(sender, Fps30Btn)) SelectedFps = 30;
        else SelectedFps = 60;
        RefreshOverlayAndFpsUi();
    }

    private void AudioBtn_Click(object sender, Wpf.RoutedEventArgs e)
    {
        CancelHotkeyCapture();
        if (ReferenceEquals(sender, AudioNoneBtn)) SelectedAudioMode = AudioCaptureMode.None;
        else if (ReferenceEquals(sender, AudioSysBtn)) SelectedAudioMode = AudioCaptureMode.System;
        else if (ReferenceEquals(sender, AudioMicBtn)) SelectedAudioMode = AudioCaptureMode.Microphone;
        else SelectedAudioMode = AudioCaptureMode.Both;
        RefreshOverlayAndFpsUi();
    }

    private void OverlayOptionCheck_Click(object sender, Wpf.RoutedEventArgs e)
    {
        CancelHotkeyCapture();
        ShowMouseCursor = ShowMouseCursorCheck.IsChecked == true;
        ShowMouseClicks = ShowMouseClicksCheck.IsChecked == true;
    }

    private void KeystrokeModeBtn_Click(object sender, Wpf.RoutedEventArgs e)
    {
        CancelHotkeyCapture();
        if (ReferenceEquals(sender, KeyShortcutsBtn)) KeystrokeMode = KeystrokeDisplayMode.ShortcutsOnly;
        else if (ReferenceEquals(sender, KeyAllBtn)) KeystrokeMode = KeystrokeDisplayMode.AllKeys;
        else KeystrokeMode = KeystrokeDisplayMode.Off;
        RefreshOverlayAndFpsUi();
    }

    private void KeyPosBtn_Click(object sender, Wpf.RoutedEventArgs e)
    {
        CancelHotkeyCapture();
        SelectedKeystrokePosition = ReferenceEquals(sender, PosBottomLeftBtn)
            ? KeystrokeHudPosition.BottomLeft
            : KeystrokeHudPosition.BottomRight;
        RefreshOverlayAndFpsUi();
    }

    private void GeneralOptionCheck_Click(object sender, Wpf.RoutedEventArgs e)
    {
        CancelHotkeyCapture();
        AutoStartEnabled = AutoStartCheck.IsChecked == true;
    }

    private void CloseBehaviorBtn_Click(object sender, Wpf.RoutedEventArgs e)
    {
        CancelHotkeyCapture();
        if (ReferenceEquals(sender, CloseTrayBtn)) SelectedCloseBehavior = CloseButtonBehavior.MinimizeToTray;
        else if (ReferenceEquals(sender, CloseExitBtn)) SelectedCloseBehavior = CloseButtonBehavior.Exit;
        else SelectedCloseBehavior = CloseButtonBehavior.Ask;
        RefreshOverlayAndFpsUi();
    }

    private void RefreshButtons()
    {
        ApplyHotkeyBtnState(RecordHotkeyBtn, _capturing == CaptureTarget.Record, _recordConflict, HotkeyFormatter.Format(RecordModifiers, RecordVirtualKey));
        ApplyHotkeyBtnState(ToggleUiHotkeyBtn, _capturing == CaptureTarget.ToggleUi, _toggleUiConflict, HotkeyFormatter.Format(ToggleUiModifiers, ToggleUiVirtualKey));
        ApplyHotkeyBtnState(ScreenshotHotkeyBtn, _capturing == CaptureTarget.Screenshot, _screenshotConflict, HotkeyFormatter.Format(ScreenshotModifiers, ScreenshotVirtualKey));
    }

    private static void ApplyHotkeyBtnState(System.Windows.Controls.Button btn, bool capturing, bool conflict, string hotkeyText)
    {
        if (capturing)
        {
            btn.Content = "请按新快捷键...";
            btn.Foreground = new Media.SolidColorBrush(Media.Color.FromRgb(250, 204, 21));
            btn.BorderBrush = new Media.SolidColorBrush(Media.Color.FromRgb(234, 179, 8));
        }
        else if (conflict)
        {
            btn.Content = $"{hotkeyText} (被占用)";
            btn.Foreground = new Media.SolidColorBrush(Media.Color.FromRgb(252, 165, 165));
            btn.BorderBrush = new Media.SolidColorBrush(Media.Color.FromRgb(239, 68, 68));
        }
        else
        {
            btn.Content = hotkeyText;
            btn.Foreground = new Media.SolidColorBrush(Media.Color.FromRgb(226, 232, 240));
            btn.BorderBrush = new Media.SolidColorBrush(Media.Color.FromRgb(51, 65, 85));
        }
    }

    private void SetHint(string message, bool isError)
    {
        HintText.Text = message;
        HintText.Foreground = isError
            ? new Media.SolidColorBrush(Media.Color.FromRgb(252, 165, 165))
            : new Media.SolidColorBrush(Media.Color.FromRgb(148, 163, 184));
    }

    private void Header_MouseLeftButtonDown(object sender, Input.MouseButtonEventArgs e)
    {
        if (e.LeftButton == Input.MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void RecordHotkeyBtn_Click(object sender, Wpf.RoutedEventArgs e)
    {
        _capturing = _capturing == CaptureTarget.Record ? CaptureTarget.None : CaptureTarget.Record;
        RefreshButtons();
        if (_capturing == CaptureTarget.Record)
        {
            Activate();
            Focus();
            SetHint("请按下「开始/停止录制」的新快捷键（Esc 取消）", isError: false);
        }
        else
        {
            SetHint("点击右侧按钮后按下新组合键（支持 F1–F12 单键）", isError: false);
        }
    }

    private void ToggleUiHotkeyBtn_Click(object sender, Wpf.RoutedEventArgs e)
    {
        _capturing = _capturing == CaptureTarget.ToggleUi ? CaptureTarget.None : CaptureTarget.ToggleUi;
        RefreshButtons();
        if (_capturing == CaptureTarget.ToggleUi)
        {
            Activate();
            Focus();
            SetHint("请按下「显示/隐藏悬浮条」的新快捷键（Esc 取消）", isError: false);
        }
        else
        {
            SetHint("点击右侧按钮后按下新组合键（支持 F1–F12 单键）", isError: false);
        }
    }

    private void ScreenshotHotkeyBtn_Click(object sender, Wpf.RoutedEventArgs e)
    {
        _capturing = _capturing == CaptureTarget.Screenshot ? CaptureTarget.None : CaptureTarget.Screenshot;
        RefreshButtons();
        if (_capturing == CaptureTarget.Screenshot)
        {
            Activate();
            Focus();
            SetHint("请按下「屏幕截图」的新快捷键（Esc 取消）", isError: false);
        }
        else
        {
            SetHint("点击右侧按钮后按下新组合键（支持 F1–F12 单键）", isError: false);
        }
    }

    private void Window_PreviewKeyDown(object sender, Input.KeyEventArgs e)
    {
        Input.Key key = e.Key == Input.Key.System ? e.SystemKey : e.Key;

        if (key == Input.Key.Escape)
        {
            e.Handled = true;
            if (_capturing != CaptureTarget.None)
            {
                _capturing = CaptureTarget.None;
                RefreshButtons();
                SetHint("已取消按键录入", isError: false);
            }
            else
            {
                DialogResult = false;
                Close();
            }
            return;
        }

        if (_capturing == CaptureTarget.None) return;
        e.Handled = true;

        if (key is Input.Key.LeftCtrl or Input.Key.RightCtrl or Input.Key.LeftAlt or Input.Key.RightAlt
            or Input.Key.LeftShift or Input.Key.RightShift or Input.Key.LWin or Input.Key.RWin)
        {
            return;
        }

        uint modifiers = 0;
        Input.ModifierKeys mods = Input.Keyboard.Modifiers;
        if ((mods & Input.ModifierKeys.Control) != 0) modifiers |= Win32Interop.MOD_CONTROL;
        if ((mods & Input.ModifierKeys.Alt) != 0) modifiers |= Win32Interop.MOD_ALT;
        if ((mods & Input.ModifierKeys.Shift) != 0) modifiers |= Win32Interop.MOD_SHIFT;
        if ((mods & Input.ModifierKeys.Windows) != 0) modifiers |= Win32Interop.MOD_WIN;

        uint vk = (uint)Input.KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0) return;

        bool isFunctionKey = vk is >= 0x70 and <= 0x87;
        if (modifiers == 0 && !isFunctionKey)
        {
            SetHint("普通键需搭配 Ctrl/Alt/Shift 使用，或直接按 F1–F12", isError: true);
            return;
        }

        if (_capturing == CaptureTarget.Record)
        {
            if ((modifiers == ToggleUiModifiers && vk == ToggleUiVirtualKey) ||
                (modifiers == ScreenshotModifiers && vk == ScreenshotVirtualKey))
            {
                SetHint("不能与其他快捷键相同", isError: true);
                return;
            }
            RecordModifiers = modifiers;
            RecordVirtualKey = vk;
            _recordConflict = false;
        }
        else if (_capturing == CaptureTarget.ToggleUi)
        {
            if ((modifiers == RecordModifiers && vk == RecordVirtualKey) ||
                (modifiers == ScreenshotModifiers && vk == ScreenshotVirtualKey))
            {
                SetHint("不能与其他快捷键相同", isError: true);
                return;
            }
            ToggleUiModifiers = modifiers;
            ToggleUiVirtualKey = vk;
            _toggleUiConflict = false;
        }
        else if (_capturing == CaptureTarget.Screenshot)
        {
            if ((modifiers == RecordModifiers && vk == RecordVirtualKey) ||
                (modifiers == ToggleUiModifiers && vk == ToggleUiVirtualKey))
            {
                SetHint("不能与其他快捷键相同", isError: true);
                return;
            }
            ScreenshotModifiers = modifiers;
            ScreenshotVirtualKey = vk;
            _screenshotConflict = false;
        }

        _capturing = CaptureTarget.None;
        RefreshButtons();
        SetHint("已捕获新快捷键，点击「保存」生效", isError: false);
    }

    private void ResetButton_Click(object sender, Wpf.RoutedEventArgs e)
    {
        _capturing = CaptureTarget.None;
        SelectedFps = 60;
        SelectedAudioMode = AudioCaptureMode.Both;
        ShowMouseCursor = true;
        ShowMouseClicks = false;
        KeystrokeMode = KeystrokeDisplayMode.Off;
        SelectedKeystrokePosition = KeystrokeHudPosition.BottomRight;
        SelectedCloseBehavior = CloseButtonBehavior.Ask;
        RecordModifiers = Win32Interop.MOD_CONTROL | Win32Interop.MOD_ALT;
        RecordVirtualKey = 0x52; // R
        ToggleUiModifiers = Win32Interop.MOD_CONTROL | Win32Interop.MOD_ALT;
        ToggleUiVirtualKey = 0x48; // H
        ScreenshotModifiers = 0;
        ScreenshotVirtualKey = 0x70; // F1
        _recordConflict = false;
        _toggleUiConflict = false;
        _screenshotConflict = false;
        RefreshOverlayAndFpsUi();
        RefreshButtons();
        SetHint("已还原默认设置，点击「保存」生效", isError: false);
    }

    private void SaveButton_Click(object sender, Wpf.RoutedEventArgs e)
    {
        if ((RecordModifiers == ToggleUiModifiers && RecordVirtualKey == ToggleUiVirtualKey) ||
            (RecordModifiers == ScreenshotModifiers && RecordVirtualKey == ScreenshotVirtualKey) ||
            (ToggleUiModifiers == ScreenshotModifiers && ToggleUiVirtualKey == ScreenshotVirtualKey))
        {
            SetHint("三个快捷键不能相同", isError: true);
            return;
        }

        string? error = _applyCallback(
            RecordModifiers,
            RecordVirtualKey,
            ToggleUiModifiers,
            ToggleUiVirtualKey,
            ScreenshotModifiers,
            ScreenshotVirtualKey);
        if (!string.IsNullOrWhiteSpace(error))
        {
            SetHint(error, isError: true);
            return;
        }

        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, Wpf.RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
