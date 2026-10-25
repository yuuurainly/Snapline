using System.Windows;
using System.Windows.Media;

namespace LiangTu.App.Controls;

public sealed class RopeRail : FrameworkElement
{
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke),
        typeof(Brush),
        typeof(RopeRail),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShadowBrushProperty = DependencyProperty.Register(
        nameof(ShadowBrush),
        typeof(Brush),
        typeof(RopeRail),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Stroke
    {
        get => (Brush)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public Brush ShadowBrush
    {
        get => (Brush)GetValue(ShadowBrushProperty);
        set => SetValue(ShadowBrushProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (ActualWidth < 1 || ActualHeight < 1)
        {
            return;
        }

        var width = ActualWidth;
        var top = ActualHeight * 0.36;
        var sag = Math.Min(5, ActualHeight * 0.18);
        var shadowGeometry = CreateCurve(width, top + 1.1, sag);
        var mainGeometry = CreateCurve(width, top, sag);

        drawingContext.DrawGeometry(
            null,
            new Pen(ShadowBrush, 1.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
            shadowGeometry);
        drawingContext.DrawGeometry(
            null,
            new Pen(Stroke, 1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
            mainGeometry);
    }

    private static StreamGeometry CreateCurve(double width, double y, double sag)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        context.BeginFigure(new Point(0, y), isFilled: false, isClosed: false);
        context.BezierTo(
            new Point(width * 0.28, y + sag),
            new Point(width * 0.72, y + sag),
            new Point(width, y),
            isStroked: true,
            isSmoothJoin: true);
        geometry.Freeze();
        return geometry;
    }
}
