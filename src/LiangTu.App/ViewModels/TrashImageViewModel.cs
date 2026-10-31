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
}
