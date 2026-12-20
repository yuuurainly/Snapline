using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using LiangTu.Core;

namespace LiangTu.App.Windows;

public partial class PreviewWindow : Window
{
    private double _zoom = 1;

    public PreviewWindow(ImageAsset asset, BitmapSource image)
        : this(
            Path.GetFileName(asset.FilePath),
            $"{asset.PixelWidth} × {asset.PixelHeight}",
            image)
    {
    }

    public PreviewWindow(string fileName, string dimensions, BitmapSource image)
    {
        InitializeComponent();
        Title = $"快速预览 · {fileName}";
        FileTitleText.Text = string.IsNullOrWhiteSpace(fileName) ? "快速预览" : fileName;
        DimensionBadgeText.Text = dimensions;
        PreviewImage.Source = image;
        Loaded += PreviewWindow_Loaded;
        StateChanged += PreviewWindow_StateChanged;
    }

    private void PreviewWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            QuickLookShell.Opacity = 1;
            ShellPopScale.ScaleX = 1;
            ShellPopScale.ScaleY = 1;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(145);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        QuickLookShell.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        ShellPopScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.965, 1, duration) { EasingFunction = ease });
        ShellPopScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.965, 1, duration) { EasingFunction = ease });
    }

    private void PreviewWindow_StateChanged(object? sender, EventArgs e)
    {
        QuickLookShell.Margin = WindowState == WindowState.Maximized ? new Thickness(6) : new Thickness(14);
        QuickLookShell.CornerRadius = WindowState == WindowState.Maximized ? new CornerRadius(0) : new CornerRadius(14);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source
            && FindAncestor<System.Windows.Controls.Primitives.ButtonBase>(source) is not null)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            e.Handled = true;
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ImageScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
        {
            return;
        }

        _zoom = Math.Clamp(_zoom + (e.Delta > 0 ? 0.1 : -0.1), 0.2, 4);
        ImageScale.ScaleX = _zoom;
        ImageScale.ScaleY = _zoom;
        ZoomBadgeText.Text = $"{Math.Round(_zoom * 100)}%";
        e.Handled = true;
    }

    private void PreviewWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Escape or Key.Space)
        {
            e.Handled = true;
            Close();
        }
    }

    private static T? FindAncestor<T>(DependencyObject? current)
        where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }
}
