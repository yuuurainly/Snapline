namespace LiangTu.App.Services;

public sealed record LibraryIntegrityReport(int MissingFileCount, int OrphanedRopeItemsRemoved)
{
    public bool HasIssues => MissingFileCount > 0 || OrphanedRopeItemsRemoved > 0;
}
