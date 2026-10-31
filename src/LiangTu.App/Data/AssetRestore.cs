namespace LiangTu.App.Data;

public sealed record AssetRestore(
    Guid ImageId,
    string FilePath,
    DateTimeOffset ModifiedAt);
