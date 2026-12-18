using CandyPlayer.Application.Abstractions;
using CandyPlayer.Application.Library;
using CandyPlayer.Application.Playback;
using CandyPlayer.Infrastructure.Audio;
using CandyPlayer.Infrastructure.Library;
using CandyPlayer.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CandyPlayer.Infrastructure;

public static class ServiceRegistration
{
    public static IServiceCollection AddCandyPlayer(this IServiceCollection services, StorageOptions storage)
    {
        storage.EnsureDirectories();
        services.AddSingleton(storage);
        services.AddLogging(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddProvider(new FileLoggerProvider(storage.LogsDirectory));
        });
        services.AddSingleton<SqliteDatabase>();
        services.AddSingleton<ITrackStore, TrackRepository>();
        services.AddSingleton<IPlaylistStore, PlaylistRepository>();
        services.AddSingleton<IFavouriteStore, FavouriteRepository>();
        services.AddSingleton<IHistoryStore, HistoryRepository>();
        services.AddSingleton<ISettingsStore, SettingsRepository>();
        services.AddSingleton<IPlaybackStore, PlaybackStateRepository>();
        services.AddSingleton<IFolderStore, FolderRepository>();
        services.AddSingleton<IMetadataReader, TagLibMetadataReader>();
        services.AddSingleton<IArtworkCache, ArtworkCache>();
        services.AddSingleton<IFileFingerprint, FileFingerprint>();
        services.AddSingleton<ILibraryScanner, FolderScanner>();
        services.AddSingleton<IAudioDecoder, AudioDecoder>();
        services.AddSingleton<IAudioDeviceCatalog, AudioDeviceCatalog>();
        services.AddSingleton<IStartupRegistration, WindowsStartupRegistration>();
        services.AddSingleton<IAudioEngine, NAudioEngine>();
        services.AddSingleton<MusicLibraryService>();
        services.AddSingleton<PlaylistService>();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<PlaybackService>();
        return services;
    }
}
