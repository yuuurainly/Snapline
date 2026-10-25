using LiangTu.Core;

namespace LiangTu.Core.Tests;

[TestClass]
public sealed class ProductInfoTests
{
    [TestMethod]
    [DataRow("晾图", "Phase 0", "net10.0-windows")]
    public void ProductIdentity_MatchesStageZeroBaseline(
        string expectedName,
        string expectedStage,
        string expectedTargetFramework)
    {
        Assert.AreEqual(ProductInfo.Name, expectedName);
        Assert.AreEqual(ProductInfo.CurrentStage, expectedStage);
        Assert.AreEqual(ProductInfo.WindowsTargetFramework, expectedTargetFramework);
    }
}
