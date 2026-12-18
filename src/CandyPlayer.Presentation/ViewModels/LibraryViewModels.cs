using System.Collections.ObjectModel;
using System.Diagnostics;
using CandyPlayer.Application.Abstractions;
using CandyPlayer.Application.Library;
using CandyPlayer.Application.Playback;
using CandyPlayer.Domain.Audio;
using CandyPlayer.Domain.Library;
using CandyPlayer.Domain.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CandyPlayer;

public enum AppPage { Home, Library, Playlists, Recent, Liked, Queue, Settings }

public partial class HomeViewModel : ObservableObject
{
    private readonly MusicLibraryService _library;
    private readonly PlaybackService _playback;
    private readonly PlaylistService _playlistService;
    private readonly IPlaybackStore _playbackStore;
    private readonly IUserDialogs _dialogs;

    public HomeViewModel(MusicLibraryService library, PlaybackService playback, PlaylistService playlists, IPlaybackStore playbackStore, IUserDialogs dialogs)
    {
        _library = library;
        _playback = playback;
        _playlistService = playlists;
        _playbackStore = playbackStore;
        _dialogs = dialogs;
        _library.Changed += (_, _) => Refresh();
        _playlistService.Changed += (_, _) => Refresh();
        Refresh();
    }

    public ObservableCollection<Track> Recent { get; } = [];
    public ObservableCollection<Track> Added { get; } = [];
    public ObservableCollection<Track> Favourites { get; } = [];
    public ObservableCollection<Playlist> Playlists { get; } = [];
    [ObservableProperty] private bool isEmpty = true;
    [ObservableProperty] private Track? continueTrack;
    [ObservableProperty] private string continueSubtitle = "";
    [ObservableProperty] private string continueClock = "";
    [ObservableProperty] private double continueRatio;
    [ObservableProperty] private int trackCount;
    [ObservableProperty] private int playlistCount;
    [ObservableProperty] private int likedCount;
    [ObservableProperty] private int playedCount;
    [ObservableProperty] private string todayText = "";

    public void Refresh()
    {
        Replace(Recent, _library.GetRecent(8).Select(row => row.Track!).Where(track => track is not null));
        Replace(Added, _library.GetRecentlyAdded(8));
        Replace(Favourites, _library.GetFavourites().Take(8));
        Replace(Playlists, _playlistService.GetAll().Take(6));
        var present = _library.GetPresentTracks();
        IsEmpty = present.Count == 0;
        TrackCount = present.Count;
        PlaylistCount = _playlistService.GetAll().Count;
        LikedCount = _library.GetFavourites().Count;
        PlayedCount = _library.GetRecent(200).Count;
        TodayText = DateTime.Now.ToString("dddd, d MMM yyyy");
        var recent = _library.GetRecent(1).FirstOrDefault();
        ContinueTrack = recent?.Track;
        ContinueSubtitle = DescribeContinue(recent);
        var saved = _playbackStore.Load();
        if (recent?.Track is not null && saved.CurrentTrackId == recent.Track.Id && recent.Track.Duration.TotalSeconds > 0 && saved.PositionMs > 0)
        {
            var position = TimeSpan.FromMilliseconds(Math.Min(saved.PositionMs, recent.Track.Duration.TotalMilliseconds));
            ContinueRatio = position.TotalSeconds / recent.Track.Duration.TotalSeconds;
            ContinueClock = $"{Clock.Format(position)} / {Clock.Format(recent.Track.Duration)}";
        }
        else if (recent?.Track is not null)
        {
            ContinueRatio = 0;
            ContinueClock = $"0:00 / {Clock.Format(recent.Track.Duration)}";
        }
        else
        {
            ContinueRatio = 0;
            ContinueClock = "";
        }
    }

    private string DescribeContinue(HistoryRow? recent)
    {
        if (recent?.Track is null)
            return "";
        var saved = _playbackStore.Load();
        var when = recent.Entry.StartedUtc.ToLocalTime().ToString("g");
        if (saved.CurrentTrackId == recent.Track.Id && saved.PositionMs > 0)
            return $"Resume from {Clock.Format(TimeSpan.FromMilliseconds(saved.PositionMs))} · played {when}";
        return $"Played {when}";
    }

    public void LoadPlaylists(IEnumerable<Playlist> playlists) => Replace(Playlists, playlists.Take(6));

    [RelayCommand] private Task OpenFiles() => Import(play: true);
    [RelayCommand] private Task AddFolder() => AddFolderCore();
    [RelayCommand] private void Play(Track? track) => Start(track, resume: false);

    [RelayCommand]
    private void Continue() => Start(ContinueTrack, resume: true);

    private void Start(Track? track, bool resume)
    {
        if (track is null) return;
        var list = _library.GetPresentTracks().ToList();
        var index = list.FindIndex(item => item.Id == track.Id);
        TimeSpan? position = null;
        if (resume)
        {
            var saved = _playbackStore.Load();
            if (saved.CurrentTrackId == track.Id && saved.PositionMs > 0)
                position = TimeSpan.FromMilliseconds(saved.PositionMs);
        }

        _playback.PlayTracks(index >= 0 ? list : [track], Math.Max(0, index), position);
    }

    private async Task Import(bool play)
    {
        var files = _dialogs.PickAudioFiles();
        if (files is null || files.Length == 0) return;
        var result = await _library.ImportAsync(files, null);
        if (play)
        {
            var imported = files.Select(path => _library.GetPresentTracks().FirstOrDefault(track => track.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase))).Where(track => track is not null).Cast<Track>().ToList();
            if (imported.Count > 0)
                _playback.PlayTracks(imported, 0);
        }
        if (result.Failed > 0)
            _dialogs.Notify("Import finished", string.Join(Environment.NewLine, result.Errors.Take(6)));
    }

    private async Task AddFolderCore()
    {
        var folder = _dialogs.PickFolder();
        if (string.IsNullOrWhiteSpace(folder)) return;
        await _library.AddFolderAsync(folder, null);
    }

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
            target.Add(item);
    }
}

public partial class LibraryViewModel : ObservableObject
{
    private readonly MusicLibraryService _library;
    private readonly PlaybackService _playback;
    private readonly PlaylistService _playlists;
    private readonly IUserDialogs _dialogs;
    private List<Track> _source = [];

    public LibraryViewModel(MusicLibraryService library, PlaybackService playback, PlaylistService playlists, IUserDialogs dialogs)
    {
        _library = library;
        _playback = playback;
        _playlists = playlists;
        _dialogs = dialogs;
        _library.Changed += (_, _) => Reload();
        Reload();
    }

    public ObservableCollection<Track> Tracks { get; } = [];
    public ObservableCollection<ArtistSummary> Artists { get; } = [];
    public ObservableCollection<AlbumSummary> Albums { get; } = [];
    public ObservableCollection<GenreSummary> Genres { get; } = [];
    public ObservableCollection<LibraryFolder> Folders { get; } = [];
    public Array Sorts { get; } = Enum.GetValues<TrackSort>();
    [ObservableProperty] private string mode = "Tracks";
    [ObservableProperty] private string filter = "";
    [ObservableProperty] private TrackSort sort = TrackSort.Title;
    [ObservableProperty] private bool isScanning;
    [ObservableProperty] private string scanStatus = "";
    [ObservableProperty] private string? notice;
    [ObservableProperty] private bool isEmpty;

    partial void OnFilterChanged(string value) => Apply();
    partial void OnSortChanged(TrackSort value) => Apply();

    [RelayCommand] private void ShowTracks() { Mode = "Tracks"; _source = _library.GetPresentTracks().ToList(); Apply(); }
    [RelayCommand] private void ShowArtists() { Mode = "Artists"; ReloadLists(); }
    [RelayCommand] private void ShowAlbums() { Mode = "Albums"; ReloadLists(); }
    [RelayCommand] private void ShowGenres() { Mode = "Genres"; ReloadLists(); }
    [RelayCommand] private void ShowFolders() { Mode = "Folders"; ReloadLists(); }

    [RelayCommand]
    private void OpenArtist(ArtistSummary? artist)
    {
        if (artist is null) return;
        Mode = "Tracks";
        _source = _library.GetByArtist(artist.Name).ToList();
        Apply();
    }

    [RelayCommand]
    private void OpenAlbum(AlbumSummary? album)
    {
        if (album is null) return;
        Mode = "Tracks";
        _source = _library.GetByAlbum(album.Album, album.Artist).ToList();
        Apply();
    }

    [RelayCommand]
    private void OpenGenre(GenreSummary? genre)
    {
        if (genre is null) return;
        Mode = "Tracks";
        _source = _library.GetByGenre(genre.Name).ToList();
        Apply();
    }

    public Task ImportPaths(IReadOnlyList<string> files) => RunScan(() => _library.ImportAsync(files, Progress()));

    [RelayCommand] private async Task Import()
    {
        var files = _dialogs.PickAudioFiles();
        if (files is null || files.Length == 0) return;
        await RunScan(() => _library.ImportAsync(files, Progress()));
    }

    [RelayCommand] private async Task AddFolder()
    {
        var folder = _dialogs.PickFolder();
        if (string.IsNullOrWhiteSpace(folder)) return;
        await RunScan(() => _library.AddFolderAsync(folder, Progress()));
    }

    [RelayCommand] private Task Rescan() => RunScan(() => _library.RescanAsync(Progress()));
    [RelayCommand] private void CancelScan() => _library.CancelScan();

    [RelayCommand] private void Play(Track? track) => PlayList(track);
    [RelayCommand] private void Enqueue(Track? track)
    {
        if (track is not null)
            _playback.Enqueue([track]);
    }

    [RelayCommand] private void ToggleFavourite(Track? track)
    {
        if (track is null) return;
        _library.SetFavourite(track.Id, !_library.IsFavourite(track.Id));
    }

    [RelayCommand]
    private void AddToPlaylist(Track? track)
    {
        if (track is null) return;
        var playlist = _dialogs.PickPlaylist(_playlists.GetAll());
        if (playlist is null) return;
        _playlists.AddTracks(playlist.Id, [track.Id]);
    }

    [RelayCommand]
    private void Remove(Track? track)
    {
        if (track is null) return;
        if (_dialogs.Confirm("Remove from library", $"Remove {track.DisplayTitle} from CandyPlayer? The file stays on disk."))
            _library.RemoveTrack(track.Id);
    }

    [RelayCommand]
    private void ShowInFolder(Track? track)
    {
        if (track is null || !File.Exists(track.FilePath)) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{track.FilePath}\"") { UseShellExecute = true });
    }

    public bool IsFavourite(Track track) => _library.IsFavourite(track.Id);

    private void PlayList(Track? track)
    {
        if (track is null) return;
        var list = Tracks.ToList();
        var index = list.FindIndex(item => item.Id == track.Id);
        _playback.PlayTracks(list, Math.Max(0, index));
    }

    private async Task RunScan(Func<Task<ScanResult>> work)
    {
        IsScanning = true;
        try
        {
            var result = await work();
            Notice = result.Cancelled
                ? "Scan cancelled."
                : $"Added {result.Added}, updated {result.Updated}, skipped {result.Skipped}, missing {result.Missing}, failed {result.Failed}.";
            if (result.Errors.Count > 0)
                Notice += " " + result.Errors[0];
        }
        catch (Exception ex)
        {
            Notice = ex.Message;
        }
        finally
        {
            IsScanning = false;
            ScanStatus = "";
            Reload();
        }
    }

    private Progress<ScanProgress> Progress() => new(progress =>
        ScanStatus = $"{progress.Processed} / {Math.Max(progress.Total, progress.Processed)} · {progress.FileName}");

    private void Reload()
    {
        if (!string.IsNullOrEmpty(_library.RecoveryNotice))
            Notice = _library.RecoveryNotice;
        ReloadLists();
        if (Mode == "Tracks")
        {
            _source = _library.GetPresentTracks().ToList();
            Apply();
        }
        IsEmpty = _library.GetPresentTracks().Count == 0;
    }

    private void ReloadLists()
    {
        Fill(Artists, _library.GetArtists());
        Fill(Albums, _library.GetAlbums());
        Fill(Genres, _library.GetGenres());
        Fill(Folders, _library.GetFolders());
    }

    private void Apply()
    {
        var query = TextMatch.Normalize(Filter);
        IEnumerable<Track> rows = TrackSorting.Apply(_source, Sort);
        if (query.Length > 0)
            rows = rows.Where(track => TextMatch.Matches(track.SearchText, Filter));
        Fill(Tracks, rows);
        IsEmpty = _library.GetPresentTracks().Count == 0 && Tracks.Count == 0;
    }

    private static void Fill<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
            target.Add(item);
    }
}
