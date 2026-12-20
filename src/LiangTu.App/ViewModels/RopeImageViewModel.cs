using System.Windows.Media.Imaging;
using LiangTu.Core;

namespace LiangTu.App.ViewModels;

public sealed record RopeImageViewModel(
    RopeItem Item,
    BitmapSource Thumbnail,
    bool ThumbnailUnavailable = false)
{
    /// <summary>
    /// 四周统一 5px 精致相纸窄白边，使得外框 DisplayWidth/Height = InnerPhoto + 10，
    /// 保证内部照片区域与原图真实宽高比严格 1:1 贴合，彻底零黑边、零裁切变形。
    /// </summary>
    public const double PaperFrameInset = 5d;

    public Guid Id => Item.Image.Id;

    public bool IsDetached => Item.IsDetached;

    public string DisplayTime => Item.Image.ModifiedAt.ToLocalTime().ToString("MM-dd HH:mm");

    public string Dimensions => $"{Item.Image.PixelWidth} × {Item.Image.PixelHeight}";

    public double DisplayWidth => CalculateCardFrameSize().Width;

    public double DisplayHeight => CalculateCardFrameSize().Height;

    public double FrameWidth => DisplayWidth + 16;

    public double FrameHeight => DisplayHeight + 36;

    public static (double FrameWidth, double FrameHeight) ComputeAdaptiveFrameSize(int pixelWidth, int pixelHeight)
    {
        const double baseInnerHeight = 76;
        const double maxInnerWidth = 150;
        const double minInnerWidth = 38;
        const double maxInnerHeight = 86;
        const double minInnerHeight = 34;

        var pw = Math.Max(1, pixelWidth);
        var ph = Math.Max(1, pixelHeight);
        var aspect = (double)pw / ph;

        var innerH = baseInnerHeight;
        var innerW = innerH * aspect;

        if (innerW > maxInnerWidth)
        {
            innerW = maxInnerWidth;
            innerH = Math.Max(minInnerHeight, innerW / aspect);
        }
        else if (innerW < minInnerWidth)
        {
            innerW = minInnerWidth;
            innerH = Math.Min(maxInnerHeight, innerW / aspect);
        }

        innerW = Math.Max(32, Math.Round(innerW));
        innerH = Math.Max(32, Math.Round(innerH));
        var inset2 = PaperFrameInset * 2;
        return (innerW + inset2, innerH + inset2);
    }

    private (double Width, double Height) CalculateCardFrameSize()
    {
        var pw = Item.Image.PixelWidth > 0
            ? Item.Image.PixelWidth
            : (Thumbnail is { PixelWidth: > 0 } ? Thumbnail.PixelWidth : 120);
        var ph = Item.Image.PixelHeight > 0
            ? Item.Image.PixelHeight
            : (Thumbnail is { PixelHeight: > 0 } ? Thumbnail.PixelHeight : 90);
        return ComputeAdaptiveFrameSize(pw, ph);
    }
}
