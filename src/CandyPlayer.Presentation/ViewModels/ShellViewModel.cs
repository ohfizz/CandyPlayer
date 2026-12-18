using System.Collections.ObjectModel;
using System.Windows.Threading;
using CandyPlayer.Application.Library;
using CandyPlayer.Application.Playback;
using CandyPlayer.Domain.Library;
using CandyPlayer.Domain.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CandyPlayer;

public partial class ShellViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly MusicLibraryService _music;
    private readonly PlaybackService _playback;
    private readonly Dispatcher _dispatcher;
    private int _searchVersion;

    public ShellViewModel(
        PlaybackBarViewModel player,
        HomeViewModel home,
        LibraryViewModel library,
        PlaylistsViewModel playlists,
        RecentPageViewModel recent,
        LikedPageViewModel liked,
        QueueViewModel queue,
        SettingsViewModel settings,
        MusicLibraryService music,
        PlaybackService playback,
        SettingsService appSettings)
    {
        Player = player;
        Home = home;
        Library = library;
        Playlists = playlists;
        Recent = recent;
        Liked = liked;
        Queue = queue;
        Settings = settings;
        _settings = appSettings;
        _music = music;
        _playback = playback;
        _dispatcher = Dispatcher.CurrentDispatcher;
        music.Changed += (_, _) => SearchIfNeeded();
        if (Enum.TryParse<AppPage>(appSettings.Current.LastPage, out var page))
            Page = page;
    }

    public PlaybackBarViewModel Player { get; }
    public HomeViewModel Home { get; }
    public LibraryViewModel Library { get; }
    public PlaylistsViewModel Playlists { get; }
    public RecentPageViewModel Recent { get; }
    public LikedPageViewModel Liked { get; }
    public QueueViewModel Queue { get; }
    public SettingsViewModel Settings { get; }
    public ObservableCollection<SearchHit> SearchHits { get; } = [];

    [ObservableProperty] private AppPage page = AppPage.Home;
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private bool searchOpen;
    [ObservableProperty] private bool searchEmpty;
    [ObservableProperty] private bool equalizerOpen;
    [ObservableProperty] private bool nowPlayingOpen = true;
    [ObservableProperty] private bool compact;

    partial void OnPageChanged(AppPage value)
    {
        _settings.Update(settings => settings.LastPage = value.ToString());
        if (value == AppPage.Recent) Recent.Reload();
        if (value == AppPage.Liked) Liked.Reload();
        if (value == AppPage.Home) Home.Refresh();
    }

    partial void OnSearchTextChanged(string value) => _ = DebouncedSearch();

    [RelayCommand] private void Navigate(AppPage page) => Page = page;

    [RelayCommand]
    private void OpenPlaylist(Playlist? playlist)
    {
        if (playlist is null) return;
        Playlists.Selected = Playlists.Playlists.FirstOrDefault(item => item.Id == playlist.Id) ?? playlist;
        Page = AppPage.Playlists;
    }
    [RelayCommand]
    private void CloseSearch()
    {
        SearchOpen = false;
        SearchEmpty = false;
        SearchText = "";
    }

    public void AcceptSearch()
    {
        if (!SearchOpen)
            return;
        OpenHit(SearchHits.FirstOrDefault());
    }

    [RelayCommand]
    private void OpenHit(SearchHit? hit)
    {
        if (hit is null)
            return;

        if (hit.Track is Track track)
        {
            var list = _music.GetPresentTracks().ToList();
            var index = list.FindIndex(item => item.Id == track.Id);
            if (index < 0)
                _playback.PlayTracks([track], 0);
            else
                _playback.PlayTracks(list, index);
        }
        else if (hit.Kind == "Playlist" && hit.PlaylistId is Guid playlistId)
        {
            Playlists.Selected = Playlists.Playlists.FirstOrDefault(item => item.Id == playlistId) ?? Playlists.Selected;
            Page = AppPage.Playlists;
        }
        else if (hit.Kind is "Artist" or "Album")
        {
            Page = AppPage.Library;
            Library.ShowTracksCommand.Execute(null);
            Library.Filter = hit.Title;
        }
        else
        {
            Page = AppPage.Library;
        }

        SearchOpen = false;
    }
    [RelayCommand] private void ToggleEqualizer() => EqualizerOpen = !EqualizerOpen;
    [RelayCommand] private void ToggleNowPlaying() => NowPlayingOpen = !NowPlayingOpen;

    [RelayCommand]
    private void OpenLibrary(string? mode)
    {
        Page = AppPage.Library;
        switch (mode)
        {
            case "Artists": Library.ShowArtistsCommand.Execute(null); break;
            case "Albums": Library.ShowAlbumsCommand.Execute(null); break;
            case "Genres": Library.ShowGenresCommand.Execute(null); break;
            case "Folders": Library.ShowFoldersCommand.Execute(null); break;
            default: Library.ShowTracksCommand.Execute(null); break;
        }
    }

    public void HandleShortcut(string action)
    {
        switch (action)
        {
            case ShortcutAction.PlayPause: Player.TogglePlayCommand.Execute(null); break;
            case ShortcutAction.Next: Player.NextCommand.Execute(null); break;
            case ShortcutAction.Previous: Player.PreviousCommand.Execute(null); break;
            case ShortcutAction.Stop: Player.StopCommand.Execute(null); break;
            case ShortcutAction.VolumeUp: Player.Volume = Math.Min(1, Player.Volume + 0.05); break;
            case ShortcutAction.VolumeDown: Player.Volume = Math.Max(0, Player.Volume - 0.05); break;
            case ShortcutAction.Mute: Player.ToggleMuteCommand.Execute(null); break;
        }
    }

    private async Task DebouncedSearch()
    {
        var version = Interlocked.Increment(ref _searchVersion);
        try
        {
            await Task.Delay(180).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return;
        }

        if (version != Volatile.Read(ref _searchVersion))
            return;

        var query = SearchText;
        IReadOnlyList<SearchHit> hits = [];
        if (!string.IsNullOrWhiteSpace(query))
        {
            try
            {
                hits = _music.Search(query);
            }
            catch (Exception)
            {
                hits = [];
            }
        }

        if (version != Volatile.Read(ref _searchVersion))
            return;

        try
        {
            await _dispatcher.InvokeAsync(() =>
            {
                if (version != _searchVersion)
                    return;

                SearchHits.Clear();
                if (string.IsNullOrWhiteSpace(SearchText))
                {
                    SearchOpen = false;
                    SearchEmpty = false;
                    return;
                }

                foreach (var hit in hits)
                    SearchHits.Add(hit);
                SearchEmpty = hits.Count == 0;
                SearchOpen = true;
            });
        }
        catch (Exception)
        {
            // The window can close while a search is still waiting to publish.
        }
    }

    private IReadOnlyList<SearchHit> LibrarySearch(string query) => _music.Search(query);

    private void SearchIfNeeded()
    {
        if (SearchOpen && !string.IsNullOrWhiteSpace(SearchText))
            _ = DebouncedSearch();
    }
}
