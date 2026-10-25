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

    public double Tilt => Item.SortPosition % 4 switch
    {
        0 => -0.7,
        1 => 0.45,
        2 => 0.8,
        _ => -0.35,
    };
}
