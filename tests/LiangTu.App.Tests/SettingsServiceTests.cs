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

    [TestMethod]
    public void Theme_IsNormalizedAndRoundTrips()
    {
        var root = Path.Combine(Path.GetTempPath(), "LiangTu.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var paths = new AppPaths(root);
            paths.EnsureDirectories();
            var service = new SettingsService(paths);
            var settings = service.Clone();
            settings.Theme = " Paper ";
            service.Save(settings);

            var reloaded = new SettingsService(paths);
            Assert.AreEqual(ThemeService.Paper, reloaded.Current.Theme);

            var unknown = service.Clone();
            unknown.Theme = "unknown";
            unknown.Normalize();
            Assert.AreEqual(ThemeService.Glass, unknown.Theme);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
