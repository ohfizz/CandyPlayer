using System.Buffers;
using System.Runtime.InteropServices;
using Concentus.Oggfile;
using Concentus.Structs;
using NAudio.Wave;
using NVorbis;

namespace CandyPlayer.Infrastructure.Audio;

internal sealed class VorbisWaveStream : WaveStream
{
    private readonly VorbisReader _reader;
    private readonly WaveFormat _format;
    private readonly long _lengthBytes;
    private long _position;

    public VorbisWaveStream(string path)
    {
        _reader = new VorbisReader(path);
        _format = WaveFormat.CreateIeeeFloatWaveFormat(_reader.SampleRate, _reader.Channels);
        _lengthBytes = _reader.TotalSamples * _reader.Channels * sizeof(float);
    }

    public override WaveFormat WaveFormat => _format;
    public override long Length => _lengthBytes;
    public override bool CanSeek => true;

    public override long Position
    {
        get => _position;
        set
        {
            var frames = Math.Clamp(value / (_format.Channels * sizeof(float)), 0, _reader.TotalSamples);
            _reader.SamplePosition = frames;
            _position = frames * _format.Channels * sizeof(float);
        }
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var floats = MemoryMarshal.Cast<byte, float>(buffer);
        var samples = ArrayPool<float>.Shared.Rent(floats.Length);
        try
        {
            var count = _reader.ReadSamples(samples, 0, floats.Length);
            samples.AsSpan(0, count).CopyTo(floats);
            _position += count * sizeof(float);
            return count * sizeof(float);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(samples);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _reader.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class OpusWaveStream : WaveStream
{
    private readonly Stream _stream;
    private readonly OpusOggReadStream _ogg;
    private readonly WaveFormat _format;
    private readonly List<float> _pending = [];
    private long _position;
    private bool _done;

    public OpusWaveStream(string path)
    {
        _stream = File.OpenRead(path);
        var decoder = new OpusDecoder(48000, 2);
        _ogg = new OpusOggReadStream(decoder, _stream);
        _format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
    }

    public override WaveFormat WaveFormat => _format;
    public override long Length => 0;
    public override bool CanSeek => false;
    public override long Position
    {
        get => _position;
        set => throw new NotSupportedException("Seeking Opus without libsndfile is not available.");
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var floats = MemoryMarshal.Cast<byte, float>(buffer);
        while (_pending.Count < floats.Length && !_done)
        {
            if (!_ogg.HasNextPacket)
            {
                _done = true;
                break;
            }

            var packet = _ogg.DecodeNextPacket();
            if (packet is null || packet.Length == 0)
            {
                _done = true;
                break;
            }

            foreach (var value in packet)
                _pending.Add(value / 32768f);
        }

        var take = Math.Min(floats.Length, _pending.Count);
        for (var i = 0; i < take; i++)
            floats[i] = _pending[i];
        _pending.RemoveRange(0, take);
        _position += take * sizeof(float);
        return take * sizeof(float);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _stream.Dispose();

        base.Dispose(disposing);
    }
}
