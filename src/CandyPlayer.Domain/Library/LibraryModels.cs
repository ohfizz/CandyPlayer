namespace CandyPlayer.Domain.Library;

public sealed class Track
{
    public required Guid Id { get; init; }
    public required string FilePath { get; init; }
    public required string ContentKey { get; init; }
    public required long FileSize { get; init; }
    public required DateTime ModifiedUtc { get; init; }
    public required string Title { get; init; }
    public required string Artist { get; init; }
    public required string Album { get; init; }
    public required string AlbumArtist { get; init; }
    public required string Genre { get; init; }
    public required TimeSpan Duration { get; init; }
    public int? TrackNumber { get; init; }
    public int? DiscNumber { get; init; }
    public int? Year { get; init; }
    public required string Format { get; init; }
    public int? Bitrate { get; init; }
    public int? SampleRate { get; init; }
    public string? ArtworkPath { get; init; }
    public required DateTime DateAddedUtc { get; init; }
    public bool IsMissing { get; init; }
    public required string SearchText { get; init; }

    public string DisplayTitle => string.IsNullOrWhiteSpace(Title)
        ? Path.GetFileNameWithoutExtension(FilePath)
        : Title;

    public string DisplayArtist => string.IsNullOrWhiteSpace(Artist) ? "Unknown artist" : Artist;
    public string DisplayAlbum => string.IsNullOrWhiteSpace(Album) ? "Unknown album" : Album;
}

public sealed class Playlist
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public List<Guid> TrackIds { get; set; } = [];
}

public sealed class LibraryFolder
{
    public Guid Id { get; set; }
    public string Path { get; set; } = "";
    public DateTime AddedUtc { get; set; }
}

public sealed class ListeningEntry
{
    public Guid Id { get; set; }
    public Guid TrackId { get; set; }
    public DateTime StartedUtc { get; set; }
    public TimeSpan Listened { get; set; }
    public bool Completed { get; set; }
}

public sealed record ArtistSummary(string Name, int TrackCount, TimeSpan Duration);
public sealed record AlbumSummary(string Album, string Artist, int TrackCount, TimeSpan Duration, string? ArtworkPath);
public sealed record GenreSummary(string Name, int TrackCount);
public sealed record HistoryRow(ListeningEntry Entry, Track? Track);

public sealed record TrackMetadata(
    string Title,
    string Artist,
    string Album,
    string AlbumArtist,
    string Genre,
    TimeSpan Duration,
    int? TrackNumber,
    int? DiscNumber,
    int? Year,
    int? Bitrate,
    int? SampleRate,
    byte[]? Artwork,
    string? ArtworkMime);

public static class TrackText
{
    public static string BuildSearchText(string? title, string? artist, string? album, string? albumArtist, string? genre, string? fileName)
    {
        return TextMatch.Normalize(string.Join(' ', new[] { title, artist, album, albumArtist, genre, fileName }.Where(s => !string.IsNullOrWhiteSpace(s))));
    }

    public static string DisplayName(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}

public static class TextMatch
{
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";

        Span<char> buffer = value.Length <= 256 ? stackalloc char[value.Length] : new char[value.Length];
        var n = 0;
        var pendingSpace = false;
        foreach (var ch in value)
        {
            if (char.IsLetterOrDigit(ch))
            {
                if (pendingSpace && n > 0)
                    buffer[n++] = ' ';
                buffer[n++] = char.ToLowerInvariant(ch);
                pendingSpace = false;
            }
            else if (ch is '\'' or '’' or '´' or '`')
            {
                // Keep "it's" searchable as "its".
            }
            else
            {
                pendingSpace = n > 0;
            }
        }

        return new string(buffer[..n]);
    }

    public static bool Matches(string normalizedDocument, string? query)
    {
        var normalizedQuery = Normalize(query);
        if (normalizedQuery.Length == 0)
            return false;

        var tokens = normalizedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var token in tokens)
        {
            if (!normalizedDocument.Contains(token, StringComparison.Ordinal))
                return false;
        }

        return true;
    }
}

public static class TrackIdentity
{
    public static string NormalizePath(string path)
    {
        var full = Path.GetFullPath(path);
        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public static bool SamePath(string left, string right) =>
        string.Equals(NormalizePath(left), NormalizePath(right), StringComparison.OrdinalIgnoreCase);

    public static bool IsUnderFolder(string filePath, string folderPath)
    {
        var file = NormalizePath(filePath);
        var folder = NormalizePath(folderPath);
        if (file.Equals(folder, StringComparison.OrdinalIgnoreCase))
            return true;

        var prefix = folder.EndsWith(Path.DirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar;
        return file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public static bool Unchanged(Track track, long size, DateTime modifiedUtc) =>
        !track.IsMissing
        && track.FileSize == size
        && Math.Abs((track.ModifiedUtc - modifiedUtc.ToUniversalTime()).TotalSeconds) < 2;

    public static bool IsContentDuplicate(string? existingKey, string newKey) =>
        !string.IsNullOrWhiteSpace(existingKey)
        && string.Equals(existingKey, newKey, StringComparison.Ordinal);
}

public enum TrackSort
{
    Title,
    Artist,
    Album,
    Duration,
    DateAdded,
    TrackNumber,
    FileName
}

public static class TrackSorting
{
    public static IEnumerable<Track> Apply(IEnumerable<Track> tracks, TrackSort sort)
    {
        return sort switch
        {
            TrackSort.Artist => tracks.OrderBy(t => t.DisplayArtist, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.DisplayAlbum, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.TrackNumber ?? int.MaxValue).ThenBy(t => t.DisplayTitle, StringComparer.OrdinalIgnoreCase),
            TrackSort.Album => tracks.OrderBy(t => t.DisplayAlbum, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.DiscNumber ?? 1).ThenBy(t => t.TrackNumber ?? int.MaxValue),
            TrackSort.Duration => tracks.OrderBy(t => t.Duration),
            TrackSort.DateAdded => tracks.OrderByDescending(t => t.DateAddedUtc),
            TrackSort.TrackNumber => tracks.OrderBy(t => t.DiscNumber ?? 1).ThenBy(t => t.TrackNumber ?? int.MaxValue).ThenBy(t => t.DisplayTitle, StringComparer.OrdinalIgnoreCase),
            TrackSort.FileName => tracks.OrderBy(t => Path.GetFileName(t.FilePath), StringComparer.OrdinalIgnoreCase),
            _ => tracks.OrderBy(t => t.DisplayTitle, StringComparer.OrdinalIgnoreCase)
        };
    }
}

public static class ListenCompletion
{
    public static bool IsCompleted(TimeSpan listened, TimeSpan duration, bool naturalEnd)
    {
        if (listened < TimeSpan.FromSeconds(5) && !naturalEnd)
            return false;

        if (duration <= TimeSpan.Zero)
            return naturalEnd && listened >= TimeSpan.FromSeconds(5);

        var ratio = listened.TotalSeconds / duration.TotalSeconds;
        if (naturalEnd)
            return listened >= TimeSpan.FromSeconds(Math.Min(20, duration.TotalSeconds * 0.5)) || ratio >= 0.5;

        return duration.TotalSeconds < 30 ? ratio >= 0.8 : ratio >= 0.5;
    }

    public static bool ShouldStore(TimeSpan listened, TimeSpan duration, bool naturalEnd) =>
        listened >= TimeSpan.FromSeconds(5) || IsCompleted(listened, duration, naturalEnd);
}

public sealed class ListeningSession
{
    private TimeSpan _lastPosition;

    public Guid? TrackId { get; private set; }
    public DateTime StartedUtc { get; private set; }
    public TimeSpan Listened { get; private set; }
    public TimeSpan Duration { get; private set; }

    public void Start(Guid trackId, TimeSpan duration)
    {
        TrackId = trackId;
        StartedUtc = DateTime.UtcNow;
        Listened = TimeSpan.Zero;
        Duration = duration;
        _lastPosition = TimeSpan.Zero;
    }

    public void Advance(TimeSpan position)
    {
        if (TrackId is null)
            return;

        if (position > _lastPosition && position - _lastPosition <= TimeSpan.FromSeconds(2))
            Listened += position - _lastPosition;

        _lastPosition = position < TimeSpan.Zero ? TimeSpan.Zero : position;
    }

    public void Clear()
    {
        TrackId = null;
        Listened = TimeSpan.Zero;
        Duration = TimeSpan.Zero;
        _lastPosition = TimeSpan.Zero;
    }
}
