namespace CandyPlayer.Domain.Library;

public static class AudioExtensions
{
    public static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".flac", ".aac", ".m4a", ".mp4", ".ogg", ".opus", ".wma", ".alac", ".aiff", ".aif"
    };

    public static bool IsCandidate(string path) =>
        Known.Contains(Path.GetExtension(path));
}
