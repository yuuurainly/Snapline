using System.Windows;
using System.Windows.Media;
using LiangTu.App.ViewModels;
using Size = System.Windows.Size;

namespace LiangTu.App.Controls;

public sealed class RopeOverflowStack : FrameworkElement
{
    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource),
        typeof(IReadOnlyList<RopeImageViewModel>),
        typeof(RopeOverflowStack),
        new FrameworkPropertyMetadata(
            null,
            FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Brush FrameBrush = CreateBrush(255, 249, 248, 242);
    private static readonly Brush EmptyBrush = CreateBrush(255, 234, 236, 232);
    private static readonly Pen FrameEdge = CreatePen(138, 128, 137, 131, 0.7);
    private static readonly Pen InnerEdge = CreatePen(170, 255, 255, 255, 0.65);

    public IReadOnlyList<RopeImageViewModel>? ItemsSource
    {
        get => (IReadOnlyList<RopeImageViewModel>?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        return new Size(
            double.IsInfinity(availableSize.Width) ? 100 : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? 150 : availableSize.Height);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var items = ItemsSource?
            .Where(item => item.Thumbnail is not null)
            .Take(5)
            .ToList() ?? [];
        if (items.Count == 0)
        {
            return;
        }

        var frameCount = Math.Min(5, Math.Max(3, items.Count));
        var width = 64d;
        var height = 84d;
        var left = (ActualWidth - width) / 2;
        for (var index = 0; index < frameCount; index++)
        {
            var depth = frameCount - 1 - index;
            var direction = depth % 2 == 0 ? -1 : 1;
            var magnitude = ((depth + 1) / 2) * 7;
            var offsetX = direction * magnitude;
            var offsetY = 18 + (depth * 2.2);
            var angle = direction * magnitude * 1.05;

            drawingContext.PushTransform(new TranslateTransform(left + offsetX, offsetY));
            drawingContext.PushTransform(new RotateTransform(angle, width / 2, 10));
            var outer = new Rect(0, 0, width, height);
            drawingContext.DrawRoundedRectangle(FrameBrush, FrameEdge, outer, 7, 7);

            var inner = new Rect(4.5, 4.5, width - 9, height - 9);
            drawingContext.PushClip(new RectangleGeometry(inner, 4, 4));
            drawingContext.DrawRectangle(EmptyBrush, null, inner);
            var sourceIndex = items.Count - frameCount + index;
            if (sourceIndex >= 0)
            {
                DrawImage(drawingContext, items[sourceIndex].Thumbnail, inner);
            }
            drawingContext.Pop();
            drawingContext.DrawRoundedRectangle(null, InnerEdge, inner, 4, 4);
            drawingContext.Pop();
            drawingContext.Pop();
        }
    }

    private static void DrawImage(DrawingContext context, ImageSource image, Rect bounds)
    {
        if (image.Width <= 0 || image.Height <= 0)
        {
            return;
        }

        var scale = Math.Max(bounds.Width / image.Width, bounds.Height / image.Height);
        var width = image.Width * scale;
        var height = image.Height * scale;
        var destination = new Rect(
            bounds.X + ((bounds.Width - width) / 2),
            bounds.Y + ((bounds.Height - height) / 2),
            width,
            height);
        context.DrawImage(image, destination);
    }

    private static Brush CreateBrush(byte alpha, byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, red, green, blue));
        brush.Freeze();
        return brush;
    }

    private static Pen CreatePen(byte alpha, byte red, byte green, byte blue, double thickness)
    {
        var pen = new Pen(CreateBrush(alpha, red, green, blue), thickness);
        pen.Freeze();
        return pen;
    }
}
