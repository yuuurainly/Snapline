using System.Text.Json;
using System.Windows.Media.Imaging;
using LiangTu.App.Data;
using LiangTu.App.Infrastructure;
using LiangTu.Core;

namespace LiangTu.App.Services;

public sealed class ImageLibraryService
{
    private readonly AppSettingsAccessor _settings;
    private readonly ImageRepository _repository;
    private readonly ThumbnailService _thumbnails;
    private readonly AppPaths _paths;
    private readonly string? _migrationBackupPath;
    private readonly SemaphoreSlim _importGate = new(1, 1);
    private static readonly TimeSpan TrashRetention = TimeSpan.FromDays(30);

    public ImageLibraryService(
        AppSettingsAccessor settings,
        ImageRepository repository,
        ThumbnailService thumbnails,
        AppPaths paths,
        string? migrationBackupPath = null)
    {
        _settings = settings;
        _repository = repository;
        _thumbnails = thumbnails;
        _paths = paths;
        _migrationBackupPath = migrationBackupPath;
    }

    public event EventHandler? RopeChanged;

    public event EventHandler<ImageAsset>? AssetUpdated;

    public event EventHandler<ImageAsset>? AssetTrashed;

    public event EventHandler<ImageAsset>? AssetRestored;

    public event EventHandler<ImageAsset>? AssetDeleted;

    public event EventHandler<string>? Warning;

    public Task InitializeAsync()
    {
        return Task.Run(() => _repository.Initialize(_migrationBackupPath));
    }

    public Task<IReadOnlyList<RopeItem>> GetRopeItemsAsync()
    {
        return Task.Run(_repository.GetRopeItems);
    }

    public Task<IReadOnlyList<ImageAsset>> GetAssetsAsync()
    {
        return Task.Run(_repository.GetAssets);
    }

    public Task<IReadOnlyList<LibraryEntry>> GetLibraryEntriesAsync()
    {
        return Task.Run(_repository.GetLibraryEntries);
    }

    public Task<ImageAsset?> GetAssetAsync(Guid id)
    {
        return Task.Run(() => _repository.GetAsset(id));
    }

    public Task<ImageAsset?> FindMatchingAssetAsync(BitmapSource image)
    {
        if (image.CanFreeze)
        {
            image.Freeze();
        }

        return Task.Run(() =>
        {
            var hash = ImageCodec.ComputeContentHash(image);
            return _repository.FindByHash(hash);
        });
    }

    public Task<BitmapSource> GetThumbnailAsync(ImageAsset asset)
    {
        return _thumbnails.GetThumbnailAsync(asset);
    }

    public Task<BitmapSource> LoadFullImageAsync(ImageAsset asset)
    {
        return Task.Run(() => ImageCodec.Load(asset.FilePath));
    }

    public Task<BitmapSource> LoadPreviewImageAsync(ImageAsset asset, int decodePixelWidth = 960)
    {
        return Task.Run(() => ImageCodec.Load(asset.FilePath, decodePixelWidth));
    }

    public async Task<ImageAsset> ImportBitmapAsync(BitmapSource image, ImageSourceType sourceType)
    {
        if (image.CanFreeze)
        {
            image.Freeze();
        }

        await _importGate.WaitAsync();
        try
        {
            var asset = await Task.Run(() => ImportCore(image, sourceType));
            RopeChanged?.Invoke(this, EventArgs.Empty);
            return asset;
        }
        finally
        {
            _importGate.Release();
        }
    }

    public Task<ImageAsset> ImportFileAsync(string filePath)
    {
        return ImportFileCoreAsync(filePath);
    }

    public async Task MoveRopeItemAsync(Guid ropeItemId, int targetIndex)
    {
        var items = await GetRopeItemsAsync();
        var list = items.ToList();
        var sourceIndex = list.FindIndex(item => item.Id == ropeItemId);
        if (sourceIndex < 0)
        {
            return;
        }

        targetIndex = Math.Clamp(targetIndex, 0, list.Count - 1);
        if (sourceIndex == targetIndex)
        {
            return;
        }

        var item = list[sourceIndex];
        list.RemoveAt(sourceIndex);
        list.Insert(targetIndex, item);
        await Task.Run(() => _repository.SetRopeOrder(list.Select(entry => entry.Id).ToList()));
        RopeChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task RemoveFromRopeAsync(Guid ropeItemId)
    {
        await Task.Run(() => _repository.RemoveFromRope(ropeItemId));
        RopeChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task RemoveAssetFromRopeAsync(Guid imageId)
    {
        return UnmountAssetsAsync([imageId]);
    }

    public async Task<int> DeleteAssetsAsync(IReadOnlyCollection<ImageAsset> assets)
    {
        if (assets.Count == 0)
        {
            return 0;
        }

        await _importGate.WaitAsync();
        try
        {
            var prepared = await Task.Run(() =>
            {
                var pending = new List<(ImageAsset Asset, TrashItem Item)>();
                try
                {
                    foreach (var asset in assets)
                    {
                        if (_repository.GetTrashItem(asset.Id) is not null)
                        {
                            continue;
                        }

                        pending.Add((asset, PrepareTrashItem(asset)));
                    }

                    _repository.MoveAssetsToTrash(pending.Select(entry => entry.Item).ToList());
                    return pending;
                }
                catch
                {
                    foreach (var entry in pending)
                    {
                        TryDelete(entry.Item.TrashPath);
                    }

                    throw;
                }
            });

            foreach (var entry in prepared)
            {
                _thumbnails.DeleteCachedThumbnails(entry.Asset.Id);
                try
                {
                    if (File.Exists(entry.Asset.FilePath))
                    {
                        File.Delete(entry.Asset.FilePath);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Warning?.Invoke(
                        this,
                        $"图片已安全移入回收站，但原位置文件未能清理：{Path.GetFileName(entry.Asset.FilePath)}");
                }

                AssetTrashed?.Invoke(this, entry.Asset);
            }

            RopeChanged?.Invoke(this, EventArgs.Empty);
            return prepared.Count;
        }
        finally
        {
            _importGate.Release();
        }
    }

    public Task<IReadOnlyList<TrashItem>> GetTrashItemsAsync()
    {
        return Task.Run(_repository.GetTrashItems);
    }

    public async Task<int> PurgeExpiredTrashAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var expired = (await GetTrashItemsAsync())
            .Where(item => item.ExpiresAt <= now)
            .Select(item => item.ImageId)
            .ToList();
        return expired.Count == 0
            ? 0
            : await PermanentlyDeleteAssetsAsync(expired);
    }

    public async Task<int> RestoreAssetsAsync(IReadOnlyCollection<Guid> imageIds, bool unmountedToLibraryOnly = false)
    {
        if (imageIds.Count == 0)
        {
            return 0;
        }

        await _importGate.WaitAsync();
        try
        {
            var distinctIds = imageIds.Distinct().ToList();
            var prepared = await Task.Run(() =>
            {
                var restores = new List<PreparedRestore>();
                try
                {
                    foreach (var imageId in distinctIds)
                    {
                        var trash = _repository.GetTrashItem(imageId)
                                    ?? throw new InvalidOperationException("图片不在回收站中。");
                        restores.Add(PrepareRestore(trash));
                    }

                    _repository.RestoreAssets(restores.Select(entry => entry.Restore).ToList());
                    if (unmountedToLibraryOnly)
                    {
                        _repository.RemoveAssetsFromRope(distinctIds);
                    }

                    return restores;
                }
                catch
                {
                    foreach (var entry in restores.Where(entry => entry.CreatedFile))
                    {
                        TryDelete(entry.Restore.FilePath);
                    }

                    throw;
                }
            });

            var restoredAssets = new List<ImageAsset>(prepared.Count);
            foreach (var entry in prepared)
            {
                TryDelete(entry.Trash.TrashPath);
                _thumbnails.DeleteCachedThumbnails(entry.Trash.ImageId);
                var asset = await GetAssetAsync(entry.Trash.ImageId);
                if (asset is not null)
                {
                    restoredAssets.Add(asset);
                    AssetRestored?.Invoke(this, asset);
                }
            }

            RopeChanged?.Invoke(this, EventArgs.Empty);
            return restoredAssets.Count;
        }
        finally
        {
            _importGate.Release();
        }
    }

    public async Task<int> PermanentlyDeleteAssetsAsync(IReadOnlyCollection<Guid> imageIds)
    {
        if (imageIds.Count == 0)
        {
            return 0;
        }

        await _importGate.WaitAsync();
        try
        {
            var trashItems = await Task.Run(() =>
                imageIds.Distinct()
                    .Select(_repository.GetTrashItem)
                    .Where(item => item is not null)
                    .Cast<TrashItem>()
                    .ToList());
            if (trashItems.Count == 0)
            {
                return 0;
            }

            var assets = trashItems
                .Select(item => _repository.GetAssetIncludingTrashed(item.ImageId))
                .Where(asset => asset is not null)
                .Cast<ImageAsset>()
                .ToList();
            await Task.Run(() =>
                _repository.PermanentlyDeleteAssets(trashItems.Select(item => item.ImageId).ToList()));
            foreach (var item in trashItems)
            {
                TryDelete(item.TrashPath);
                _thumbnails.DeleteCachedThumbnails(item.ImageId);
            }

            foreach (var asset in assets)
            {
                AssetDeleted?.Invoke(this, asset);
            }

            RopeChanged?.Invoke(this, EventArgs.Empty);
            return trashItems.Count;
        }
        finally
        {
            _importGate.Release();
        }
    }

    public Task PromoteToRopeAsync(ImageAsset asset)
    {
        return MountAssetsAsync([asset.Id]);
    }

    public async Task<int> MountAssetsAsync(IReadOnlyCollection<Guid> imageIds)
    {
        if (imageIds.Count == 0)
        {
            return 0;
        }

        await _importGate.WaitAsync();
        try
        {
            await Task.Run(() => _repository.PromoteAssetsToRope(imageIds.Distinct().ToList()));
            RopeChanged?.Invoke(this, EventArgs.Empty);
            return imageIds.Distinct().Count();
        }
        finally
        {
            _importGate.Release();
        }
    }

    public async Task<bool> DetachFromRopeAsync(Guid imageId, Guid pinId)
    {
        await _importGate.WaitAsync();
        try
        {
            var detached = await Task.Run(() => _repository.DetachRopeItem(imageId, pinId));
            if (detached)
            {
                RopeChanged?.Invoke(this, EventArgs.Empty);
            }

            return detached;
        }
        finally
        {
            _importGate.Release();
        }
    }

    public async Task<bool> ReattachToRopeAsync(Guid imageId)
    {
        await _importGate.WaitAsync();
        try
        {
            var reattached = await Task.Run(() => _repository.ReattachRopeItem(imageId));
            if (reattached)
            {
                RopeChanged?.Invoke(this, EventArgs.Empty);
            }

            return reattached;
        }
        finally
        {
            _importGate.Release();
        }
    }

    public async Task<int> UnmountAssetsAsync(IReadOnlyCollection<Guid> imageIds)
    {
        if (imageIds.Count == 0)
        {
            return 0;
        }

        await _importGate.WaitAsync();
        try
        {
            await Task.Run(() => _repository.RemoveAssetsFromRope(imageIds.Distinct().ToList()));
            RopeChanged?.Invoke(this, EventArgs.Empty);
            return imageIds.Distinct().Count();
        }
        finally
        {
            _importGate.Release();
        }
    }

    public async Task<ImageAsset> SaveEditedImageAsync(ImageAsset asset, byte[] pngBytes)
    {
        var result = await Task.Run(() => SaveEditedImageCore(asset, pngBytes));
        AssetUpdated?.Invoke(this, result);
        RopeChanged?.Invoke(this, EventArgs.Empty);
        return result;
    }

    public Task RecoverPendingEditAsync()
    {
        return Task.Run(RecoverPendingEdit);
    }
    public async Task<LibraryIntegrityReport> VerifyIntegrityAsync()
    {
        var (report, clearedDetachments) = await Task.Run(() =>
        {
            var assets = _repository.GetAssets();
            var missingFileCount = assets.Count(asset => !File.Exists(asset.FilePath));
            var removedOrphanedItems = _repository.RemoveOrphanedRopeItems();
            var cleared = _repository.ClearDanglingDetachments();
            return (new LibraryIntegrityReport(missingFileCount, removedOrphanedItems), cleared);
        });

        if (report.OrphanedRopeItemsRemoved > 0 || clearedDetachments > 0)
        {
            RopeChanged?.Invoke(this, EventArgs.Empty);
        }

        return report;
    }


    public Task<int> PruneMissingAssetsAsync() => Task.Run(() =>
    {
        var removed = _repository.RemoveMissingAssets();
        if (removed > 0)
        {
            RopeChanged?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    });

    private ImageAsset ImportCore(BitmapSource image, ImageSourceType sourceType)
    {
        var contentHash = ImageCodec.ComputeContentHash(image);
        var existing = _repository.FindByHash(contentHash);
        if (existing is not null)
        {
            if (!File.Exists(existing.FilePath))
            {
                WriteNewImageFile(existing.FilePath, ImageCodec.EncodePng(image));
            }

            _repository.PromoteToRope(existing.Id);
            return existing;
        }

        var trashed = _repository.FindTrashByHash(contentHash);
        if (trashed is not null)
        {
            var prepared = PrepareRestore(trashed);
            try
            {
                _repository.RestoreAssets([prepared.Restore]);
            }
            catch
            {
                if (prepared.CreatedFile)
                {
                    TryDelete(prepared.Restore.FilePath);
                }

                throw;
            }

            TryDelete(trashed.TrashPath);
            _thumbnails.DeleteCachedThumbnails(trashed.ImageId);
            var restored = _repository.GetAsset(trashed.ImageId)
                           ?? throw new InvalidOperationException("回收站图片恢复失败。");
            _repository.PromoteToRope(restored.Id);
            AssetRestored?.Invoke(this, restored);
            return restored;
        }

        var directory = _settings.Current.ScreenshotsDirectory;
        Directory.CreateDirectory(directory);
        var filePath = Path.Combine(
            directory,
            $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.png");
        var pngBytes = ImageCodec.EncodePng(image);
        WriteNewImageFile(filePath, pngBytes);

        var now = DateTimeOffset.UtcNow;
        var asset = new ImageAsset(
            Guid.NewGuid(),
            filePath,
            contentHash,
            now,
            now,
            image.PixelWidth,
            image.PixelHeight,
            sourceType,
            IsManaged: true);

        try
        {
            _repository.InsertAsset(asset);
            _repository.PromoteToRope(asset.Id);
            return asset;
        }
        catch
        {
            TryDelete(filePath);
            throw;
        }
    }

    private async Task<ImageAsset> ImportFileCoreAsync(string filePath)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("图片文件不存在。", filePath);
        }

        var image = await Task.Run(() => ImageCodec.Load(filePath));
        return await ImportBitmapAsync(image, ImageSourceType.FileImport);
    }

    private ImageAsset SaveEditedImageCore(ImageAsset asset, byte[] pngBytes)
    {
        var editedImage = ImageCodec.LoadBytes(pngBytes);
        var newHash = ImageCodec.ComputeContentHash(editedImage);
        var targetPath = asset.FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        var temporaryPath = Path.Combine(
            Path.GetDirectoryName(targetPath)!,
            $".{Path.GetFileNameWithoutExtension(targetPath)}.{Guid.NewGuid():N}.tmp");
        File.WriteAllBytes(temporaryPath, pngBytes);
        var fileReplaced = false;

        try
        {
            var verified = ImageCodec.Load(temporaryPath);
            var verifiedHash = ImageCodec.ComputeContentHash(verified);
            if (!string.Equals(verifiedHash, newHash, StringComparison.Ordinal))
            {
                throw new InvalidDataException("编辑结果校验失败。");
            }

            WriteRecoveryJournal(new EditRecoveryJournal(
                asset.Id,
                targetPath,
                temporaryPath,
                asset.ContentHash,
                newHash,
                editedImage.PixelWidth,
                editedImage.PixelHeight));

            if (File.Exists(targetPath))
            {
                File.Replace(temporaryPath, targetPath, null);
            }
            else
            {
                File.Move(temporaryPath, targetPath);
            }
            fileReplaced = true;

            var modifiedAt = DateTimeOffset.UtcNow;
            _repository.UpdateAssetContent(
                asset.Id,
                newHash,
                modifiedAt,
                editedImage.PixelWidth,
                editedImage.PixelHeight);
            DeleteRecoveryJournal();

            return asset with
            {
                ContentHash = newHash,
                ModifiedAt = modifiedAt,
                PixelWidth = editedImage.PixelWidth,
                PixelHeight = editedImage.PixelHeight,
            };
        }
        catch
        {
            TryDelete(temporaryPath);
            if (!fileReplaced)
            {
                DeleteRecoveryJournal();
            }

            throw;
        }
    }

    private void RecoverPendingEdit()
    {
        if (!File.Exists(_paths.RecoveryPath))
        {
            return;
        }

        EditRecoveryJournal? journal;
        try
        {
            journal = JsonSerializer.Deserialize<EditRecoveryJournal>(File.ReadAllText(_paths.RecoveryPath));
        }
        catch (JsonException)
        {
            return;
        }

        if (journal is null || !File.Exists(journal.TargetPath))
        {
            return;
        }

        var recovery = journal;
        var currentImage = ImageCodec.Load(recovery.TargetPath);
        var currentHash = ImageCodec.ComputeContentHash(currentImage);
        if (string.Equals(currentHash, recovery.NewHash, StringComparison.Ordinal))
        {
            _repository.UpdateAssetContent(
                recovery.AssetId,
                recovery.NewHash,
                DateTimeOffset.UtcNow,
                recovery.NewPixelWidth,
                recovery.NewPixelHeight);
            var recovered = _repository.GetAsset(recovery.AssetId);
            if (recovered is not null)
            {
                AssetUpdated?.Invoke(this, recovered);
            }

            DeleteRecoveryJournal();
        }
        else if (string.Equals(currentHash, recovery.OldHash, StringComparison.Ordinal))
        {
            DeleteRecoveryJournal();
        }

        TryDelete(recovery.TemporaryPath);
    }

    private void WriteRecoveryJournal(EditRecoveryJournal journal)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.RecoveryPath)!);
        var temporaryPath = _paths.RecoveryPath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(journal, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporaryPath, _paths.RecoveryPath, overwrite: true);
    }

    private void DeleteRecoveryJournal()
    {
        if (File.Exists(_paths.RecoveryPath))
        {
            File.Delete(_paths.RecoveryPath);
        }
    }

    private TrashItem PrepareTrashItem(ImageAsset asset)
    {
        if (!asset.IsManaged)
        {
            throw new InvalidOperationException("外部引用图片不能直接移入晾图回收站。");
        }

        if (!File.Exists(asset.FilePath))
        {
            throw new FileNotFoundException("图片文件不存在，无法移入回收站。", asset.FilePath);
        }

        Directory.CreateDirectory(_paths.TrashDirectory);
        var extension = Path.GetExtension(asset.FilePath);
        var trashPath = Path.Combine(
            _paths.TrashDirectory,
            $"{asset.Id:N}-{Guid.NewGuid():N}{extension}");
        var temporaryPath = Path.Combine(
            _paths.TrashDirectory,
            $".{asset.Id:N}-{Guid.NewGuid():N}.tmp");
        try
        {
            File.Copy(asset.FilePath, temporaryPath);
            var verified = ImageCodec.Load(temporaryPath);
            var copiedHash = ImageCodec.ComputeContentHash(verified);
            if (!string.Equals(copiedHash, asset.ContentHash, StringComparison.Ordinal))
            {
                throw new InvalidDataException("图片移入回收站前的完整性校验失败。");
            }

            File.Move(temporaryPath, trashPath);
            var now = DateTimeOffset.UtcNow;
            return new TrashItem(
                Guid.NewGuid(),
                asset.Id,
                trashPath,
                asset.FilePath,
                asset.ContentHash,
                now,
                now + TrashRetention);
        }
        catch
        {
            TryDelete(temporaryPath);
            TryDelete(trashPath);
            throw;
        }
    }

    private PreparedRestore PrepareRestore(TrashItem trash)
    {
        if (!File.Exists(trash.TrashPath))
        {
            throw new FileNotFoundException("回收站中的图片文件不存在。", trash.TrashPath);
        }

        var content = ImageCodec.Load(trash.TrashPath);
        var hash = ImageCodec.ComputeContentHash(content);
        if (!string.Equals(hash, trash.ContentHash, StringComparison.Ordinal))
        {
            throw new InvalidDataException("回收站图片的完整性校验失败。");
        }

        var destination = trash.OriginalPath;
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var existingMatches = false;
        if (File.Exists(destination))
        {
            var existing = ImageCodec.Load(destination);
            existingMatches = string.Equals(
                ImageCodec.ComputeContentHash(existing),
                trash.ContentHash,
                StringComparison.Ordinal);
            if (!existingMatches)
            {
                destination = BuildRestorePath(destination);
            }
        }

        var temporaryPath = destination + $".{Guid.NewGuid():N}.restore.tmp";
        try
        {
            if (!existingMatches)
            {
                File.Copy(trash.TrashPath, temporaryPath);
                var verified = ImageCodec.Load(temporaryPath);
                var copiedHash = ImageCodec.ComputeContentHash(verified);
                if (!string.Equals(copiedHash, trash.ContentHash, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("回收站图片恢复校验失败。");
                }

                File.Move(temporaryPath, destination);
            }

            return new PreparedRestore(
                trash,
                new AssetRestore(trash.ImageId, destination, DateTimeOffset.UtcNow),
                CreatedFile: !existingMatches);
        }
        catch
        {
            TryDelete(temporaryPath);
            throw;
        }
    }

    private static string BuildRestorePath(string originalPath)
    {
        var directory = Path.GetDirectoryName(originalPath)!;
        var name = Path.GetFileNameWithoutExtension(originalPath);
        var extension = Path.GetExtension(originalPath);
        return Path.Combine(
            directory,
            $"{name}-restored-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}{extension}");
    }

    private static void WriteNewImageFile(string filePath, byte[] pngBytes)
    {
        var temporaryPath = filePath + $".{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(temporaryPath, pngBytes);
        try
        {
            var verified = ImageCodec.Load(temporaryPath);
            _ = ImageCodec.ComputeContentHash(verified);
            File.Move(temporaryPath, filePath);
        }
        catch
        {
            TryDelete(temporaryPath);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed record EditRecoveryJournal(
        Guid AssetId,
        string TargetPath,
        string TemporaryPath,
        string OldHash,
        string NewHash,
        int NewPixelWidth,
        int NewPixelHeight);

    private sealed record PreparedRestore(
        TrashItem Trash,
        AssetRestore Restore,
        bool CreatedFile);
}

public interface AppSettingsAccessor
{
    AppSettings Current { get; }
}
