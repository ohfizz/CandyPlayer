using System.Collections.ObjectModel;
using System.Reflection;
using System.Windows.Input;
using CandyPlayer.Application.Abstractions;
using CandyPlayer.Application.Library;
using CandyPlayer.Application.Playback;
using CandyPlayer.Domain.Audio;
using CandyPlayer.Domain.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CandyPlayer;

public partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly PlaybackService _playback;
    private readonly IAudioDeviceCatalog _devices;
    private readonly IAudioDecoder _decoder;
    private readonly IStartupRegistration _startup;
    private bool _loading = true;

    public SettingsViewModel(SettingsService settings, PlaybackService playback, IAudioDeviceCatalog devices, IAudioDecoder decoder, IStartupRegistration startup)
    {
        _settings = settings;
        _playback = playback;
        _devices = devices;
        _decoder = decoder;
        _startup = startup;
        foreach (var preset in EqualizerPresets.All)
            Presets.Add(preset.Name);
        for (var i = 0; i < EqualizerBands.Count; i++)
        {
            var band = new EqBandViewModel(i, FormatHz(EqualizerBands.CentreHz[i]));
            band.GainEdited += PushEqualizer;
            Bands.Add(band);
        }
        Load();
        _loading = false;
        _devices.DevicesChanged += (_, _) => RefreshDevices();
    }

    public ObservableCollection<AudioDeviceInfo> Devices { get; } = [];
    public ObservableCollection<string> Presets { get; } = [];
    public ObservableCollection<EqBandViewModel> Bands { get; } = [];
    public ObservableCollection<FormatCapability> Formats { get; } = [];
    public ObservableCollection<ShortcutRow> Shortcuts { get; } = [];
    public string Version { get; } = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
    public string DataFolder { get; } = StorageFolder();

    [ObservableProperty] private string section = "General";
    [ObservableProperty] private bool restoreContext = true;
    [ObservableProperty] private bool resumeOnStartup;
    [ObservableProperty] private bool minimizeToTray;
    [ObservableProperty] private bool startWithWindows;
    [ObservableProperty] private bool shuffle;
    [ObservableProperty] private int repeat;
    [ObservableProperty] private double defaultVolume = 80;
    [ObservableProperty] private string density = "Comfortable";
    [ObservableProperty] private bool visualizerEnabled = true;
    [ObservableProperty] private int visualizerMode;
    [ObservableProperty] private bool equalizerEnabled;
    [ObservableProperty] private string preset = "Flat";
    [ObservableProperty] private string? selectedDeviceId;
    [ObservableProperty] private string shortcutConflicts = "";
    [ObservableProperty] private bool miniTopmost;

    partial void OnRestoreContextChanged(bool value) => SaveGeneral();
    partial void OnResumeOnStartupChanged(bool value) => SaveGeneral();
    partial void OnMinimizeToTrayChanged(bool value) => SaveGeneral();
    partial void OnStartWithWindowsChanged(bool value) => SaveGeneral();
    partial void OnShuffleChanged(bool value) => SavePlayback();
    partial void OnRepeatChanged(int value) => SavePlayback();
    partial void OnDefaultVolumeChanged(double value) => SavePlayback();
    partial void OnDensityChanged(string value) => SaveAppearance();
    partial void OnVisualizerEnabledChanged(bool value) => SaveAppearance();
    partial void OnVisualizerModeChanged(int value) => SaveAppearance();
    partial void OnMiniTopmostChanged(bool value) => SaveAppearance();
    partial void OnEqualizerEnabledChanged(bool value) => PushEqualizer();
    partial void OnPresetChanged(string value) => ApplyPreset(value);
    partial void OnSelectedDeviceIdChanged(string? value)
    {
        if (_loading) return;
        _playback.SetOutputDevice(value);
        SaveDevice(value);
    }

    [RelayCommand] private void Choose(string section) => Section = section;
    [RelayCommand] private void ResetEqualizer() { Preset = "Flat"; ApplyPreset("Flat"); }
    [RelayCommand] private void RestoreShortcuts()
    {
        var defaults = ShortcutBinding.CreateDefaults();
        for (var i = 0; i < Shortcuts.Count && i < defaults.Count; i++)
            Shortcuts[i].Apply(defaults[i]);
        SaveShortcuts();
    }

    public void CaptureShortcut(ShortcutRow row, Key key, ModifierKeys modifiers)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;
        var resolved = key == Key.System ? Key.None : key;
        var vk = KeyInterop.VirtualKeyFromKey(resolved == Key.None ? key : resolved);
        var mods = 0;
        if (modifiers.HasFlag(ModifierKeys.Control)) mods |= 0x0002;
        if (modifiers.HasFlag(ModifierKeys.Alt)) mods |= 0x0001;
        if (modifiers.HasFlag(ModifierKeys.Shift)) mods |= 0x0004;
        if (modifiers.HasFlag(ModifierKeys.Windows)) mods |= 0x0008;
        row.Apply(new ShortcutBinding { Action = row.Action, Modifiers = mods, VirtualKey = vk });
        SaveShortcuts();
    }

    public void Load()
    {
        _loading = true;
        var settings = _settings.Current;
        RestoreContext = settings.RestorePlaybackContext;
        ResumeOnStartup = settings.ResumePlaybackOnStartup;
        MinimizeToTray = settings.MinimizeToTray;
        StartWithWindows = settings.StartWithWindows;
        Shuffle = settings.Shuffle;
        Repeat = (int)settings.Repeat;
        DefaultVolume = settings.DefaultVolume * 100;
        Density = settings.Density;
        VisualizerEnabled = settings.VisualizerEnabled;
        VisualizerMode = (int)settings.VisualizerMode;
        MiniTopmost = settings.MiniPlayerTopmost;
        EqualizerEnabled = settings.EqualizerEnabled;
        Preset = settings.EqualizerPreset;
        var gains = EqualizerBands.Clamp(settings.EqualizerGains);
        for (var i = 0; i < Bands.Count; i++)
            Bands[i].SetSilent(gains[i]);
        SelectedDeviceId = settings.OutputDeviceId;
        Shortcuts.Clear();
        foreach (var shortcut in settings.Shortcuts)
            Shortcuts.Add(new ShortcutRow(shortcut));
        Formats.Clear();
        foreach (var format in _decoder.GetCapabilities())
            Formats.Add(format.Advertised
                ? format
                : format with { Mechanism = format.Mechanism + " (not verified on this computer)" });
        RefreshDevices();
        UpdateConflicts();
        _loading = false;
    }

    private void RefreshDevices()
    {
        var selected = SelectedDeviceId;
        Devices.Clear();
        Devices.Add(new AudioDeviceInfo("", "System default", string.IsNullOrEmpty(selected)));
        foreach (var device in _devices.GetOutputDevices())
            Devices.Add(device);
    }

    private void ApplyPreset(string name)
    {
        if (_loading) return;
        var gains = EqualizerPresets.ByName(name);
        for (var i = 0; i < Bands.Count; i++)
            Bands[i].SetSilent(gains[i]);
        PushEqualizer();
    }

    private void PushEqualizer()
    {
        if (_loading) return;
        var gains = Bands.Select(band => (float)band.Gain).ToArray();
        var match = EqualizerPresets.Match(gains);
        if (match is not null && !string.Equals(Preset, match, StringComparison.Ordinal))
        {
            _loading = true;
            Preset = match;
            _loading = false;
        }
        else if (match is null && Preset != "Custom")
        {
            _loading = true;
            Preset = "Custom";
            _loading = false;
        }
        _playback.SetEqualizer(EqualizerEnabled, gains, Preset);
    }

    private void SaveGeneral()
    {
        if (_loading) return;
        _settings.Update(settings =>
        {
            settings.RestorePlaybackContext = RestoreContext;
            settings.ResumePlaybackOnStartup = ResumeOnStartup;
            settings.MinimizeToTray = MinimizeToTray;
            settings.StartWithWindows = StartWithWindows;
        });
        _startup.SetStartWithWindows(StartWithWindows);
    }

    private void SavePlayback()
    {
        if (_loading) return;
        _settings.Update(settings =>
        {
            settings.Shuffle = Shuffle;
            settings.Repeat = (RepeatMode)Repeat;
            settings.DefaultVolume = (float)(DefaultVolume / 100);
        });
        _playback.SetShuffle(Shuffle);
        _playback.SetRepeat((RepeatMode)Repeat);
    }

    private void SaveAppearance()
    {
        if (_loading) return;
        _settings.Update(settings =>
        {
            settings.Density = Density;
            settings.VisualizerEnabled = VisualizerEnabled;
            settings.VisualizerMode = (VisualizerMode)VisualizerMode;
            settings.MiniPlayerTopmost = MiniTopmost;
        });
        ThemeApplier.Apply(Density);
    }

    private void SaveDevice(string? id)
    {
        _settings.Update(settings => settings.OutputDeviceId = string.IsNullOrEmpty(id) ? null : id);
    }

    private void SaveShortcuts()
    {
        UpdateConflicts();
        _settings.Update(settings => settings.Shortcuts = Shortcuts.Select(row => row.ToBinding()).ToList());
        ShortcutsChanged?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? ShortcutsChanged;

    private void UpdateConflicts()
    {
        var conflicts = ShortcutRules.FindConflicts(Shortcuts.Select(row => row.ToBinding()).ToList());
        ShortcutConflicts = conflicts.Count == 0 ? "" : string.Join(" ", conflicts);
    }

    private static string FormatHz(float hz) => hz >= 1000 ? $"{hz / 1000:0.#}k" : $"{hz:0}";

    private static string StorageFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CandyPlayer");
}

public partial class ShortcutRow : ObservableObject
{
    public ShortcutRow(ShortcutBinding binding)
    {
        Action = binding.Action;
        Label = ShortcutAction.Display(binding.Action);
        Apply(binding);
    }

    public string Action { get; }
    public string Label { get; }
    [ObservableProperty] private string gesture = "";
    public int Modifiers { get; private set; }
    public int VirtualKey { get; private set; }

    public void Apply(ShortcutBinding binding)
    {
        Modifiers = binding.Modifiers;
        VirtualKey = binding.VirtualKey;
        Gesture = Describe(binding);
    }

    public ShortcutBinding ToBinding() => new() { Action = Action, Modifiers = Modifiers, VirtualKey = VirtualKey };

    private static string Describe(ShortcutBinding binding)
    {
        if (binding.VirtualKey == 0)
            return "Unassigned";
        var parts = new List<string>();
        if ((binding.Modifiers & 0x0002) != 0) parts.Add("Ctrl");
        if ((binding.Modifiers & 0x0001) != 0) parts.Add("Alt");
        if ((binding.Modifiers & 0x0004) != 0) parts.Add("Shift");
        if ((binding.Modifiers & 0x0008) != 0) parts.Add("Win");
        parts.Add(binding.VirtualKey switch
        {
            0xB3 => "Media Play/Pause",
            0xB0 => "Media Next",
            0xB1 => "Media Previous",
            0xB2 => "Media Stop",
            0x26 => "Up",
            0x28 => "Down",
            _ => KeyInterop.KeyFromVirtualKey(binding.VirtualKey).ToString()
        });
        return string.Join(" + ", parts);
    }
}

public static class ThemeApplier
{
    public static void Apply(string density)
    {
        if (System.Windows.Application.Current is null)
            return;
        System.Windows.Application.Current.Resources["RowHeight"] = density == "Compact" ? 52d : 68d;
    }
}
