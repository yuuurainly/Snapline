using System.IO;
using System.Text.Json;
using LiangTu.App.Data;
using LiangTu.App.Infrastructure;
using Microsoft.Data.Sqlite;

namespace LiangTu.App.Tests;

[TestClass]
public sealed class DatabaseMigrationBackupServiceTests
{
    [TestMethod]
    public void EnsureBackup_CopiesOlderDatabaseAndUserFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "LiangTu.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var paths = new AppPaths(root);
            paths.EnsureDirectories();
            CreateVersionTwoDatabase(paths.DatabasePath);
            File.WriteAllText(paths.SettingsPath, "{\"AutoCollect\":true}");

            var result = new DatabaseMigrationBackupService(paths)
                .EnsureBackup(ImageRepository.CurrentSchemaVersion);

            Assert.AreEqual(2, result.SourceVersion);
            Assert.IsNotNull(result.BackupDirectory);
            Assert.IsTrue(Directory.Exists(result.BackupDirectory));
            Assert.IsTrue(File.Exists(Path.Combine(result.BackupDirectory, "liangtu.db")));
            Assert.IsTrue(File.Exists(Path.Combine(result.BackupDirectory, "settings.json")));
            Assert.IsTrue(File.Exists(Path.Combine(result.BackupDirectory, "manifest.json")));

            using var manifest = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(result.BackupDirectory, "manifest.json")));
            Assert.AreEqual(
                2,
                manifest.RootElement.GetProperty("source_schema").GetInt32());
            Assert.AreEqual(
                3,
                manifest.RootElement.GetProperty("target_schema").GetInt32());

            using var connection = new SqliteConnection($"Data Source={paths.DatabasePath}");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM image_assets;";
            Assert.AreEqual(1L, Convert.ToInt64(command.ExecuteScalar()));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void EnsureBackup_SkipsCurrentSchema()
    {
        var root = Path.Combine(Path.GetTempPath(), "LiangTu.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var paths = new AppPaths(root);
            paths.EnsureDirectories();
            new LiangTu.App.Data.ImageRepository(paths.DatabasePath).Initialize();

            var result = new DatabaseMigrationBackupService(paths)
                .EnsureBackup(ImageRepository.CurrentSchemaVersion);

            Assert.IsNull(result.BackupDirectory);
            Assert.AreEqual(ImageRepository.CurrentSchemaVersion, result.SourceVersion);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    private static void CreateVersionTwoDatabase(string databasePath)
    {
        using var connection = new SqliteConnection($"Data Source={databasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE image_assets (
                id TEXT PRIMARY KEY,
                file_path TEXT NOT NULL,
                content_hash TEXT NOT NULL,
                created_at INTEGER NOT NULL,
                modified_at INTEGER NOT NULL,
                pixel_width INTEGER NOT NULL,
                pixel_height INTEGER NOT NULL,
                source_type INTEGER NOT NULL
            );
            CREATE TABLE rope_items (
                id TEXT PRIMARY KEY,
                image_id TEXT NOT NULL UNIQUE REFERENCES image_assets(id) ON DELETE CASCADE,
                sort_position INTEGER NOT NULL,
                added_at INTEGER NOT NULL
            );
            CREATE TABLE pin_instances (
                id TEXT PRIMARY KEY,
                image_id TEXT NULL REFERENCES image_assets(id) ON DELETE SET NULL,
                x REAL NOT NULL,
                y REAL NOT NULL,
                width REAL NOT NULL,
                height REAL NOT NULL,
                opacity REAL NOT NULL,
                is_topmost INTEGER NOT NULL,
                created_at INTEGER NOT NULL
            );
            INSERT INTO image_assets
            VALUES ($id, 'sample.png', 'hash', 1, 1, 100, 80, 1);
            PRAGMA user_version = 2;
            """;
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
        command.ExecuteNonQuery();
    }
}
