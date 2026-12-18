namespace CandyPlayer.Domain.Audio;

public enum RepeatMode
{
    Off = 0,
    Track = 1,
    Queue = 2
}

public enum EngineState
{
    Idle = 0,
    Loading = 1,
    Playing = 2,
    Paused = 3,
    Stopped = 4,
    Error = 5
}

public enum VisualizerMode
{
    Bars = 0,
    Waveform = 1,
    Line = 2,
    Radial = 3,
    Curve = 4,
    Pulse = 5
}

public sealed record AudioDeviceInfo(string Id, string Name, bool IsDefault);

public static class EqualizerBands
{
    public const int Count = 10;
    public const float MinGainDb = -12f;
    public const float MaxGainDb = 12f;

    public static readonly float[] CentreHz = [31.5f, 63f, 125f, 250f, 500f, 1000f, 2000f, 4000f, 8000f, 16000f];

    public static float Clamp(float gain) => Math.Clamp(gain, MinGainDb, MaxGainDb);

    public static float[] Clamp(IReadOnlyList<float>? gains)
    {
        var result = new float[Count];
        if (gains is null)
            return result;

        for (var i = 0; i < Count && i < gains.Count; i++)
            result[i] = Clamp(gains[i]);
        return result;
    }
}

public static class EqualizerPresets
{
    public static IReadOnlyList<(string Name, float[] Gains)> All { get; } =
    [
        ("Flat", Zeros()),
        ("Bass Boost", [6f, 5f, 4f, 2f, 0f, 0f, 0f, 0f, 0f, 0f]),
        ("Bass Reducer", [-6f, -4f, -2f, -1f, 0f, 0f, 0f, 0f, 0f, 0f]),
        ("Treble Boost", [0f, 0f, 0f, 0f, 0f, 1f, 2f, 4f, 5f, 6f]),
        ("Vocal", [-2f, -1f, 0f, 1f, 3f, 4f, 3f, 1f, 0f, -1f]),
        ("Rock", [4f, 3f, 1f, 0f, -1f, 0f, 2f, 3f, 3f, 3f]),
        ("Electronic", [5f, 4f, 1f, 0f, -1f, 0f, 1f, 2f, 4f, 5f]),
        ("Classical", [0f, 0f, 0f, 0f, 0f, 0f, -1f, -2f, -2f, -3f])
    ];

    public static float[] ByName(string? name)
    {
        foreach (var preset in All)
        {
            if (string.Equals(preset.Name, name, StringComparison.OrdinalIgnoreCase))
                return (float[])preset.Gains.Clone();
        }

        return Zeros();
    }

    public static string? Match(IReadOnlyList<float> gains)
    {
        foreach (var preset in All)
        {
            var same = true;
            for (var i = 0; i < EqualizerBands.Count; i++)
            {
                if (Math.Abs(preset.Gains[i] - gains[i]) > 0.05f)
                {
                    same = false;
                    break;
                }
            }

            if (same)
                return preset.Name;
        }

        return null;
    }

    private static float[] Zeros() => new float[EqualizerBands.Count];
}

public sealed record FormatCapability(string Extension, string DisplayName, string Mechanism, bool Advertised);

public enum PlaybackStopKind
{
    Ignore = 0,
    NaturalEnd = 1,
    DeviceGlitch = 2,
    Failure = 3
}

public static class PlaybackStop
{
    public static readonly TimeSpan GlitchMargin = TimeSpan.FromMilliseconds(1500);

    public static PlaybackStopKind Classify(bool stopRequested, EngineState state, TimeSpan position, TimeSpan duration, bool hasException)
    {
        if (stopRequested || state is EngineState.Paused or EngineState.Stopped or EngineState.Idle or EngineState.Loading)
            return PlaybackStopKind.Ignore;
        if (hasException)
            return PlaybackStopKind.Failure;
        if (duration > TimeSpan.Zero && duration - position > GlitchMargin)
            return PlaybackStopKind.DeviceGlitch;
        return PlaybackStopKind.NaturalEnd;
    }
}

public static class SampleMath
{
    public static void Sanitize(Span<float> samples, float minimum, float maximum)
    {
        for (var i = 0; i < samples.Length; i++)
        {
            var value = samples[i];
            samples[i] = float.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : 0f;
        }
    }

    public static float SpectrumBar(float magnitude)
    {
        if (!float.IsFinite(magnitude) || magnitude <= 0f)
            return 0f;

        // NAudio's forward FFT scales by 1/N, so a full-scale sine is about 0.5 in one bin.
        var level = magnitude * 2f;
        if (level < 1e-6f)
            return 0f;

        var decibels = 20f * MathF.Log10(level);
        return Math.Clamp((decibels + 54f) / 54f, 0f, 1f);
    }
}
