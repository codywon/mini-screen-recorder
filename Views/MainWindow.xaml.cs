using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MiniRec.Native;
using MiniRec.Services;
using Wpf = System.Windows;
using Media = System.Windows.Media;

namespace MiniRec.Views;

public partial class MainWindow : Wpf.Window
{
    private const int HotkeyRecordId = 1;
    private const int HotkeyToggleUiId = 2;
    private const int HotkeyScreenshotId = 3;

    private readonly ConfigStore _configStore = new();
    private readonly ScreenRecorder _recorder = new();
    private readonly TrayService _tray = new();
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _bannerTimer = new() { Interval = TimeSpan.FromSeconds(4.5) };
    private readonly List<PinImageWindow> _pinWindows = [];

    private AppConfig _config;
    private DateTime _recordStartUtc;
    private IntPtr _hwnd;
    private HwndSource? _hwndSource;
    private bool _isConfiguringHotkeys;
    private bool _isCapturingScreenshot;
    private bool _isCheckingUpdates;
    private bool _isBusy;
    private bool _allowRealClose;
    private string? _lastSavedFilePath;
    private CaptureRegion? _selectedRegion;
    private RegionGuideWindow? _guideWindow;
    private UpdateWindow? _updateWindow;
    private Storyboard? _pulseStoryboard;
    private readonly string? _updatedToVersion;
    private bool _recordHotkeyOk = true;
    private bool _toggleUiHotkeyOk = true;
    private bool _screenshotHotkeyOk = true;
    private string? _startupHotkeyError;

    public MainWindow(string? updatedToVersion = null)
    {
        InitializeComponent();
        _updatedToVersion = updatedToVersion;

        _config = _configStore.Load();
        UpdateRegionButton();
        UpdateAudioButton();
        UpdateSettingsButtonVisual();
        UpdateTooltipsWithHotkeys();

        _clockTimer.Tick += (_, _) =>
        {
            if (_recorder.IsRecording)
            {
                TimeSpan elapsed = DateTime.UtcNow - _recordStartUtc;
                TimerText.Text = elapsed.TotalHours >= 1
                    ? elapsed.ToString(@"hh\:mm\:ss")
                    : elapsed.ToString(@"mm\:ss");
            }
        };

        _bannerTimer.Tick += (_, _) =>
        {
            _bannerTimer.Stop();
            StatusBanner.Visibility = Wpf.Visibility.Collapsed;
        };

        _recorder.UnexpectedStopped += msg =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                _clockTimer.Stop();
                CloseGuideWindow();
                SetRecordingVisualState(false);
                ShowBanner(msg, isError: true, persistent: true);
            });
        };

        AutoStartService.SyncPathIfEnabled();

        _tray.ScreenshotClicked += () => Dispatcher.BeginInvoke(StartScreenshot);
        _tray.RecordClicked += () => Dispatcher.BeginInvoke(async () => await ToggleRecordingAsync());
        _tray.SelectRegionClicked += () => Dispatcher.BeginInvoke(SelectRegion);
        _tray.ClearRegionClicked += () => Dispatcher.BeginInvoke(ClearRegion);
        _tray.CloseAllPinsClicked += () => Dispatcher.BeginInvoke(CloseAllPinWindows);
        _tray.ToggleUiClicked += () => Dispatcher.BeginInvoke(ToggleVisibility);
        _tray.OpenFolderClicked += () => Dispatcher.BeginInvoke(OpenOutputFolder);
        _tray.ConfigureHotkeysClicked += () => Dispatcher.BeginInvoke(OpenHotkeySettings);
        _tray.AboutClicked += () => Dispatcher.BeginInvoke(OpenAboutWindow);
        _tray.ExitClicked += () => Dispatcher.BeginInvoke(RequestExit);

        Loaded += (_, _) =>
        {
            PositionTopRight();
            if (!string.IsNullOrWhiteSpace(_updatedToVersion))
            {
                if (!string.IsNullOrWhiteSpace(_startupHotkeyError))
                {
                    ShowBanner($"✓ 已更新至 v{_updatedToVersion} · {_startupHotkeyError}", isError: true, persistent: true);
                }
                else
                {
                    ShowBanner($"✓ 已成功更新至 v{_updatedToVersion}", isError: false);
                }
            }
        };
        PositionTopRight();
        ScheduleStartupUpdateCheck();
    }

    private void PositionTopRight()
    {
        Wpf.Rect area = Wpf.SystemParameters.WorkArea;
        double w = ActualWidth > 0 ? ActualWidth : 320;
        Left = area.Right - w - 10;
        Top = area.Top + 12;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;

        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);

        RegisterAllHotkeys(showFeedbackOnError: true);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Interop.WM_HOTKEY && !_isConfiguringHotkeys)
        {
            int id = wParam.ToInt32();
            if (id == HotkeyRecordId)
            {
                handled = true;
                _ = ToggleRecordingAsync();
            }
            else if (id == HotkeyToggleUiId)
            {
                handled = true;
                ToggleVisibility();
            }
            else if (id == HotkeyScreenshotId)
            {
                handled = true;
                StartScreenshot();
            }
        }

        return IntPtr.Zero;
    }

    private void RegisterAllHotkeys(bool showFeedbackOnError)
    {
        if (_hwnd == IntPtr.Zero) return;

        Win32Interop.UnregisterHotKey(_hwnd, HotkeyRecordId);
        Win32Interop.UnregisterHotKey(_hwnd, HotkeyToggleUiId);
        Win32Interop.UnregisterHotKey(_hwnd, HotkeyScreenshotId);

        bool recOk = Win32Interop.RegisterHotKey(
            _hwnd,
            HotkeyRecordId,
            _config.RecordModifiers | Win32Interop.MOD_NOREPEAT,
            _config.RecordVirtualKey);

        bool uiOk = Win32Interop.RegisterHotKey(
            _hwnd,
            HotkeyToggleUiId,
            _config.ToggleUiModifiers | Win32Interop.MOD_NOREPEAT,
            _config.ToggleUiVirtualKey);

        bool shotOk = Win32Interop.RegisterHotKey(
            _hwnd,
            HotkeyScreenshotId,
            _config.ScreenshotModifiers | Win32Interop.MOD_NOREPEAT,
            _config.ScreenshotVirtualKey);

        _recordHotkeyOk = recOk;
        _toggleUiHotkeyOk = uiOk;
        _screenshotHotkeyOk = shotOk;

        var conflictParts = new List<string>(3);
        if (!recOk) conflictParts.Add($"录制 {HotkeyFormatter.Format(_config.RecordModifiers, _config.RecordVirtualKey)}");
        if (!uiOk) conflictParts.Add($"显隐 {HotkeyFormatter.Format(_config.ToggleUiModifiers, _config.ToggleUiVirtualKey)}");
        if (!shotOk) conflictParts.Add($"截图 {HotkeyFormatter.Format(_config.ScreenshotModifiers, _config.ScreenshotVirtualKey)}");

        _startupHotkeyError = conflictParts.Count > 0
            ? $"{string.Join("、", conflictParts)} 被占用，点 ⚙ 可修改"
            : null;

        if (showFeedbackOnError && _startupHotkeyError is not null)
        {
            ShowBanner(_startupHotkeyError, isError: true, persistent: true);
        }

        SyncTrayState();
    }

    private async Task ToggleRecordingAsync()
    {
        if (_isBusy) return;
        _isBusy = true;
        RecordButton.IsEnabled = false;

        try
        {
            if (_recorder.IsRecording)
            {
                _clockTimer.Stop();
                CloseGuideWindow();
                RecordButton.ToolTip = "正在保存 MP4...";
                RecordStopResult result = await _recorder.StopAsync();
                SetRecordingVisualState(false);

                if (result.Success && !string.IsNullOrWhiteSpace(result.FilePath))
                {
                    _lastSavedFilePath = result.FilePath;
                    string name = Path.GetFileName(result.FilePath);
                    ShowBanner($"✓ 已保存 {name}（点击定位文件）", isError: false);
                }
                else
                {
                    ShowBanner(result.Error ?? "停止录屏时出错", isError: true, persistent: true);
                }
            }
            else
            {
                _lastSavedFilePath = null;
                RecordButton.ToolTip = "正在启动录屏...";
                if (_hwnd != IntPtr.Zero)
                {
                    Win32Interop.SetCaptureExclusion(_hwnd, true);
                }
                var overlayOptions = new RecordingInputOverlayOptions(
                    _config.ShowMouseCursor,
                    _config.ShowMouseClicks,
                    _config.KeystrokeMode,
                    _config.RecordModifiers,
                    _config.RecordVirtualKey,
                    _config.KeystrokePosition);
                RecordStartResult result = await _recorder.StartAsync(
                    _config.OutputDirectory,
                    _config.Fps,
                    _selectedRegion,
                    _config.AudioMode,
                    overlayOptions);

                if (result.Success)
                {
                    _recordStartUtc = DateTime.UtcNow;
                    TimerText.Text = "00:00";
                    _clockTimer.Start();
                    SetRecordingVisualState(true);
                    if (_selectedRegion is not null)
                    {
                        _guideWindow = new RegionGuideWindow(_selectedRegion);
                        _guideWindow.Show();
                    }

                    string hotkey = HotkeyFormatter.Format(_config.RecordModifiers, _config.RecordVirtualKey);
                    string bannerText = string.IsNullOrWhiteSpace(result.Warning)
                        ? $"录制中 ({result.Backend} · {_config.Fps}FPS) · 按 {hotkey} 停止"
                        : $"录制中 · {result.Warning}";
                    ShowBanner(bannerText, isError: false, persistent: !string.IsNullOrWhiteSpace(result.Warning));
                }
                else
                {
                    CloseGuideWindow();
                    SetRecordingVisualState(false);
                    ShowBanner(result.Error ?? "启动录屏失败", isError: true, persistent: true);
                }
            }
        }
        finally
        {
            RecordButton.IsEnabled = true;
            _isBusy = false;
        }
    }

    private void SetRecordingVisualState(bool isRecording)
    {
        if (_hwnd != IntPtr.Zero)
        {
            Win32Interop.SetCaptureExclusion(_hwnd, isRecording);
        }

        RegionButton.IsEnabled = !isRecording;
        RegionButton.Opacity = isRecording ? 0.5 : 1.0;
        AudioButton.IsEnabled = !isRecording;
        AudioButton.Opacity = isRecording ? 0.5 : 1.0;
        SettingsButton.IsEnabled = !isRecording;
        SettingsButton.Opacity = isRecording ? 0.5 : 1.0;

        if (isRecording)
        {
            RecordIconIdle.Visibility = Wpf.Visibility.Collapsed;
            RecordIconStop.Visibility = Wpf.Visibility.Visible;
            RecordButton.Background = new Media.SolidColorBrush(Media.Color.FromRgb(220, 38, 38));
            RecordButton.BorderBrush = new Media.SolidColorBrush(Media.Color.FromRgb(239, 68, 68));
            StatusDot.Fill = new Media.SolidColorBrush(Media.Color.FromRgb(239, 68, 68));
            StartDotPulse();
        }
        else
        {
            StopDotPulse();
            RecordIconIdle.Visibility = Wpf.Visibility.Visible;
            RecordIconStop.Visibility = Wpf.Visibility.Collapsed;
            RecordButton.Background = new Media.SolidColorBrush(Media.Color.FromRgb(30, 41, 59));
            RecordButton.BorderBrush = new Media.SolidColorBrush(Media.Color.FromRgb(51, 65, 85));
            StatusDot.Fill = new Media.SolidColorBrush(Media.Color.FromRgb(100, 116, 139));
            TimerText.Text = "00:00";
        }

        UpdateTooltipsWithHotkeys();
        SyncTrayState();
    }

    private void StartDotPulse()
    {
        StopDotPulse();
        var anim = new DoubleAnimation(1.0, 0.3, TimeSpan.FromMilliseconds(650))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };
        _pulseStoryboard = new Storyboard();
        Storyboard.SetTarget(anim, StatusDot);
        Storyboard.SetTargetProperty(anim, new Wpf.PropertyPath("Opacity"));
        _pulseStoryboard.Children.Add(anim);
        _pulseStoryboard.Begin();
    }

    private void StopDotPulse()
    {
        _pulseStoryboard?.Stop();
        _pulseStoryboard = null;
        StatusDot.Opacity = 1.0;
    }

    private void SyncTrayState()
    {
        string recKey = HotkeyFormatter.Format(_config.RecordModifiers, _config.RecordVirtualKey);
        string uiKey = HotkeyFormatter.Format(_config.ToggleUiModifiers, _config.ToggleUiVirtualKey);
        string shotKey = HotkeyFormatter.Format(_config.ScreenshotModifiers, _config.ScreenshotVirtualKey);
        _tray.UpdateState(
            _recorder.IsRecording,
            recKey,
            uiKey,
            _selectedRegion,
            _config.Fps,
            shotKey,
            _pinWindows.Count);
    }

    private void UpdateSettingsButtonVisual()
    {
        string keyLabel = _config.KeystrokeMode switch
        {
            KeystrokeDisplayMode.ShortcutsOnly => "仅快捷键",
            KeystrokeDisplayMode.AllKeys => "全部按键",
            _ => "关"
        };
        SettingsButton.ToolTip = $"设置（{_config.Fps} FPS · 鼠标点击:{(_config.ShowMouseClicks ? "开" : "关")} · 键盘:{keyLabel}）";
    }

    private void UpdateAudioButton()
    {
        switch (_config.AudioMode)
        {
            case AudioCaptureMode.None:
                AudioButton.Content = "🔇";
                AudioButton.Foreground = new Media.SolidColorBrush(Media.Color.FromRgb(148, 163, 184));
                AudioButton.BorderBrush = new Media.SolidColorBrush(Media.Color.FromRgb(51, 65, 85));
                AudioButton.ToolTip = "当前：静音（点击切换录音模式）";
                break;
            case AudioCaptureMode.System:
                AudioButton.Content = "🔊";
                AudioButton.Foreground = new Media.SolidColorBrush(Media.Color.FromRgb(52, 211, 153));
                AudioButton.BorderBrush = new Media.SolidColorBrush(Media.Color.FromRgb(16, 185, 129));
                AudioButton.ToolTip = "当前：仅录制系统声音（点击切换）";
                break;
            case AudioCaptureMode.Microphone:
                AudioButton.Content = "🎤";
                AudioButton.Foreground = new Media.SolidColorBrush(Media.Color.FromRgb(52, 211, 153));
                AudioButton.BorderBrush = new Media.SolidColorBrush(Media.Color.FromRgb(16, 185, 129));
                AudioButton.ToolTip = "当前：仅录制麦克风（点击切换）";
                break;
            case AudioCaptureMode.Both:
                AudioButton.Content = "🎧";
                AudioButton.Foreground = new Media.SolidColorBrush(Media.Color.FromRgb(52, 211, 153));
                AudioButton.BorderBrush = new Media.SolidColorBrush(Media.Color.FromRgb(16, 185, 129));
                AudioButton.ToolTip = "当前：系统声音 + 麦克风混音（点击切换）";
                break;
        }
    }

    private void UpdateTooltipsWithHotkeys()
    {
        string recKey = HotkeyFormatter.Format(_config.RecordModifiers, _config.RecordVirtualKey);
        string uiKey = HotkeyFormatter.Format(_config.ToggleUiModifiers, _config.ToggleUiVirtualKey);
        string shotKey = HotkeyFormatter.Format(_config.ScreenshotModifiers, _config.ScreenshotVirtualKey);
        ScreenshotButton.ToolTip = $"屏幕截图（快捷键 {shotKey}）";
        RecordButton.ToolTip = $"开始/停止录制（快捷键 {recKey}，⚙ 可修改）";
        HideButton.ToolTip = $"隐藏到系统托盘（快捷键 {uiKey} 恢复）";
    }

    private void SetAudioMode(AudioCaptureMode mode)
    {
        if (_recorder.IsRecording || _isBusy) return;

        _config.AudioMode = mode;
        _configStore.Save(_config);
        UpdateAudioButton();
        SyncTrayState();

        string label = mode switch
        {
            AudioCaptureMode.None => "静音（不录声音）",
            AudioCaptureMode.System => "仅录制系统声音",
            AudioCaptureMode.Microphone => "仅录制麦克风",
            AudioCaptureMode.Both => "系统声音 + 麦克风混音",
            _ => ""
        };
        ShowBanner($"录音模式：{label}", isError: false);
    }

    private void UpdateRegionButton()
    {
        if (_selectedRegion is null)
        {
            RegionButton.Content = "⛶";
            RegionButton.Foreground = new Media.SolidColorBrush(Media.Color.FromRgb(148, 163, 184));
            RegionButton.BorderBrush = new Media.SolidColorBrush(Media.Color.FromRgb(51, 65, 85));
            RegionButton.ToolTip = "左键框选录制区域（当前：全屏）";
        }
        else
        {
            RegionButton.Content = $"⛶ {_selectedRegion.Width}×{_selectedRegion.Height}";
            RegionButton.Foreground = new Media.SolidColorBrush(Media.Color.FromRgb(56, 189, 248));
            RegionButton.BorderBrush = new Media.SolidColorBrush(Media.Color.FromRgb(2, 132, 199));
            RegionButton.ToolTip = "左键重新框选 · 右键恢复全屏";
        }
    }

    private void SelectRegion()
    {
        if (_recorder.IsRecording || _isBusy)
        {
            ShowBanner("请先停止录制再更改区域", isError: true);
            return;
        }

        bool wasVisible = IsVisible;
        if (wasVisible)
        {
            Hide();
        }

        List<(IntPtr Hwnd, int X, int Y, int Width, int Height)> topWindows =
            Win32Interop.EnumerateVisibleWindowsWithHwnd(Environment.ProcessId);

        var overlay = new RegionOverlayWindow(topWindows);
        bool? dialogResult = overlay.ShowDialog();

        if (wasVisible)
        {
            Show();
            Activate();
        }

        if (dialogResult == true)
        {
            if (overlay.ClearedToFullScreen)
            {
                _selectedRegion = null;
                ShowBanner("已恢复全屏录制", isError: false);
            }
            else if (overlay.SelectedRegion is not null)
            {
                _selectedRegion = overlay.SelectedRegion;
                if (!overlay.StartRecordingImmediately)
                {
                    ShowBanner($"已选定区域 {_selectedRegion.Width}×{_selectedRegion.Height}（右键选区按钮可恢复全屏）", isError: false);
                }
            }

            UpdateRegionButton();
            SyncTrayState();

            if (overlay.StartRecordingImmediately && _selectedRegion is not null)
            {
                _ = ToggleRecordingAsync();
            }
        }
    }

    private void ClearRegion()
    {
        if (_recorder.IsRecording || _isBusy || _selectedRegion is null)
        {
            return;
        }

        _selectedRegion = null;
        UpdateRegionButton();
        SyncTrayState();
        ShowBanner("已恢复全屏录制", isError: false);
    }

    private void CloseGuideWindow()
    {
        if (_guideWindow is not null)
        {
            try
            {
                _guideWindow.Close();
            }
            catch
            {
                // Ignore if already closed.
            }
            _guideWindow = null;
        }
    }

    private void OpenHotkeySettings()
    {
        if (_recorder.IsRecording || _isBusy)
        {
            Show();
            ShowBanner("请先停止录制再修改设置", isError: true);
            return;
        }

        if (_isConfiguringHotkeys) return;
        _isConfiguringHotkeys = true;

        try
        {
            bool prevAutoStart = AutoStartService.IsEnabled();
            var dlg = new HotkeySettingsWindow(
                _config.Fps,
                _config.AudioMode,
                _config.ShowMouseCursor,
                _config.ShowMouseClicks,
                _config.KeystrokeMode,
                _config.KeystrokePosition,
                prevAutoStart,
                _config.CloseBehavior,
                _config.RecordModifiers,
                _config.RecordVirtualKey,
                _config.ToggleUiModifiers,
                _config.ToggleUiVirtualKey,
                _config.ScreenshotModifiers,
                _config.ScreenshotVirtualKey,
                TryApplyHotkeys,
                _recordHotkeyOk,
                _toggleUiHotkeyOk,
                _screenshotHotkeyOk);

            if (dlg.ShowDialog() == true)
            {
                _config.Fps = dlg.SelectedFps;
                _config.AudioMode = dlg.SelectedAudioMode;
                _config.ShowMouseCursor = dlg.ShowMouseCursor;
                _config.ShowMouseClicks = dlg.ShowMouseClicks;
                _config.KeystrokeMode = dlg.KeystrokeMode;
                _config.KeystrokePosition = dlg.SelectedKeystrokePosition;
                _config.CloseBehavior = dlg.SelectedCloseBehavior;
                _config.RecordModifiers = dlg.RecordModifiers;
                _config.RecordVirtualKey = dlg.RecordVirtualKey;
                _config.ToggleUiModifiers = dlg.ToggleUiModifiers;
                _config.ToggleUiVirtualKey = dlg.ToggleUiVirtualKey;
                _config.ScreenshotModifiers = dlg.ScreenshotModifiers;
                _config.ScreenshotVirtualKey = dlg.ScreenshotVirtualKey;
                _configStore.Save(_config);

                string? autoStartErr = null;
                if (dlg.AutoStartEnabled != prevAutoStart)
                {
                    AutoStartService.SetEnabled(dlg.AutoStartEnabled, out autoStartErr);
                }

                UpdateAudioButton();
                UpdateTooltipsWithHotkeys();
                UpdateSettingsButtonVisual();
                SyncTrayState();

                if (IsVisible)
                {
                    if (!string.IsNullOrWhiteSpace(autoStartErr))
                    {
                        ShowBanner($"设置已保存，但开机自启动失败：{autoStartErr}", isError: true);
                    }
                    else
                    {
                        ShowBanner("✓ 设置已保存", isError: false);
                    }
                }
            }
        }
        finally
        {
            _isConfiguringHotkeys = false;
        }
    }

    private string? TryApplyHotkeys(uint recMods, uint recVk, uint uiMods, uint uiVk, uint shotMods, uint shotVk)
    {
        if (_recordHotkeyOk && _toggleUiHotkeyOk && _screenshotHotkeyOk &&
            recMods == _config.RecordModifiers &&
            recVk == _config.RecordVirtualKey &&
            uiMods == _config.ToggleUiModifiers &&
            uiVk == _config.ToggleUiVirtualKey &&
            shotMods == _config.ScreenshotModifiers &&
            shotVk == _config.ScreenshotVirtualKey)
        {
            return null;
        }

        if (_hwnd == IntPtr.Zero) return "窗口尚未就绪";

        uint oldRecMods = _config.RecordModifiers;
        uint oldRecVk = _config.RecordVirtualKey;
        uint oldUiMods = _config.ToggleUiModifiers;
        uint oldUiVk = _config.ToggleUiVirtualKey;
        uint oldShotMods = _config.ScreenshotModifiers;
        uint oldShotVk = _config.ScreenshotVirtualKey;

        Win32Interop.UnregisterHotKey(_hwnd, HotkeyRecordId);
        Win32Interop.UnregisterHotKey(_hwnd, HotkeyToggleUiId);
        Win32Interop.UnregisterHotKey(_hwnd, HotkeyScreenshotId);

        void RestoreOldHotkeys()
        {
            Win32Interop.UnregisterHotKey(_hwnd, HotkeyRecordId);
            Win32Interop.UnregisterHotKey(_hwnd, HotkeyToggleUiId);
            Win32Interop.UnregisterHotKey(_hwnd, HotkeyScreenshotId);
            Win32Interop.RegisterHotKey(_hwnd, HotkeyRecordId, oldRecMods | Win32Interop.MOD_NOREPEAT, oldRecVk);
            Win32Interop.RegisterHotKey(_hwnd, HotkeyToggleUiId, oldUiMods | Win32Interop.MOD_NOREPEAT, oldUiVk);
            Win32Interop.RegisterHotKey(_hwnd, HotkeyScreenshotId, oldShotMods | Win32Interop.MOD_NOREPEAT, oldShotVk);
        }

        if (!Win32Interop.RegisterHotKey(_hwnd, HotkeyRecordId, recMods | Win32Interop.MOD_NOREPEAT, recVk))
        {
            RestoreOldHotkeys();
            return $"录制快捷键 {HotkeyFormatter.Format(recMods, recVk)} 已被其他程序占用";
        }

        if (!Win32Interop.RegisterHotKey(_hwnd, HotkeyToggleUiId, uiMods | Win32Interop.MOD_NOREPEAT, uiVk))
        {
            RestoreOldHotkeys();
            return $"显隐快捷键 {HotkeyFormatter.Format(uiMods, uiVk)} 已被其他程序占用";
        }

        if (!Win32Interop.RegisterHotKey(_hwnd, HotkeyScreenshotId, shotMods | Win32Interop.MOD_NOREPEAT, shotVk))
        {
            RestoreOldHotkeys();
            return $"截图快捷键 {HotkeyFormatter.Format(shotMods, shotVk)} 已被其他程序占用";
        }

        _recordHotkeyOk = true;
        _toggleUiHotkeyOk = true;
        _screenshotHotkeyOk = true;
        _startupHotkeyError = null;
        return null;
    }

    private void StartScreenshot()
    {
        if (_isConfiguringHotkeys || _isCapturingScreenshot) return;
        _isCapturingScreenshot = true;

        bool wasVisible = IsVisible;
        ScreenshotOverlayWindow? overlay = null;

        try
        {
            if (wasVisible)
            {
                Hide();
                Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                Thread.Sleep(35);
            }

            ScreenSnapshot snapshot = ScreenSnapshot.CaptureVirtualScreen();
            List<(IntPtr Hwnd, int X, int Y, int Width, int Height)> topWindows =
                Win32Interop.EnumerateVisibleWindowsWithHwnd(Environment.ProcessId);

            overlay = new ScreenshotOverlayWindow(snapshot, topWindows, GetScreenshotSaveDirectory, RememberScreenshotSaved);
            overlay.ShowDialog();
        }
        catch (Exception ex)
        {
            if (wasVisible)
            {
                Show();
                Activate();
            }
            ShowBanner($"截图失败：{ex.Message}", isError: true);
            return;
        }
        finally
        {
            _isCapturingScreenshot = false;
        }

        if (wasVisible)
        {
            Show();
            Activate();
        }

        if (overlay is null) return;

        switch (overlay.Outcome)
        {
            case ScreenshotOverlayOutcome.Copied:
                ShowBanner("✓ 截图已复制到剪贴板", isError: false);
                break;

            case ScreenshotOverlayOutcome.Saved when !string.IsNullOrWhiteSpace(overlay.SavedFilePath):
                _lastSavedFilePath = overlay.SavedFilePath;
                ShowBanner($"✓ 已保存 {Path.GetFileName(overlay.SavedFilePath)}（点击定位文件）", isError: false);
                break;

            case ScreenshotOverlayOutcome.Pinned when overlay.ResultBitmap is not null && overlay.SelectedRegion is not null:
                var pin = new PinImageWindow(overlay.ResultBitmap, overlay.SelectedRegion, GetScreenshotSaveDirectory, RememberScreenshotSaved);
                pin.CloseAllRequested += CloseAllPinWindows;
                pin.Closed += (_, _) =>
                {
                    _pinWindows.Remove(pin);
                    SyncTrayState();
                };
                _pinWindows.Add(pin);
                SyncTrayState();
                pin.Show();
                break;

            case ScreenshotOverlayOutcome.StartRecording when overlay.SelectedRegion is not null:
                if (_recorder.IsRecording || _isBusy)
                {
                    ShowBanner("请先停止当前录制再开始新选区录制", isError: true);
                    return;
                }
                _selectedRegion = overlay.SelectedRegion.Normalize();
                UpdateRegionButton();
                SyncTrayState();
                _ = ToggleRecordingAsync();
                break;

            case ScreenshotOverlayOutcome.StartLongScreenshot when overlay.SelectedRegion is not null:
                RunLongScreenshotSession(overlay.SelectedRegion);
                break;

            case ScreenshotOverlayOutcome.OpenOcrWindow when overlay.OcrResult is not null:
                Wpf.Rect? anchorDip = null;
                if (overlay.SelectedRegion is { } sel)
                {
                    Wpf.PresentationSource? src = Wpf.PresentationSource.FromVisual(this);
                    if (src?.CompositionTarget is not null)
                    {
                        Media.Matrix m = src.CompositionTarget.TransformFromDevice;
                        Wpf.Point tl = m.Transform(new Wpf.Point(sel.X, sel.Y));
                        Wpf.Point br = m.Transform(new Wpf.Point(sel.X + sel.Width, sel.Y + sel.Height));
                        anchorDip = new Wpf.Rect(tl, br);
                    }
                }
                var ocrWin = new OcrResultWindow(overlay.OcrResult, anchorDip);
                ocrWin.Show();
                break;

            case ScreenshotOverlayOutcome.ColorCopied when !string.IsNullOrWhiteSpace(overlay.CopiedColorText):
                ShowBanner($"✓ 已复制色值 {overlay.CopiedColorText}", isError: false);
                break;
        }
    }

    private void RunLongScreenshotSession(CaptureRegion region)
    {
        bool wasVisible = IsVisible;
        if (wasVisible)
        {
            Hide();
        }

        var longWin = new LongScreenshotWindow(region, GetScreenshotSaveDirectory, RememberScreenshotSaved);
        longWin.ShowDialog();

        if (wasVisible)
        {
            Show();
            Activate();
        }

        switch (longWin.Outcome)
        {
            case LongScreenshotOutcome.Copied:
                ShowBanner("✓ 长图已复制到剪贴板", isError: false);
                break;

            case LongScreenshotOutcome.Saved when !string.IsNullOrWhiteSpace(longWin.SavedFilePath):
                _lastSavedFilePath = longWin.SavedFilePath;
                ShowBanner($"✓ 已保存长图 {Path.GetFileName(longWin.SavedFilePath)}（点击定位文件）", isError: false);
                break;

            case LongScreenshotOutcome.Pinned when longWin.ResultBitmap is not null:
                // 长图贴图限制初始高度不超过屏幕工作区 80%，按原比例缩放避免贴出屏幕外
                int bmpW = longWin.ResultBitmap.PixelWidth;
                int bmpH = longWin.ResultBitmap.PixelHeight;
                int maxPinH = Math.Max(300, (int)(Wpf.SystemParameters.WorkArea.Height * 0.8));
                int pinW = bmpW;
                int pinH = bmpH;
                if (pinH > maxPinH)
                {
                    double ratio = maxPinH / (double)pinH;
                    pinW = Math.Max(80, (int)Math.Round(bmpW * ratio));
                    pinH = maxPinH;
                }
                var pinRegion = new CaptureRegion(region.X, Math.Max(20, region.Y), pinW, pinH);
                var pin = new PinImageWindow(longWin.ResultBitmap, pinRegion, GetScreenshotSaveDirectory, RememberScreenshotSaved);
                pin.CloseAllRequested += CloseAllPinWindows;
                pin.Closed += (_, _) =>
                {
                    _pinWindows.Remove(pin);
                    SyncTrayState();
                };
                _pinWindows.Add(pin);
                SyncTrayState();
                pin.Show();
                break;
        }
    }

    private string GetScreenshotSaveDirectory() => _config.ScreenshotDirectory;

    private void RememberScreenshotSaved(string savedFilePath)
    {
        if (!ScreenshotSaveHelper.TryExtractDirectory(savedFilePath, out string newDir))
        {
            return;
        }

        if (ScreenshotSaveHelper.AreSameDirectory(_config.ScreenshotDirectory, newDir))
        {
            return;
        }

        _config.ScreenshotDirectory = newDir;
        try
        {
            _configStore.Save(_config);
        }
        catch
        {
            // Ignore config write errors so successful image save is never interrupted.
        }
    }

    private void CloseAllPinWindows()
    {
        foreach (PinImageWindow pin in _pinWindows.ToArray())
        {
            try
            {
                pin.Close();
            }
            catch
            {
                // Ignore if already closed.
            }
        }
        _pinWindows.Clear();
        SyncTrayState();
    }

    private void ToggleVisibility()
    {
        if (IsVisible)
        {
            Hide();
        }
        else
        {
            Show();
            Activate();
        }
    }

    private void OpenOutputFolder()
    {
        try
        {
            Directory.CreateDirectory(_config.OutputDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _config.OutputDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ShowBanner($"无法打开目录：{ex.Message}", isError: true);
        }
    }

    private void ShowBanner(string message, bool isError, bool persistent = false)
    {
        _bannerTimer.Stop();
        StatusBannerText.Text = message;
        StatusBannerText.Foreground = isError
            ? new Media.SolidColorBrush(Media.Color.FromRgb(252, 165, 165))
            : new Media.SolidColorBrush(Media.Color.FromRgb(147, 197, 253));
        StatusBanner.Visibility = Wpf.Visibility.Visible;

        if (!persistent)
        {
            _bannerTimer.Start();
        }
    }

    private void RootBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private async void RecordButton_Click(object sender, Wpf.RoutedEventArgs e)
    {
        await ToggleRecordingAsync();
    }

    private void ScreenshotButton_Click(object sender, Wpf.RoutedEventArgs e)
    {
        StartScreenshot();
    }

    private void RegionButton_Click(object sender, Wpf.RoutedEventArgs e)
    {
        SelectRegion();
    }

    private void RegionButton_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        ClearRegion();
    }

    private void SettingsButton_Click(object sender, Wpf.RoutedEventArgs e)
    {
        OpenHotkeySettings();
    }

    private void AudioButton_Click(object sender, Wpf.RoutedEventArgs e)
    {
        AudioCaptureMode next = _config.AudioMode switch
        {
            AudioCaptureMode.None => AudioCaptureMode.System,
            AudioCaptureMode.System => AudioCaptureMode.Microphone,
            AudioCaptureMode.Microphone => AudioCaptureMode.Both,
            _ => AudioCaptureMode.None
        };
        SetAudioMode(next);
    }

    private void OpenFolderButton_Click(object sender, Wpf.RoutedEventArgs e)
    {
        OpenOutputFolder();
    }

    private void HideButton_Click(object sender, Wpf.RoutedEventArgs e)
    {
        Hide();
    }

    private void ScheduleStartupUpdateCheck()
    {
        if (!UpdateService.ShouldRunAutoCheck(_config)) return;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            await CheckForUpdatesAsync();
        };
        timer.Start();
    }

    private async Task<UpdateCheckResult> RunUpdateCheckAndRecordAsync()
    {
        UpdateCheckResult result = await UpdateService.CheckForUpdateAsync();
        if (result.Status != UpdateCheckStatus.Failed)
        {
            _config.LastUpdateCheckUtc = DateTime.UtcNow;
            _configStore.Save(_config);
        }
        return result;
    }

    private async Task CheckForUpdatesAsync()
    {
        if (_isCheckingUpdates) return;
        _isCheckingUpdates = true;

        try
        {
            UpdateCheckResult result = await RunUpdateCheckAndRecordAsync();

            if (result.Status == UpdateCheckStatus.UpdateAvailable && result.Release is not null)
            {
                string remoteVer = UpdateService.FormatVersion(result.Release.Version);
                if (string.Equals(_config.SkippedUpdateVersion, remoteVer, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                if (_isCapturingScreenshot || _recorder.IsRecording)
                {
                    return;
                }

                ShowUpdateWindow(result.Release);
            }
        }
        catch
        {
            // Background startup update check fails silently.
        }
        finally
        {
            _isCheckingUpdates = false;
        }
    }

    private void ShowUpdateWindow(UpdateReleaseInfo release)
    {
        if (_updateWindow is not null && _updateWindow.IsVisible)
        {
            _updateWindow.Activate();
            return;
        }

        var win = new UpdateWindow(
            UpdateService.GetCurrentVersion(),
            release,
            checkBusyBeforeUpdate: () =>
            {
                if (_recorder.IsRecording || _isBusy)
                {
                    return "当前正在录制视频，请先停止并保存录制后再执行更新。";
                }
                if (_isCapturingScreenshot)
                {
                    return "请先完成或退出当前截图后再执行更新。";
                }
                return null;
            },
            onSkipVersion: skippedVer =>
            {
                _config.SkippedUpdateVersion = skippedVer;
                _configStore.Save(_config);
            },
            onExitForUpdate: () =>
            {
                _allowRealClose = true;
                Close();
            });

        win.Closed += (_, _) => _updateWindow = null;
        _updateWindow = win;
        win.Show();
        win.Activate();
    }

    private void OpenAboutWindow()
    {
        UpdateReleaseInfo? pendingUpdate = null;
        var about = new AboutWindow(
            checkUpdateAsync: RunUpdateCheckAndRecordAsync,
            onUpdateAvailable: release => pendingUpdate = release);
        about.ShowDialog();

        if (pendingUpdate is not null)
        {
            ShowUpdateWindow(pendingUpdate);
        }
    }

    private void CloseButton_Click(object sender, Wpf.RoutedEventArgs e)
    {
        switch (_config.CloseBehavior)
        {
            case CloseButtonBehavior.MinimizeToTray:
                Hide();
                return;
            case CloseButtonBehavior.Exit:
                RequestExit();
                return;
        }

        var dlg = new CloseConfirmWindow();
        if (dlg.ShowDialog() != true)
        {
            return;
        }

        if (dlg.RememberChoice)
        {
            _config.CloseBehavior = dlg.ChosenBehavior;
            _configStore.Save(_config);
            SyncTrayState();
        }

        if (dlg.ChosenBehavior == CloseButtonBehavior.MinimizeToTray)
        {
            Hide();
        }
        else if (dlg.ChosenBehavior == CloseButtonBehavior.Exit)
        {
            RequestExit();
        }
    }

    private void StatusBanner_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_lastSavedFilePath) && File.Exists(_lastSavedFilePath))
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{_lastSavedFilePath}\"",
                    UseShellExecute = true
                });
            }
            catch
            {
                OpenOutputFolder();
            }
        }
    }

    private async void RequestExit()
    {
        if (_recorder.IsRecording)
        {
            Show();
            ShowBanner("正在停止并保存 MP4，请稍候...", isError: false, persistent: true);
            await ToggleRecordingAsync();
        }

        _allowRealClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowRealClose && _recorder.IsRecording)
        {
            e.Cancel = true;
            RequestExit();
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _clockTimer.Stop();
        _bannerTimer.Stop();
        StopDotPulse();
        CloseGuideWindow();
        CloseAllPinWindows();
        try { _updateWindow?.Close(); } catch { }
        _updateWindow = null;

        if (_hwnd != IntPtr.Zero)
        {
            Win32Interop.UnregisterHotKey(_hwnd, HotkeyRecordId);
            Win32Interop.UnregisterHotKey(_hwnd, HotkeyToggleUiId);
            Win32Interop.UnregisterHotKey(_hwnd, HotkeyScreenshotId);
        }

        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;

        _tray.Dispose();
        _recorder.Dispose();

        base.OnClosed(e);
        Wpf.Application.Current.Shutdown();
    }
}
