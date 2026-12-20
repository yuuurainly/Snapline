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

    public double ThumbWidth => CalculateThumbFrameSize().Width;

    public double ThumbHeight => CalculateThumbFrameSize().Height;

    public static (double Width, double Height) ComputeAdaptiveThumbFrameSize(
        int pixelWidth,
        int pixelHeight,
        double maxInnerWidth = 170,
        double maxInnerHeight = 102,
        double frameInset = 4)
    {
        var pw = Math.Max(1, pixelWidth);
        var ph = Math.Max(1, pixelHeight);
        var scale = Math.Min(maxInnerWidth / pw, maxInnerHeight / ph);
        var innerW = Math.Max(28, Math.Round(pw * scale));
        var innerH = Math.Max(28, Math.Round(ph * scale));
        var inset2 = frameInset * 2;
        return (innerW + inset2, innerH + inset2);
    }

    private (double Width, double Height) CalculateThumbFrameSize()
    {
        var pw = Asset.PixelWidth > 0 ? Asset.PixelWidth : Math.Max(1, Thumbnail.PixelWidth);
        var ph = Asset.PixelHeight > 0 ? Asset.PixelHeight : Math.Max(1, Thumbnail.PixelHeight);
        return ComputeAdaptiveThumbFrameSize(pw, ph);
    }
}
