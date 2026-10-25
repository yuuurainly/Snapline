using System.Windows.Media.Imaging;
using LiangTu.Core;

namespace LiangTu.App.ViewModels;

public sealed record RopeImageViewModel(
    RopeItem Item,
    BitmapSource Thumbnail)
{
    public Guid Id => Item.Image.Id;

    public string DisplayTime => Item.Image.ModifiedAt.ToLocalTime().ToString("MM-dd HH:mm");

    public string Dimensions => $"{Item.Image.PixelWidth} × {Item.Image.PixelHeight}";
}
