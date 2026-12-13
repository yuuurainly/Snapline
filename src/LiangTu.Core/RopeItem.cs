namespace LiangTu.Core;

public sealed record RopeItem(
    Guid Id,
    ImageAsset Image,
    int SortPosition,
    DateTimeOffset AddedAt,
    Guid? DetachedPinId = null)
{
    public bool IsDetached => DetachedPinId.HasValue;
}
