using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LiangTu.App.Data;
using LiangTu.App.Infrastructure;
using LiangTu.App.Services;
using LiangTu.Core;
using Microsoft.Data.Sqlite;

namespace LiangTu.App.Tests;

[TestClass]
public sealed class ImageLibraryServiceTests
{
    [TestMethod]
    public async Task Import_IsDeduplicatedAndRopeOrderPersists()
    {
        await WithLibraryAsync(async (library, imageDirectory) =>
        {
            var image = CreateBitmap(64, 48, Colors.SteelBlue);

            var first = await library.ImportBitmapAsync(image, ImageSourceType.Clipboard);
            var second = await library.ImportBitmapAsync(image, ImageSourceType.Clipboard);

            Assert.AreEqual(first.Id, second.Id);
            Assert.HasCount(1, Directory.GetFiles(imageDirectory, "*.png"));
            Assert.HasCount(1, await library.GetRopeItemsAsync());
        });
    }

    [TestMethod]
    public async Task EditedImage_ReplacesOriginalWithoutNewAssetOrRopeItem()
    {
        await WithLibraryAsync(async (library, imageDirectory) =>
        {
            var original = CreateBitmap(80, 60, Colors.DarkGreen);
            var asset = await library.ImportBitmapAsync(original, ImageSourceType.Screenshot);
            var edited = CreateBitmap(80, 60, Colors.OrangeRed);
            var editedBytes = ImageCodec.EncodePng(edited);

            var updated = await library.SaveEditedImageAsync(asset, editedBytes);

            Assert.AreEqual(asset.Id, updated.Id);
            Assert.AreNotEqual(asset.ContentHash, updated.ContentHash);
            Assert.HasCount(1, Directory.GetFiles(imageDirectory, "*.png"));
            Assert.HasCount(1, await library.GetRopeItemsAsync());
            Assert.AreEqual(updated.ContentHash, (await library.GetAssetAsync(asset.Id))?.ContentHash);
        });
    }

    [TestMethod]
    public async Task RemovingFromRope_KeepsImageInLibrary()
    {
        await WithLibraryAsync(async (library, imageDirectory) =>
        {
            var asset = await library.ImportBitmapAsync(
                CreateBitmap(90, 60, Colors.DarkSlateBlue),
                ImageSourceType.Clipboard);

            await library.RemoveAssetFromRopeAsync(asset.Id);

            Assert.IsEmpty(await library.GetRopeItemsAsync());
            Assert.HasCount(1, await library.GetAssetsAsync());
            Assert.IsTrue(File.Exists(asset.FilePath));
        });
    }

    [TestMethod]
    public async Task LibraryEntries_ReflectBatchMountAndUnmountState()
    {
        await WithLibraryAsync(async (library, _) =>
        {
            var first = await library.ImportBitmapAsync(
                CreateBitmap(60, 40, Colors.DarkCyan),
                ImageSourceType.Clipboard);
            var second = await library.ImportBitmapAsync(
                CreateBitmap(61, 41, Colors.DarkSalmon),
                ImageSourceType.Clipboard);

            await library.UnmountAssetsAsync([first.Id, second.Id]);
            var pending = await library.GetLibraryEntriesAsync();
            Assert.IsTrue(pending.All(entry => !entry.IsOnRope));

            await library.MountAssetsAsync([first.Id, second.Id]);
            var mounted = await library.GetLibraryEntriesAsync();
            Assert.IsTrue(mounted.All(entry => entry.IsOnRope));
            Assert.HasCount(2, await library.GetRopeItemsAsync());
        });
    }

    [TestMethod]
    public async Task DeletingAssets_MovesToTrashAndCanRestoreResource()
    {
        await WithLibraryAsync(async (library, imageDirectory) =>
        {
            var asset = await library.ImportBitmapAsync(
                CreateBitmap(90, 60, Colors.DarkGoldenrod),
                ImageSourceType.FileImport);

            var deletedCount = await library.DeleteAssetsAsync([asset]);

            Assert.AreEqual(1, deletedCount);
            Assert.IsEmpty(await library.GetAssetsAsync());
            Assert.IsEmpty(await library.GetRopeItemsAsync());
            Assert.IsFalse(File.Exists(asset.FilePath));
            var trash = await library.GetTrashItemsAsync();
            Assert.HasCount(1, trash);
            Assert.IsTrue(File.Exists(trash[0].TrashPath));

            var restoredCount = await library.RestoreAssetsAsync([asset.Id]);
            Assert.AreEqual(1, restoredCount);
            var restored = await library.GetAssetAsync(asset.Id);
            Assert.IsNotNull(restored);
            Assert.IsTrue(File.Exists(restored.FilePath));
            Assert.HasCount(1, await library.GetRopeItemsAsync());
            Assert.IsEmpty(await library.GetTrashItemsAsync());
        });
    }

    [TestMethod]
    public async Task PermanentlyDeletingTrashedAsset_RemovesMetadataAndFile()
    {
        await WithLibraryAsync(async (library, _) =>
        {
            var asset = await library.ImportBitmapAsync(
                CreateBitmap(70, 50, Colors.CadetBlue),
                ImageSourceType.Clipboard);
            await library.DeleteAssetsAsync([asset]);
            var trash = await library.GetTrashItemsAsync();

            var count = await library.PermanentlyDeleteAssetsAsync([asset.Id]);

            Assert.AreEqual(1, count);
            Assert.IsFalse(File.Exists(trash.Single().TrashPath));
            Assert.IsEmpty(await library.GetAssetsAsync());
            Assert.IsEmpty(await library.GetTrashItemsAsync());
        });
    }

    [TestMethod]
    public async Task ExpiredTrash_IsPermanentlyPurged()
    {
        await WithLibraryAsync(async (library, imageDirectory) =>
        {
            var asset = await library.ImportBitmapAsync(
                CreateBitmap(67, 47, Colors.MediumSeaGreen),
                ImageSourceType.Clipboard);
            await library.DeleteAssetsAsync([asset]);
            var root = Path.GetDirectoryName(imageDirectory)!;
            var databasePath = Path.Combine(root, "liangtu.db");
            using (var connection = new SqliteConnection($"Data Source={databasePath}"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "UPDATE trash_items SET expires_at = 0;";
                command.ExecuteNonQuery();
            }

            var purged = await library.PurgeExpiredTrashAsync();

            Assert.AreEqual(1, purged);
            Assert.IsEmpty(await library.GetTrashItemsAsync());
            Assert.IsEmpty(await library.GetAssetsAsync());
        });
    }

    [TestMethod]
    public async Task ReimportingTrashedContent_RestoresSameAsset()
    {
        await WithLibraryAsync(async (library, imageDirectory) =>
        {
            var image = CreateBitmap(66, 44, Colors.Olive);
            var asset = await library.ImportBitmapAsync(image, ImageSourceType.Clipboard);
            await library.DeleteAssetsAsync([asset]);

            var restored = await library.ImportBitmapAsync(image, ImageSourceType.Clipboard);

            Assert.AreEqual(asset.Id, restored.Id);
            Assert.AreEqual(asset.FilePath, restored.FilePath);
            Assert.IsTrue(File.Exists(restored.FilePath));
            Assert.HasCount(1, Directory.GetFiles(imageDirectory, "*.png"));
            Assert.HasCount(1, await library.GetRopeItemsAsync());
        });
    }

    [TestMethod]
    public async Task BatchTrashFailure_DoesNotLeavePartialTrashCopies()
    {
        await WithLibraryAsync(async (library, _) =>
        {
            var first = await library.ImportBitmapAsync(
                CreateBitmap(50, 40, Colors.Sienna),
                ImageSourceType.Clipboard);
            var second = await library.ImportBitmapAsync(
                CreateBitmap(51, 41, Colors.Silver),
                ImageSourceType.Clipboard);
            File.Delete(second.FilePath);

            var failed = false;
            try
            {
                await library.DeleteAssetsAsync([first, second]);
            }
            catch (FileNotFoundException)
            {
                failed = true;
            }

            Assert.IsTrue(failed);
            Assert.HasCount(2, await library.GetAssetsAsync());
            Assert.IsEmpty(await library.GetTrashItemsAsync());
            Assert.IsTrue(File.Exists(first.FilePath));
        });
    }

    [TestMethod]
    public async Task BatchRestoreFailure_KeepsAllResourcesInTrash()
    {
        await WithLibraryAsync(async (library, _) =>
        {
            var first = await library.ImportBitmapAsync(
                CreateBitmap(52, 42, Colors.IndianRed),
                ImageSourceType.Clipboard);
            var second = await library.ImportBitmapAsync(
                CreateBitmap(53, 43, Colors.MediumPurple),
                ImageSourceType.Clipboard);
            await library.DeleteAssetsAsync([first, second]);
            var trash = await library.GetTrashItemsAsync();
            File.Delete(trash.Single(item => item.ImageId == second.Id).TrashPath);

            var failed = false;
            try
            {
                await library.RestoreAssetsAsync([first.Id, second.Id]);
            }
            catch (FileNotFoundException)
            {
                failed = true;
            }

            Assert.IsTrue(failed);
            Assert.IsFalse(File.Exists(first.FilePath));
            Assert.IsEmpty(await library.GetAssetsAsync());
            Assert.HasCount(2, await library.GetTrashItemsAsync());
        });
    }

    [TestMethod]
    public async Task InvalidEdit_DoesNotChangeOriginalAsset()
    {
        await WithLibraryAsync(async (library, imageDirectory) =>
        {
            var image = CreateBitmap(48, 32, Colors.SeaGreen);
            var asset = await library.ImportBitmapAsync(image, ImageSourceType.Screenshot);
            var originalBytes = File.ReadAllBytes(asset.FilePath);

            var failed = false;
            try
            {
                await library.SaveEditedImageAsync(asset, [1, 2, 3, 4]);
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException)
            {
                failed = true;
            }

            Assert.IsTrue(failed);
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(asset.FilePath));
            var current = await library.GetAssetAsync(asset.Id);
            Assert.IsNotNull(current);
            Assert.AreEqual(asset.ContentHash, current.ContentHash);
            Assert.IsFalse(File.Exists(Path.Combine(Path.GetDirectoryName(imageDirectory)!, "pending-edit.json")));
        });
    }

    [TestMethod]
    public async Task LockedOriginal_OnEditFailure_PreservesFileAndRecoveryState()
    {
        await WithLibraryAsync(async (library, imageDirectory) =>
        {
            var asset = await library.ImportBitmapAsync(
                CreateBitmap(72, 52, Colors.SlateBlue),
                ImageSourceType.Screenshot);
            var editedBytes = ImageCodec.EncodePng(CreateBitmap(72, 52, Colors.Gold));
            var originalBytes = File.ReadAllBytes(asset.FilePath);
            var failed = false;

            using (new FileStream(
                       asset.FilePath,
                       FileMode.Open,
                       FileAccess.ReadWrite,
                       FileShare.None))
            {
                try
                {
                    await library.SaveEditedImageAsync(asset, editedBytes);
                }
                catch (IOException)
                {
                    failed = true;
                }
            }

            Assert.IsTrue(failed);
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(asset.FilePath));
            Assert.IsFalse(File.Exists(Path.Combine(Path.GetDirectoryName(imageDirectory)!, "pending-edit.json")));
        });
    }

    [TestMethod]
    public void ContentHash_IsStableAcrossRowChunkBoundaries()
    {
        var image = CreateBitmap(41, 301, Colors.Teal);
        var first = ImageCodec.ComputeContentHash(image);
        var second = ImageCodec.ComputeContentHash(image);

        Assert.AreEqual(first, second);
    }

    [TestMethod]
    public void PinWindow_ComputeTightWindowSize_PreservesWideLandscapeAspectWithoutDeadWhitespace()
    {
        var (windowWidth, windowHeight) = LiangTu.App.Windows.PinWindow.ComputeTightWindowSize(1200, 300);
        var photoWidth = windowWidth - LiangTu.App.Windows.PinWindow.FrameChromeSize;
        var photoHeight = windowHeight - LiangTu.App.Windows.PinWindow.FrameChromeSize;

        Assert.IsTrue(photoWidth > 0 && photoHeight > 0);
        Assert.AreEqual(4.0, photoWidth / photoHeight, 0.08);
    }

    [TestMethod]
    public void RopeCard_ComputeAdaptiveFrameSize_MatchesLandscapePortraitAndSquareRatios()
    {
        var inset2 = LiangTu.App.ViewModels.RopeImageViewModel.PaperFrameInset * 2;

        var (wideW, wideH) = LiangTu.App.ViewModels.RopeImageViewModel.ComputeAdaptiveFrameSize(1600, 900);
        Assert.AreEqual(86d, wideH, 0.01);
        Assert.AreEqual(145d, wideW, 1.0);
        Assert.AreEqual(16d / 9d, (wideW - inset2) / (wideH - inset2), 0.04);

        var (tallW, tallH) = LiangTu.App.ViewModels.RopeImageViewModel.ComputeAdaptiveFrameSize(600, 1200);
        Assert.AreEqual(0.5d, (tallW - inset2) / (tallH - inset2), 0.04);

        var (sqW, sqH) = LiangTu.App.ViewModels.RopeImageViewModel.ComputeAdaptiveFrameSize(400, 400);
        Assert.AreEqual(86d, sqW, 0.01);
        Assert.AreEqual(86d, sqH, 0.01);
        Assert.AreEqual(1.0d, (sqW - inset2) / (sqH - inset2), 0.02);
    }

    [TestMethod]
    public void LibraryAndTrashWindows_InitializeXamlStylesWithoutException()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), $"LiangTuWindowXamlTests_{Guid.NewGuid():N}");
            var imageDirectory = Path.Combine(root, "images");
            var thumbnailDirectory = Path.Combine(root, "thumbnails");
            Directory.CreateDirectory(imageDirectory);

            try
            {
                if (System.Windows.Application.Current is null)
                {
                    var app = new LiangTu.App.App();
                    app.InitializeComponent();
                }

                var appPaths = new AppPaths(root);
                appPaths.EnsureDirectories();
                var settingsService = new SettingsService(appPaths);
                var settings = new TestSettingsAccessor(imageDirectory);
                var repository = new ImageRepository(Path.Combine(root, "liangtu.db"));
                var library = new ImageLibraryService(
                    settings,
                    repository,
                    new ThumbnailService(thumbnailDirectory),
                    appPaths);
                library.InitializeAsync().GetAwaiter().GetResult();
                var clipboard = new ClipboardService();
                var sampleBitmap = CreateBitmap(120, 80, Colors.CornflowerBlue);

                foreach (var theme in new[] { ThemeService.Glass, ThemeService.Paper, ThemeService.Dusk })
                {
                    ThemeService.Apply(theme);

                    var settingsWindow = new LiangTu.App.Windows.SettingsWindow(settingsService);
                    settingsWindow.Close();

                    var libraryWindow = new LiangTu.App.Windows.LibraryWindow(library, clipboard);
                    libraryWindow.Close();

                    var trashWindow = new LiangTu.App.Windows.TrashWindow(library);
                    trashWindow.Close();

                    var previewWindow = new LiangTu.App.Windows.PreviewWindow("sample.png", "120 × 80", sampleBitmap);
                    previewWindow.Close();

                    var trayMenu = new LiangTu.App.Windows.TrayMenuWindow();
                    trayMenu.ConfigureState(true, true, false, "Alt+S", "F1", "F3");
                    trayMenu.Close();
                }

                var (thumbW, thumbH) = LiangTu.App.ViewModels.LibraryImageViewModel.ComputeAdaptiveThumbFrameSize(1600, 900);
                Assert.AreEqual(16d / 9d, (thumbW - 8) / (thumbH - 8), 0.04);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                SqliteConnection.ClearAllPools();
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.IsNull(failure, failure?.ToString());
    }

    [TestMethod]
    public async Task BatchRestoreToLibraryOnly_RestoresFilesWithoutMountingOntoRope()
    {
        await WithLibraryAsync(async (library, _) =>
        {
            var first = await library.ImportBitmapAsync(CreateBitmap(60, 40, Colors.Teal), ImageSourceType.Screenshot);
            var second = await library.ImportBitmapAsync(CreateBitmap(60, 50, Colors.Peru), ImageSourceType.Screenshot);
            await library.DeleteAssetsAsync([first, second]);
            Assert.HasCount(2, await library.GetTrashItemsAsync());

            var restored = await library.RestoreAssetsAsync([first.Id, second.Id], unmountedToLibraryOnly: true);

            Assert.AreEqual(2, restored);
            Assert.IsEmpty(await library.GetTrashItemsAsync());
            Assert.IsEmpty(await library.GetRopeItemsAsync());
            var entries = await library.GetLibraryEntriesAsync();
            Assert.HasCount(2, entries);
            Assert.IsTrue(entries.All(e => !e.IsOnRope));
        });
    }

    [TestMethod]
    public async Task IntegrityCheck_FlagsMissingFiles_AndDropsOrphanedRopeRows()
    {
        await WithLibraryAsync(async (library, imageDirectory) =>
        {
            var missing = await library.ImportBitmapAsync(
                CreateBitmap(52, 42, Colors.Goldenrod),
                ImageSourceType.Clipboard);
            await library.ImportBitmapAsync(
                CreateBitmap(53, 43, Colors.CadetBlue),
                ImageSourceType.Clipboard);
            File.Delete(missing.FilePath);

            var databasePath = Path.Combine(Path.GetDirectoryName(imageDirectory)!, "liangtu.db");
            await using (var connection = new SqliteConnection($"Data Source={databasePath};Foreign Keys=False"))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText =
                    "INSERT INTO rope_items (id, image_id, sort_position, added_at) VALUES ($id, $imageId, 99, 0);";
                command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
                command.Parameters.AddWithValue("$imageId", Guid.NewGuid().ToString("D"));
                await command.ExecuteNonQueryAsync();
            }

            var report = await library.VerifyIntegrityAsync();

            Assert.IsTrue(report.HasIssues);
            Assert.AreEqual(1, report.MissingFileCount);
            Assert.AreEqual(1, report.OrphanedRopeItemsRemoved);
            Assert.HasCount(2, await library.GetRopeItemsAsync());
        });
    }

    [TestMethod]
    public async Task IntegrityCheck_IsCleanAfterNormalImport()
    {
        await WithLibraryAsync(async (library, _) =>
        {
            await library.ImportBitmapAsync(
                CreateBitmap(44, 33, Colors.SeaGreen),
                ImageSourceType.Screenshot);

            var report = await library.VerifyIntegrityAsync();

            Assert.IsFalse(report.HasIssues);
        });
    }

    [TestMethod]
    public async Task Detach_BasketUnmount_AndTrashDelete_AreStrictlyIsolated()
    {
        await WithLibraryAsync(async (library, _) =>
        {
            var first = await library.ImportBitmapAsync(CreateBitmap(50, 40, Colors.Coral), ImageSourceType.Screenshot);
            var second = await library.ImportBitmapAsync(CreateBitmap(52, 40, Colors.CornflowerBlue), ImageSourceType.Screenshot);
            var third = await library.ImportBitmapAsync(CreateBitmap(54, 40, Colors.SeaGreen), ImageSourceType.Screenshot);

            var initialRope = await library.GetRopeItemsAsync();
            var secondSlotId = initialRope[1].Id;
            var pinId = Guid.NewGuid();

            // 1. 桌面取下：不从 rope_items 删除，仍视为挂载位保留，不进入待挂篮子，也不进回收站
            Assert.IsTrue(await library.DetachFromRopeAsync(second.Id, pinId));
            var afterDetach = await library.GetRopeItemsAsync();
            Assert.HasCount(3, afterDetach);
            Assert.IsTrue(afterDetach[1].IsDetached);
            Assert.AreEqual(secondSlotId, afterDetach[1].Id);
            var entriesAfterDetach = await library.GetLibraryEntriesAsync();
            Assert.IsTrue(entriesAfterDetach.Single(e => e.Asset.Id == second.Id).IsOnRope);
            Assert.IsEmpty(await library.GetTrashItemsAsync());

            // 2. 取下期间将第一张放入收纳篮（待挂），第三张移入回收站
            await library.UnmountAssetsAsync([first.Id]);
            await library.DeleteAssetsAsync([third]);

            // 3. 原位返回：second 仍在原 ropeItemId，不产生重复，first 在待挂篮子，third 在回收站
            Assert.IsTrue(await library.ReattachToRopeAsync(second.Id));
            var afterReturn = await library.GetRopeItemsAsync();
            Assert.HasCount(1, afterReturn);
            Assert.AreEqual(secondSlotId, afterReturn[0].Id);
            Assert.IsFalse(afterReturn[0].IsDetached);

            var entriesAfterReturn = await library.GetLibraryEntriesAsync();
            Assert.HasCount(2, entriesAfterReturn);
            Assert.IsFalse(entriesAfterReturn.Single(e => e.Asset.Id == first.Id).IsOnRope);
            Assert.IsTrue(entriesAfterReturn.Single(e => e.Asset.Id == second.Id).IsOnRope);
            Assert.HasCount(1, await library.GetTrashItemsAsync());
        });
    }

    private static async Task WithLibraryAsync(
        Func<ImageLibraryService, string, Task> test)
    {
        var root = Path.Combine(Path.GetTempPath(), "LiangTu.Tests", Guid.NewGuid().ToString("N"));
        var imageDirectory = Path.Combine(root, "images");
        var thumbnailDirectory = Path.Combine(root, "thumbnails");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(imageDirectory);
        try
        {
            var settings = new TestSettingsAccessor(imageDirectory);
            var repository = new ImageRepository(Path.Combine(root, "liangtu.db"));
            var library = new ImageLibraryService(
                settings,
                repository,
                new ThumbnailService(thumbnailDirectory),
                new AppPaths(root));
            await library.InitializeAsync();
            await test(library, imageDirectory);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    private static BitmapSource CreateBitmap(int width, int height, Color color)
    {
        var stride = width * 4;
        var pixels = new byte[stride * height];
        for (var index = 0; index < pixels.Length; index += 4)
        {
            pixels[index] = color.B;
            pixels[index + 1] = color.G;
            pixels[index + 2] = color.R;
            pixels[index + 3] = 255;
        }

        var image = BitmapSource.Create(
            width,
            height,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            pixels,
            stride);
        image.Freeze();
        return image;
    }

    private sealed class TestSettingsAccessor(string imageDirectory) : AppSettingsAccessor
    {
        public AppSettings Current { get; } = new() { ScreenshotsDirectory = imageDirectory };
    }
}
