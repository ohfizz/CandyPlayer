using System.Security.Cryptography;
using CandyPlayer.Application.Abstractions;
using CandyPlayer.Domain.Library;

namespace CandyPlayer.Infrastructure.Library;

public sealed class FileFingerprint : IFileFingerprint
{
    public string Compute(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var length = stream.Length;
        var headCount = (int)Math.Min(65536, length);
        var head = new byte[headCount];
        stream.ReadExactly(head);

        byte[] tail = [];
        if (length > headCount)
        {
            var tailCount = (int)Math.Min(65536, length - headCount);
            tail = new byte[tailCount];
            stream.Seek(-tailCount, SeekOrigin.End);
            stream.ReadExactly(tail);
        }

        var prefix = BitConverter.GetBytes(length);
        var hash = SHA256.HashData(prefix.Concat(head).Concat(tail).ToArray());
        return Convert.ToHexString(hash);
    }
}

public sealed class ArtworkCache : IArtworkCache
{
    private static readonly string[] SiblingNames = ["cover.jpg", "cover.png", "folder.jpg", "folder.png", "albumart.jpg", "front.jpg"];
    private readonly string _directory;

    public ArtworkCache(Storage.StorageOptions storage)
    {
        _directory = storage.ArtworkDirectory;
        Directory.CreateDirectory(_directory);
    }

    public string? StoreEmbedded(byte[] data)
    {
        if (data.Length == 0)
            return null;

        var name = Convert.ToHexString(SHA256.HashData(data)) + ".img";
        var path = Path.Combine(_directory, name);
        if (!File.Exists(path))
            File.WriteAllBytes(path, data);
        return path;
    }

    public string? FindSibling(string audioPath)
    {
        var directory = Path.GetDirectoryName(audioPath);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return null;

        foreach (var name in SiblingNames)
        {
            var candidate = Path.Combine(directory, name);
            if (File.Exists(candidate))
                return candidate;
        }

        try
        {
            return Directory.EnumerateFiles(directory)
                .FirstOrDefault(file => SiblingNames.Contains(Path.GetFileName(file), StringComparer.OrdinalIgnoreCase));
        }
        catch
        {
            return null;
        }
    }
}

public sealed class TagLibMetadataReader : IMetadataReader
{
    public TrackMetadata Read(string path)
    {
        var fallbackTitle = Path.GetFileNameWithoutExtension(path);
        try
        {
            using var file = TagLib.File.Create(path);
            var tag = file.Tag;
            var properties = file.Properties;
            var picture = tag.Pictures.FirstOrDefault(item => item.Data.Count > 0);
            return new TrackMetadata(
                TrackText.DisplayName(tag.Title, fallbackTitle),
                First(tag.Performers) ?? First(tag.AlbumArtists) ?? "",
                tag.Album ?? "",
                First(tag.AlbumArtists) ?? First(tag.Performers) ?? "",
                First(tag.Genres) ?? "",
                properties?.Duration ?? TimeSpan.Zero,
                tag.Track > 0 ? (int)tag.Track : null,
                tag.Disc > 0 ? (int)tag.Disc : null,
                tag.Year > 0 ? (int)tag.Year : null,
                properties?.AudioBitrate > 0 ? properties.AudioBitrate : null,
                properties?.AudioSampleRate > 0 ? properties.AudioSampleRate : null,
                picture is null ? null : picture.Data.Data,
                picture?.MimeType);
        }
        catch
        {
            return new TrackMetadata(fallbackTitle, "", "", "", "", TimeSpan.Zero, null, null, null, null, null, null, null);
        }
    }

    private static string? First(string[]? values) =>
        values?.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();
}
