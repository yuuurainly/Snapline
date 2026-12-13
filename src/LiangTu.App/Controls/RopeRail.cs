using System.Windows;
using System.Windows.Media;

namespace LiangTu.App.Controls;

public sealed class RopeRail : FrameworkElement
{
    private const double EndpointInset = 24d;
    private const double FadeZoneWidth = 68d;
    private static readonly DashStyle FiberDashStyle = CreateFrozenDashStyle();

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
        var inset = Math.Min(EndpointInset, width * 0.08);
        var endX = Math.Max(inset + 1, width - inset);

        var shadowGeometry = CreateCurve(inset, endX, top + 1.7, sag + 0.7);
        var underlayGeometry = CreateCurve(inset, endX, top + 0.7, sag);
        var mainGeometry = CreateCurve(inset, endX, top, sag);
        var fiberGeometry = CreateCurve(inset, endX, top - 0.45, sag - 0.3);

        var fadeRatio = Math.Clamp(FadeZoneWidth / Math.Max(1, width), 0.03, 0.18);
        var edgeMask = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
        };
        edgeMask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0));
        edgeMask.GradientStops.Add(new GradientStop(Color.FromArgb(145, 255, 255, 255), fadeRatio * 0.42));
        edgeMask.GradientStops.Add(new GradientStop(Colors.White, fadeRatio));
        edgeMask.GradientStops.Add(new GradientStop(Colors.White, 1 - fadeRatio));
        edgeMask.GradientStops.Add(new GradientStop(Color.FromArgb(145, 255, 255, 255), 1 - (fadeRatio * 0.42)));
        edgeMask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
        edgeMask.Freeze();

        drawingContext.PushOpacityMask(edgeMask);

        drawingContext.PushOpacity(0.26);
        drawingContext.DrawGeometry(
            null,
            CreateCapPen(ShadowBrush, 4.2),
            shadowGeometry);
        drawingContext.Pop();

        drawingContext.PushOpacity(0.52);
        drawingContext.DrawGeometry(
            null,
            CreateCapPen(ShadowBrush, 2.55),
            underlayGeometry);
        drawingContext.Pop();

        drawingContext.DrawGeometry(
            null,
            CreateCapPen(Stroke, 1.7),
            mainGeometry);

        drawingContext.PushOpacity(0.34);
        var fiberPen = new Pen(FiberBrush, 0.55)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            DashStyle = FiberDashStyle,
        };
        if (fiberPen.CanFreeze)
        {
            fiberPen.Freeze();
        }

        drawingContext.DrawGeometry(null, fiberPen, fiberGeometry);
        drawingContext.Pop();

        // 两端精致环形绳结锚点（处于柔化渐隐区内，自然收束不悬空突兀）
        DrawAnchorEyelet(drawingContext, new Point(inset + 18, GetCurveYBetween(inset, endX, top, sag, inset + 18)));
        DrawAnchorEyelet(drawingContext, new Point(endX - 18, GetCurveYBetween(inset, endX, top, sag, endX - 18)));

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
        var inset = Math.Min(EndpointInset, ActualWidth * 0.08);
        return GetCurveYBetween(inset, Math.Max(inset + 1, ActualWidth - inset), top, sag, x);
    }

    private static double GetCurveYBetween(double startX, double endX, double baseline, double sag, double x)
    {
        var span = Math.Max(1, endX - startX);
        var fraction = Math.Clamp((x - startX) / span, 0, 1);
        return baseline + (4 * sag * fraction * (1 - fraction));
    }

    private void DrawAnchorEyelet(DrawingContext drawingContext, Point center)
    {
        var ringShadowPen = CreateCapPen(ShadowBrush, 2.1);
        var ringMainPen = CreateCapPen(Stroke, 1.35);
        drawingContext.PushOpacity(0.38);
        drawingContext.DrawEllipse(null, ringShadowPen, new Point(center.X, center.Y + 0.9), 3.1, 3.1);
        drawingContext.Pop();
        drawingContext.PushOpacity(0.76);
        drawingContext.DrawEllipse(null, ringMainPen, center, 2.8, 2.8);
        drawingContext.DrawEllipse(Stroke, null, center, 1.05, 1.05);
        drawingContext.Pop();
    }

    private static Pen CreateCapPen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        if (pen.CanFreeze)
        {
            pen.Freeze();
        }

        return pen;
    }

    private static DashStyle CreateFrozenDashStyle()
    {
        var dash = new DashStyle([2.5, 6.5], 0);
        dash.Freeze();
        return dash;
    }

    private static StreamGeometry CreateCurve(double startX, double endX, double baseline, double sag)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        context.BeginFigure(new Point(startX, baseline), isFilled: false, isClosed: false);
        context.QuadraticBezierTo(
            new Point((startX + endX) * 0.5, baseline + (sag * 2)),
            new Point(endX, baseline),
            isStroked: true,
            isSmoothJoin: true);
        geometry.Freeze();
        return geometry;
    }
}
