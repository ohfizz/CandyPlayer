namespace CandyPlayer.Domain.Settings;

public sealed class ShortcutBinding
{
    public string Action { get; set; } = "";
    public int Modifiers { get; set; }
    public int VirtualKey { get; set; }

    public ShortcutBinding Clone() => new()
    {
        Action = Action,
        Modifiers = Modifiers,
        VirtualKey = VirtualKey
    };

    public static List<ShortcutBinding> CreateDefaults() =>
    [
        new() { Action = ShortcutAction.PlayPause, Modifiers = 0, VirtualKey = 0xB3 },
        new() { Action = ShortcutAction.Next, Modifiers = 0, VirtualKey = 0xB0 },
        new() { Action = ShortcutAction.Previous, Modifiers = 0, VirtualKey = 0xB1 },
        new() { Action = ShortcutAction.Stop, Modifiers = 0, VirtualKey = 0xB2 },
        new() { Action = ShortcutAction.VolumeUp, Modifiers = 0x0001 | 0x0002, VirtualKey = 0x26 },
        new() { Action = ShortcutAction.VolumeDown, Modifiers = 0x0001 | 0x0002, VirtualKey = 0x28 },
        new() { Action = ShortcutAction.Mute, Modifiers = 0x0001 | 0x0002, VirtualKey = 0x4D }
    ];
}

public static class ShortcutAction
{
    public const string PlayPause = "PlayPause";
    public const string Next = "Next";
    public const string Previous = "Previous";
    public const string Stop = "Stop";
    public const string VolumeUp = "VolumeUp";
    public const string VolumeDown = "VolumeDown";
    public const string Mute = "Mute";

    public static readonly string[] All =
    [
        PlayPause, Next, Previous, Stop, VolumeUp, VolumeDown, Mute
    ];

    public static string Display(string action) => action switch
    {
        PlayPause => "Play / Pause",
        Next => "Next track",
        Previous => "Previous track",
        Stop => "Stop",
        VolumeUp => "Volume up",
        VolumeDown => "Volume down",
        Mute => "Mute",
        _ => action
    };
}

public static class ShortcutRules
{
    public static IReadOnlyList<string> FindConflicts(IReadOnlyList<ShortcutBinding> shortcuts)
    {
        var conflicts = new List<string>();
        var seen = new Dictionary<(int Modifiers, int Key), string>();
        foreach (var shortcut in shortcuts)
        {
            if (shortcut.VirtualKey == 0)
                continue;

            var key = (shortcut.Modifiers, shortcut.VirtualKey);
            if (seen.TryGetValue(key, out var existing))
                conflicts.Add($"{ShortcutAction.Display(existing)} and {ShortcutAction.Display(shortcut.Action)} use the same shortcut.");
            else
                seen[key] = shortcut.Action;
        }

        return conflicts;
    }
}

public sealed class AppSettings
{
    public bool RestorePlaybackContext { get; set; } = true;
    public bool ResumePlaybackOnStartup { get; set; }
    public bool MinimizeToTray { get; set; }
    public bool StartWithWindows { get; set; }
    public float DefaultVolume { get; set; } = 0.8f;
    public bool Shuffle { get; set; }
    public RepeatMode Repeat { get; set; } = RepeatMode.Off;
    public string? OutputDeviceId { get; set; }
    public bool EqualizerEnabled { get; set; }
    public float[] EqualizerGains { get; set; } = new float[EqualizerBands.Count];
    public string EqualizerPreset { get; set; } = "Flat";
    public bool VisualizerEnabled { get; set; } = true;
    public VisualizerMode VisualizerMode { get; set; } = VisualizerMode.Bars;
    public string Density { get; set; } = "Comfortable";
    public bool MiniPlayerTopmost { get; set; }
    public string LastPage { get; set; } = "Home";
    public List<ShortcutBinding> Shortcuts { get; set; } = ShortcutBinding.CreateDefaults();

    public AppSettings Clone()
    {
        return new AppSettings
        {
            RestorePlaybackContext = RestorePlaybackContext,
            ResumePlaybackOnStartup = ResumePlaybackOnStartup,
            MinimizeToTray = MinimizeToTray,
            StartWithWindows = StartWithWindows,
            DefaultVolume = DefaultVolume,
            Shuffle = Shuffle,
            Repeat = Repeat,
            OutputDeviceId = OutputDeviceId,
            EqualizerEnabled = EqualizerEnabled,
            EqualizerGains = (float[])EqualizerGains.Clone(),
            EqualizerPreset = EqualizerPreset,
            VisualizerEnabled = VisualizerEnabled,
            VisualizerMode = VisualizerMode,
            Density = Density,
            MiniPlayerTopmost = MiniPlayerTopmost,
            LastPage = LastPage,
            Shortcuts = Shortcuts.Select(shortcut => shortcut.Clone()).ToList()
        };
    }
}

public sealed class PersistedPlayback
{
    public List<Guid> Queue { get; set; } = [];
    public Guid? CurrentTrackId { get; set; }
    public int PositionMs { get; set; }
    public float Volume { get; set; } = 0.8f;
    public bool Muted { get; set; }
    public bool Shuffle { get; set; }
    public RepeatMode Repeat { get; set; }
}
