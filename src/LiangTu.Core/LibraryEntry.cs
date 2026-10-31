namespace LiangTu.Core;

public sealed record LibraryEntry(
    ImageAsset Asset,
    bool IsOnRope,
    int? SortPosition);
