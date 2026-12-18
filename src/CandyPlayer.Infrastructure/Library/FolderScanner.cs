using CandyPlayer.Application.Abstractions;
using CandyPlayer.Domain.Library;
using Microsoft.Extensions.Logging;

namespace CandyPlayer.Infrastructure.Library;

public sealed class FolderScanner : ILibraryScanner
{
    private readonly ITrackStore _tracks;
    private readonly IFolderStore _folders;
    private readonly IMetadataReader _metadata;
    private readonly IArtworkCache _artwork;
    private readonly IFileFingerprint _fingerprint;
    private readonly ILogger<FolderScanner> _logger;

    public FolderScanner(
        ITrackStore tracks,
        IFolderStore folders,
        IMetadataReader metadata,
        IArtworkCache artwork,
        IFileFingerprint fingerprint,
        ILogger<FolderScanner> logger)
    {
        _tracks = tracks;
        _folders = folders;
        _metadata = metadata;
        _artwork = artwork;
        _fingerprint = fingerprint;
        _logger = logger;
    }

    public Task<ScanResult> ImportAsync(IReadOnlyList<string> files, IProgress<ScanProgress>? progress, CancellationToken cancellationToken) =>
        Task.Run(() => Import(files, folder: null, progress, cancellationToken), cancellationToken);

    public Task<ScanResult> ScanFolderAsync(LibraryFolder folder, IProgress<ScanProgress>? progress, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            var files = EnumerateSafe(folder.Path).Where(AudioExtensions.IsCandidate).ToList();
            return Import(files, folder, progress, cancellationToken);
        }, cancellationToken);

    public Task<ScanResult> RescanAsync(IProgress<ScanProgress>? progress, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            var aggregate = new MutableScan();
            var folders = _folders.GetAll();
            if (folders.Count == 0)
            {
                var loose = _tracks.GetAll(true).Select(track => track.FilePath).Where(File.Exists).ToList();
                return Import(loose, null, progress, cancellationToken);
            }

            foreach (var folder in folders)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!Directory.Exists(folder.Path))
                {
                    aggregate.Errors.Add($"Folder is unavailable: {Path.GetFileName(folder.Path)}");
                    var missing = _tracks.GetAll(true).Where(track => TrackIdentity.IsUnderFolder(track.FilePath, folder.Path)).Select(track => track.Id).ToArray();
                    _tracks.MarkMissing(missing, true);
                    aggregate.Missing += missing.Length;
                    continue;
                }

                var files = EnumerateSafe(folder.Path).Where(AudioExtensions.IsCandidate).ToList();
                var result = Import(files, folder, progress, cancellationToken);
                aggregate.Add(result);
            }

            return aggregate.ToResult(cancellationToken.IsCancellationRequested);
        }, cancellationToken);

    private ScanResult Import(IReadOnlyList<string> files, LibraryFolder? folder, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var scan = new MutableScan();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var total = files.Count;
        for (var index = 0; index < files.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = files[index];
            progress?.Report(new ScanProgress(index + 1, total, Path.GetFileName(path), scan.Added, scan.Failed));
            try
            {
                if (!AudioExtensions.IsCandidate(path))
                {
                    scan.Failed++;
                    AddError(scan, $"{Path.GetFileName(path)} is not a supported audio type.");
                    continue;
                }

                var full = TrackIdentity.NormalizePath(path);
                seen.Add(full);
                var info = new FileInfo(full);
                if (!info.Exists)
                {
                    scan.Failed++;
                    AddError(scan, $"{info.Name} could not be read.");
                    continue;
                }

                var existing = _tracks.GetByPath(full);
                if (existing is not null && TrackIdentity.Unchanged(existing, info.Length, info.LastWriteTimeUtc))
                {
                    scan.Skipped++;
                    continue;
                }

                var key = _fingerprint.Compute(full);
                var sameContent = _tracks.GetByContentKey(key);
                var moved = sameContent.FirstOrDefault(track => track.IsMissing || !File.Exists(track.FilePath));
                var duplicate = sameContent.FirstOrDefault(track =>
                    !track.IsMissing
                    && File.Exists(track.FilePath)
                    && !TrackIdentity.SamePath(track.FilePath, full));
                if (duplicate is not null && existing is null && moved is null)
                {
                    scan.Skipped++;
                    continue;
                }

                var metadata = _metadata.Read(full);
                string? artwork = null;
                if (metadata.Artwork is { Length: > 0 })
                    artwork = _artwork.StoreEmbedded(metadata.Artwork);
                artwork ??= _artwork.FindSibling(full);

                var duration = metadata.Duration;
                var track = new Track
                {
                    Id = existing?.Id ?? moved?.Id ?? Guid.NewGuid(),
                    FilePath = full,
                    ContentKey = key,
                    FileSize = info.Length,
                    ModifiedUtc = info.LastWriteTimeUtc,
                    Title = metadata.Title,
                    Artist = metadata.Artist,
                    Album = metadata.Album,
                    AlbumArtist = metadata.AlbumArtist,
                    Genre = metadata.Genre,
                    Duration = duration,
                    TrackNumber = metadata.TrackNumber,
                    DiscNumber = metadata.DiscNumber,
                    Year = metadata.Year,
                    Format = Path.GetExtension(full).TrimStart('.').ToUpperInvariant(),
                    Bitrate = metadata.Bitrate,
                    SampleRate = metadata.SampleRate,
                    ArtworkPath = artwork ?? existing?.ArtworkPath,
                    DateAddedUtc = existing?.DateAddedUtc ?? moved?.DateAddedUtc ?? DateTime.UtcNow,
                    IsMissing = false,
                    SearchText = TrackText.BuildSearchText(metadata.Title, metadata.Artist, metadata.Album, metadata.AlbumArtist, metadata.Genre, info.Name)
                };

                if (moved is not null && existing is null)
                    _tracks.Remove(moved.Id);

                _tracks.Upsert(track);
                if (existing is null && moved is null)
                    scan.Added++;
                else
                    scan.Updated++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                scan.Failed++;
                AddError(scan, Path.GetFileName(path));
                _logger.LogWarning(ex, "Skipped unreadable audio file {File}", Path.GetFileName(path));
            }
        }

        if (folder is not null)
        {
            var missingIds = _tracks.GetAll(true)
                .Where(track => TrackIdentity.IsUnderFolder(track.FilePath, folder.Path) && !seen.Contains(TrackIdentity.NormalizePath(track.FilePath)) && !track.IsMissing)
                .Select(track => track.Id)
                .ToArray();
            _tracks.MarkMissing(missingIds, true);
            scan.Missing += missingIds.Length;
        }

        return scan.ToResult(cancellationToken.IsCancellationRequested);
    }

    private static List<string> EnumerateSafe(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static void AddError(MutableScan scan, string message)
    {
        if (scan.Errors.Count < 30)
            scan.Errors.Add(message);
    }

    private sealed class MutableScan
    {
        public int Added { get; set; }
        public int Updated { get; set; }
        public int Skipped { get; set; }
        public int Missing { get; set; }
        public int Failed { get; set; }
        public List<string> Errors { get; } = [];

        public void Add(ScanResult result)
        {
            Added += result.Added;
            Updated += result.Updated;
            Skipped += result.Skipped;
            Missing += result.Missing;
            Failed += result.Failed;
            foreach (var error in result.Errors)
            {
                if (Errors.Count < 30)
                    Errors.Add(error);
            }
        }

        public ScanResult ToResult(bool cancelled) =>
            new(Added, Updated, Skipped, Missing, Failed, cancelled, Errors.ToArray());
    }
}
