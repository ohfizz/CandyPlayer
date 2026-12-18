using CandyPlayer.Application.Abstractions;
using CandyPlayer.Domain.Audio;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NLayer.NAudioSupport;

namespace CandyPlayer.Infrastructure.Audio;

public static class AudioGraph
{
    private static int _soundFileState;

    public static bool SoundFileLibraryPresent
    {
        get
        {
            if (_soundFileState != 0)
                return _soundFileState == 1;
            try
            {
                _ = NAudio.SoundFile.SoundFileCapabilities.LibraryVersion;
                _soundFileState = 1;
            }
            catch
            {
                _soundFileState = -1;
            }

            return _soundFileState == 1;
        }
    }

    public static IReadOnlyList<FormatCapability> Capabilities() =>
    [
        new(".wav", "WAV", "Built-in PCM reader", true),
        new(".mp3", "MP3", "Windows Media Foundation, with a managed NLayer fallback", true),
        new(".aac", "AAC", "Windows Media Foundation", true),
        new(".m4a", "M4A / AAC", "Windows Media Foundation", true),
        new(".wma", "WMA", "Windows Media Foundation", true),
        new(".flac", "FLAC", SoundFileLibraryPresent ? "libsndfile" : "Windows Media Foundation", false),
        new(".ogg", "Ogg Vorbis", SoundFileLibraryPresent ? "libsndfile or NVorbis" : "NVorbis", false),
        new(".opus", "Opus", SoundFileLibraryPresent ? "libsndfile or Concentus" : "Concentus", false),
        new(".alac", "ALAC", "Windows Media Foundation when the system codec is installed", false)
    ];

    public static WaveStream Open(string path)
    {
        var extension = Path.GetExtension(path);
        if (extension.Equals(".wav", StringComparison.OrdinalIgnoreCase))
            return new WaveFileReader(path);

        if (SoundFileLibraryPresent && extension.Equals(".flac", StringComparison.OrdinalIgnoreCase)
            || SoundFileLibraryPresent && extension.Equals(".ogg", StringComparison.OrdinalIgnoreCase)
            || SoundFileLibraryPresent && extension.Equals(".opus", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return new NAudio.SoundFile.SoundFileReader(path);
            }
            catch
            {
                // Fall through to a managed or system decoder.
            }
        }

        if (extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase))
            return OpenMp3(path);

        if (extension.Equals(".ogg", StringComparison.OrdinalIgnoreCase))
            return OpenOgg(path);

        if (extension.Equals(".opus", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return new MediaFoundationReader(path);
            }
            catch
            {
                return new OpusWaveStream(path);
            }
        }

        if (extension.Equals(".aiff", StringComparison.OrdinalIgnoreCase) || extension.Equals(".aif", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return new AiffFileReader(path);
            }
            catch
            {
                return new MediaFoundationReader(path);
            }
        }

        return new MediaFoundationReader(path);
    }

    private static WaveStream OpenMp3(string path)
    {
        try
        {
            return new MediaFoundationReader(path);
        }
        catch
        {
            return new Mp3FileReaderBase(path, waveform => new Mp3FrameDecompressor(waveform));
        }
    }

    private static WaveStream OpenOgg(string path)
    {
        if (LooksLikeOpus(path))
        {
            try
            {
                return new MediaFoundationReader(path);
            }
            catch
            {
                return new OpusWaveStream(path);
            }
        }

        return new VorbisWaveStream(path);
    }

    private static bool LooksLikeOpus(string path)
    {
        Span<byte> header = stackalloc byte[64];
        using var stream = File.OpenRead(path);
        var read = stream.Read(header);
        var text = System.Text.Encoding.ASCII.GetString(header[..read]);
        return text.Contains("OpusHead", StringComparison.Ordinal);
    }
}

public sealed class AudioDecoder : IAudioDecoder
{
    public IReadOnlyList<FormatCapability> GetCapabilities() => AudioGraph.Capabilities();

    public DecodeProbe Probe(string path, TimeSpan maxDuration)
    {
        try
        {
            using var reader = AudioGraph.Open(path);
            var samples = reader.ToSampleProvider();
            var format = samples.WaveFormat;
            var limit = Math.Max(1, (int)(maxDuration.TotalSeconds * format.SampleRate * format.Channels));
            var buffer = new float[Math.Min(8192, limit)];
            var readTotal = 0;
            var peak = 0f;
            while (readTotal < limit)
            {
                var count = Math.Min(buffer.Length, limit - readTotal);
                var read = samples.Read(buffer.AsSpan(0, count));
                if (read <= 0)
                    break;
                for (var i = 0; i < read; i++)
                    peak = Math.Max(peak, Math.Abs(buffer[i]));
                readTotal += read;
            }

            return new DecodeProbe(readTotal > 0, reader.TotalTime, format.SampleRate, format.Channels, peak, null, Path.GetExtension(path));
        }
        catch (Exception ex)
        {
            return new DecodeProbe(false, TimeSpan.Zero, 0, 0, 0, ex.Message, Path.GetExtension(path));
        }
    }
}
