using System.Windows.Media.Imaging;
using LiangTu.Core;

namespace LiangTu.App.ViewModels;

public sealed record RopeImageViewModel(
    RopeItem Item,
    BitmapSource Thumbnail,
    bool ThumbnailUnavailable = false)
{
    public Guid Id => Item.Image.Id;

    public bool IsDetached => Item.IsDetached;

    public string DisplayTime => Item.Image.ModifiedAt.ToLocalTime().ToString("MM-dd HH:mm");

    public string Dimensions => $"{Item.Image.PixelWidth} × {Item.Image.PixelHeight}";

    public double DisplayWidth => CalculateDisplaySize().Width;

    public double DisplayHeight => CalculateDisplaySize().Height;

    public double FrameWidth => DisplayWidth + 16;

    public double FrameHeight => DisplayHeight + 36;

    private (double Width, double Height) CalculateDisplaySize()
    {
        const double maximumWidth = 150;
        const double maximumHeight = 104;
        const double minimumWidth = 56;
        const double minimumHeight = 48;

        var pixelWidth = Thumbnail is { PixelWidth: > 0 } ? Thumbnail.PixelWidth : Item.Image.PixelWidth;
        var pixelHeight = Thumbnail is { PixelHeight: > 0 } ? Thumbnail.PixelHeight : Item.Image.PixelHeight;
        if (pixelWidth <= 0 || pixelHeight <= 0)
        {
            pixelWidth = Math.Max(1, Item.Image.PixelWidth);
            pixelHeight = Math.Max(1, Item.Image.PixelHeight);
        }

        var aspect = (double)pixelWidth / pixelHeight;
        var scale = Math.Min(maximumWidth / pixelWidth, maximumHeight / pixelHeight);
        var width = pixelWidth * scale;
        var height = pixelHeight * scale;

        if (width < minimumWidth)
        {
            width = minimumWidth;
            height = Math.Min(maximumHeight, width / aspect);
        }

        if (height < minimumHeight)
        {
            height = minimumHeight;
            width = Math.Min(maximumWidth, height * aspect);
        }

        return (Math.Round(width), Math.Round(height));
    }
}
