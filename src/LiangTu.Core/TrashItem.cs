namespace LiangTu.Core;

public sealed record TrashItem(
    Guid Id,
    Guid ImageId,
    string TrashPath,
    string OriginalPath,
    string ContentHash,
    DateTimeOffset DeletedAt,
    DateTimeOffset ExpiresAt);
