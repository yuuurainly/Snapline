using LiangTu.App.Infrastructure;

namespace LiangTu.App.Tests;

[TestClass]
public sealed class HotkeyGestureTests
{
    [TestMethod]
    public void Parsing_NormalizesModifierAliases()
    {
        Assert.IsTrue(HotkeyGesture.TryParse("Control+Shift+s", out var first));
        Assert.IsTrue(HotkeyGesture.TryParse("ctrl + shift + S", out var second));

        Assert.IsNotNull(first);
        Assert.IsNotNull(second);
        Assert.AreEqual(first.Normalized, second.Normalized);
    }

    [TestMethod]
    public void Parsing_RejectsUnknownModifierAndModifierOnlyKey()
    {
        Assert.IsFalse(HotkeyGesture.TryParse("Hyper+S", out _));
        Assert.IsFalse(HotkeyGesture.TryParse("Ctrl+LeftCtrl", out _));
        Assert.IsFalse(HotkeyGesture.TryParse("", out _));
    }

    [TestMethod]
    public void Validate_DetectsEquivalentDuplicates()
    {
        var settings = new AppSettings
        {
            RegionHotkey = "Alt+S",
            WindowHotkey = "alt + s",
            PinHotkey = "F3",
        };

        var error = HotkeyService.Validate(settings);

        StringAssert.Contains(error, "不能重复");
    }
}
