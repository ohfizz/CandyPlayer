using System.Diagnostics;
using CandyPlayer.Application.Abstractions;
using CandyPlayer.Domain.Audio;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;

namespace CandyPlayer.Infrastructure.Audio;

public sealed class AudioDeviceCatalog : IAudioDeviceCatalog, IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly MMDeviceNotificationClient _notifications;

    public AudioDeviceCatalog(ILogger<AudioDeviceCatalog> logger)
    {
        _notifications = _enumerator.CreateNotificationClient(false);
        _notifications.DeviceStateChanged += (_, _) => DevicesChanged?.Invoke(this, EventArgs.Empty);
        _notifications.DefaultDeviceChanged += (_, _) => DevicesChanged?.Invoke(this, EventArgs.Empty);
        _notifications.DeviceAdded += (_, _) => DevicesChanged?.Invoke(this, EventArgs.Empty);
        _notifications.DeviceRemoved += (_, _) => DevicesChanged?.Invoke(this, EventArgs.Empty);
        logger.LogInformation("Audio device notifications registered.");
    }

    public event EventHandler? DevicesChanged;

    public IReadOnlyList<AudioDeviceInfo> GetOutputDevices()
    {
        var devices = new List<AudioDeviceInfo>();
        string? defaultId = null;
        if (_enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out var preferred) && preferred is not null)
        {
            defaultId = preferred.ID;
            preferred.Dispose();
        }

        using var collection = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
        for (var i = 0; i < collection.Count; i++)
        {
            using var device = collection[i];
            devices.Add(new AudioDeviceInfo(device.ID, device.FriendlyName, device.ID == defaultId));
        }

        return devices;
    }

    public void Dispose()
    {
        _notifications.Dispose();
        _enumerator.Dispose();
    }
}

public sealed class WindowsStartupRegistration : IStartupRegistration
{
    public void SetStartWithWindows(bool enabled)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("CANDYPLAYER_SKIP_STARTUP"), "1", StringComparison.Ordinal))
            return;

        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
        if (key is null)
            return;

        if (!enabled)
        {
            key.DeleteValue("CandyPlayer", throwOnMissingValue: false);
            return;
        }

        var path = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(path))
            key.SetValue("CandyPlayer", $"\"{path}\"");
    }
}

public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _path;
    private readonly object _gate = new();

    public FileLoggerProvider(string logsDirectory)
    {
        Directory.CreateDirectory(logsDirectory);
        _path = Path.Combine(logsDirectory, "candyplayer.log");
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(categoryName, _path, _gate);
    public void Dispose() { }

    private sealed class FileLogger : ILogger
    {
        private readonly string _category;
        private readonly string _path;
        private readonly object _gate;

        public FileLogger(string category, string path, object gate)
        {
            _category = category;
            _path = path;
            _gate = gate;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {logLevel} {_category}: {formatter(state, exception)}";
            if (exception is not null)
                line += " " + exception.GetType().Name + ": " + exception.Message;

            lock (_gate)
            {
                try
                {
                    var info = new FileInfo(_path);
                    if (info.Exists && info.Length > 1_000_000)
                    {
                        var previous = _path + ".1";
                        if (File.Exists(previous))
                            File.Delete(previous);
                        File.Move(_path, previous);
                    }

                    File.AppendAllText(_path, line + Environment.NewLine);
                }
                catch
                {
                    Debug.WriteLine(line);
                }
            }
        }
    }
}
