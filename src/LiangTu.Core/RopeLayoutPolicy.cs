namespace LiangTu.Core;

/// <summary>
/// 绳子上一整排卡片的摆放度量。顺序从旧到新，最新的一张在最右侧。
/// </summary>
/// <param name="TotalWidth">所有卡片连同间距的总宽度。</param>
/// <param name="ContentWidth">整排内容的宽度，放不下时会大于可视宽度。</param>
/// <param name="Left">整排内容左边缘相对可视区域的位置；放得下时居中。</param>
/// <param name="MaxScroll">横向滚动的最大偏移；放得下时为 0。</param>
public readonly record struct RopeRowMetrics(
    double TotalWidth,
    double ContentWidth,
    double Left,
    double MaxScroll);

public static class RopeLayoutPolicy
{
    public const double DefaultSpacing = 14;

    /// <summary>横向滚动时两端保留的空白，避免最新/最旧的卡片贴边。</summary>
    public const double EdgePadding = 16;

    public static RopeRowMetrics Measure(
        IReadOnlyList<double> cardWidths,
        double availableWidth,
        double spacing = DefaultSpacing)
    {
        var totalWidth = 0d;
        for (var index = 0; index < cardWidths.Count; index++)
        {
            totalWidth += Math.Max(0, cardWidths[index]);
            if (index > 0)
            {
                totalWidth += spacing;
            }
        }

        var available = Math.Max(0, availableWidth);
        var contentWidth = Math.Max(available, totalWidth + (EdgePadding * 2));
        var left = (contentWidth - totalWidth) / 2;
        return new RopeRowMetrics(
            totalWidth,
            contentWidth,
            left,
            Math.Max(0, contentWidth - available));
    }
}
