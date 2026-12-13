using LiangTu.Core;
using Microsoft.Data.Sqlite;

namespace LiangTu.App.Data;

public sealed class ImageRepository
{
    public const int CurrentSchemaVersion = 4;

    private readonly string _databasePath;
    private readonly string _connectionString;

    public ImageRepository(string databasePath)
    {
        _databasePath = databasePath;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true,
        }.ToString();
    }

    public void Initialize(string? migrationBackupPath = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_databasePath)!);
        using var connection = CreateConnection();
        var version = GetSchemaVersion(connection);
        if (version > CurrentSchemaVersion)
        {
            throw new InvalidOperationException($"数据库版本 {version} 高于当前应用支持的版本。");
        }

        using var transaction = connection.BeginTransaction();
        if (version < 1)
        {
            Execute(connection, transaction, CreateSchemaSql);
            version = CurrentSchemaVersion;
        }
        else if (version == 1)
        {
            Execute(connection, transaction, MigrateVersionOneSql);
            version = 2;
        }

        if (version == 2)
        {
            Execute(connection, transaction, MigrateVersionTwoSql);
            version = 3;
        }

        if (version == 3)
        {
            Execute(connection, transaction, MigrateVersionThreeSql);
            version = 4;
        }

        if (version != CurrentSchemaVersion)
        {
            throw new InvalidOperationException($"数据库迁移未达到预期版本 {CurrentSchemaVersion}。");
        }

        RecordMigration(connection, transaction, version, migrationBackupPath);
        transaction.Commit();
        Execute(connection, null, "PRAGMA foreign_keys = ON;");
    }

    private const string CreateSchemaSql =
        """
            CREATE TABLE IF NOT EXISTS image_assets (
                id TEXT PRIMARY KEY,
                file_path TEXT NOT NULL,
                content_hash TEXT NOT NULL,
                created_at INTEGER NOT NULL,
                modified_at INTEGER NOT NULL,
                pixel_width INTEGER NOT NULL,
                pixel_height INTEGER NOT NULL,
                source_type INTEGER NOT NULL,
                is_managed INTEGER NOT NULL DEFAULT 1
            );

            CREATE INDEX IF NOT EXISTS ix_image_assets_hash ON image_assets(content_hash);

            CREATE TABLE IF NOT EXISTS rope_items (
                id TEXT PRIMARY KEY,
                image_id TEXT NOT NULL UNIQUE REFERENCES image_assets(id) ON DELETE CASCADE,
                sort_position INTEGER NOT NULL,
                added_at INTEGER NOT NULL,
                detached_pin_id TEXT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_rope_items_sort ON rope_items(sort_position);

            CREATE TABLE IF NOT EXISTS pin_instances (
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

            CREATE TABLE IF NOT EXISTS trash_items (
                id TEXT PRIMARY KEY,
                image_id TEXT NOT NULL UNIQUE REFERENCES image_assets(id) ON DELETE CASCADE,
                trash_path TEXT NOT NULL,
                original_path TEXT NOT NULL,
                content_hash TEXT NOT NULL,
                deleted_at INTEGER NOT NULL,
                expires_at INTEGER NOT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_trash_items_expires ON trash_items(expires_at);

            CREATE TABLE IF NOT EXISTS schema_migrations (
                version INTEGER PRIMARY KEY,
                applied_at INTEGER NOT NULL,
                backup_path TEXT NULL,
                result TEXT NOT NULL
            );

            PRAGMA user_version = 4;
            """;

    private const string MigrateVersionOneSql =
        """
            DROP INDEX IF EXISTS ix_rope_items_sort;
            ALTER TABLE image_assets RENAME TO image_assets_v1;
            ALTER TABLE rope_items RENAME TO rope_items_v1;
            ALTER TABLE pin_instances RENAME TO pin_instances_v1;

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

            CREATE INDEX ix_image_assets_hash ON image_assets(content_hash);

            CREATE TABLE rope_items (
                id TEXT PRIMARY KEY,
                image_id TEXT NOT NULL UNIQUE REFERENCES image_assets(id) ON DELETE CASCADE,
                sort_position INTEGER NOT NULL,
                added_at INTEGER NOT NULL
            );

            CREATE INDEX ix_rope_items_sort ON rope_items(sort_position);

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
            SELECT id, file_path, content_hash, created_at, modified_at,
                   pixel_width, pixel_height, source_type
            FROM image_assets_v1;

            INSERT INTO rope_items
            SELECT id, image_id, sort_position, added_at
            FROM rope_items_v1;

            INSERT INTO pin_instances
            SELECT id, image_id, x, y, width, height, opacity, is_topmost, created_at
            FROM pin_instances_v1;

            DROP TABLE rope_items_v1;
            DROP TABLE pin_instances_v1;
            DROP TABLE image_assets_v1;

            PRAGMA user_version = 2;
            """;

    private const string MigrateVersionTwoSql =
        """
            ALTER TABLE image_assets
            ADD COLUMN is_managed INTEGER NOT NULL DEFAULT 1;

            CREATE TABLE IF NOT EXISTS trash_items (
                id TEXT PRIMARY KEY,
                image_id TEXT NOT NULL UNIQUE REFERENCES image_assets(id) ON DELETE CASCADE,
                trash_path TEXT NOT NULL,
                original_path TEXT NOT NULL,
                content_hash TEXT NOT NULL,
                deleted_at INTEGER NOT NULL,
                expires_at INTEGER NOT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_trash_items_expires ON trash_items(expires_at);

            CREATE TABLE IF NOT EXISTS schema_migrations (
                version INTEGER PRIMARY KEY,
                applied_at INTEGER NOT NULL,
                backup_path TEXT NULL,
                result TEXT NOT NULL
            );

            PRAGMA user_version = 3;
            """;

    private const string MigrateVersionThreeSql =
        """
            ALTER TABLE rope_items
            ADD COLUMN detached_pin_id TEXT NULL;

            PRAGMA user_version = 4;
            """;

    public ImageAsset? FindByHash(string contentHash)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT a.id, a.file_path, a.content_hash, a.created_at, a.modified_at,
                   a.pixel_width, a.pixel_height, a.source_type, a.is_managed
            FROM image_assets a
            WHERE NOT EXISTS (
                SELECT 1 FROM trash_items t WHERE t.image_id = a.id
            )
              AND a.content_hash = $hash
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$hash", contentHash);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadAsset(reader) : null;
    }

    public ImageAsset? GetAsset(Guid id)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT a.id, a.file_path, a.content_hash, a.created_at, a.modified_at,
                   a.pixel_width, a.pixel_height, a.source_type, a.is_managed
            FROM image_assets a
            WHERE NOT EXISTS (
                SELECT 1 FROM trash_items t WHERE t.image_id = a.id
            )
              AND a.id = $id
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadAsset(reader) : null;
    }

    public ImageAsset? GetAssetIncludingTrashed(Guid id)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, file_path, content_hash, created_at, modified_at,
                   pixel_width, pixel_height, source_type, is_managed
            FROM image_assets
            WHERE id = $id
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadAsset(reader) : null;
    }

    public IReadOnlyList<ImageAsset> GetAssets()
    {
        var result = new List<ImageAsset>();
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT a.id, a.file_path, a.content_hash, a.created_at, a.modified_at,
                   a.pixel_width, a.pixel_height, a.source_type, a.is_managed
            FROM image_assets a
            WHERE NOT EXISTS (
                SELECT 1 FROM trash_items t WHERE t.image_id = a.id
            )
            ORDER BY a.modified_at DESC;
            """;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add(ReadAsset(reader));
        }

        return result;
    }

    public IReadOnlyList<LibraryEntry> GetLibraryEntries()
    {
        var result = new List<LibraryEntry>();
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT a.id, a.file_path, a.content_hash, a.created_at, a.modified_at,
                   a.pixel_width, a.pixel_height, a.source_type, a.is_managed,
                   r.sort_position
            FROM image_assets a
            LEFT JOIN rope_items r ON r.image_id = a.id
            WHERE NOT EXISTS (
                SELECT 1 FROM trash_items t WHERE t.image_id = a.id
            )
            ORDER BY
                CASE WHEN r.sort_position IS NULL THEN 1 ELSE 0 END,
                r.sort_position ASC,
                a.modified_at DESC;
            """;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new LibraryEntry(
                ReadAsset(reader),
                !reader.IsDBNull(9),
                reader.IsDBNull(9) ? null : reader.GetInt32(9)));
        }

        return result;
    }

    public IReadOnlyList<RopeItem> GetRopeItems()
    {
        var result = new List<RopeItem>();
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.id, r.sort_position, r.added_at, r.detached_pin_id,
                   a.id, a.file_path, a.content_hash, a.created_at, a.modified_at,
                   a.pixel_width, a.pixel_height, a.source_type, a.is_managed
            FROM rope_items r
            JOIN image_assets a ON a.id = r.image_id
            WHERE NOT EXISTS (
                SELECT 1 FROM trash_items t WHERE t.image_id = a.id
            )
            ORDER BY r.sort_position ASC;
            """;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var detachedPinId = reader.IsDBNull(3) ? (Guid?)null : Guid.Parse(reader.GetString(3));
            var asset = ReadAsset(reader, 4);
            result.Add(new RopeItem(
                Guid.Parse(reader.GetString(0)),
                asset,
                reader.GetInt32(1),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(2)),
                detachedPinId));
        }

        return result;
    }

    public void InsertAsset(ImageAsset asset)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO image_assets (
                id, file_path, content_hash, created_at, modified_at,
                pixel_width, pixel_height, source_type, is_managed
            )
            VALUES (
                $id, $filePath, $hash, $createdAt, $modifiedAt,
                $width, $height, $sourceType, $isManaged
            );
            """;
        command.Parameters.AddWithValue("$id", asset.Id.ToString("D"));
        command.Parameters.AddWithValue("$filePath", asset.FilePath);
        command.Parameters.AddWithValue("$hash", asset.ContentHash);
        command.Parameters.AddWithValue("$createdAt", asset.CreatedAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$modifiedAt", asset.ModifiedAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$width", asset.PixelWidth);
        command.Parameters.AddWithValue("$height", asset.PixelHeight);
        command.Parameters.AddWithValue("$sourceType", (int)asset.SourceType);
        command.Parameters.AddWithValue("$isManaged", asset.IsManaged ? 1 : 0);
        command.ExecuteNonQuery();
    }

    public void PromoteToRope(Guid assetId)
    {
        PromoteAssetsToRope([assetId]);
    }

    public void PromoteAssetsToRope(IReadOnlyList<Guid> assetIds)
    {
        if (assetIds.Count == 0)
        {
            return;
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var nextCommand = connection.CreateCommand();
        nextCommand.Transaction = transaction;
        nextCommand.CommandText = "SELECT COALESCE(MAX(sort_position), -1) + 1 FROM rope_items;";
        var nextPosition = Convert.ToInt32(nextCommand.ExecuteScalar());

        foreach (var assetId in assetIds.Distinct())
        {
            using var exists = connection.CreateCommand();
            exists.Transaction = transaction;
            exists.CommandText = "SELECT 1 FROM rope_items WHERE image_id = $imageId LIMIT 1;";
            exists.Parameters.AddWithValue("$imageId", assetId.ToString("D"));
            if (exists.ExecuteScalar() is not null)
            {
                continue;
            }

            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO rope_items (id, image_id, sort_position, added_at)
                VALUES ($id, $imageId, $position, $addedAt);
                """;
            command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
            command.Parameters.AddWithValue("$imageId", assetId.ToString("D"));
            command.Parameters.AddWithValue("$position", nextPosition++);
            command.Parameters.AddWithValue("$addedAt", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public void SetRopeOrder(IReadOnlyList<Guid> ropeItemIds)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        for (var index = 0; index < ropeItemIds.Count; index++)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "UPDATE rope_items SET sort_position = $position WHERE id = $id;";
            command.Parameters.AddWithValue("$position", index);
            command.Parameters.AddWithValue("$id", ropeItemIds[index].ToString("D"));
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public int RemoveMissingAssets()
    {
        var missing = GetAssets()
            .Where(asset => !File.Exists(asset.FilePath))
            .Select(asset => asset.Id)
            .ToList();
        if (missing.Count == 0)
        {
            return 0;
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        foreach (var imageId in missing)
        {
            foreach (var sql in new[]
                     {
                         "DELETE FROM rope_items WHERE image_id = $id;",
                         "DELETE FROM trash_items WHERE image_id = $id;",
                         "DELETE FROM image_assets WHERE id = $id;",
                     })
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = sql;
                command.Parameters.AddWithValue("$id", imageId.ToString("D"));
                command.ExecuteNonQuery();
            }
        }

        transaction.Commit();
        return missing.Count;
    }

    public int RemoveOrphanedRopeItems()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM rope_items
            WHERE image_id NOT IN (SELECT id FROM image_assets);
            """;
        return command.ExecuteNonQuery();
    }

    public bool DetachRopeItem(Guid imageId, Guid pinId)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE rope_items
            SET detached_pin_id = $pinId
            WHERE image_id = $imageId;
            """;
        command.Parameters.AddWithValue("$pinId", pinId.ToString("D"));
        command.Parameters.AddWithValue("$imageId", imageId.ToString("D"));
        return command.ExecuteNonQuery() > 0;
    }

    public bool ReattachRopeItem(Guid imageId)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE rope_items
            SET detached_pin_id = NULL
            WHERE image_id = $imageId AND detached_pin_id IS NOT NULL;
            """;
        command.Parameters.AddWithValue("$imageId", imageId.ToString("D"));
        return command.ExecuteNonQuery() > 0;
    }

    public int ClearDanglingDetachments()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE rope_items
            SET detached_pin_id = NULL
            WHERE detached_pin_id IS NOT NULL
              AND detached_pin_id NOT IN (SELECT id FROM pin_instances);
            """;
        return command.ExecuteNonQuery();
    }

    public void RemoveFromRope(Guid ropeItemId)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM rope_items WHERE id = $id;";
        command.Parameters.AddWithValue("$id", ropeItemId.ToString("D"));
        command.ExecuteNonQuery();
    }

    public void RemoveAssetFromRope(Guid imageId)
    {
        RemoveAssetsFromRope([imageId]);
    }

    public void RemoveAssetsFromRope(IReadOnlyList<Guid> imageIds)
    {
        if (imageIds.Count == 0)
        {
            return;
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        foreach (var imageId in imageIds.Distinct())
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "DELETE FROM rope_items WHERE image_id = $imageId;";
            command.Parameters.AddWithValue("$imageId", imageId.ToString("D"));
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public void DeleteAsset(Guid imageId)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM image_assets WHERE id = $id;";
        command.Parameters.AddWithValue("$id", imageId.ToString("D"));
        command.ExecuteNonQuery();
    }

    public void UpdateAssetContent(
        Guid assetId,
        string contentHash,
        DateTimeOffset modifiedAt,
        int pixelWidth,
        int pixelHeight)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE image_assets
            SET content_hash = $hash,
                modified_at = $modifiedAt,
                pixel_width = $width,
                pixel_height = $height
            WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$hash", contentHash);
        command.Parameters.AddWithValue("$modifiedAt", modifiedAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$width", pixelWidth);
        command.Parameters.AddWithValue("$height", pixelHeight);
        command.Parameters.AddWithValue("$id", assetId.ToString("D"));
        if (command.ExecuteNonQuery() != 1)
        {
            throw new InvalidOperationException("图片记录不存在，无法完成编辑保存。");
        }
    }

    public IReadOnlyList<TrashItem> GetTrashItems()
    {
        var result = new List<TrashItem>();
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, image_id, trash_path, original_path, content_hash, deleted_at, expires_at
            FROM trash_items
            ORDER BY deleted_at DESC;
            """;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add(ReadTrashItem(reader));
        }

        return result;
    }

    public TrashItem? GetTrashItem(Guid imageId)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, image_id, trash_path, original_path, content_hash, deleted_at, expires_at
            FROM trash_items
            WHERE image_id = $imageId
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$imageId", imageId.ToString("D"));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadTrashItem(reader) : null;
    }

    public TrashItem? FindTrashByHash(string contentHash)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, image_id, trash_path, original_path, content_hash, deleted_at, expires_at
            FROM trash_items
            WHERE content_hash = $hash
            ORDER BY deleted_at DESC
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$hash", contentHash);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadTrashItem(reader) : null;
    }

    public void MoveAssetsToTrash(IReadOnlyList<TrashItem> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        foreach (var item in items)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO trash_items (
                    id, image_id, trash_path, original_path, content_hash, deleted_at, expires_at
                )
                VALUES (
                    $id, $imageId, $trashPath, $originalPath, $hash, $deletedAt, $expiresAt
                )
                ON CONFLICT(image_id) DO UPDATE SET
                    trash_path = excluded.trash_path,
                    original_path = excluded.original_path,
                    content_hash = excluded.content_hash,
                    deleted_at = excluded.deleted_at,
                    expires_at = excluded.expires_at;
                """;
            command.Parameters.AddWithValue("$id", item.Id.ToString("D"));
            command.Parameters.AddWithValue("$imageId", item.ImageId.ToString("D"));
            command.Parameters.AddWithValue("$trashPath", item.TrashPath);
            command.Parameters.AddWithValue("$originalPath", item.OriginalPath);
            command.Parameters.AddWithValue("$hash", item.ContentHash);
            command.Parameters.AddWithValue("$deletedAt", item.DeletedAt.ToUnixTimeMilliseconds());
            command.Parameters.AddWithValue("$expiresAt", item.ExpiresAt.ToUnixTimeMilliseconds());
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public void RestoreAssets(IReadOnlyList<AssetRestore> restores)
    {
        if (restores.Count == 0)
        {
            return;
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        foreach (var restore in restores)
        {
            using (var update = connection.CreateCommand())
            {
                update.Transaction = transaction;
                update.CommandText = """
                    UPDATE image_assets
                    SET file_path = $filePath,
                        modified_at = $modifiedAt
                    WHERE id = $id;
                    """;
                update.Parameters.AddWithValue("$filePath", restore.FilePath);
                update.Parameters.AddWithValue("$modifiedAt", restore.ModifiedAt.ToUnixTimeMilliseconds());
                update.Parameters.AddWithValue("$id", restore.ImageId.ToString("D"));
                if (update.ExecuteNonQuery() != 1)
                {
                    throw new InvalidOperationException("图片记录不存在，无法恢复。");
                }
            }

            using var delete = connection.CreateCommand();
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM trash_items WHERE image_id = $imageId;";
            delete.Parameters.AddWithValue("$imageId", restore.ImageId.ToString("D"));
            delete.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public void PermanentlyDeleteAssets(IReadOnlyList<Guid> imageIds)
    {
        if (imageIds.Count == 0)
        {
            return;
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        foreach (var imageId in imageIds)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "DELETE FROM image_assets WHERE id = $id;";
            command.Parameters.AddWithValue("$id", imageId.ToString("D"));
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public IReadOnlyList<PinInstanceState> GetPinInstances()
    {
        var result = new List<PinInstanceState>();
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, image_id, x, y, width, height, opacity, is_topmost, created_at
            FROM pin_instances
            ORDER BY created_at ASC;
            """;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new PinInstanceState(
                Guid.Parse(reader.GetString(0)),
                reader.IsDBNull(1) ? null : Guid.Parse(reader.GetString(1)),
                reader.GetDouble(2),
                reader.GetDouble(3),
                reader.GetDouble(4),
                reader.GetDouble(5),
                reader.GetDouble(6),
                reader.GetInt64(7) != 0,
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(8))));
        }

        return result;
    }

    public void UpsertPin(PinInstanceState state)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO pin_instances (
                id, image_id, x, y, width, height, opacity, is_topmost, created_at
            )
            VALUES (
                $id, $imageId, $x, $y, $width, $height, $opacity, $isTopmost, $createdAt
            )
            ON CONFLICT(id) DO UPDATE SET
                image_id = excluded.image_id,
                x = excluded.x,
                y = excluded.y,
                width = excluded.width,
                height = excluded.height,
                opacity = excluded.opacity,
                is_topmost = excluded.is_topmost;
            """;
        command.Parameters.AddWithValue("$id", state.Id.ToString("D"));
        command.Parameters.AddWithValue("$imageId", state.ImageId is null ? DBNull.Value : state.ImageId.Value.ToString("D"));
        command.Parameters.AddWithValue("$x", state.X);
        command.Parameters.AddWithValue("$y", state.Y);
        command.Parameters.AddWithValue("$width", state.Width);
        command.Parameters.AddWithValue("$height", state.Height);
        command.Parameters.AddWithValue("$opacity", state.Opacity);
        command.Parameters.AddWithValue("$isTopmost", state.IsTopmost ? 1 : 0);
        command.Parameters.AddWithValue("$createdAt", state.CreatedAt.ToUnixTimeMilliseconds());
        command.ExecuteNonQuery();
    }

    public void DeletePin(Guid id)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM pin_instances WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        command.ExecuteNonQuery();
    }

    private SqliteConnection OpenConnection()
    {
        var connection = CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA foreign_keys = ON;
            PRAGMA busy_timeout = 5000;
            PRAGMA journal_mode = WAL;
            """;
        command.ExecuteNonQuery();
        return connection;
    }

    private SqliteConnection CreateConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private static int GetSchemaVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static void Execute(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void RecordMigration(
        SqliteConnection connection,
        SqliteTransaction transaction,
        int version,
        string? backupPath)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO schema_migrations (version, applied_at, backup_path, result)
            VALUES ($version, $appliedAt, $backupPath, 'completed')
            ON CONFLICT(version) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$version", version);
        command.Parameters.AddWithValue("$appliedAt", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$backupPath", backupPath is null ? DBNull.Value : backupPath);
        command.ExecuteNonQuery();
    }

    private static ImageAsset ReadAsset(SqliteDataReader reader, int offset = 0)
    {
        return new ImageAsset(
            Guid.Parse(reader.GetString(offset)),
            reader.GetString(offset + 1),
            reader.GetString(offset + 2),
            DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(offset + 3)),
            DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(offset + 4)),
            reader.GetInt32(offset + 5),
            reader.GetInt32(offset + 6),
            (ImageSourceType)reader.GetInt32(offset + 7),
            reader.GetInt32(offset + 8) != 0);
    }

    private static TrashItem ReadTrashItem(SqliteDataReader reader)
    {
        return new TrashItem(
            Guid.Parse(reader.GetString(0)),
            Guid.Parse(reader.GetString(1)),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(5)),
            DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(6)));
    }
}
