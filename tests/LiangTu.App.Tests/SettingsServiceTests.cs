using System.IO;
using LiangTu.App.Infrastructure;

namespace LiangTu.App.Tests;

[TestClass]
public sealed class SettingsServiceTests
{
    [TestMethod]
    public void CorruptSettings_ArePreservedAndDefaultsLoad()
    {
        var root = Path.Combine(Path.GetTempPath(), "LiangTu.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var paths = new AppPaths(root);
            paths.EnsureDirectories();
            File.WriteAllText(paths.SettingsPath, "{ this is not valid json");

            var service = new SettingsService(paths);

            Assert.IsTrue(service.Current.AutoCollect);
            Assert.IsFalse(File.Exists(paths.SettingsPath));
            var corrupt = Directory.GetFiles(root, "settings.corrupt-*.json");
            Assert.HasCount(1, corrupt);
            StringAssert.Contains(File.ReadAllText(corrupt[0]), "not valid json");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
