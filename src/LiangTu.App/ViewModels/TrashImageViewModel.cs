using System.Windows.Media.Imaging;
using LiangTu.Core;

namespace LiangTu.App.ViewModels;

public sealed record TrashImageViewModel(
    TrashItem Item,
    BitmapSource Thumbnail)
{
    public string FileName => Path.GetFileName(Item.OriginalPath);

    public string DeletedText => Item.DeletedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

    public string ExpiresText => $"保留至 {Item.ExpiresAt.ToLocalTime():yyyy-MM-dd}";

    public double ThumbWidth => LibraryImageViewModel.ComputeAdaptiveThumbFrameSize(
        Math.Max(1, Thumbnail.PixelWidth),
        Math.Max(1, Thumbnail.PixelHeight),
        maxInnerWidth: 176,
        maxInnerHeight: 108,
        frameInset: 4).Width;

    public double ThumbHeight => LibraryImageViewModel.ComputeAdaptiveThumbFrameSize(
        Math.Max(1, Thumbnail.PixelWidth),
        Math.Max(1, Thumbnail.PixelHeight),
        maxInnerWidth: 176,
        maxInnerHeight: 108,
        frameInset: 4).Height;
}
