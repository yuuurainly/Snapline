using System.Windows;
using System.Windows.Media;

namespace LiangTu.App.Controls;

/// <summary>
/// 珍珠浅灰微层次相框图片控件：无黑边、严格贴合原图比例，同时通过柔和浅灰渐变相框底色、
/// 外框微高光与内图微凹阴影描边，让纯白背景截图与相框之间拥有清晰层次感。
/// </summary>
public sealed class RoundedImage : FrameworkElement
{
    private static readonly Brush DefaultPaperBrush = CreateFrozenMatGradient();
    private static readonly SolidColorBrush DefaultOuterLineBrush = CreateFrozenBrush(Color.FromArgb(215, 181, 191, 204));
    private static readonly SolidColorBrush DefaultMatInnerRimBrush = CreateFrozenBrush(Color.FromArgb(180, 252, 253, 255));
    private static readonly SolidColorBrush DefaultInnerShadowBrush = CreateFrozenBrush(Color.FromArgb(38, 26, 36, 51));
    private static readonly SolidColorBrush DefaultInnerHairlineBrush = CreateFrozenBrush(Color.FromArgb(196, 173, 183, 196));

    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source),
        typeof(ImageSource),
        typeof(RoundedImage),
        new FrameworkPropertyMetadata(
            null,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius),
        typeof(double),
        typeof(RoundedImage),
        new FrameworkPropertyMetadata(
            10d,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BorderBrushProperty = DependencyProperty.Register(
        nameof(BorderBrush),
        typeof(Brush),
        typeof(RoundedImage),
        new FrameworkPropertyMetadata(
            DefaultPaperBrush,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BorderThicknessProperty = DependencyProperty.Register(
        nameof(BorderThickness),
        typeof(double),
        typeof(RoundedImage),
        new FrameworkPropertyMetadata(
            0.8d,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty OuterBorderBrushProperty = DependencyProperty.Register(
        nameof(OuterBorderBrush),
        typeof(Brush),
        typeof(RoundedImage),
        new FrameworkPropertyMetadata(
            DefaultPaperBrush,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty OuterBorderThicknessProperty = DependencyProperty.Register(
        nameof(OuterBorderThickness),
        typeof(double),
        typeof(RoundedImage),
        new FrameworkPropertyMetadata(
            5d,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty OuterEdgeBrushProperty = DependencyProperty.Register(
        nameof(OuterEdgeBrush),
        typeof(Brush),
        typeof(RoundedImage),
        new FrameworkPropertyMetadata(
            DefaultOuterLineBrush,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BackgroundProperty = DependencyProperty.Register(
        nameof(Background),
        typeof(Brush),
        typeof(RoundedImage),
        new FrameworkPropertyMetadata(
            DefaultPaperBrush,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HighlightBrushProperty = DependencyProperty.Register(
        nameof(HighlightBrush),
        typeof(Brush),
        typeof(RoundedImage),
        new FrameworkPropertyMetadata(
            Brushes.Transparent,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StretchProperty = DependencyProperty.Register(
        nameof(Stretch),
        typeof(Stretch),
        typeof(RoundedImage),
        new FrameworkPropertyMetadata(
            Stretch.UniformToFill,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public RoundedImage()
    {
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        RenderOptions.SetEdgeMode(this, EdgeMode.Unspecified);
    }

    public ImageSource? Source
    {
        get => (ImageSource?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public double CornerRadius
    {
        get => (double)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public Brush BorderBrush
    {
        get => (Brush)GetValue(BorderBrushProperty);
        set => SetValue(BorderBrushProperty, value);
    }

    public double BorderThickness
    {
        get => (double)GetValue(BorderThicknessProperty);
        set => SetValue(BorderThicknessProperty, value);
    }

    public Brush OuterBorderBrush
    {
        get => (Brush)GetValue(OuterBorderBrushProperty);
        set => SetValue(OuterBorderBrushProperty, value);
    }

    public double OuterBorderThickness
    {
        get => (double)GetValue(OuterBorderThicknessProperty);
        set => SetValue(OuterBorderThicknessProperty, value);
    }

    public Brush OuterEdgeBrush
    {
        get => (Brush)GetValue(OuterEdgeBrushProperty);
        set => SetValue(OuterEdgeBrushProperty, value);
    }

    public Brush Background
    {
        get => (Brush)GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public Brush HighlightBrush
    {
        get => (Brush)GetValue(HighlightBrushProperty);
        set => SetValue(HighlightBrushProperty, value);
    }

    public Stretch Stretch
    {
        get => (Stretch)GetValue(StretchProperty);
        set => SetValue(StretchProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (ActualWidth <= 1 || ActualHeight <= 1)
        {
            return;
        }

        var radius = Math.Min(CornerRadius, Math.Min(ActualWidth, ActualHeight) / 2);
        var framePad = Math.Max(0, OuterBorderThickness);

        // 1. 铺满珍珠浅灰渐变相纸底板（无深色黑衬底，且与纯白背景截图拉开柔和明度层次）
        var cardBounds = new Rect(0, 0, ActualWidth, ActualHeight);
        var paperFill = OuterBorderBrush ?? DefaultPaperBrush;
        var outerEdgePen = new Pen(OuterEdgeBrush ?? DefaultOuterLineBrush, 1.0);
        if (outerEdgePen.CanFreeze)
        {
            outerEdgePen.Freeze();
        }

        drawingContext.DrawRoundedRectangle(
            paperFill,
            outerEdgePen,
            new Rect(0.5, 0.5, Math.Max(0, ActualWidth - 1), Math.Max(0, ActualHeight - 1)),
            Math.Max(1, radius - 0.5),
            Math.Max(1, radius - 0.5));

        if (ActualWidth > 4 && ActualHeight > 4)
        {
            var matRimPen = new Pen(DefaultMatInnerRimBrush, 0.75);
            matRimPen.Freeze();
            drawingContext.DrawRoundedRectangle(
                null,
                matRimPen,
                new Rect(1.35, 1.35, Math.Max(0, ActualWidth - 2.7), Math.Max(0, ActualHeight - 2.7)),
                Math.Max(1, radius - 1.2),
                Math.Max(1, radius - 1.2));
        }

        // 2. 计算四周等距内缩的照片视口并圆角裁切绘制原图
        var innerBounds = new Rect(
            framePad,
            framePad,
            Math.Max(0, ActualWidth - (framePad * 2)),
            Math.Max(0, ActualHeight - (framePad * 2)));
        if (innerBounds.Width <= 0.5 || innerBounds.Height <= 0.5)
        {
            return;
        }

        var innerRadius = Math.Max(1.5, radius - (framePad * 0.82));
        var clip = new RectangleGeometry(innerBounds, innerRadius, innerRadius);
        clip.Freeze();

        if (Source is not null && Source.Width > 0 && Source.Height > 0)
        {
            Rect destination;
            if (Stretch == Stretch.Fill)
            {
                destination = innerBounds;
            }
            else
            {
                var scale = Stretch == Stretch.Uniform
                    ? Math.Min(innerBounds.Width / Source.Width, innerBounds.Height / Source.Height)
                    : Math.Max(innerBounds.Width / Source.Width, innerBounds.Height / Source.Height);
                // 微微外扩 0.35 DIP 被 clip 干净收边，彻底消灭高 DPI 缩放下边缘亚像素缝隙
                var width = (Source.Width * scale) + 0.35;
                var height = (Source.Height * scale) + 0.35;
                destination = new Rect(
                    innerBounds.X + ((innerBounds.Width - width) / 2),
                    innerBounds.Y + ((innerBounds.Height - height) / 2),
                    width,
                    height);
            }

            drawingContext.PushClip(clip);
            drawingContext.DrawImage(Source, destination);

            // 内图边缘极柔和微凹内阴影 + 浅灰交界细线，让纯白背景截图与浅灰相框层次分明且零黑边
            var innerShadowPen = new Pen(DefaultInnerShadowBrush, 1.6);
            innerShadowPen.Freeze();
            drawingContext.DrawRoundedRectangle(
                null,
                innerShadowPen,
                innerBounds,
                innerRadius,
                innerRadius);
            drawingContext.Pop();

            var innerPen = new Pen(DefaultInnerHairlineBrush, 0.85);
            innerPen.Freeze();
            drawingContext.DrawRoundedRectangle(
                null,
                innerPen,
                innerBounds,
                innerRadius,
                innerRadius);
        }
        else
        {
            drawingContext.DrawRoundedRectangle(
                Background ?? DefaultPaperBrush,
                null,
                cardBounds,
                radius,
                radius);
        }
    }

    private static Brush CreateFrozenMatGradient()
    {
        var gradient = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
        };
        gradient.GradientStops.Add(new GradientStop(Color.FromRgb(239, 242, 246), 0.0));
        gradient.GradientStops.Add(new GradientStop(Color.FromRgb(227, 232, 239), 1.0));
        gradient.Freeze();
        return gradient;
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
