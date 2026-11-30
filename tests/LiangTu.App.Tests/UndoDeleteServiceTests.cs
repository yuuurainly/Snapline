using LiangTu.App.Services;

namespace LiangTu.App.Tests;

[TestClass]
public sealed class UndoDeleteServiceTests
{
    [TestMethod]
    public void Begin_ThenUndo_ClearsPending()
    {
        var service = new UndoDeleteService();
        var imageId = Guid.NewGuid();

        Assert.IsTrue(service.Begin(imageId));
        Assert.AreEqual(imageId, service.PendingImageId);

        Assert.IsTrue(service.TryUndo(imageId));
        Assert.IsNull(service.PendingImageId);
    }

    [TestMethod]
    public void TryUndo_WithDifferentImage_DoesNotClearPending()
    {
        var service = new UndoDeleteService();
        var imageId = Guid.NewGuid();
        service.Begin(imageId);

        Assert.IsFalse(service.TryUndo(Guid.NewGuid()));
        Assert.AreEqual(imageId, service.PendingImageId);
    }

    [TestMethod]
    public void TakePending_ReturnsOnceThenNull()
    {
        var service = new UndoDeleteService();
        var imageId = Guid.NewGuid();
        service.Begin(imageId);

        Assert.AreEqual(imageId, service.TakePending());
        Assert.IsNull(service.TakePending());
    }

    [TestMethod]
    public void Begin_SameImageTwice_IsIgnored()
    {
        var service = new UndoDeleteService();
        var imageId = Guid.NewGuid();
        service.Begin(imageId);

        Assert.IsFalse(service.Begin(imageId));
        Assert.AreEqual(imageId, service.PendingImageId);
    }
}
