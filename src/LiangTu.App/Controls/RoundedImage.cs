using System.Windows;
using System.Windows.Media;

namespace LiangTu.App.Controls;

public sealed class RoundedImage : FrameworkElement
{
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
            8d,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BorderBrushProperty = DependencyProperty.Register(
        nameof(BorderBrush),
        typeof(Brush),
        typeof(RoundedImage),
        new FrameworkPropertyMetadata(
            Brushes.White,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BorderThicknessProperty = DependencyProperty.Register(
        nameof(BorderThickness),
        typeof(double),
        typeof(RoundedImage),
        new FrameworkPropertyMetadata(
            1d,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public RoundedImage()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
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

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var bounds = new Rect(0, 0, ActualWidth, ActualHeight);
        var radius = Math.Min(CornerRadius, Math.Min(ActualWidth, ActualHeight) / 2);
        var clip = new RectangleGeometry(bounds, radius, radius);

        if (Source is not null && Source.Width > 0 && Source.Height > 0)
        {
            var scale = Math.Max(ActualWidth / Source.Width, ActualHeight / Source.Height);
            var width = Source.Width * scale;
            var height = Source.Height * scale;
            var destination = new Rect(
                (ActualWidth - width) / 2,
                (ActualHeight - height) / 2,
                width,
                height);

            drawingContext.PushClip(clip);
            drawingContext.DrawImage(Source, destination);
            drawingContext.Pop();
        }

        if (BorderThickness <= 0 || BorderBrush is null)
        {
            return;
        }

        var inset = BorderThickness / 2;
        var borderBounds = new Rect(
            inset,
            inset,
            Math.Max(0, ActualWidth - BorderThickness),
            Math.Max(0, ActualHeight - BorderThickness));
        drawingContext.DrawRoundedRectangle(
            null,
            new Pen(BorderBrush, BorderThickness),
            borderBounds,
            Math.Max(0, radius - inset),
            Math.Max(0, radius - inset));
    }
}
