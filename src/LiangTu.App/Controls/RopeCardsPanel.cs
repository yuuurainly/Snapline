using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Panel = System.Windows.Controls.Panel;
using Size = System.Windows.Size;

namespace LiangTu.App.Controls;

public sealed class RopeCardsPanel : Panel
{
    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
        nameof(Spacing),
        typeof(double),
        typeof(RopeCardsPanel),
        new FrameworkPropertyMetadata(
            14d,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty VerticalSagProperty = DependencyProperty.Register(
        nameof(VerticalSag),
        typeof(double),
        typeof(RopeCardsPanel),
        new FrameworkPropertyMetadata(
            24d,
            FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty BaseTopProperty = DependencyProperty.Register(
        nameof(BaseTop),
        typeof(double),
        typeof(RopeCardsPanel),
        new FrameworkPropertyMetadata(
            3d,
            FrameworkPropertyMetadataOptions.AffectsArrange));

    private readonly Dictionary<UIElement, Point> _previousPositions = [];

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public double VerticalSag
    {
        get => (double)GetValue(VerticalSagProperty);
        set => SetValue(VerticalSagProperty, value);
    }

    public double BaseTop
    {
        get => (double)GetValue(BaseTopProperty);
        set => SetValue(BaseTopProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width)
            ? 0
            : availableSize.Width;
        var height = 0d;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(width, height + VerticalSag + 4);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count == 0)
        {
            _previousPositions.Clear();
            return finalSize;
        }

        var first = InternalChildren[0];
        var centerX = finalSize.Width / 2;
        var firstX = centerX - (first.DesiredSize.Width / 2);
        ArrangeChild(first, firstX, finalSize, animate: true);

        var leftCursor = firstX - Spacing;
        var rightCursor = firstX + first.DesiredSize.Width + Spacing;
        var fillingLeft = true;
        for (var index = 1; index < InternalChildren.Count; index++)
        {
            var child = InternalChildren[index];
            double x;
            if (fillingLeft)
            {
                var candidate = leftCursor - child.DesiredSize.Width;
                if (candidate >= 0)
                {
                    x = candidate;
                    leftCursor = x - Spacing;
                }
                else
                {
                    fillingLeft = false;
                    x = rightCursor;
                    rightCursor = x + child.DesiredSize.Width + Spacing;
                }
            }
            else
            {
                x = rightCursor;
                rightCursor = x + child.DesiredSize.Width + Spacing;
            }

            ArrangeChild(child, x, finalSize, animate: true);
        }

        var active = new HashSet<UIElement>(InternalChildren.Cast<UIElement>());
        foreach (var stale in _previousPositions.Keys.Where(child => !active.Contains(child)).ToList())
        {
            _previousPositions.Remove(stale);
        }

        return finalSize;
    }

    private void ArrangeChild(UIElement child, double x, Size finalSize, bool animate)
    {
        var center = x + (child.DesiredSize.Width / 2);
        var fraction = finalSize.Width <= 0
            ? 0.5
            : Math.Clamp(center / finalSize.Width, 0, 1);
        var y = BaseTop + (4 * VerticalSag * fraction * (1 - fraction));
        var target = new Point(x, y);
        if (animate && _previousPositions.TryGetValue(child, out var previous))
        {
            var deltaX = previous.X - target.X;
            var deltaY = previous.Y - target.Y;
            if (Math.Abs(deltaX) > 0.2 || Math.Abs(deltaY) > 0.2)
            {
                var transform = new TranslateTransform(deltaX, deltaY);
                child.RenderTransform = transform;
                var duration = TimeSpan.FromMilliseconds(240);
                var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
                transform.BeginAnimation(
                    TranslateTransform.XProperty,
                    new DoubleAnimation(0, duration) { EasingFunction = easing });
                transform.BeginAnimation(
                    TranslateTransform.YProperty,
                    new DoubleAnimation(0, duration) { EasingFunction = easing });
            }
        }
        else if (child.RenderTransform is null)
        {
            child.RenderTransform = new TranslateTransform();
        }

        _previousPositions[child] = target;
        child.Arrange(new Rect(target, child.DesiredSize));
    }
}
