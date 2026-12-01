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
    public void Utf8BomSettings_LoadSuccessfully()
    {
        var root = Path.Combine(Path.GetTempPath(), "LiangTu.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var paths = new AppPaths(root);
            paths.EnsureDirectories();
            var json = @"{
  ""AutoCollect"": false,
  ""AutoHideSeconds"": 45,
  ""Theme"": ""dusk""
}";
            File.WriteAllText(paths.SettingsPath, json, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            var service = new SettingsService(paths);

            Assert.IsFalse(service.Current.AutoCollect);
            Assert.AreEqual(45, service.Current.AutoHideSeconds);
            Assert.AreEqual(ThemeService.Dusk, service.Current.Theme);
            Assert.HasCount(0, Directory.GetFiles(root, "settings.corrupt-*.json"));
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

    [TestMethod]
    [DataRow(0, 1)]
    [DataRow(1, 1)]
    [DataRow(5000, 3600)]
    public void AutoHideSeconds_IsClampedToRange(int input, int expected)
    {
        var settings = new AppSettings { AutoHideSeconds = input };

        settings.Normalize();

        Assert.AreEqual(expected, settings.AutoHideSeconds);
    }
}
