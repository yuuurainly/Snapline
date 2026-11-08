using LiangTu.Core;

namespace LiangTu.Core.Tests;

[TestClass]
public sealed class RopeLayoutPolicyTests
{
    [TestMethod]
    public void RowThatFits_IsCentered_WithoutScrolling()
    {
        var metrics = RopeLayoutPolicy.Measure(new[] { 120d, 72d }, 1060);

        Assert.AreEqual(206, metrics.TotalWidth, 0.001);
        Assert.AreEqual(1060, metrics.ContentWidth, 0.001);
        Assert.AreEqual((1060 - 206) / 2d, metrics.Left, 0.001);
        Assert.AreEqual(0, metrics.MaxScroll, 0.001);
    }

    [TestMethod]
    public void RowThatOverflows_AddsEdgePadding_AndScrollRange()
    {
        var widths = Enumerable.Repeat(166d, 10).ToArray();

        var metrics = RopeLayoutPolicy.Measure(widths, 1060);

        var total = (10 * 166d) + (9 * 14d);
        Assert.AreEqual(total, metrics.TotalWidth, 0.001);
        Assert.AreEqual(total + 32, metrics.ContentWidth, 0.001);
        Assert.AreEqual(RopeLayoutPolicy.EdgePadding, metrics.Left, 0.001);
        Assert.AreEqual(total + 32 - 1060, metrics.MaxScroll, 0.001);
    }

    [TestMethod]
    public void EmptyRow_KeepsViewportWidth()
    {
        var metrics = RopeLayoutPolicy.Measure([], 800);

        Assert.AreEqual(0, metrics.TotalWidth, 0.001);
        Assert.AreEqual(800, metrics.ContentWidth, 0.001);
        Assert.AreEqual(0, metrics.MaxScroll, 0.001);
    }

    [TestMethod]
    public void DefaultSpacing_IsUsedWhenNotProvided()
    {
        var metrics = RopeLayoutPolicy.Measure(new[] { 100d, 100d }, 2000);

        Assert.AreEqual(214, metrics.TotalWidth, 0.001);
    }
}
