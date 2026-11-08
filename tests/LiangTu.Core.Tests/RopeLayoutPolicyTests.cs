using LiangTu.Core;

namespace LiangTu.Core.Tests;

[TestClass]
public sealed class RopeLayoutPolicyTests
{
    [TestMethod]
    public void WideWindow_ShowsAtMostThreeCenteredCards()
    {
        var widths = Enumerable.Repeat(166d, 10).ToArray();

        var visible = RopeLayoutPolicy.VisibleCardCount(widths, 1060, 1440);

        Assert.AreEqual(3, visible);
    }

    [TestMethod]
    public void NarrowWindow_ShowsOneCardAndStacksTheRest()
    {
        var widths = Enumerable.Repeat(166d, 5).ToArray();

        var visible = RopeLayoutPolicy.VisibleCardCount(widths, 360, 760);

        Assert.AreEqual(1, visible);
    }

    [TestMethod]
    public void SmallLibrary_ShowsAllCards()
    {
        var widths = new[] { 120d, 72d };

        var visible = RopeLayoutPolicy.VisibleCardCount(widths, 1060, 1440);

        Assert.AreEqual(2, visible);
    }
}
