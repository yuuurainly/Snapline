namespace LiangTu.Core;

public static class RopeLayoutPolicy
{
    private const double CardChrome = 10;
    private const double Spacing = 14;

    public static int VisibleCardCount(
        IReadOnlyList<double> cardWidths,
        double availableWidth,
        double windowWidth)
    {
        if (cardWidths.Count == 0)
        {
            return 0;
        }

        var used = 0d;
        var count = 0;
        foreach (var width in cardWidths)
        {
            var needed = width + CardChrome + (count == 0 ? 0 : Spacing);
            if (count > 0 && used + needed > availableWidth)
            {
                break;
            }

            used += needed;
            count++;
        }

        // 按可用宽度挂满整条绳子，不再固定最多三张；放不下的部分进入右侧堆叠。
        return Math.Max(1, count);
    }
}
