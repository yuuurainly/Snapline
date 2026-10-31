using System.Windows.Media.Imaging;
using LiangTu.Core;

namespace LiangTu.App.ViewModels;

public sealed record LibraryImageViewModel(
    LibraryEntry Entry,
    BitmapSource Thumbnail)
{
    public ImageAsset Asset => Entry.Asset;

    public string ModifiedText => Asset.ModifiedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

    public string Dimensions => $"{Asset.PixelWidth} × {Asset.PixelHeight}";

    public string FileName => Path.GetFileName(Asset.FilePath);

    public bool IsOnRope => Entry.IsOnRope;

    public string StatusText => IsOnRope ? "已挂绳子" : "待挂";

    public string SourceText => Asset.SourceType switch
    {
        ImageSourceType.Screenshot => "截图",
        ImageSourceType.Clipboard => "剪贴板",
        _ => "导入",
    };
}
