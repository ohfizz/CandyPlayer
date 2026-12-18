using CandyPlayer.Application.Abstractions;
using Microsoft.Extensions.Logging;

namespace CandyPlayer.Application.Library;

public sealed record SearchHit(string Kind, string Title, string Subtitle, Guid? TrackId, Guid? PlaylistId, Track? Track);

public sealed class MusicLibraryService
{
    private readonly ITrackStore _tracks;
    private readonly IPlaylistStore _playlists;
    private readonly IFavouriteStore _favourites;
    private readonly IHistoryStore _history;
    private readonly IFolderStore _folders;
    private readonly ILibraryScanner _scanner;
    private readonly ILogger<MusicLibraryService> _logger;
    private CancellationTokenSource? _scan;

    public MusicLibraryService(
        ITrackStore tracks,
        IPlaylistStore playlists,
        IFavouriteStore favourites,
        IHistoryStore history,
        IFolderStore folders,
        ILibraryScanner scanner,
        ILogger<MusicLibraryService> logger)
    {
        _tracks = tracks;
        _playlists = playlists;
        _favourites = favourites;
        _history = history;
        _folders = folders;
        _scanner = scanner;
        _logger = logger;
    }

    public event EventHandler? Changed;

    public string? RecoveryNotice { get; set; }

    public IReadOnlyList<Track> GetTracks(bool includeMissing = false) => _tracks.GetAll(includeMissing);

    public IReadOnlyList<Track> GetPresentTracks() => _tracks.GetAll(false).Where(track => !track.IsMissing).ToArray();

    public Track? GetTrack(Guid id) => _tracks.Get(id);

    public IReadOnlyList<ArtistSummary> GetArtists()
    {
        return GetPresentTracks()
            .GroupBy(track => track.DisplayArtist, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ArtistSummary(group.Key, group.Count(), TimeSpan.FromTicks(group.Sum(track => track.Duration.Ticks))))
            .OrderBy(artist => artist.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public IReadOnlyList<AlbumSummary> GetAlbums()
    {
        return GetPresentTracks()
            .GroupBy(track => (track.DisplayAlbum, track.AlbumArtist.Length > 0 ? track.AlbumArtist : track.DisplayArtist))
            .Select(group => new AlbumSummary(
                group.Key.Item1,
                group.Key.Item2,
                group.Count(),
                TimeSpan.FromTicks(group.Sum(track => track.Duration.Ticks)),
                group.Select(track => track.ArtworkPath).FirstOrDefault(path => !string.IsNullOrWhiteSpace(path))))
            .OrderBy(album => album.Album, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public IReadOnlyList<GenreSummary> GetGenres()
    {
        return GetPresentTracks()
            .Where(track => !string.IsNullOrWhiteSpace(track.Genre))
            .GroupBy(track => track.Genre, StringComparer.OrdinalIgnoreCase)
            .Select(group => new GenreSummary(group.Key, group.Count()))
            .OrderBy(genre => genre.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public IReadOnlyList<Track> GetByArtist(string artist) =>
        TrackSorting.Apply(GetPresentTracks().Where(track => track.DisplayArtist.Equals(artist, StringComparison.OrdinalIgnoreCase)), TrackSort.Album).ToArray();

    public IReadOnlyList<Track> GetByAlbum(string album, string artist) =>
        TrackSorting.Apply(GetPresentTracks().Where(track =>
            track.DisplayAlbum.Equals(album, StringComparison.OrdinalIgnoreCase)
            && (track.AlbumArtist.Equals(artist, StringComparison.OrdinalIgnoreCase) || track.DisplayArtist.Equals(artist, StringComparison.OrdinalIgnoreCase))), TrackSort.TrackNumber).ToArray();

    public IReadOnlyList<Track> GetByGenre(string genre) =>
        TrackSorting.Apply(GetPresentTracks().Where(track => track.Genre.Equals(genre, StringComparison.OrdinalIgnoreCase)), TrackSort.Artist).ToArray();

    public IReadOnlyList<LibraryFolder> GetFolders() => _folders.GetAll();

    public IReadOnlyList<Track> GetFavourites()
    {
        var ids = _favourites.GetAll().ToHashSet();
        return GetPresentTracks().Where(track => ids.Contains(track.Id)).OrderBy(track => track.DisplayTitle, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public bool IsFavourite(Guid trackId) => _favourites.IsFavourite(trackId);

    public void SetFavourite(Guid trackId, bool favourite)
    {
        _favourites.Set(trackId, favourite);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<Track> GetRecentlyAdded(int count) =>
        GetPresentTracks().OrderByDescending(track => track.DateAddedUtc).Take(count).ToArray();

    public IReadOnlyList<HistoryRow> GetRecent(int count)
    {
        var rows = new List<HistoryRow>();
        var seen = new HashSet<Guid>();
        foreach (var entry in _history.GetRecent(Math.Max(count * 4, count)))
        {
            if (!seen.Add(entry.TrackId))
                continue;
            var track = _tracks.Get(entry.TrackId);
            if (track is null || track.IsMissing)
                continue;
            rows.Add(new HistoryRow(entry, track));
            if (rows.Count == count)
                break;
        }

        return rows;
    }

    public void ClearHistory()
    {
        _history.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<SearchHit> Search(string? query, int limit = 40)
    {
        if (string.IsNullOrWhiteSpace(query))
            return [];

        var tracks = new List<SearchHit>();
        foreach (var track in GetPresentTracks())
        {
            var document = string.IsNullOrWhiteSpace(track.SearchText)
                ? TrackText.BuildSearchText(track.Title, track.Artist, track.Album, track.AlbumArtist, track.Genre, Path.GetFileName(track.FilePath))
                : track.SearchText;
            if (!TextMatch.Matches(document, query))
                continue;
            tracks.Add(new SearchHit("Track", track.DisplayTitle, $"{track.DisplayArtist} · {track.DisplayAlbum}", track.Id, null, track));
        }

        var others = new List<SearchHit>();
        foreach (var artist in GetArtists())
        {
            if (!TextMatch.Matches(TextMatch.Normalize(artist.Name), query))
                continue;
            others.Add(new SearchHit("Artist", artist.Name, $"{artist.TrackCount} tracks", null, null, null));
        }

        foreach (var album in GetAlbums())
        {
            if (!TextMatch.Matches(TextMatch.Normalize(album.Album + " " + album.Artist), query))
                continue;
            others.Add(new SearchHit("Album", album.Album, album.Artist, null, null, null));
        }

        foreach (var playlist in _playlists.GetAll())
        {
            if (!TextMatch.Matches(TextMatch.Normalize(playlist.Name), query))
                continue;
            others.Add(new SearchHit("Playlist", playlist.Name, $"{playlist.TrackIds.Count} tracks", null, playlist.Id, null));
        }

        var reserved = Math.Min(others.Count, Math.Min(8, Math.Max(0, limit)));
        var hits = new List<SearchHit>(limit);
        hits.AddRange(tracks.Take(Math.Max(0, limit - reserved)));
        hits.AddRange(others.Take(limit - hits.Count));
        return hits;
    }

    public void RemoveTrack(Guid id)
    {
        _tracks.Remove(id);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void RemoveFolder(Guid id)
    {
        _folders.Remove(id);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public Task<ScanResult> ImportAsync(IReadOnlyList<string> files, IProgress<ScanProgress>? progress)
    {
        var token = BeginScan();
        return FinishScan(_scanner.ImportAsync(files, progress, token));
    }

    public Task<ScanResult> AddFolderAsync(string path, IProgress<ScanProgress>? progress)
    {
        var normalized = TrackIdentity.NormalizePath(path);
        var existing = _folders.GetAll().FirstOrDefault(folder => TrackIdentity.SamePath(folder.Path, normalized));
        var folder = existing ?? new LibraryFolder { Id = Guid.NewGuid(), Path = normalized, AddedUtc = DateTime.UtcNow };
        if (existing is null)
            _folders.Add(folder);
        var token = BeginScan();
        return FinishScan(_scanner.ScanFolderAsync(folder, progress, token));
    }

    public Task<ScanResult> RescanAsync(IProgress<ScanProgress>? progress)
    {
        var token = BeginScan();
        return FinishScan(_scanner.RescanAsync(progress, token));
    }

    public void CancelScan() => _scan?.Cancel();

    private CancellationToken BeginScan()
    {
        _scan?.Cancel();
        _scan = new CancellationTokenSource();
        return _scan.Token;
    }

    private async Task<ScanResult> FinishScan(Task<ScanResult> work)
    {
        var ui = SynchronizationContext.Current;
        try
        {
            var result = await work.ConfigureAwait(false);
            Notify(ui);
            return result;
        }
        catch (OperationCanceledException)
        {
            Notify(ui);
            return new ScanResult(0, 0, 0, 0, 0, true, []);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Library scan failed.");
            throw;
        }
    }

    private void Notify(SynchronizationContext? ui)
    {
        if (ui is null || SynchronizationContext.Current == ui)
            Changed?.Invoke(this, EventArgs.Empty);
        else
            ui.Post(_ => Changed?.Invoke(this, EventArgs.Empty), null);
    }
}

public sealed class PlaylistService
{
    private readonly IPlaylistStore _playlists;
    private readonly ITrackStore _tracks;

    public PlaylistService(IPlaylistStore playlists, ITrackStore tracks)
    {
        _playlists = playlists;
        _tracks = tracks;
    }

    public event EventHandler? Changed;

    public IReadOnlyList<Playlist> GetAll() => _playlists.GetAll();

    public Playlist? Get(Guid id) => _playlists.Get(id);

    public Playlist Create(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
            throw new InvalidOperationException("Playlist name cannot be empty.");

        var playlist = new Playlist
        {
            Id = Guid.NewGuid(),
            Name = trimmed,
            CreatedUtc = DateTime.UtcNow,
            UpdatedUtc = DateTime.UtcNow
        };
        _playlists.Save(playlist);
        Changed?.Invoke(this, EventArgs.Empty);
        return playlist;
    }

    public void Rename(Guid id, string name)
    {
        var playlist = Require(id);
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
            throw new InvalidOperationException("Playlist name cannot be empty.");
        playlist.Name = trimmed;
        playlist.UpdatedUtc = DateTime.UtcNow;
        _playlists.Save(playlist);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Delete(Guid id)
    {
        _playlists.Delete(id);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void AddTracks(Guid id, IReadOnlyList<Guid> trackIds)
    {
        var playlist = Require(id);
        foreach (var trackId in trackIds)
        {
            if (_tracks.Get(trackId) is null)
                continue;
            if (!playlist.TrackIds.Contains(trackId))
                playlist.TrackIds.Add(trackId);
        }

        playlist.UpdatedUtc = DateTime.UtcNow;
        _playlists.Save(playlist);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void RemoveAt(Guid id, int index)
    {
        var playlist = Require(id);
        if (index < 0 || index >= playlist.TrackIds.Count)
            return;
        playlist.TrackIds.RemoveAt(index);
        playlist.UpdatedUtc = DateTime.UtcNow;
        _playlists.Save(playlist);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Move(Guid id, int from, int to)
    {
        var playlist = Require(id);
        if (from == to || from < 0 || to < 0 || from >= playlist.TrackIds.Count || to >= playlist.TrackIds.Count)
            return;
        var trackId = playlist.TrackIds[from];
        playlist.TrackIds.RemoveAt(from);
        playlist.TrackIds.Insert(to, trackId);
        playlist.UpdatedUtc = DateTime.UtcNow;
        _playlists.Save(playlist);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<Track> GetTracks(Guid id)
    {
        var playlist = _playlists.Get(id);
        if (playlist is null)
            return [];

        var tracks = new List<Track>();
        foreach (var trackId in playlist.TrackIds)
        {
            var track = _tracks.Get(trackId);
            if (track is not null)
                tracks.Add(track);
        }

        return tracks;
    }

    public TimeSpan Duration(Guid id) =>
        TimeSpan.FromTicks(GetTracks(id).Sum(track => track.Duration.Ticks));

    private Playlist Require(Guid id) =>
        _playlists.Get(id) ?? throw new InvalidOperationException("Playlist was not found.");
}

public sealed class SettingsService
{
    private readonly ISettingsStore _store;
    private readonly IStartupRegistration _startup;

    public SettingsService(ISettingsStore store, IStartupRegistration startup)
    {
        _store = store;
        _startup = startup;
        Current = store.Load();
    }

    public AppSettings Current { get; private set; }

    public event EventHandler? Changed;

    public void Update(Action<AppSettings> edit)
    {
        var copy = Current.Clone();
        edit(copy);
        copy.EqualizerGains = EqualizerBands.Clamp(copy.EqualizerGains);
        copy.DefaultVolume = Math.Clamp(copy.DefaultVolume, 0f, 1f);
        if (string.IsNullOrWhiteSpace(copy.Density))
            copy.Density = "Comfortable";
        _store.Save(copy);
        _startup.SetStartWithWindows(copy.StartWithWindows);
        Current = copy;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Reload()
    {
        Current = _store.Load();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
