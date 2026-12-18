using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CandyPlayer.Application.Library;
using CandyPlayer.Application.Playback;
using CandyPlayer.Domain.Audio;
using CandyPlayer.Domain.Library;
using CandyPlayer.Domain.Playback;
using CandyPlayer.Domain.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CandyPlayer;

public partial class PlaybackBarViewModel : ObservableObject
{
    private readonly PlaybackService _playback;
    private readonly MusicLibraryService _library;
    private readonly DispatcherTimer _visualTimer;
    private readonly float[] _idleSpectrum = new float[32];
    private readonly float[] _idleWaveform = new float[64];
    private bool _suppress;
    private Guid? _describedTrack;

    public PlaybackBarViewModel(PlaybackService playback, MusicLibraryService library, SettingsService settings)
    {
        _playback = playback;
        _library = library;
        Settings = settings;
        _playback.Changed += (_, _) => Apply(_playback.GetSnapshot());
        settings.Changed += (_, _) => Apply(_playback.GetSnapshot());
        _visualTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _visualTimer.Tick += (_, _) => RefreshVisual();
        _library.Changed += (_, _) => _visualTimer.Dispatcher.InvokeAsync(RefreshFavourite);
        Apply(_playback.GetSnapshot());
    }

    public SettingsService Settings { get; }

    [ObservableProperty] private string title = "No track playing";
    [ObservableProperty] private string artist = "—";
    [ObservableProperty] private string? artworkPath;
    [ObservableProperty] private bool hasTrack;
    [ObservableProperty] private bool isPlaying;
    [ObservableProperty] private bool shuffle;
    [ObservableProperty] private RepeatMode repeat;
    [ObservableProperty] private double positionSeconds;
    [ObservableProperty] private double durationSeconds = 1;
    [ObservableProperty] private string positionText = "0:00";
    [ObservableProperty] private string durationText = "0:00";
    [ObservableProperty] private double volume = 0.8;
    [ObservableProperty] private bool muted;
    [ObservableProperty] private string? error;
    [ObservableProperty] private bool isFavourite;
    [ObservableProperty] private bool userSeeking;
    [ObservableProperty] private float[] spectrum = new float[32];
    [ObservableProperty] private float[] waveform = new float[64];
    [ObservableProperty] private bool visualizerEnabled = true;
    [ObservableProperty] private string visualizerMode = "Bars";
    [ObservableProperty] private string technical = "";

    public Guid? TrackId { get; private set; }

    partial void OnVolumeChanged(double value)
    {
        if (!_suppress)
            _playback.SetVolume((float)value);
    }

    [RelayCommand] private void TogglePlay() => _playback.TogglePlayPause();
    [RelayCommand] private void Next() => _playback.Next();
    [RelayCommand] private void Previous() => _playback.Previous();
    [RelayCommand] private void Stop() => _playback.Stop();
    [RelayCommand] private void ToggleShuffle() => _playback.SetShuffle(!Shuffle);
    [RelayCommand] private void CycleRepeat() => _playback.SetRepeat(Repeat switch
    {
        RepeatMode.Off => RepeatMode.Track,
        RepeatMode.Track => RepeatMode.Queue,
        _ => RepeatMode.Off
    });
    [RelayCommand] private void ToggleMute() => _playback.ToggleMute();
    [RelayCommand]
    private void ToggleFavourite()
    {
        if (TrackId is Guid id)
            _library.SetFavourite(id, !IsFavourite);
        IsFavourite = TrackId is Guid track && _library.IsFavourite(track);
    }

    public void CommitSeek(double seconds) => _playback.Seek(TimeSpan.FromSeconds(Math.Max(0, seconds)));

    private void RefreshFavourite()
    {
        IsFavourite = TrackId is Guid id && _library.IsFavourite(id);
    }

    public void ApplyExternal()
    {
        Apply(_playback.GetSnapshot());
    }

    private void Apply(PlaybackSnapshot snapshot)
    {
        _suppress = true;
        HasTrack = snapshot.HasTrack;
        Title = snapshot.Current?.Title ?? "No track playing";
        Artist = snapshot.Current?.Artist ?? "—";
        ArtworkPath = snapshot.Current?.ArtworkPath;
        IsPlaying = snapshot.State == EngineState.Playing;
        Shuffle = snapshot.Shuffle;
        Repeat = snapshot.Repeat;
        DurationSeconds = Math.Max(1, snapshot.Duration.TotalSeconds);
        if (!UserSeeking)
        {
            PositionSeconds = snapshot.Position.TotalSeconds;
            PositionText = Clock.Format(snapshot.Position);
        }
        DurationText = Clock.Format(snapshot.Duration);
        Volume = snapshot.Volume;
        Muted = snapshot.Muted;
        Error = snapshot.Error;
        TrackId = snapshot.Current?.TrackId;
        if (TrackId != _describedTrack)
        {
            _describedTrack = TrackId;
            IsFavourite = TrackId is Guid id && _library.IsFavourite(id);
            Technical = Describe(TrackId);
        }
        VisualizerEnabled = Settings.Current.VisualizerEnabled && HasTrack;
        VisualizerMode = Settings.Current.VisualizerMode.ToString();
        _suppress = false;
        if (VisualizerEnabled)
            _visualTimer.Start();
        else
            _visualTimer.Stop();
    }

    private string Describe(Guid? id)
    {
        if (id is not Guid trackId)
            return "";
        var track = _library.GetPresentTracks().FirstOrDefault(item => item.Id == trackId);
        if (track is null)
            return "";
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(track.Format))
            parts.Add(track.Format.ToUpperInvariant());
        if (track.Bitrate is > 0)
            parts.Add($"{track.Bitrate} kbps");
        if (track.SampleRate is > 0)
            parts.Add($"{track.SampleRate / 1000.0:0.#} kHz");
        return string.Join("  ·  ", parts);
    }

    private void RefreshVisual()
    {
        if (!VisualizerEnabled)
            return;

        try
        {
            var spectrum = new float[32];
            var waveform = new float[64];
            if (IsPlaying)
            {
                _playback.ReadVisualization(spectrum, waveform);
                spectrum.AsSpan().CopyTo(_idleSpectrum);
                waveform.AsSpan().CopyTo(_idleWaveform);
            }
            else
            {
                Decay(_idleSpectrum, spectrum);
                Decay(_idleWaveform, waveform);
            }

            SampleMath.Sanitize(spectrum, 0f, 1f);
            SampleMath.Sanitize(waveform, -1f, 1f);
            Waveform = waveform;
            Spectrum = VisualizerMode is "Waveform" or "Line" ? waveform : spectrum;
        }
        catch (Exception)
        {
            // One bad frame must not stop the timer or raise a dialog.
        }
    }

    private static void Decay(float[] source, float[] destination)
    {
        for (var i = 0; i < destination.Length && i < source.Length; i++)
        {
            var value = source[i] * 0.82f;
            source[i] = Math.Abs(value) < 0.02f ? 0f : value;
            destination[i] = source[i];
        }
    }
}

public partial class EqBandViewModel : ObservableObject
{
    private bool _suppress;
    public EqBandViewModel(int index, string label) { Index = index; Label = label; }
    public int Index { get; }
    public string Label { get; }
    public event Action? GainEdited;
    [ObservableProperty] private double gain;
    partial void OnGainChanged(double value) { if (!_suppress) GainEdited?.Invoke(); }
    public void SetSilent(double value) { _suppress = true; Gain = value; _suppress = false; }
}
