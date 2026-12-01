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
    private const double GhostWidth = 158;
    private const double GhostHeight = 112;

    private readonly double _dpiScaleX;
    private readonly double _dpiScaleY;

    public DetachGhostWindow(BitmapSource source, double dpiScaleX, double dpiScaleY)
    {
        _dpiScaleX = dpiScaleX > 0 ? dpiScaleX : 1;
        _dpiScaleY = dpiScaleY > 0 ? dpiScaleY : 1;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        IsHitTestVisible = false;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        Width = GhostWidth;
        Height = GhostHeight;

        Content = new Border
        {
            Padding = new Thickness(4),
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)),
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Opacity = 0.35 },
            Child = new System.Windows.Controls.Image
            {
                Source = source,
                Stretch = Stretch.Uniform,
            },
        };
    }

    public void MoveTo(Point screenPoint)
    {
        Left = screenPoint.X / _dpiScaleX - GhostWidth / 2;
        Top = screenPoint.Y / _dpiScaleY - GhostHeight / 2;
    }
}
