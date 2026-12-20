using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace LiangTu.App.Windows;

/// <summary>
/// 取下卡片时跟随鼠标的顶置预览窗口：独立于 204px 的晾衣绳窗口，
/// 拖到屏幕任意位置都不会被其他应用覆盖。
/// </summary>
public sealed class DetachGhostWindow : Window
{
    private readonly Border _frame;
    private readonly double _dpiScaleX;
    private readonly double _dpiScaleY;

    public DetachGhostWindow(BitmapSource source, double dpiScaleX, double dpiScaleY)
    {
        _dpiScaleX = dpiScaleX > 0 ? dpiScaleX : 1;
        _dpiScaleY = dpiScaleY > 0 ? dpiScaleY : 1;

        var pw = Math.Max(1, source.PixelWidth);
        var ph = Math.Max(1, source.PixelHeight);
        var scale = Math.Min(150d / pw, 108d / ph);
        var imgW = Math.Max(48, Math.Round(pw * scale));
        var imgH = Math.Max(36, Math.Round(ph * scale));

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        IsHitTestVisible = false;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        Width = imgW + 32;
        Height = imgH + 32;

        var photo = new System.Windows.Controls.Image
        {
            Width = imgW,
            Height = imgH,
            Source = source,
            Stretch = Stretch.Fill,
            Clip = new RectangleGeometry(new Rect(0, 0, imgW, imgH), 5, 5),
        };
        RenderOptions.SetBitmapScalingMode(photo, BitmapScalingMode.HighQuality);

        _frame = new Border
        {
            Margin = new Thickness(10),
            Padding = new Thickness(6),
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Color.FromRgb(235, 239, 245)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(186, 195, 207)),
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { BlurRadius = 16, Direction = 270, ShadowDepth = 4, Opacity = 0.25 },
            Child = photo,
        };
        Content = _frame;
    }

    public void MoveTo(Point screenPoint)
    {
        Left = (screenPoint.X / _dpiScaleX) - (Width / 2);
        Top = (screenPoint.Y / _dpiScaleY) - (Height / 2);
    }

    public Rect? TryGetScreenBoundsPixels()
    {
        if (!IsLoaded || PresentationSource.FromVisual(_frame) is null || _frame.ActualWidth <= 0)
        {
            return null;
        }

        var topLeft = _frame.PointToScreen(new Point(0, 0));
        var bottomRight = _frame.PointToScreen(new Point(_frame.ActualWidth, _frame.ActualHeight));
        return new Rect(topLeft, bottomRight);
    }
}
