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

        var maximumVisible = windowWidth switch
        {
            >= 900 => 3,
            _ => 1,
        };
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

        return Math.Clamp(count, 1, maximumVisible);
    }
}
