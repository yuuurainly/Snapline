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

    public static readonly DependencyProperty FiberBrushProperty = DependencyProperty.Register(
        nameof(FiberBrush),
        typeof(Brush),
        typeof(RopeRail),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SagProperty = DependencyProperty.Register(
        nameof(Sag),
        typeof(double),
        typeof(RopeRail),
        new FrameworkPropertyMetadata(7d, FrameworkPropertyMetadataOptions.AffectsRender));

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

    public Brush FiberBrush
    {
        get => (Brush)GetValue(FiberBrushProperty);
        set => SetValue(FiberBrushProperty, value);
    }

    public double Sag
    {
        get => (double)GetValue(SagProperty);
        set => SetValue(SagProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (ActualWidth < 1 || ActualHeight < 1)
        {
            return;
        }

        var width = ActualWidth;
        var top = ActualHeight * 0.28;
        var sag = Math.Clamp(Sag, 0.5, Math.Max(0.5, ActualHeight - top - 2));
        var shadowGeometry = CreateCurve(width, top + 1.7, sag + 0.7);
        var underlayGeometry = CreateCurve(width, top + 0.7, sag);
        var mainGeometry = CreateCurve(width, top, sag);
        var fiberGeometry = CreateCurve(width, top - 0.45, sag - 0.3);

        drawingContext.PushOpacity(0.28);
        drawingContext.DrawGeometry(
            null,
            new Pen(ShadowBrush, 4.2)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            },
            shadowGeometry);
        drawingContext.Pop();

        drawingContext.PushOpacity(0.54);
        drawingContext.DrawGeometry(
            null,
            new Pen(ShadowBrush, 2.55)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            },
            underlayGeometry);
        drawingContext.Pop();

        drawingContext.DrawGeometry(
            null,
            new Pen(Stroke, 1.65)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            },
            mainGeometry);

        drawingContext.PushOpacity(0.32);
        drawingContext.DrawGeometry(
            null,
            new Pen(FiberBrush, 0.55)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                DashStyle = new DashStyle([2.5, 6.5], 0),
            },
            fiberGeometry);
        drawingContext.Pop();
    }

    public double GetCurveYAt(double x)
    {
        if (ActualWidth <= 1 || ActualHeight <= 1)
        {
            return 0;
        }

        var top = ActualHeight * 0.28;
        var sag = Math.Clamp(Sag, 0.5, Math.Max(0.5, ActualHeight - top - 2));
        var fraction = Math.Clamp(x / ActualWidth, 0, 1);
        return top + (4 * sag * fraction * (1 - fraction));
    }

    private static StreamGeometry CreateCurve(double width, double baseline, double sag)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        context.BeginFigure(new Point(0, baseline), isFilled: false, isClosed: false);
        context.QuadraticBezierTo(
            new Point(width * 0.5, baseline + (sag * 2)),
            new Point(width, baseline),
            isStroked: true,
            isSmoothJoin: true);
        geometry.Freeze();
        return geometry;
    }
}
