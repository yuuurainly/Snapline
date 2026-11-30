using LiangTu.App.Controls;

namespace LiangTu.App.Tests;

[TestClass]
public sealed class RopeCardsPanelTests
{
    [TestMethod]
    [DataRow(300d, 100d, 800d, 1d)]
    [DataRow(0d, 100d, 800d, 1d)]
    [DataRow(-18d, 100d, 800d, 0.5d)]
    [DataRow(-36d, 100d, 800d, 0d)]
    [DataRow(-120d, 100d, 800d, 0d)]
    [DataRow(740d, 100d, 800d, 0d)]
    [DataRow(10d, 0d, 800d, 1d)]
    public void ComputeEdgeFade_ClampsToViewportEdges(double left, double width, double viewportWidth, double expected)
    {
        var actual = RopeCardsPanel.ComputeEdgeFade(left, width, viewportWidth);

        Assert.AreEqual(expected, actual, 0.001);
    }

    [TestMethod]
    public void ComputeEdgeFade_FadesGraduallyNearRightEdge()
    {
        var barelyInside = RopeCardsPanel.ComputeEdgeFade(730, 100, 800);
        var halfOut = RopeCardsPanel.ComputeEdgeFade(850, 100, 800);

        Assert.IsGreaterThan(0d, barelyInside);
        Assert.IsLessThan(1d, barelyInside);
        Assert.AreEqual(0d, halfOut, 0.001);
    }
}
