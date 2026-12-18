using System.Globalization;
using System.Text.Json;
using CandyPlayer.Application.Abstractions;
using CandyPlayer.Domain.Library;
using CandyPlayer.Domain.Settings;
using Microsoft.Data.Sqlite;

namespace CandyPlayer.Infrastructure.Storage;

internal static class Sql
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Time(DateTime value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    public static DateTime Time(string value) => DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();

    public static void Add(this SqliteCommand command, string name, object? value)
    {
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);
    }
}

public sealed class TrackRepository : ITrackStore
{
    private readonly SqliteDatabase _database;

    public TrackRepository(SqliteDatabase database) => _database = database;

    public Track? Get(Guid id)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM tracks WHERE id = $id";
        command.Add("$id", id.ToString());
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public Track? GetByPath(string path)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM tracks WHERE path = $path COLLATE NOCASE";
        command.Add("$path", TrackIdentity.NormalizePath(path));
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public IReadOnlyList<Track> GetByContentKey(string contentKey)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM tracks WHERE content_key = $key";
        command.Add("$key", contentKey);
        return ReadAll(command);
    }

    public IReadOnlyList<Track> GetAll(bool includeMissing = false)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = includeMissing
            ? "SELECT * FROM tracks ORDER BY title"
            : "SELECT * FROM tracks WHERE missing = 0 ORDER BY title";
        return ReadAll(command);
    }

    public void Upsert(Track track)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO tracks (
                id, path, content_key, file_size, modified_utc, title, artist, album, album_artist, genre,
                duration_ms, track_number, disc_number, year, format, bitrate, sample_rate, artwork_path,
                date_added_utc, missing, search_text)
            VALUES (
                $id, $path, $key, $size, $modified, $title, $artist, $album, $albumArtist, $genre,
                $duration, $trackNo, $disc, $year, $format, $bitrate, $rate, $artwork,
                $added, $missing, $search)
            ON CONFLICT(path) DO UPDATE SET
                content_key = excluded.content_key,
                file_size = excluded.file_size,
                modified_utc = excluded.modified_utc,
                title = excluded.title,
                artist = excluded.artist,
                album = excluded.album,
                album_artist = excluded.album_artist,
                genre = excluded.genre,
                duration_ms = excluded.duration_ms,
                track_number = excluded.track_number,
                disc_number = excluded.disc_number,
                year = excluded.year,
                format = excluded.format,
                bitrate = excluded.bitrate,
                sample_rate = excluded.sample_rate,
                artwork_path = excluded.artwork_path,
                missing = excluded.missing,
                search_text = excluded.search_text
            """;
        Bind(command, track);
        command.ExecuteNonQuery();
    }

    public void MarkMissing(IReadOnlyCollection<Guid> ids, bool missing)
    {
        if (ids.Count == 0)
            return;

        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction();
        foreach (var id in ids)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "UPDATE tracks SET missing = $missing WHERE id = $id";
            command.Add("$missing", missing ? 1 : 0);
            command.Add("$id", id.ToString());
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public void Remove(Guid id)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM tracks WHERE id = $id";
        command.Add("$id", id.ToString());
        command.ExecuteNonQuery();
    }

    private static void Bind(SqliteCommand command, Track track)
    {
        command.Add("$id", track.Id.ToString());
        command.Add("$path", TrackIdentity.NormalizePath(track.FilePath));
        command.Add("$key", track.ContentKey);
        command.Add("$size", track.FileSize);
        command.Add("$modified", Sql.Time(track.ModifiedUtc));
        command.Add("$title", track.Title);
        command.Add("$artist", track.Artist);
        command.Add("$album", track.Album);
        command.Add("$albumArtist", track.AlbumArtist);
        command.Add("$genre", track.Genre);
        command.Add("$duration", (long)track.Duration.TotalMilliseconds);
        command.Add("$trackNo", track.TrackNumber);
        command.Add("$disc", track.DiscNumber);
        command.Add("$year", track.Year);
        command.Add("$format", track.Format);
        command.Add("$bitrate", track.Bitrate);
        command.Add("$rate", track.SampleRate);
        command.Add("$artwork", track.ArtworkPath);
        command.Add("$added", Sql.Time(track.DateAddedUtc));
        command.Add("$missing", track.IsMissing ? 1 : 0);
        command.Add("$search", track.SearchText);
    }

    private static List<Track> ReadAll(SqliteCommand command)
    {
        var list = new List<Track>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            list.Add(Map(reader));
        return list;
    }

    private static Track Map(SqliteDataReader reader) => new()
    {
        Id = Guid.Parse(reader.GetString(reader.GetOrdinal("id"))),
        FilePath = reader.GetString(reader.GetOrdinal("path")),
        ContentKey = reader.GetString(reader.GetOrdinal("content_key")),
        FileSize = reader.GetInt64(reader.GetOrdinal("file_size")),
        ModifiedUtc = Sql.Time(reader.GetString(reader.GetOrdinal("modified_utc"))),
        Title = reader.GetString(reader.GetOrdinal("title")),
        Artist = reader.GetString(reader.GetOrdinal("artist")),
        Album = reader.GetString(reader.GetOrdinal("album")),
        AlbumArtist = reader.GetString(reader.GetOrdinal("album_artist")),
        Genre = reader.GetString(reader.GetOrdinal("genre")),
        Duration = TimeSpan.FromMilliseconds(reader.GetInt64(reader.GetOrdinal("duration_ms"))),
        TrackNumber = reader.IsDBNull(reader.GetOrdinal("track_number")) ? null : reader.GetInt32(reader.GetOrdinal("track_number")),
        DiscNumber = reader.IsDBNull(reader.GetOrdinal("disc_number")) ? null : reader.GetInt32(reader.GetOrdinal("disc_number")),
        Year = reader.IsDBNull(reader.GetOrdinal("year")) ? null : reader.GetInt32(reader.GetOrdinal("year")),
        Format = reader.GetString(reader.GetOrdinal("format")),
        Bitrate = reader.IsDBNull(reader.GetOrdinal("bitrate")) ? null : reader.GetInt32(reader.GetOrdinal("bitrate")),
        SampleRate = reader.IsDBNull(reader.GetOrdinal("sample_rate")) ? null : reader.GetInt32(reader.GetOrdinal("sample_rate")),
        ArtworkPath = reader.IsDBNull(reader.GetOrdinal("artwork_path")) ? null : reader.GetString(reader.GetOrdinal("artwork_path")),
        DateAddedUtc = Sql.Time(reader.GetString(reader.GetOrdinal("date_added_utc"))),
        IsMissing = reader.GetInt32(reader.GetOrdinal("missing")) != 0,
        SearchText = reader.GetString(reader.GetOrdinal("search_text"))
    };
}

public sealed class PlaylistRepository : IPlaylistStore
{
    private readonly SqliteDatabase _database;
    public PlaylistRepository(SqliteDatabase database) => _database = database;

    public IReadOnlyList<Playlist> GetAll()
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM playlists ORDER BY name";
        var list = new List<Playlist>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            list.Add(MapHeader(reader));
        foreach (var playlist in list)
            playlist.TrackIds = LoadTracks(connection, playlist.Id);
        return list;
    }

    public Playlist? Get(Guid id)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM playlists WHERE id = $id";
        command.Add("$id", id.ToString());
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            return null;
        var playlist = MapHeader(reader);
        reader.Close();
        playlist.TrackIds = LoadTracks(connection, id);
        return playlist;
    }

    public void Save(Playlist playlist)
    {
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO playlists (id, name, created_utc, updated_utc)
                VALUES ($id, $name, $created, $updated)
                ON CONFLICT(id) DO UPDATE SET name = excluded.name, updated_utc = excluded.updated_utc
                """;
            command.Add("$id", playlist.Id.ToString());
            command.Add("$name", playlist.Name);
            command.Add("$created", Sql.Time(playlist.CreatedUtc));
            command.Add("$updated", Sql.Time(playlist.UpdatedUtc));
            command.ExecuteNonQuery();
        }

        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM playlist_tracks WHERE playlist_id = $id";
            delete.Add("$id", playlist.Id.ToString());
            delete.ExecuteNonQuery();
        }

        for (var i = 0; i < playlist.TrackIds.Count; i++)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = "INSERT INTO playlist_tracks (playlist_id, position, track_id) VALUES ($id, $pos, $track)";
            insert.Add("$id", playlist.Id.ToString());
            insert.Add("$pos", i);
            insert.Add("$track", playlist.TrackIds[i].ToString());
            insert.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public void Delete(Guid id)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM playlists WHERE id = $id";
        command.Add("$id", id.ToString());
        command.ExecuteNonQuery();
    }

    private static Playlist MapHeader(SqliteDataReader reader) => new()
    {
        Id = Guid.Parse(reader.GetString(reader.GetOrdinal("id"))),
        Name = reader.GetString(reader.GetOrdinal("name")),
        CreatedUtc = Sql.Time(reader.GetString(reader.GetOrdinal("created_utc"))),
        UpdatedUtc = Sql.Time(reader.GetString(reader.GetOrdinal("updated_utc")))
    };

    private static List<Guid> LoadTracks(SqliteConnection connection, Guid id)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT track_id FROM playlist_tracks WHERE playlist_id = $id ORDER BY position";
        command.Add("$id", id.ToString());
        var ids = new List<Guid>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            ids.Add(Guid.Parse(reader.GetString(0)));
        return ids;
    }
}

public sealed class FavouriteRepository : IFavouriteStore
{
    private readonly SqliteDatabase _database;
    public FavouriteRepository(SqliteDatabase database) => _database = database;

    public bool IsFavourite(Guid trackId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM favourites WHERE track_id = $id";
        command.Add("$id", trackId.ToString());
        return command.ExecuteScalar() is not null;
    }

    public IReadOnlyList<Guid> GetAll()
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT track_id FROM favourites ORDER BY added_utc DESC";
        var ids = new List<Guid>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            ids.Add(Guid.Parse(reader.GetString(0)));
        return ids;
    }

    public void Set(Guid trackId, bool favourite)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        if (favourite)
        {
            command.CommandText = """
                INSERT INTO favourites (track_id, added_utc) VALUES ($id, $added)
                ON CONFLICT(track_id) DO NOTHING
                """;
            command.Add("$id", trackId.ToString());
            command.Add("$added", Sql.Time(DateTime.UtcNow));
        }
        else
        {
            command.CommandText = "DELETE FROM favourites WHERE track_id = $id";
            command.Add("$id", trackId.ToString());
        }

        command.ExecuteNonQuery();
    }
}

public sealed class HistoryRepository : IHistoryStore
{
    private readonly SqliteDatabase _database;
    public HistoryRepository(SqliteDatabase database) => _database = database;

    public void Add(ListeningEntry entry)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO listening_history (id, track_id, started_utc, listened_ms, completed)
            VALUES ($id, $track, $started, $listened, $completed)
            """;
        command.Add("$id", entry.Id.ToString());
        command.Add("$track", entry.TrackId.ToString());
        command.Add("$started", Sql.Time(entry.StartedUtc));
        command.Add("$listened", (long)entry.Listened.TotalMilliseconds);
        command.Add("$completed", entry.Completed ? 1 : 0);
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<ListeningEntry> GetRecent(int limit)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM listening_history ORDER BY started_utc DESC LIMIT $limit";
        command.Add("$limit", limit);
        var list = new List<ListeningEntry>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new ListeningEntry
            {
                Id = Guid.Parse(reader.GetString(reader.GetOrdinal("id"))),
                TrackId = Guid.Parse(reader.GetString(reader.GetOrdinal("track_id"))),
                StartedUtc = Sql.Time(reader.GetString(reader.GetOrdinal("started_utc"))),
                Listened = TimeSpan.FromMilliseconds(reader.GetInt64(reader.GetOrdinal("listened_ms"))),
                Completed = reader.GetInt32(reader.GetOrdinal("completed")) != 0
            });
        }

        return list;
    }

    public void Clear()
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM listening_history";
        command.ExecuteNonQuery();
    }
}

public sealed class FolderRepository : IFolderStore
{
    private readonly SqliteDatabase _database;
    public FolderRepository(SqliteDatabase database) => _database = database;

    public IReadOnlyList<LibraryFolder> GetAll()
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM library_folders ORDER BY path";
        var list = new List<LibraryFolder>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new LibraryFolder
            {
                Id = Guid.Parse(reader.GetString(reader.GetOrdinal("id"))),
                Path = reader.GetString(reader.GetOrdinal("path")),
                AddedUtc = Sql.Time(reader.GetString(reader.GetOrdinal("added_utc")))
            });
        }

        return list;
    }

    public void Add(LibraryFolder folder)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO library_folders (id, path, added_utc) VALUES ($id, $path, $added)
            ON CONFLICT(path) DO NOTHING
            """;
        command.Add("$id", folder.Id.ToString());
        command.Add("$path", TrackIdentity.NormalizePath(folder.Path));
        command.Add("$added", Sql.Time(folder.AddedUtc));
        command.ExecuteNonQuery();
    }

    public void Remove(Guid id)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM library_folders WHERE id = $id";
        command.Add("$id", id.ToString());
        command.ExecuteNonQuery();
    }
}

public sealed class SettingsRepository : ISettingsStore
{
    private const string Key = "app";
    private readonly SqliteDatabase _database;
    public SettingsRepository(SqliteDatabase database) => _database = database;

    public AppSettings Load()
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM settings WHERE key = $key";
        command.Add("$key", Key);
        var json = command.ExecuteScalar() as string;
        if (string.IsNullOrWhiteSpace(json))
            return new AppSettings();

        try
        {
            return JsonSerializer.Deserialize<AppSettings>(json, Sql.Json) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO settings (key, value) VALUES ($key, $value)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value
            """;
        command.Add("$key", Key);
        command.Add("$value", JsonSerializer.Serialize(settings, Sql.Json));
        command.ExecuteNonQuery();
    }
}

public sealed class PlaybackStateRepository : IPlaybackStore
{
    private readonly SqliteDatabase _database;
    public PlaybackStateRepository(SqliteDatabase database) => _database = database;

    public PersistedPlayback Load()
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT payload FROM playback_state WHERE id = 1";
        var json = command.ExecuteScalar() as string;
        if (string.IsNullOrWhiteSpace(json))
            return new PersistedPlayback();
        try
        {
            return JsonSerializer.Deserialize<PersistedPlayback>(json, Sql.Json) ?? new PersistedPlayback();
        }
        catch
        {
            return new PersistedPlayback();
        }
    }

    public void Save(PersistedPlayback state)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO playback_state (id, payload) VALUES (1, $payload)
            ON CONFLICT(id) DO UPDATE SET payload = excluded.payload
            """;
        command.Add("$payload", JsonSerializer.Serialize(state, Sql.Json));
        command.ExecuteNonQuery();
    }
}
