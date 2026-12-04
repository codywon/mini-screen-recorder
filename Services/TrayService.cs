using MiniRec.Native;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using Forms = System.Windows.Forms;

namespace MiniRec.Services;

internal sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ToolStripMenuItem _screenshotItem;
    private readonly Forms.ToolStripMenuItem _recordItem;
    private readonly Forms.ToolStripMenuItem _selectRegionItem;
    private readonly Forms.ToolStripMenuItem _clearRegionItem;
    private readonly Forms.ToolStripMenuItem _closeAllPinsItem;
    private readonly Forms.ToolStripMenuItem _toggleUiItem;
    private readonly Forms.ToolStripMenuItem _openFolderItem;
    private readonly Forms.ToolStripMenuItem _settingsItem;
    private readonly Forms.ToolStripMenuItem _aboutItem;
    private readonly Forms.ToolStripMenuItem _exitItem;

    private IntPtr _currentIconHandle = IntPtr.Zero;
    private Drawing.Icon? _currentIcon;
    private bool _disposed;

    public event Action? ScreenshotClicked;
    public event Action? RecordClicked;
    public event Action? SelectRegionClicked;
    public event Action? ClearRegionClicked;
    public event Action? CloseAllPinsClicked;
    public event Action? ToggleUiClicked;
    public event Action? OpenFolderClicked;
    public event Action? ConfigureHotkeysClicked;
    public event Action? AboutClicked;
    public event Action? ExitClicked;

    public TrayService()
    {
        _screenshotItem = new Forms.ToolStripMenuItem("屏幕截图");
        _recordItem = new Forms.ToolStripMenuItem("全屏录屏");
        _selectRegionItem = new Forms.ToolStripMenuItem("框选区域...");
        _clearRegionItem = new Forms.ToolStripMenuItem("恢复全屏");
        _closeAllPinsItem = new Forms.ToolStripMenuItem("关闭贴图");
        _toggleUiItem = new Forms.ToolStripMenuItem("悬浮条");
        _openFolderItem = new Forms.ToolStripMenuItem("录制目录");
        _settingsItem = new Forms.ToolStripMenuItem("设置...");
        _aboutItem = new Forms.ToolStripMenuItem("关于 MiniRec...");
        _exitItem = new Forms.ToolStripMenuItem("退出");

        _screenshotItem.Click += (_, _) => ScreenshotClicked?.Invoke();
        _recordItem.Click += (_, _) => RecordClicked?.Invoke();
        _selectRegionItem.Click += (_, _) => SelectRegionClicked?.Invoke();
        _clearRegionItem.Click += (_, _) => ClearRegionClicked?.Invoke();
        _closeAllPinsItem.Click += (_, _) => CloseAllPinsClicked?.Invoke();
        _toggleUiItem.Click += (_, _) => ToggleUiClicked?.Invoke();
        _openFolderItem.Click += (_, _) => OpenFolderClicked?.Invoke();
        _settingsItem.Click += (_, _) => ConfigureHotkeysClicked?.Invoke();
        _aboutItem.Click += (_, _) => AboutClicked?.Invoke();
        _exitItem.Click += (_, _) => ExitClicked?.Invoke();

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(_screenshotItem);
        menu.Items.Add(_recordItem);
        menu.Items.Add(_selectRegionItem);
        menu.Items.Add(_clearRegionItem);
        menu.Items.Add(_closeAllPinsItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_toggleUiItem);
        menu.Items.Add(_openFolderItem);
        menu.Items.Add(_settingsItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_aboutItem);
        menu.Items.Add(_exitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Text = "MiniRec - 极简录屏",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => ToggleUiClicked?.Invoke();
        UpdateState(isRecording: false, "Ctrl+Alt+R", "Ctrl+Alt+H", null, 60, "F1", 0);
    }

    public void UpdateState(
        bool isRecording,
        string recordHotkey,
        string toggleHotkey,
        CaptureRegion? region = null,
        int fps = 60,
        string screenshotHotkey = "F1",
        int pinCount = 0)
    {
        if (_disposed) return;

        _screenshotItem.Text = $"屏幕截图 ({screenshotHotkey})";

        _recordItem.Text = isRecording
            ? $"停止录屏 ({recordHotkey})"
            : region is null
                ? $"全屏录屏 ({recordHotkey})"
                : $"区域录屏 · {region.Width}×{region.Height} ({recordHotkey})";

        _selectRegionItem.Enabled = !isRecording;
        _clearRegionItem.Visible = region is not null;
        _clearRegionItem.Enabled = !isRecording;
        _closeAllPinsItem.Visible = pinCount > 0;
        _closeAllPinsItem.Text = $"关闭贴图 ({pinCount})";
        _settingsItem.Enabled = !isRecording;

        _toggleUiItem.Text = $"悬浮条 ({toggleHotkey})";
        _notifyIcon.Text = isRecording
            ? $"MiniRec - 正在录制 {fps}FPS ({recordHotkey})"
            : $"MiniRec - 截图 {screenshotHotkey} · 录屏 {recordHotkey}";

        SetIcon(isRecording);
    }

    private void SetIcon(bool isRecording)
    {
        using var bmp = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);

            if (isRecording)
            {
                using var outerBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(239, 68, 68));
                g.FillEllipse(outerBrush, 2, 2, 28, 28);

                using var innerBrush = new Drawing.SolidBrush(Drawing.Color.White);
                g.FillRectangle(innerBrush, 11, 11, 10, 10);
            }
            else
            {
                using var bgBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(15, 23, 42));
                g.FillEllipse(bgBrush, 2, 2, 28, 28);

                using var ringPen = new Drawing.Pen(Drawing.Color.FromArgb(56, 189, 248), 2.2f);
                g.DrawEllipse(ringPen, 4, 4, 24, 24);

                using var dotBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(239, 68, 68));
                g.FillEllipse(dotBrush, 10, 10, 12, 12);
            }
        }

        IntPtr newHandle = bmp.GetHicon();
        Drawing.Icon newIcon = Drawing.Icon.FromHandle(newHandle);

        _notifyIcon.Icon = newIcon;

        _currentIcon?.Dispose();
        if (_currentIconHandle != IntPtr.Zero)
        {
            Win32Interop.DestroyIcon(_currentIconHandle);
        }

        _currentIcon = newIcon;
        _currentIconHandle = newHandle;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();

        _currentIcon?.Dispose();
        if (_currentIconHandle != IntPtr.Zero)
        {
            Win32Interop.DestroyIcon(_currentIconHandle);
            _currentIconHandle = IntPtr.Zero;
        }
    }
}
