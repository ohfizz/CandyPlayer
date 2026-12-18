namespace CandyPlayer.Infrastructure.Storage;

public sealed class StorageOptions
{
    public StorageOptions(string root)
    {
        Root = root;
    }

    public string Root { get; }
    public string DataDirectory => Path.Combine(Root, "Data");
    public string LogsDirectory => Path.Combine(Root, "Logs");
    public string CacheDirectory => Path.Combine(Root, "Cache");
    public string ArtworkDirectory => Path.Combine(Root, "Artwork");
    public string DatabasePath => Path.Combine(DataDirectory, "candyplayer.db");

    public static StorageOptions ForLocalAppData() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CandyPlayer"));

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(CacheDirectory);
        Directory.CreateDirectory(ArtworkDirectory);
    }
}
