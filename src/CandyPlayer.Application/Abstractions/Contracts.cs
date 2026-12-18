using CandyPlayer.Domain.Audio;
using CandyPlayer.Domain.Library;
using CandyPlayer.Domain.Playback;
using CandyPlayer.Domain.Settings;

namespace CandyPlayer.Application.Abstractions;

public interface ITrackStore
{
    Track? Get(Guid id);
    Track? GetByPath(string path);
    IReadOnlyList<Track> GetByContentKey(string contentKey);
    IReadOnlyList<Track> GetAll(bool includeMissing = false);
    void Upsert(Track track);
    void MarkMissing(IReadOnlyCollection<Guid> ids, bool missing);
    void Remove(Guid id);
}

public interface IPlaylistStore
{
    IReadOnlyList<Playlist> GetAll();
    Playlist? Get(Guid id);
    void Save(Playlist playlist);
    void Delete(Guid id);
}

public interface IFavouriteStore
{
    bool IsFavourite(Guid trackId);
    IReadOnlyList<Guid> GetAll();
    void Set(Guid trackId, bool favourite);
}

public interface IHistoryStore
{
    void Add(ListeningEntry entry);
    IReadOnlyList<ListeningEntry> GetRecent(int limit);
    void Clear();
}

public interface ISettingsStore
{
    AppSettings Load();
    void Save(AppSettings settings);
}

public interface IPlaybackStore
{
    PersistedPlayback Load();
    void Save(PersistedPlayback state);
}

public interface IFolderStore
{
    IReadOnlyList<LibraryFolder> GetAll();
    void Add(LibraryFolder folder);
    void Remove(Guid id);
}

public interface IMetadataReader
{
    TrackMetadata Read(string path);
}

public interface IArtworkCache
{
    string? StoreEmbedded(byte[] data);
    string? FindSibling(string audioPath);
}

public interface IFileFingerprint
{
    string Compute(string path);
}

public interface IAudioDeviceCatalog
{
    IReadOnlyList<AudioDeviceInfo> GetOutputDevices();
    event EventHandler? DevicesChanged;
}

public sealed record ScanProgress(int Processed, int Total, string FileName, int Added, int Failed);

public sealed record ScanResult(int Added, int Updated, int Skipped, int Missing, int Failed, bool Cancelled, IReadOnlyList<string> Errors);

public interface ILibraryScanner
{
    Task<ScanResult> ImportAsync(IReadOnlyList<string> files, IProgress<ScanProgress>? progress, CancellationToken cancellationToken);
    Task<ScanResult> ScanFolderAsync(LibraryFolder folder, IProgress<ScanProgress>? progress, CancellationToken cancellationToken);
    Task<ScanResult> RescanAsync(IProgress<ScanProgress>? progress, CancellationToken cancellationToken);
}

public interface IStartupRegistration
{
    void SetStartWithWindows(bool enabled);
}

public interface IAudioEngine : IDisposable
{
    event EventHandler? Changed;
    event EventHandler? Ended;
    event EventHandler<string>? Failed;

    EngineState State { get; }
    TimeSpan Position { get; }
    TimeSpan Duration { get; }
    string? Error { get; }
    float Volume { get; set; }
    bool Muted { get; set; }

    void Load(string path);
    void Play();
    void Pause();
    void Stop();
    void Seek(TimeSpan position);
    void SetDevice(string? deviceId);
    void SetEqualizer(bool enabled, IReadOnlyList<float> gains);
    void ReadVisualization(Span<float> spectrum, Span<float> waveform);
}

public interface IAudioDecoder
{
    IReadOnlyList<FormatCapability> GetCapabilities();
    DecodeProbe Probe(string path, TimeSpan maxDuration);
}

public sealed record DecodeProbe(bool Success, TimeSpan Duration, int SampleRate, int Channels, float Peak, string? Error, string Mechanism);
