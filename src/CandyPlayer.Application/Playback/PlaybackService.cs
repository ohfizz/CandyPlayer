using CandyPlayer.Application.Abstractions;
using Microsoft.Extensions.Logging;

namespace CandyPlayer.Application.Playback;

public sealed class PlaybackSnapshot
{
    public EngineState State { get; init; } = EngineState.Idle;
    public QueueEntry? Current { get; init; }
    public int CurrentIndex { get; init; } = -1;
    public IReadOnlyList<QueueEntry> Queue { get; init; } = [];
    public IReadOnlyList<QueueEntry> UpNext { get; init; } = [];
    public TimeSpan Position { get; init; }
    public TimeSpan Duration { get; init; }
    public float Volume { get; init; } = 0.8f;
    public bool Muted { get; init; }
    public bool Shuffle { get; init; }
    public RepeatMode Repeat { get; init; }
    public string? Error { get; init; }
    public bool EqualizerEnabled { get; init; }
    public float[] EqualizerGains { get; init; } = new float[EqualizerBands.Count];
    public string EqualizerPreset { get; init; } = "Flat";
    public bool HasTrack => Current is not null;
}

public sealed class PlaybackService : IDisposable
{
    private readonly IAudioEngine _engine;
    private readonly ITrackStore _tracks;
    private readonly IHistoryStore _history;
    private readonly IPlaybackStore _playbackStore;
    private readonly ISettingsStore _settingsStore;
    private readonly ILogger<PlaybackService> _logger;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private readonly object _gate = new();
    private readonly QueueManager _queue = new();
    private readonly ListeningSession _listen = new();
    private readonly Timer _positionTimer;
    private float[] _gains = new float[EqualizerBands.Count];
    private bool _equalizerEnabled;
    private string _preset = "Flat";
    private string? _error;
    private bool _disposed;
    private int _skipBurst;

    public PlaybackService(
        IAudioEngine engine,
        ITrackStore tracks,
        IHistoryStore history,
        IPlaybackStore playbackStore,
        ISettingsStore settingsStore,
        ILogger<PlaybackService> logger)
    {
        _engine = engine;
        _tracks = tracks;
        _history = history;
        _playbackStore = playbackStore;
        _settingsStore = settingsStore;
        _logger = logger;
        _engine.Changed += (_, _) => Publish();
        _engine.Ended += (_, _) => OnEnded();
        _engine.Failed += (_, message) => OnFailed(message);
        _positionTimer = new Timer(_ => Publish(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public event EventHandler? Changed;

    public PlaybackSnapshot GetSnapshot()
    {
        lock (_gate)
            return Capture();
    }

    public void Initialize()
    {
        var settings = _settingsStore.Load();
        var persisted = _playbackStore.Load();
        lock (_gate)
        {
            _engine.Volume = persisted.Volume <= 0 ? settings.DefaultVolume : persisted.Volume;
            _engine.Muted = persisted.Muted;
            _queue.SetShuffle(settings.Shuffle || persisted.Shuffle);
            _queue.SetRepeat(persisted.Repeat != RepeatMode.Off ? persisted.Repeat : settings.Repeat);
            _equalizerEnabled = settings.EqualizerEnabled;
            _gains = EqualizerBands.Clamp(settings.EqualizerGains);
            _preset = settings.EqualizerPreset;
            _engine.SetEqualizer(_equalizerEnabled, _gains);
            _engine.SetDevice(settings.OutputDeviceId);

            if (settings.RestorePlaybackContext && persisted.Queue.Count > 0)
            {
                var entries = persisted.Queue.Select(ToEntry).Where(entry => entry is not null).Cast<QueueEntry>().ToList();
                var start = 0;
                if (persisted.CurrentTrackId is Guid current)
                {
                    var index = entries.FindIndex(entry => entry.TrackId == current);
                    if (index >= 0)
                        start = index;
                }

                _queue.Replace(entries, start);
                if (_queue.Current is { } track && File.Exists(track.FilePath))
                {
                    TryLoad(track.FilePath);
                    if (persisted.PositionMs > 0)
                        _engine.Seek(TimeSpan.FromMilliseconds(persisted.PositionMs));
                    if (settings.ResumePlaybackOnStartup)
                        _engine.Play();
                }
            }
        }

        Publish();
    }

    public void PlayTracks(IReadOnlyList<Track> tracks, int startIndex, TimeSpan? startPosition = null)
    {
        var entries = tracks.Where(track => !track.IsMissing).Select(ToEntry).ToList();
        lock (_gate)
        {
            _error = null;
            _skipBurst = 0;
            _queue.Replace(entries, startIndex);
            StartCurrent(resetListen: true);
            if (startPosition is { } position && position > TimeSpan.Zero && _queue.Current is not null)
                _engine.Seek(position);
        }

        Publish();
    }

    public void Enqueue(IReadOnlyList<Track> tracks)
    {
        lock (_gate)
            _queue.Enqueue(tracks.Where(track => !track.IsMissing).Select(ToEntry).ToList());
        Publish();
    }

    public void TogglePlayPause()
    {
        lock (_gate)
        {
            if (_queue.Current is null)
                return;

            if (_engine.State == EngineState.Playing)
            {
                _engine.Pause();
                FlushListen(naturalEnd: false, endSession: false);
            }
            else
            {
                if (_engine.State is EngineState.Idle or EngineState.Stopped or EngineState.Error)
                    StartCurrent(resetListen: _listen.TrackId != _queue.Current.TrackId);
                else
                    _engine.Play();
            }
        }

        Publish();
    }

    public void Pause()
    {
        lock (_gate)
        {
            _engine.Pause();
            FlushListen(false, endSession: false);
        }

        Publish();
    }

    public void Stop()
    {
        lock (_gate)
        {
            FlushListen(false, endSession: true);
            _engine.Stop();
        }

        Publish();
    }

    public void Next()
    {
        lock (_gate)
            Move(natural: false, forward: true);
        Publish();
    }

    public void Previous()
    {
        lock (_gate)
        {
            if (_engine.Position > TimeSpan.FromSeconds(3) && _queue.Current is not null)
            {
                _engine.Seek(TimeSpan.Zero);
                _listen.Advance(TimeSpan.Zero);
            }
            else
            {
                Move(natural: false, forward: false);
            }
        }

        Publish();
    }

    public void Seek(TimeSpan position)
    {
        lock (_gate)
        {
            if (_queue.Current is null)
                return;
            _engine.Seek(position < TimeSpan.Zero ? TimeSpan.Zero : position);
        }

        Publish();
    }

    public void SetVolume(float volume)
    {
        lock (_gate)
            _engine.Volume = Math.Clamp(volume, 0f, 1f);
        Publish();
    }

    public void AdjustVolume(float delta)
    {
        lock (_gate)
            _engine.Volume = Math.Clamp(_engine.Volume + delta, 0f, 1f);
        Publish();
    }

    public void SetMuted(bool muted)
    {
        lock (_gate)
            _engine.Muted = muted;
        Publish();
    }

    public void ToggleMute()
    {
        lock (_gate)
            _engine.Muted = !_engine.Muted;
        Publish();
    }

    public void SetShuffle(bool enabled)
    {
        lock (_gate)
            _queue.SetShuffle(enabled);
        Publish();
        PersistModes();
    }

    public void SetRepeat(RepeatMode mode)
    {
        lock (_gate)
            _queue.SetRepeat(mode);
        Publish();
        PersistModes();
    }

    public void PlayQueueIndex(int index)
    {
        lock (_gate)
        {
            _error = null;
            var entry = _queue.PlayAt(index);
            if (entry is null)
                return;
            StartEntry(entry, resetListen: true);
        }

        Publish();
    }

    public void RemoveFromQueue(int index)
    {
        lock (_gate)
        {
            var currentId = _queue.Current?.TrackId;
            var removedCurrent = _queue.RemoveAt(index);
            if (removedCurrent)
            {
                FlushListen(false, endSession: true);
                if (_queue.Current is { } next && next.TrackId != currentId)
                    StartEntry(next, resetListen: true);
                else if (_queue.Current is null)
                    _engine.Stop();
            }
        }

        Publish();
    }

    public void MoveQueueItem(int from, int to)
    {
        lock (_gate)
            _queue.Move(from, to);
        Publish();
    }

    public void ClearQueue()
    {
        lock (_gate)
        {
            FlushListen(false, endSession: true);
            _queue.Clear();
            _engine.Stop();
        }

        Publish();
    }

    public void SetEqualizer(bool enabled, IReadOnlyList<float> gains, string? presetName)
    {
        lock (_gate)
        {
            _equalizerEnabled = enabled;
            _gains = EqualizerBands.Clamp(gains);
            _preset = presetName ?? EqualizerPresets.Match(_gains) ?? "Custom";
            _engine.SetEqualizer(_equalizerEnabled, _gains);
        }

        var settings = _settingsStore.Load();
        settings.EqualizerEnabled = enabled;
        settings.EqualizerGains = (float[])_gains.Clone();
        settings.EqualizerPreset = _preset;
        _settingsStore.Save(settings);
        Publish();
    }

    public void SetOutputDevice(string? deviceId)
    {
        lock (_gate)
        {
            var position = _engine.Position;
            var playing = _engine.State == EngineState.Playing;
            _engine.SetDevice(deviceId);
            if (_queue.Current is { } current && File.Exists(current.FilePath))
            {
                TryLoad(current.FilePath);
                if (position > TimeSpan.Zero)
                    _engine.Seek(position);
                if (playing)
                    _engine.Play();
            }
        }

        var settings = _settingsStore.Load();
        settings.OutputDeviceId = deviceId;
        _settingsStore.Save(settings);
        Publish();
    }

    public void ReadVisualization(Span<float> spectrum, Span<float> waveform) =>
        _engine.ReadVisualization(spectrum, waveform);

    public void Persist()
    {
        PersistedPlayback state;
        lock (_gate)
        {
            state = new PersistedPlayback
            {
                Queue = _queue.Items.Select(item => item.TrackId).ToList(),
                CurrentTrackId = _queue.Current?.TrackId,
                PositionMs = (int)Math.Clamp(_engine.Position.TotalMilliseconds, 0, int.MaxValue),
                Volume = _engine.Volume,
                Muted = _engine.Muted,
                Shuffle = _queue.Shuffle,
                Repeat = _queue.Repeat
            };
            FlushListen(false, endSession: true);
        }

        try
        {
            _playbackStore.Save(state);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to persist playback.");
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Persist();
        _positionTimer.Dispose();
        _engine.Dispose();
    }

    private void OnEnded()
    {
        lock (_gate)
            Move(natural: true, forward: true);
        Publish();
    }

    private void OnFailed(string message)
    {
        lock (_gate)
        {
            _error = message;
            _logger.LogWarning("Playback failed: {Message}", message);
            if (_skipBurst < 8 && _queue.Items.Count > 1)
            {
                _skipBurst++;
                Move(natural: true, forward: true);
            }
        }

        Publish();
    }

    private void Move(bool natural, bool forward)
    {
        FlushListen(natural, endSession: true);
        var step = forward ? _queue.Next(natural) : _queue.Previous();
        if (step.Ended || step.Entry is null)
        {
            _engine.Stop();
            _error = step.Ended ? null : _error;
            return;
        }

        if (step.RestartedCurrent && natural)
        {
            _engine.Seek(TimeSpan.Zero);
            _engine.Play();
            _listen.Start(step.Entry.TrackId, step.Entry.Duration);
            return;
        }

        StartEntry(step.Entry, resetListen: true);
    }

    private void StartCurrent(bool resetListen)
    {
        if (_queue.Current is { } current)
            StartEntry(current, resetListen);
    }

    private void StartEntry(QueueEntry entry, bool resetListen)
    {
        if (!File.Exists(entry.FilePath))
        {
            _error = $"Missing file: {Path.GetFileName(entry.FilePath)}";
            _engine.Stop();
            return;
        }

        if (!TryLoad(entry.FilePath))
            return;

        _engine.Play();
        if (resetListen)
            _listen.Start(entry.TrackId, entry.Duration);
        _error = _engine.Error;
        ArmTimer();
    }

    private bool TryLoad(string path)
    {
        try
        {
            _engine.Load(path);
            _error = null;
            return true;
        }
        catch (Exception ex)
        {
            _error = ex.Message;
            _logger.LogWarning(ex, "Could not load {File}", Path.GetFileName(path));
            return false;
        }
    }

    private void FlushListen(bool naturalEnd, bool endSession)
    {
        if (_listen.TrackId is not Guid trackId)
            return;

        _listen.Advance(_engine.Position);
        if (ListenCompletion.ShouldStore(_listen.Listened, _listen.Duration, naturalEnd))
        {
            try
            {
                _history.Add(new ListeningEntry
                {
                    Id = Guid.NewGuid(),
                    TrackId = trackId,
                    StartedUtc = _listen.StartedUtc,
                    Listened = _listen.Listened,
                    Completed = ListenCompletion.IsCompleted(_listen.Listened, _listen.Duration, naturalEnd)
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to write listening history.");
            }

            _listen.Clear();
            return;
        }

        if (endSession)
            _listen.Clear();
    }

    private void PersistModes()
    {
        try
        {
            var settings = _settingsStore.Load();
            settings.Shuffle = _queue.Shuffle;
            settings.Repeat = _queue.Repeat;
            _settingsStore.Save(settings);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to persist playback modes.");
        }
    }

    private QueueEntry ToEntry(Track track) => new(
        track.Id,
        track.FilePath,
        track.DisplayTitle,
        track.DisplayArtist,
        track.DisplayAlbum,
        track.ArtworkPath,
        track.Duration);

    private QueueEntry? ToEntry(Guid id)
    {
        var track = _tracks.Get(id);
        return track is null || track.IsMissing ? null : ToEntry(track);
    }

    private PlaybackSnapshot Capture()
    {
        if (_engine.State == EngineState.Playing)
            _listen.Advance(_engine.Position);

        return new PlaybackSnapshot
        {
            State = _engine.State,
            Current = _queue.Current,
            CurrentIndex = _queue.CurrentVisibleIndex,
            Queue = _queue.Items.ToArray(),
            UpNext = _queue.UpNext.ToArray(),
            Position = _engine.Position,
            Duration = _queue.Current?.Duration > TimeSpan.Zero ? _queue.Current.Duration : _engine.Duration,
            Volume = _engine.Volume,
            Muted = _engine.Muted,
            Shuffle = _queue.Shuffle,
            Repeat = _queue.Repeat,
            Error = _error ?? _engine.Error,
            EqualizerEnabled = _equalizerEnabled,
            EqualizerGains = (float[])_gains.Clone(),
            EqualizerPreset = _preset
        };
    }

    private void Publish()
    {
        ArmTimer();
        if (_ui is null || SynchronizationContext.Current == _ui)
            Changed?.Invoke(this, EventArgs.Empty);
        else
            _ui.Post(_ => Changed?.Invoke(this, EventArgs.Empty), null);
    }

    private void ArmTimer()
    {
        var playing = false;
        lock (_gate)
            playing = _engine.State == EngineState.Playing;
        _positionTimer.Change(playing ? 200 : Timeout.Infinite, playing ? 200 : Timeout.Infinite);
    }
}
