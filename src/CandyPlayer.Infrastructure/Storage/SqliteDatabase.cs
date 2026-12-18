using Microsoft.Data.Sqlite;

namespace CandyPlayer.Infrastructure.Storage;

public sealed class SqliteDatabase
{
    private readonly StorageOptions _storage;
    private readonly object _gate = new();

    public SqliteDatabase(StorageOptions storage)
    {
        _storage = storage;
        storage.EnsureDirectories();
        Migrate();
    }

    public bool RecoveredFromDamage { get; private set; }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _storage.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = false
        }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        command.ExecuteNonQuery();
        return connection;
    }

    private void Migrate()
    {
        lock (_gate)
        {
            try
            {
                using var connection = Open();
                using var command = connection.CreateCommand();
                command.CommandText = "PRAGMA user_version;";
                var version = Convert.ToInt32(command.ExecuteScalar());
                if (version > 1)
                    throw new InvalidOperationException("This library was written by a newer CandyPlayer.");
                if (version < 1)
                    ApplyInitial(connection);
            }
            catch (InvalidOperationException)
            {
                throw;
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                Quarantine(ex);
                using var connection = Open();
                ApplyInitial(connection);
                RecoveredFromDamage = true;
            }
        }
    }

    private void Quarantine(Exception ex)
    {
        var path = _storage.DatabasePath;
        if (!File.Exists(path))
            return;

        SqliteConnection.ClearAllPools();
        var backup = path + ".damaged-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
        try
        {
            File.Move(path, backup);
        }
        catch
        {
            throw new IOException("CandyPlayer could not open its library and could not move the damaged database aside.", ex);
        }

        File.WriteAllText(Path.Combine(_storage.DataDirectory, "recovery.log"),
            $"{DateTime.Now:O} The library database was unreadable and was moved to {Path.GetFileName(backup)}. Music files were not changed. Add your folders again to rebuild the index.{Environment.NewLine}{ex.GetType().Name}: {ex.Message}{Environment.NewLine}");
    }

    private static void ApplyInitial(SqliteConnection connection)
    {
        string[] statements =
        [
            """
            CREATE TABLE IF NOT EXISTS library_folders (
                id TEXT PRIMARY KEY,
                path TEXT NOT NULL UNIQUE,
                added_utc TEXT NOT NULL
            )
            """,
            """
            CREATE TABLE IF NOT EXISTS tracks (
                id TEXT PRIMARY KEY,
                path TEXT NOT NULL UNIQUE,
                content_key TEXT NOT NULL,
                file_size INTEGER NOT NULL,
                modified_utc TEXT NOT NULL,
                title TEXT NOT NULL,
                artist TEXT NOT NULL,
                album TEXT NOT NULL,
                album_artist TEXT NOT NULL,
                genre TEXT NOT NULL,
                duration_ms INTEGER NOT NULL,
                track_number INTEGER NULL,
                disc_number INTEGER NULL,
                year INTEGER NULL,
                format TEXT NOT NULL,
                bitrate INTEGER NULL,
                sample_rate INTEGER NULL,
                artwork_path TEXT NULL,
                date_added_utc TEXT NOT NULL,
                missing INTEGER NOT NULL DEFAULT 0,
                search_text TEXT NOT NULL
            )
            """,
            "CREATE INDEX IF NOT EXISTS ix_tracks_content ON tracks(content_key)",
            "CREATE INDEX IF NOT EXISTS ix_tracks_artist ON tracks(artist)",
            "CREATE INDEX IF NOT EXISTS ix_tracks_album ON tracks(album)",
            """
            CREATE TABLE IF NOT EXISTS playlists (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                created_utc TEXT NOT NULL,
                updated_utc TEXT NOT NULL
            )
            """,
            """
            CREATE TABLE IF NOT EXISTS playlist_tracks (
                playlist_id TEXT NOT NULL,
                position INTEGER NOT NULL,
                track_id TEXT NOT NULL,
                PRIMARY KEY (playlist_id, position),
                FOREIGN KEY (playlist_id) REFERENCES playlists(id) ON DELETE CASCADE,
                FOREIGN KEY (track_id) REFERENCES tracks(id) ON DELETE CASCADE
            )
            """,
            """
            CREATE TABLE IF NOT EXISTS favourites (
                track_id TEXT PRIMARY KEY,
                added_utc TEXT NOT NULL,
                FOREIGN KEY (track_id) REFERENCES tracks(id) ON DELETE CASCADE
            )
            """,
            """
            CREATE TABLE IF NOT EXISTS listening_history (
                id TEXT PRIMARY KEY,
                track_id TEXT NOT NULL,
                started_utc TEXT NOT NULL,
                listened_ms INTEGER NOT NULL,
                completed INTEGER NOT NULL,
                FOREIGN KEY (track_id) REFERENCES tracks(id) ON DELETE CASCADE
            )
            """,
            "CREATE INDEX IF NOT EXISTS ix_history_started ON listening_history(started_utc)",
            """
            CREATE TABLE IF NOT EXISTS settings (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            )
            """,
            """
            CREATE TABLE IF NOT EXISTS playback_state (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                payload TEXT NOT NULL
            )
            """,
            "PRAGMA user_version = 1"
        ];

        foreach (var statement in statements)
        {
            using var command = connection.CreateCommand();
            command.CommandText = statement;
            command.ExecuteNonQuery();
        }
    }
}
