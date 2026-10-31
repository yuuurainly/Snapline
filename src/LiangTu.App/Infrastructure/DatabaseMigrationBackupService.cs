using System.Security.Cryptography;
using System.Text.Json;
using LiangTu.Core;
using Microsoft.Data.Sqlite;

namespace LiangTu.App.Infrastructure;

public sealed record MigrationBackupResult(
    int SourceVersion,
    int TargetVersion,
    string? BackupDirectory,
    IReadOnlyList<string> Files);

public sealed class DatabaseMigrationBackupService
{
    private readonly AppPaths _paths;

    public DatabaseMigrationBackupService(AppPaths paths)
    {
        _paths = paths;
    }

    public MigrationBackupResult EnsureBackup(int targetVersion)
    {
        if (!File.Exists(_paths.DatabasePath))
        {
            return new MigrationBackupResult(0, targetVersion, null, []);
        }

        var sourceVersion = ReadSchemaVersion(_paths.DatabasePath);
        if (sourceVersion >= targetVersion)
        {
            return new MigrationBackupResult(sourceVersion, targetVersion, null, []);
        }

        Directory.CreateDirectory(_paths.BackupDirectory);
        var backupDirectory = Path.Combine(
            _paths.BackupDirectory,
            $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-v{sourceVersion}-to-v{targetVersion}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(backupDirectory);

        var databaseBackupPath = Path.Combine(backupDirectory, "liangtu.db");
        using (var source = OpenConnection(_paths.DatabasePath, SqliteOpenMode.ReadOnly))
        using (var destination = OpenConnection(databaseBackupPath, SqliteOpenMode.ReadWriteCreate))
        {
            source.BackupDatabase(destination);
        }

        VerifyIntegrity(databaseBackupPath);
        var files = new List<string> { databaseBackupPath };
        CopyIfExists(_paths.SettingsPath, backupDirectory, files);
        CopyIfExists(_paths.RecoveryPath, backupDirectory, files);

        var manifestPath = Path.Combine(backupDirectory, "manifest.json");
        var manifest = new
        {
            created_at = DateTimeOffset.UtcNow,
            product = ProductInfo.Name,
            product_version = ProductInfo.Version,
            source_schema = sourceVersion,
            target_schema = targetVersion,
            files = files.Select(path => new
            {
                name = Path.GetFileName(path),
                sha256 = ComputeFileHash(path),
            }),
        };
        File.WriteAllText(
            manifestPath,
            JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
        files.Add(manifestPath);

        return new MigrationBackupResult(sourceVersion, targetVersion, backupDirectory, files);
    }

    internal static int ReadSchemaVersion(string databasePath)
    {
        using var connection = OpenConnection(databasePath, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static SqliteConnection OpenConnection(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false,
        }.ToString());
        connection.Open();
        return connection;
    }

    private static void VerifyIntegrity(string databasePath)
    {
        using var connection = OpenConnection(databasePath, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        var result = Convert.ToString(command.ExecuteScalar());
        if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"数据库备份完整性检查失败：{result}");
        }
    }

    private static void CopyIfExists(string sourcePath, string backupDirectory, ICollection<string> files)
    {
        if (!File.Exists(sourcePath))
        {
            return;
        }

        var destinationPath = Path.Combine(backupDirectory, Path.GetFileName(sourcePath));
        File.Copy(sourcePath, destinationPath);
        files.Add(destinationPath);
    }

    private static string ComputeFileHash(string path)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
