using CandyPlayer.Application.Abstractions;
using CandyPlayer.Domain.Audio;
using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Effects;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace CandyPlayer.Infrastructure.Audio;

internal sealed class VisualizationBuffer
{
    private readonly float[] _samples = new float[8192];
    private readonly object _gate = new();
    private int _write;

    public void Write(ReadOnlySpan<float> interleaved, int channels)
    {
        if (channels <= 0 || interleaved.IsEmpty)
            return;

        lock (_gate)
        {
            for (var i = 0; i + channels <= interleaved.Length; i += channels)
            {
                var sample = interleaved[i];
                if (channels > 1)
                    sample = 0.5f * (sample + interleaved[i + 1]);
                _samples[_write & 8191] = sample;
                _write++;
            }
        }
    }

    public void CopyLatest(Span<float> destination)
    {
        lock (_gate)
        {
            for (var i = 0; i < destination.Length; i++)
            {
                var index = _write - destination.Length + i;
                destination[i] = index < 0 ? 0 : _samples[index & 8191];
            }
        }
    }
}

internal sealed class SampleTap : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly VisualizationBuffer _buffer;

    public SampleTap(ISampleProvider source, VisualizationBuffer buffer)
    {
        _source = source;
        _buffer = buffer;
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    public int Read(Span<float> buffer)
    {
        var read = _source.Read(buffer);
        if (read > 0)
            _buffer.Write(buffer[..read], WaveFormat.Channels);
        return read;
    }
}

public sealed class NAudioEngine : IAudioEngine
{
    private readonly object _gate = new();
    private readonly VisualizationBuffer _visualization = new();
    private readonly FftProcessor _fft = new(1024, FftWindowType.Hann);
    private readonly Complex[] _spectrum = new Complex[513];
    private readonly float[] _time = new float[1024];
    private int _glitchRestarts;
    private DateTime _glitchWindowUtc;
    private IWavePlayer? _output;
    private MMDevice? _device;
    private WaveStream? _reader;
    private GraphicEqualizer? _equalizer;
    private VolumeSampleProvider? _volumeProvider;
    private float _volume = 0.8f;
    private bool _muted;
    private bool _equalizerEnabled;
    private readonly float[] _gains = new float[EqualizerBands.Count];
    private string? _deviceId;
    private bool _stopRequested = true;
    private EngineState _state = EngineState.Idle;

    public event EventHandler? Changed;
    public event EventHandler? Ended;
    public event EventHandler<string>? Failed;

    public EngineState State { get { lock (_gate) return _state; } }
    public string? Error { get; private set; }

    public TimeSpan Position
    {
        get { lock (_gate) return _reader?.CurrentTime ?? TimeSpan.Zero; }
    }

    public TimeSpan Duration
    {
        get { lock (_gate) return _reader?.TotalTime ?? TimeSpan.Zero; }
    }

    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0f, 1f);
            ApplyVolume();
        }
    }

    public bool Muted
    {
        get => _muted;
        set
        {
            _muted = value;
            ApplyVolume();
        }
    }

    public void Load(string path)
    {
        lock (_gate)
        {
            _state = EngineState.Loading;
            Error = null;
            StopOutput();
            _reader?.Dispose();
            _reader = AudioGraph.Open(path);
            BuildOutput();
            _state = EngineState.Stopped;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Play()
    {
        lock (_gate)
        {
            if (_output is null)
                return;
            _stopRequested = false;
            _output.Play();
            _state = EngineState.Playing;
            Error = null;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Pause()
    {
        lock (_gate)
        {
            _output?.Pause();
            if (_state == EngineState.Playing)
                _state = EngineState.Paused;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Stop()
    {
        lock (_gate)
        {
            _stopRequested = true;
            try
            {
                _output?.Stop();
            }
            catch
            {
                // A removed device can fail stop. The output is disposed on the next load.
            }

            if (_reader is not null && _reader.CanSeek)
                _reader.Position = 0;
            _state = EngineState.Stopped;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Seek(TimeSpan position)
    {
        lock (_gate)
        {
            if (_reader is null || !_reader.CanSeek)
                return;
            if (position < TimeSpan.Zero)
                position = TimeSpan.Zero;
            if (_reader.TotalTime > TimeSpan.Zero && position > _reader.TotalTime)
                position = _reader.TotalTime;
            _reader.CurrentTime = position;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetDevice(string? deviceId)
    {
        lock (_gate)
            _deviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId;
    }

    public void SetEqualizer(bool enabled, IReadOnlyList<float> gains)
    {
        var clamped = EqualizerBands.Clamp(gains);
        lock (_gate)
        {
            _equalizerEnabled = enabled;
            Array.Copy(clamped, _gains, _gains.Length);
            ApplyEqualizer();
        }
    }

    public void ReadVisualization(Span<float> spectrum, Span<float> waveform)
    {
        try
        {
            _visualization.CopyLatest(_time);
            for (var i = 0; i < _time.Length; i++)
            {
                if (!float.IsFinite(_time[i]))
                    _time[i] = 0f;
            }

            _fft.RealForward(_time, _spectrum);
            if (spectrum.Length > 0)
            {
                var bins = Math.Max(1, (_spectrum.Length - 1) / spectrum.Length);
                for (var bar = 0; bar < spectrum.Length; bar++)
                {
                    var start = 1 + bar * bins;
                    var end = Math.Min(_spectrum.Length, start + bins);
                    var peak = 0f;
                    for (var i = start; i < end; i++)
                    {
                        var real = _spectrum[i].Real;
                        var imag = _spectrum[i].Imaginary;
                        if (!float.IsFinite(real) || !float.IsFinite(imag))
                            continue;
                        peak = Math.Max(peak, MathF.Sqrt(real * real + imag * imag));
                    }

                    spectrum[bar] = SampleMath.SpectrumBar(peak);
                }
            }

            if (waveform.Length > 0)
            {
                var hop = Math.Max(1, _time.Length / waveform.Length);
                for (var i = 0; i < waveform.Length; i++)
                    waveform[i] = _time[Math.Min(_time.Length - 1, i * hop)];
            }
        }
        catch (Exception)
        {
            spectrum.Clear();
            waveform.Clear();
        }

        SampleMath.Sanitize(spectrum, 0f, 1f);
        SampleMath.Sanitize(waveform, -1f, 1f);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _stopRequested = true;
            StopOutput();
            _reader?.Dispose();
            _reader = null;
            _state = EngineState.Idle;
        }
    }

    private void BuildOutput()
    {
        if (_reader is null)
            return;

        ISampleProvider samples = _reader.ToSampleProvider();
        if (samples.WaveFormat.Channels == 1)
            samples = samples.ToStereo(1f, 1f);
        else if (samples.WaveFormat.Channels > 2)
            samples = samples.ToStereo(0.5f, 0.5f);

        if (samples.WaveFormat.SampleRate != 44100)
            samples = new WdlResamplingSampleProvider(samples, 44100);

        _equalizer = new GraphicEqualizer(GraphicEqualizerLayout.TenBandOctave);
        _equalizer.Configure(WaveFormat.CreateIeeeFloatWaveFormat(44100, samples.WaveFormat.Channels));
        ApplyEqualizer();
        var effected = new EffectSampleProvider(samples, _equalizer);
        var tapped = new SampleTap(effected, _visualization);
        _volumeProvider = new VolumeSampleProvider(tapped) { Volume = _muted ? 0 : _volume };

        _device?.Dispose();
        _device = ResolveDevice();
        var builder = new WasapiPlayerBuilder().WithSharedMode().WithEventSync().WithLatency(70);
        if (_device is not null)
            builder.WithDevice(_device);
        _output = builder.Build();
        _output.PlaybackStopped += OnPlaybackStopped;
        _output.Init(_volumeProvider);
    }

    private void ApplyEqualizer()
    {
        if (_equalizer is null)
            return;

        _equalizer.Bypass = !_equalizerEnabled;
        for (var i = 0; i < _gains.Length && i < _equalizer.BandCount; i++)
            _equalizer.SetBandGain(i, _gains[i]);
    }

    private void ApplyVolume()
    {
        if (_volumeProvider is not null)
            _volumeProvider.Volume = _muted ? 0 : _volume;
    }

    private MMDevice? ResolveDevice()
    {
        if (string.IsNullOrWhiteSpace(_deviceId))
            return null;

        using var enumerator = new MMDeviceEnumerator();
        return enumerator.GetDevice(_deviceId);
    }

    private void StopOutput()
    {
        if (_output is null)
            return;

        _output.PlaybackStopped -= OnPlaybackStopped;
        try
        {
            _output.Stop();
        }
        catch
        {
            // Device removal is reported through the next play attempt.
        }

        _output.Dispose();
        _output = null;
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs args)
    {
        PlaybackStopKind kind;
        string? failure = null;
        lock (_gate)
        {
            var position = _reader?.CurrentTime ?? TimeSpan.Zero;
            var duration = _reader?.TotalTime ?? TimeSpan.Zero;
            kind = PlaybackStop.Classify(_stopRequested, _state, position, duration, args.Exception is not null);
            if (kind == PlaybackStopKind.DeviceGlitch && !AllowGlitchRestart())
            {
                kind = PlaybackStopKind.Failure;
                failure = "Audio output stopped unexpectedly.";
                Error = failure;
                _state = EngineState.Error;
            }
            else if (kind == PlaybackStopKind.Failure)
            {
                failure = "Audio output stopped. " + args.Exception?.Message;
                Error = failure;
                _state = EngineState.Error;
            }
            else if (kind == PlaybackStopKind.NaturalEnd)
            {
                _state = EngineState.Stopped;
            }
        }

        if (kind == PlaybackStopKind.Ignore)
            return;

        if (kind == PlaybackStopKind.DeviceGlitch)
        {
            ThreadPool.UnsafeQueueUserWorkItem(_ =>
            {
                try
                {
                    Play();
                }
                catch (Exception ex)
                {
                    lock (_gate)
                    {
                        Error = ex.Message;
                        _state = EngineState.Error;
                    }

                    Failed?.Invoke(this, ex.Message);
                    Changed?.Invoke(this, EventArgs.Empty);
                }
            }, null);
            return;
        }

        if (failure is not null)
            Failed?.Invoke(this, failure);
        else if (kind == PlaybackStopKind.NaturalEnd)
            Ended?.Invoke(this, EventArgs.Empty);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private bool AllowGlitchRestart()
    {
        var now = DateTime.UtcNow;
        if (now - _glitchWindowUtc > TimeSpan.FromSeconds(5))
        {
            _glitchWindowUtc = now;
            _glitchRestarts = 0;
        }

        _glitchRestarts++;
        return _glitchRestarts <= 3;
    }
}
