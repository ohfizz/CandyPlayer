using System.Windows;
using System.Windows.Threading;
using CandyPlayer.Application.Playback;
using CandyPlayer.Infrastructure;
using CandyPlayer.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace CandyPlayer;

public partial class App : System.Windows.Application
{
    public static IServiceProvider Services { get; private set; } = null!;
    private PlaybackService? _playback;

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "CandyPlayer", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };

        var services = new ServiceCollection();
        services.AddCandyPlayer(StorageOptions.ForLocalAppData());
        services.AddSingleton<IUserDialogs, UserDialogs>();
        services.AddSingleton<GlobalHotkeyService>();
        services.AddSingleton<PlaybackBarViewModel>();
        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<LibraryViewModel>();
        services.AddSingleton<PlaylistsViewModel>();
        services.AddSingleton<RecentPageViewModel>();
        services.AddSingleton<LikedPageViewModel>();
        services.AddSingleton<QueueViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<MainWindow>();
        services.AddTransient<MiniPlayerWindow>();
        Services = services.BuildServiceProvider();

        var database = Services.GetRequiredService<SqliteDatabase>();
        var library = Services.GetRequiredService<Application.Library.MusicLibraryService>();
        if (database.RecoveredFromDamage)
            library.RecoveryNotice = "The library database was damaged and rebuilt. Your music files were not changed. Add your folders again.";

        _playback = Services.GetRequiredService<PlaybackService>();
        _playback.Initialize();
        ThemeApplier.Apply(Services.GetRequiredService<Application.Library.SettingsService>().Current.Density);

        var window = Services.GetRequiredService<MainWindow>();
        MainWindow = window;
        window.Show();
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _playback?.Dispose();
        if (Services is IDisposable disposable)
            disposable.Dispose();
        base.OnExit(e);
    }
}
