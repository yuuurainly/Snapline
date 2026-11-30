using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LiangTu.Core;
using Panel = System.Windows.Controls.Panel;
using Size = System.Windows.Size;

namespace LiangTu.App.Controls;

/// <summary>
/// 把卡片按「整排等距、最新在最右」的顺序排在绳子上；
/// 放不下时整排内容加宽，通过 <see cref="ScrollOffset"/> 横向滚动。
/// </summary>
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

    public static readonly DependencyProperty ScrollOffsetProperty = DependencyProperty.Register(
        nameof(ScrollOffset),
        typeof(double),
        typeof(RopeCardsPanel),
        new FrameworkPropertyMetadata(
            0d,
            FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>卡片靠近可视区边缘时的淡出系数（1 = 完全可见，0 = 完全淡出）。</summary>
    public static readonly DependencyProperty EdgeFadeProperty =
        DependencyProperty.RegisterAttached(
            "EdgeFade",
            typeof(double),
            typeof(RopeCardsPanel),
            new FrameworkPropertyMetadata(1d));

    private static readonly DependencyPropertyKey MaxScrollPropertyKey =
        DependencyProperty.RegisterReadOnly(
            nameof(MaxScroll),
            typeof(double),
            typeof(RopeCardsPanel),
            new FrameworkPropertyMetadata(0d));

    public static readonly DependencyProperty MaxScrollProperty = MaxScrollPropertyKey.DependencyProperty;

    private readonly Dictionary<UIElement, Point> _previousPositions = [];
    private double _lastArrangedOffset;

    public RopeCardsPanel()
    {
        // 整排内容可能比面板更宽，超出的部分必须裁掉。
        ClipToBounds = true;
    }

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

    public double ScrollOffset
    {
        get => (double)GetValue(ScrollOffsetProperty);
        set => SetValue(ScrollOffsetProperty, value);
    }

    public double MaxScroll => (double)GetValue(MaxScrollProperty);

    public const double EdgeFadeWidth = 36d;

    public static double GetEdgeFade(DependencyObject element) => (double)element.GetValue(EdgeFadeProperty);

    public static void SetEdgeFade(DependencyObject element, double value) => element.SetValue(EdgeFadeProperty, value);

    /// <summary>按卡片在可视区中的位置计算边缘淡出系数，便于单测。</summary>
    public static double ComputeEdgeFade(double left, double width, double viewportWidth)
    {
        if (width <= 0 || viewportWidth <= 0)
        {
            return 1;
        }

        var right = left + width;
        if (right <= 0 || left >= viewportWidth)
        {
            return 0;
        }

        var leftFactor = Math.Clamp((left + EdgeFadeWidth) / EdgeFadeWidth, 0, 1);
        var rightFactor = Math.Clamp((viewportWidth - right + EdgeFadeWidth) / EdgeFadeWidth, 0, 1);
        return Math.Clamp(Math.Min(leftFactor, rightFactor), 0, 1);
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
            _lastArrangedOffset = 0;
            SetValue(MaxScrollPropertyKey, 0d);
            return finalSize;
        }

        var widths = new double[InternalChildren.Count];
        for (var index = 0; index < InternalChildren.Count; index++)
        {
            widths[index] = InternalChildren[index].DesiredSize.Width;
        }

        var metrics = RopeLayoutPolicy.Measure(widths, finalSize.Width, Spacing);
        SetValue(MaxScrollPropertyKey, metrics.MaxScroll);

        var offset = Math.Clamp(ScrollOffset, 0, metrics.MaxScroll);
        var scrolling = Math.Abs(offset - _lastArrangedOffset) > 0.5;
        _lastArrangedOffset = offset;

        var x = metrics.Left - offset;
        for (var index = 0; index < InternalChildren.Count; index++)
        {
            var child = InternalChildren[index];
            // 滚动过程中不做逐卡片的位移补间，否则卡片会追着旧位置产生拖影。
            ArrangeChild(child, x, finalSize, animate: !scrolling);
            x += widths[index] + Spacing;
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
        SetEdgeFade(child, ComputeEdgeFade(x, child.DesiredSize.Width, finalSize.Width));
        child.Arrange(new Rect(target, child.DesiredSize));
    }
}
