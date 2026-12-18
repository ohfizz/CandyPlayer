using System.Collections.ObjectModel;
using CandyPlayer.Application.Abstractions;
using CandyPlayer.Application.Library;
using CandyPlayer.Application.Playback;
using CandyPlayer.Domain.Audio;
using CandyPlayer.Domain.Library;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CandyPlayer;

public partial class PlaylistsViewModel : ObservableObject
{
    private readonly PlaylistService _playlists;
    private readonly MusicLibraryService _library;
    private readonly PlaybackService _playback;
    private readonly IUserDialogs _dialogs;

    public PlaylistsViewModel(PlaylistService playlists, MusicLibraryService library, PlaybackService playback, IUserDialogs dialogs)
    {
        _playlists = playlists;
        _library = library;
        _playback = playback;
        _dialogs = dialogs;
        _playlists.Changed += (_, _) => Reload();
        Reload();
    }

    public ObservableCollection<Playlist> Playlists { get; } = [];
    public ObservableCollection<Track> Tracks { get; } = [];
    [ObservableProperty] private Playlist? selected;
    [ObservableProperty] private string summary = "No playlist selected";
    [ObservableProperty] private bool hasTracks;

    partial void OnSelectedChanged(Playlist? value) => LoadTracks();

    [RelayCommand]
    private void Create()
    {
        var name = _dialogs.Prompt("New playlist", "Name", "New playlist");
        if (string.IsNullOrWhiteSpace(name)) return;
        Selected = _playlists.Create(name);
    }

    [RelayCommand]
    private void Rename()
    {
        if (Selected is null) return;
        var name = _dialogs.Prompt("Rename playlist", "Name", Selected.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        _playlists.Rename(Selected.Id, name);
    }

    [RelayCommand]
    private void Delete()
    {
        if (Selected is null) return;
        if (_dialogs.Confirm("Delete playlist", $"Delete {Selected.Name}? Music files are not deleted."))
            _playlists.Delete(Selected.Id);
    }

    [RelayCommand] private void Play() => Play(shuffle: false);
    [RelayCommand] private void ShufflePlay() => Play(shuffle: true);
    [RelayCommand] private void AddToQueue()
    {
        if (Tracks.Count > 0)
            _playback.Enqueue(Tracks.ToList());
    }

    [RelayCommand] private void PlayTrack(Track? track)
    {
        if (track is null || Selected is null) return;
        var list = Tracks.ToList();
        _playback.PlayTracks(list, Math.Max(0, list.FindIndex(item => item.Id == track.Id)));
    }

    [RelayCommand]
    private void RemoveTrack(Track? track)
    {
        if (track is null || Selected is null) return;
        var index = Tracks.ToList().FindIndex(item => item.Id == track.Id);
        if (index >= 0)
            _playlists.RemoveAt(Selected.Id, index);
    }

    [RelayCommand]
    private void MoveUp(Track? track) => Move(track, -1);
    [RelayCommand]
    private void MoveDown(Track? track) => Move(track, 1);

    private void Move(Track? track, int delta)
    {
        if (track is null || Selected is null) return;
        var index = Tracks.ToList().FindIndex(item => item.Id == track.Id);
        var target = index + delta;
        if (index >= 0 && target >= 0 && target < Tracks.Count)
            _playlists.Move(Selected.Id, index, target);
    }

    private void Play(bool shuffle)
    {
        if (Tracks.Count == 0) return;
        _playback.SetShuffle(shuffle);
        _playback.PlayTracks(Tracks.ToList(), 0);
    }

    private void Reload()
    {
        var id = Selected?.Id;
        Playlists.Clear();
        foreach (var playlist in _playlists.GetAll())
            Playlists.Add(playlist);
        Selected = Playlists.FirstOrDefault(playlist => playlist.Id == id) ?? Playlists.FirstOrDefault();
        LoadTracks();
    }

    private void LoadTracks()
    {
        Tracks.Clear();
        if (Selected is null)
        {
            Summary = "Create a playlist to collect tracks.";
            HasTracks = false;
            return;
        }
        foreach (var track in _playlists.GetTracks(Selected.Id))
            Tracks.Add(track);
        HasTracks = Tracks.Count > 0;
        var duration = _playlists.Duration(Selected.Id);
        Summary = $"{Tracks.Count} tracks · {Clock.Format(duration)}";
    }
}

public sealed class RecentPageViewModel : CollectionViewModel
{
    public RecentPageViewModel(MusicLibraryService library, PlaybackService playback, IUserDialogs dialogs) : base(library, playback, dialogs, false) { }
}

public sealed class LikedPageViewModel : CollectionViewModel
{
    public LikedPageViewModel(MusicLibraryService library, PlaybackService playback, IUserDialogs dialogs) : base(library, playback, dialogs, true) { }
}

public partial class CollectionViewModel : ObservableObject
{
    private readonly MusicLibraryService _library;
    private readonly PlaybackService _playback;
    private readonly IUserDialogs _dialogs;
    public CollectionViewModel(MusicLibraryService library, PlaybackService playback, IUserDialogs dialogs, bool favourites)
    {
        _library = library;
        _playback = playback;
        _dialogs = dialogs;
        Favourites = favourites;
        _library.Changed += (_, _) => Reload();
        Reload();
    }

    public bool Favourites { get; }
    public ObservableCollection<CollectionItem> Tracks { get; } = [];
    [ObservableProperty] private bool isEmpty = true;
    [ObservableProperty] private string emptyText = "";

    [RelayCommand] private void Play(CollectionItem? item)
    {
        if (item is null) return;
        var list = Tracks.Select(row => row.Track).ToList();
        _playback.PlayTracks(list, Math.Max(0, list.FindIndex(track => track.Id == item.Track.Id)));
    }

    [RelayCommand]
    private void ClearHistory()
    {
        if (_dialogs.Confirm("Clear history", "Clear recently played? Your music files are not deleted."))
            _library.ClearHistory();
    }

    public void Reload()
    {
        Tracks.Clear();
        if (Favourites)
        {
            foreach (var track in _library.GetFavourites())
                Tracks.Add(new CollectionItem(track, track.DisplayAlbum));
            EmptyText = "Heart a track and it will stay here.";
        }
        else
        {
            foreach (var row in _library.GetRecent(100))
            {
                if (row.Track is null) continue;
                var listened = Clock.Format(row.Entry.Listened);
                Tracks.Add(new CollectionItem(row.Track, $"Played {row.Entry.StartedUtc.ToLocalTime():g} · listened {listened}"));
            }
            EmptyText = "Tracks you actually listen to will show up here.";
        }
        IsEmpty = Tracks.Count == 0;
    }
}

public sealed class CollectionItem
{
    public CollectionItem(Track track, string meta)
    {
        Track = track;
        Meta = meta;
    }

    public Track Track { get; }
    public string Title => Track.DisplayTitle;
    public string Artist => Track.DisplayArtist;
    public string? ArtworkPath => Track.ArtworkPath;
    public TimeSpan Duration => Track.Duration;
    public string Meta { get; }
}

public partial class QueueViewModel : ObservableObject
{
    private readonly PlaybackService _playback;
    private readonly IUserDialogs _dialogs;
    public QueueViewModel(PlaybackService playback, IUserDialogs dialogs)
    {
        _playback = playback;
        _dialogs = dialogs;
        _playback.Changed += (_, _) => Reload();
        Reload();
    }

    public ObservableCollection<QueueRow> Items { get; } = [];
    public ObservableCollection<QueueRow> UpNext { get; } = [];
    [ObservableProperty] private bool isEmpty = true;

    [RelayCommand] private void Play(QueueRow? row)
    {
        if (row is not null)
            _playback.PlayQueueIndex(row.Index);
    }
    [RelayCommand] private void Remove(QueueRow? row)
    {
        if (row is not null)
            _playback.RemoveFromQueue(row.Index);
    }
    [RelayCommand] private void MoveUp(QueueRow? row) => Move(row, -1);
    [RelayCommand] private void MoveDown(QueueRow? row) => Move(row, 1);
    [RelayCommand]
    private void Clear()
    {
        if (_dialogs.Confirm("Clear queue", "Remove every track from the queue? Playback stops. Files stay on disk."))
            _playback.ClearQueue();
    }
    public void MoveQueue(int from, int to) => _playback.MoveQueueItem(from, to);

    private void Move(QueueRow? row, int delta)
    {
        if (row is null) return;
        _playback.MoveQueueItem(row.Index, row.Index + delta);
    }

    private void Reload()
    {
        var snapshot = _playback.GetSnapshot();
        Items.Clear();
        for (var i = 0; i < snapshot.Queue.Count; i++)
        {
            var entry = snapshot.Queue[i];
            Items.Add(new QueueRow(i, entry.Title, entry.Artist, entry.ArtworkPath, Clock.Format(entry.Duration), i == snapshot.CurrentIndex));
        }
        UpNext.Clear();
        foreach (var entry in snapshot.UpNext.Take(12))
            UpNext.Add(new QueueRow(-1, entry.Title, entry.Artist, entry.ArtworkPath, Clock.Format(entry.Duration), false));
        IsEmpty = Items.Count == 0;
    }
}

public sealed record QueueRow(int Index, string Title, string Artist, string? ArtworkPath, string Duration, bool IsCurrent);
