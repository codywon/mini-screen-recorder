using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using MiniRec.Native;
using MiniRec.Services;
using Wpf = System.Windows;
using Media = System.Windows.Media;
using Shapes = System.Windows.Shapes;

namespace MiniRec.Views;

internal sealed class RegionGuideWindow : Wpf.Window
{
    private const int OuterPadPx = 6;

    private readonly CaptureRegion _region;
    private readonly Grid _cornersHost;
    private Storyboard? _pulseStoryboard;

    public RegionGuideWindow(CaptureRegion region, Media.Color? borderColor = null)
    {
        _region = region.Normalize();
        bool isRecordingGuide = borderColor is null;
        Media.Color accent = borderColor ?? Media.Color.FromRgb(244, 63, 94);
        Media.Color hairlineColor = isRecordingGuide
            ? Media.Color.FromArgb(140, 255, 255, 255)
            : Media.Color.FromArgb(135, accent.R, accent.G, accent.B);

        Title = "MiniRec Region Guide";
        WindowStyle = Wpf.WindowStyle.None;
        AllowsTransparency = true;
        Background = Media.Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        IsHitTestVisible = false;
        Focusable = false;
        ResizeMode = Wpf.ResizeMode.NoResize;

        var root = new Grid
        {
            Margin = new Wpf.Thickness(3),
            IsHitTestVisible = false
        };

        var perimeter = new Shapes.Rectangle
        {
            RadiusX = 4,
            RadiusY = 4,
            Stroke = new Media.SolidColorBrush(hairlineColor),
            StrokeThickness = 1.0,
            StrokeDashArray = new Media.DoubleCollection([5, 4]),
            StrokeDashCap = Media.PenLineCap.Round,
            Fill = Media.Brushes.Transparent,
            IsHitTestVisible = false,
            Effect = new DropShadowEffect
            {
                BlurRadius = 4,
                ShadowDepth = 0,
                Opacity = 0.55,
                Color = Media.Colors.Black
            }
        };

        _cornersHost = new Grid
        {
            IsHitTestVisible = false,
            Effect = new DropShadowEffect
            {
                BlurRadius = 6,
                ShadowDepth = 0,
                Opacity = 0.45,
                Color = Media.Colors.Black
            }
        };

        var accentBrush = new Media.SolidColorBrush(accent);
        _cornersHost.Children.Add(CreateCornerBracket("M 1,15 L 1,5 Q 1,1 5,1 L 15,1", accentBrush, Wpf.HorizontalAlignment.Left, Wpf.VerticalAlignment.Top));
        _cornersHost.Children.Add(CreateCornerBracket("M 1,1 L 11,1 Q 15,1 15,5 L 15,15", accentBrush, Wpf.HorizontalAlignment.Right, Wpf.VerticalAlignment.Top));
        _cornersHost.Children.Add(CreateCornerBracket("M 1,1 L 1,11 Q 1,15 5,15 L 15,15", accentBrush, Wpf.HorizontalAlignment.Left, Wpf.VerticalAlignment.Bottom));
        _cornersHost.Children.Add(CreateCornerBracket("M 1,15 L 11,15 Q 15,15 15,11 L 15,1", accentBrush, Wpf.HorizontalAlignment.Right, Wpf.VerticalAlignment.Bottom));

        root.Children.Add(perimeter);
        root.Children.Add(_cornersHost);
        Content = root;

        if (isRecordingGuide)
        {
            _pulseStoryboard = new Storyboard();
            var anim = new DoubleAnimation(0.95, 0.55, TimeSpan.FromMilliseconds(1400))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            Storyboard.SetTarget(anim, _cornersHost);
            Storyboard.SetTargetProperty(anim, new Wpf.PropertyPath("Opacity"));
            _pulseStoryboard.Children.Add(anim);
            Loaded += (_, _) => _pulseStoryboard?.Begin();
        }
    }

    private static Shapes.Path CreateCornerBracket(
        string geometryData,
        Media.Brush stroke,
        Wpf.HorizontalAlignment hAlign,
        Wpf.VerticalAlignment vAlign) => new()
    {
        Width = 16,
        Height = 16,
        Data = Media.Geometry.Parse(geometryData),
        Stroke = stroke,
        StrokeThickness = 2.4,
        StrokeStartLineCap = Media.PenLineCap.Round,
        StrokeEndLineCap = Media.PenLineCap.Round,
        StrokeLineJoin = Media.PenLineJoin.Round,
        HorizontalAlignment = hAlign,
        VerticalAlignment = vAlign,
        IsHitTestVisible = false
    };

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        Win32Interop.ExcludeFromCapture(hwnd);
        Win32Interop.MakeClickThroughToolWindow(hwnd);
        Win32Interop.SetWindowPos(
            hwnd,
            Win32Interop.HWND_TOPMOST,
            _region.X - OuterPadPx,
            _region.Y - OuterPadPx,
            _region.Width + OuterPadPx * 2,
            _region.Height + OuterPadPx * 2,
            Win32Interop.SWP_NOACTIVATE | Win32Interop.SWP_SHOWWINDOW);
    }

    protected override void OnClosed(EventArgs e)
    {
        _pulseStoryboard?.Stop();
        _pulseStoryboard = null;
        base.OnClosed(e);
    }
}
