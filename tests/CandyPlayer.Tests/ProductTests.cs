using CandyPlayer.Application.Abstractions;
using CandyPlayer.Application.Library;
using CandyPlayer.Application.Playback;
using CandyPlayer.Domain.Audio;
using CandyPlayer.Domain.Library;
using CandyPlayer.Infrastructure;
using CandyPlayer.Infrastructure.Audio;
using CandyPlayer.Infrastructure.Library;
using CandyPlayer.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using NAudio.Dsp;
using NAudio.Effects;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace CandyPlayer.Tests;

public class PersistenceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "CandyPlayerTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void Database_round_trips_library_playlist_favourite_history_and_settings()
    {
        using var provider = Host(_root);
        var tracks = provider.GetRequiredService<ITrackStore>();
        var track = MakeTrack(Path.Combine(_root, "song.wav"));
        tracks.Upsert(track);

        var playlists = provider.GetRequiredService<PlaylistService>();
        var playlist = playlists.Create("Evening");
        playlists.AddTracks(playlist.Id, [track.Id]);
        playlists.Move(playlist.Id, 0, 0);
        var library = provider.GetRequiredService<MusicLibraryService>();
        library.SetFavourite(track.Id, true);
        provider.GetRequiredService<IHistoryStore>().Add(new ListeningEntry
        {
            Id = Guid.NewGuid(),
            TrackId = track.Id,
            StartedUtc = DateTime.UtcNow,
            Listened = TimeSpan.FromSeconds(12),
            Completed = false
        });
        provider.GetRequiredService<SettingsService>().Update(settings =>
        {
            settings.DefaultVolume = 0.4f;
            settings.Density = "Compact";
            settings.EqualizerPreset = "Vocal";
            settings.EqualizerGains = EqualizerPresets.ByName("Vocal");
        });

        using var reopened = Host(_root);
        var again = reopened.GetRequiredService<MusicLibraryService>();
        Assert.Equal("Evening", reopened.GetRequiredService<PlaylistService>().GetAll().Single().Name);
        Assert.Equal(track.Id, reopened.GetRequiredService<PlaylistService>().GetTracks(playlist.Id).Single().Id);
        Assert.True(again.IsFavourite(track.Id));
        Assert.Equal(track.Id, again.GetRecent(5).Single().Track!.Id);
        Assert.False(again.GetRecent(5).Single().Entry.Completed);
        Assert.Equal(0.4f, reopened.GetRequiredService<SettingsService>().Current.DefaultVolume);
        Assert.Equal("Vocal", reopened.GetRequiredService<SettingsService>().Current.EqualizerPreset);

        reopened.GetRequiredService<PlaylistService>().Delete(playlist.Id);
        Assert.Empty(reopened.GetRequiredService<PlaylistService>().GetAll());
        Assert.NotNull(again.GetTrack(track.Id));
    }

    [Fact]
    public void Newer_database_is_refused_and_a_damaged_database_is_quarantined()
    {
        var newer = Path.Combine(_root, "newer");
        var created = new SqliteDatabase(new StorageOptions(newer));
        using (var connection = created.Open())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA user_version = 9;";
            command.ExecuteNonQuery();
        }

        Assert.Throws<InvalidOperationException>(() => new SqliteDatabase(new StorageOptions(newer)));

        var damaged = Path.Combine(_root, "damaged");
        var options = new StorageOptions(damaged);
        options.EnsureDirectories();
        File.WriteAllText(options.DatabasePath, "this is not a sqlite database");
        var recovered = new SqliteDatabase(options);
        Assert.True(recovered.RecoveredFromDamage);
        Assert.Contains("recovery.log", Directory.GetFiles(options.DataDirectory).Select(Path.GetFileName));
        using var connection2 = recovered.Open();
        using var check = connection2.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM tracks;";
        Assert.Equal(0L, (long)check.ExecuteScalar()!);
    }

    [Fact]
    public async Task Import_is_idempotent_and_detects_a_moved_file()
    {
        var music = Path.Combine(_root, "music");
        Directory.CreateDirectory(music);
        var original = Path.Combine(music, "tone.wav");
        WriteTone(original, 440);
        using var provider = Host(_root);
        var library = provider.GetRequiredService<MusicLibraryService>();
        var first = await library.ImportAsync([original], null);
        var second = await library.ImportAsync([original], null);
        Assert.Equal(1, first.Added);
        Assert.Equal(1, second.Skipped);
        Assert.Single(library.GetPresentTracks());

        var moved = Path.Combine(music, "nested");
        Directory.CreateDirectory(moved);
        var relocated = Path.Combine(moved, "tone.wav");
        File.Move(original, relocated);
        await library.AddFolderAsync(music, null);
        var tracks = library.GetPresentTracks();
        Assert.Single(tracks);
        Assert.Equal(TrackIdentity.NormalizePath(relocated), tracks[0].FilePath);
        Assert.Contains("tone", tracks[0].SearchText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Same_content_at_two_present_paths_is_not_duplicated()
    {
        var music = Path.Combine(_root, "dupes");
        Directory.CreateDirectory(music);
        var first = Path.Combine(music, "a.wav");
        var second = Path.Combine(music, "b.wav");
        WriteTone(first, 440);
        File.Copy(first, second);
        using var provider = Host(_root);
        var library = provider.GetRequiredService<MusicLibraryService>();
        var result = await library.ImportAsync([first, second], null);
        Assert.Equal(1, result.Added);
        Assert.Equal(1, result.Skipped);
        Assert.Single(library.GetPresentTracks());
    }

    [Fact]
    public void Fingerprint_changes_when_the_file_changes()
    {
        var path = Path.Combine(_root, "finger.wav");
        Directory.CreateDirectory(_root);
        WriteTone(path, 440);
        var fingerprint = new FileFingerprint();
        var before = fingerprint.Compute(path);
        WriteTone(path, 880);
        Assert.NotEqual(before, fingerprint.Compute(path));
    }

    [Fact]
    public void Search_finds_tracks_artists_albums_and_playlists()
    {
        using var provider = Host(_root);
        var tracks = provider.GetRequiredService<ITrackStore>();
        var track = MakeTrack(Path.Combine(_root, "night.wav"), "Night Drive", "Silver", "Coast", "Electronic");
        tracks.Upsert(track);
        provider.GetRequiredService<PlaylistService>().Create("Coast Roads");
        var library = provider.GetRequiredService<MusicLibraryService>();
        Assert.Contains(library.Search("night"), hit => hit.Kind == "Track");
        Assert.Contains(library.Search("silver"), hit => hit.Kind == "Artist");
        Assert.Contains(library.Search("coast"), hit => hit.Kind is "Album" or "Playlist" or "Track");
        Assert.Empty(library.Search("zzz-not-present"));
        Assert.Contains(library.Search("  NIGHT  "), hit => hit.Kind == "Track");
    }

    [Fact]
    public void Search_keeps_artist_album_and_playlist_hits_when_many_tracks_match()
    {
        using var provider = Host(_root);
        var tracks = provider.GetRequiredService<ITrackStore>();
        for (var i = 0; i < 45; i++)
            tracks.Upsert(MakeTrack(Path.Combine(_root, $"tone-{i}.wav"), $"tone {i}", "Tone Collective", "Tone Album"));
        provider.GetRequiredService<PlaylistService>().Create("Tone Playlist");
        var hits = provider.GetRequiredService<MusicLibraryService>().Search("tone", 40);
        Assert.Contains(hits, hit => hit.Kind == "Artist" && hit.Title == "Tone Collective");
        Assert.Contains(hits, hit => hit.Kind == "Album");
        Assert.Contains(hits, hit => hit.Kind == "Playlist");
        Assert.True(hits.Count(hit => hit.Kind == "Track") >= 30);
        Assert.True(hits.Count <= 40);
    }

    [Fact]
    public void Search_matches_a_track_whose_stored_search_text_is_blank()
    {
        using var provider = Host(_root);
        var tracks = provider.GetRequiredService<ITrackStore>();
        var track = MakeTrack(Path.Combine(_root, "blank.wav"), "Glass Room", "Mori", "Night", searchText: "");
        tracks.Upsert(track);
        var hits = provider.GetRequiredService<MusicLibraryService>().Search("glass");
        Assert.Contains(hits, hit => hit.Kind == "Track" && hit.Title == "Glass Room");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
    }

    internal static ServiceProvider Host(string root)
    {
        var services = new ServiceCollection();
        services.AddCandyPlayer(new StorageOptions(root));
        services.AddSingleton<IStartupRegistration, NoStartup>();
        return services.BuildServiceProvider();
    }

    internal static Track MakeTrack(string path, string title = "Song", string artist = "Artist", string album = "Album", string genre = "Genre", string? searchText = null) => new()
    {
        Id = Guid.NewGuid(),
        FilePath = path,
        ContentKey = Guid.NewGuid().ToString("N"),
        FileSize = 10,
        ModifiedUtc = DateTime.UtcNow,
        Title = title,
        Artist = artist,
        Album = album,
        AlbumArtist = artist,
        Genre = genre,
        Duration = TimeSpan.FromSeconds(30),
        Format = "WAV",
        DateAddedUtc = DateTime.UtcNow,
        SearchText = searchText ?? TrackText.BuildSearchText(title, artist, album, artist, genre, Path.GetFileName(path))
    };

    internal static void WriteTone(string path, double frequency)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var format = new WaveFormat(44100, 16, 2);
        using var writer = new WaveFileWriter(path, format);
        var samples = new float[44100 * 2];
        for (var i = 0; i < 44100; i++)
        {
            var sample = (float)(Math.Sin(2 * Math.PI * frequency * i / 44100) * 0.4);
            samples[i * 2] = sample;
            samples[i * 2 + 1] = sample;
        }

        writer.WriteSamples(samples, 0, samples.Length);
    }

    private sealed class NoStartup : IStartupRegistration
    {
        public void SetStartWithWindows(bool enabled) { }
    }
}

public class AudioProcessingTests
{
    [Fact]
    public void Bass_boost_increases_a_low_tone_and_flat_does_not()
    {
        var low = Rms(80, EqualizerPresets.ByName("Flat"), enabled: true);
        var boosted = Rms(80, EqualizerPresets.ByName("Bass Boost"), enabled: true);
        var bypassed = Rms(80, EqualizerPresets.ByName("Bass Boost"), enabled: false);
        Assert.True(boosted > low * 1.4, $"boosted {boosted} vs flat {low}");
        Assert.InRange(bypassed, low * 0.9, low * 1.1);
    }

    [Fact]
    public void Fft_peaks_at_the_tone_frequency()
    {
        var fft = new FftProcessor(1024, FftWindowType.Hann);
        var spectrum = new Complex[513];
        var time = new float[1024];
        for (var i = 0; i < time.Length; i++)
            time[i] = (float)Math.Sin(2 * Math.PI * 440 * i / 44100);
        fft.RealForward(time, spectrum);
        var peak = 0;
        var peakMagnitude = 0f;
        for (var bin = 1; bin < spectrum.Length; bin++)
        {
            var magnitude = MathF.Sqrt(spectrum[bin].Real * spectrum[bin].Real + spectrum[bin].Imaginary * spectrum[bin].Imaginary);
            if (magnitude > peakMagnitude)
            {
                peakMagnitude = magnitude;
                peak = bin;
            }
        }

        var expected = 440d / 44100d * 1024d;
        Assert.InRange(peak, expected - 2, expected + 2);
    }

    private static double Rms(double frequency, float[] gains, bool enabled)
    {
        var equalizer = new GraphicEqualizer(GraphicEqualizerLayout.TenBandOctave);
        equalizer.Configure(WaveFormat.CreateIeeeFloatWaveFormat(44100, 2));
        equalizer.Bypass = !enabled;
        for (var band = 0; band < gains.Length; band++)
            equalizer.SetBandGain(band, gains[band]);

        var source = new Tone(frequency);
        var effected = new EffectSampleProvider(source, equalizer);
        var buffer = new float[1024];
        double sum = 0;
        var count = 0;
        for (var block = 0; block < 40; block++)
        {
            var read = effected.Read(buffer);
            var start = block < 4 ? read : 0;
            for (var i = start; i < read; i++)
            {
                sum += buffer[i] * buffer[i];
                count++;
            }
        }

        return Math.Sqrt(sum / count);
    }

    private sealed class Tone(double frequency) : ISampleProvider
    {
        private int _index;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

        public int Read(Span<float> buffer)
        {
            for (var i = 0; i < buffer.Length; i += 2)
            {
                var sample = (float)(Math.Sin(2 * Math.PI * frequency * _index / 44100) * 0.2);
                buffer[i] = sample;
                buffer[i + 1] = sample;
                _index++;
            }

            return buffer.Length;
        }
    }
}

public class DecoderTests
{
    [Fact]
    public void Every_advertised_format_decodes_and_unverified_formats_stay_hidden()
    {
        var root = Path.Combine(Path.GetTempPath(), "CandyPlayerFormats", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var wav = Path.Combine(root, "tone.wav");
            PersistenceTests.WriteTone(wav, 440);
            var produced = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [".wav"] = wav
            };
            TryEncode(wav, Path.Combine(root, "tone.mp3"), ".mp3", produced, (reader, path) => MediaFoundationEncoder.EncodeToMp3(reader, path));
            TryEncode(wav, Path.Combine(root, "tone.aac"), ".aac", produced, (reader, path) => MediaFoundationEncoder.EncodeToAac(reader, path));
            TryEncode(wav, Path.Combine(root, "tone.m4a"), ".m4a", produced, (reader, path) => MediaFoundationEncoder.EncodeToAac(reader, path));
            TryEncode(wav, Path.Combine(root, "tone.wma"), ".wma", produced, (reader, path) => MediaFoundationEncoder.EncodeToWma(reader, path));
            TrySoundFile(wav, Path.Combine(root, "tone.flac"), ".flac", produced);
            TrySoundFile(wav, Path.Combine(root, "tone.ogg"), ".ogg", produced);
            TrySoundFile(wav, Path.Combine(root, "tone.opus"), ".opus", produced);

            var decoder = new AudioDecoder();
            foreach (var capability in decoder.GetCapabilities())
            {
                if (!produced.TryGetValue(capability.Extension, out var path))
                {
                    Assert.False(capability.Advertised, $"{capability.DisplayName} is advertised but no test file could be produced.");
                    continue;
                }

                var probe = decoder.Probe(path, TimeSpan.FromSeconds(1));
                if (capability.Advertised)
                    Assert.True(probe.Success && probe.Peak > 0.05f, $"{capability.DisplayName} failed: {probe.Error}");
                else
                    Assert.Fail($"{capability.DisplayName} decoded successfully and must be advertised. Peak {probe.Peak}.");
            }

            var corrupt = Path.Combine(root, "corrupt.mp3");
            File.WriteAllBytes(corrupt, [0, 1, 2, 3, 4, 5, 6, 7]);
            Assert.False(decoder.Probe(corrupt, TimeSpan.FromSeconds(1)).Success);
            Assert.False(decoder.Probe(Path.Combine(root, "missing.wav"), TimeSpan.FromSeconds(1)).Success);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    private static void TryEncode(string wav, string destination, string extension, Dictionary<string, string> produced, Action<AudioFileReader, string> encode)
    {
        try
        {
            using var reader = new AudioFileReader(wav);
            encode(reader, destination);
            if (File.Exists(destination) && new FileInfo(destination).Length > 32)
                produced[extension] = destination;
        }
        catch
        {
        }
    }

    private static void TrySoundFile(string wav, string destination, string extension, Dictionary<string, string> produced)
    {
        if (!AudioGraph.SoundFileLibraryPresent)
            return;

        try
        {
            using var reader = new AudioFileReader(wav);
            using var writer = new NAudio.SoundFile.SoundFileWriter(destination, reader.WaveFormat);
            var buffer = new byte[8192];
            int read;
            while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
                writer.Write(buffer, 0, read);
            produced[extension] = destination;
        }
        catch
        {
        }
    }
}

public class PlaybackServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "CandyPlayerPlayback", Guid.NewGuid().ToString("N"));

    [Fact]
    public void Play_pause_seek_volume_and_transitions_do_not_require_a_device()
    {
        Directory.CreateDirectory(_root);
        var firstPath = Path.Combine(_root, "one.wav");
        var secondPath = Path.Combine(_root, "two.wav");
        PersistenceTests.WriteTone(firstPath, 440);
        PersistenceTests.WriteTone(secondPath, 880);
        var engine = new FakeEngine();
        using var provider = Host(engine);
        var tracks = provider.GetRequiredService<ITrackStore>();
        var first = PersistenceTests.MakeTrack(firstPath, "One");
        var second = PersistenceTests.MakeTrack(secondPath, "Two");
        first = WithDuration(first, TimeSpan.FromSeconds(30));
        second = WithDuration(second, TimeSpan.FromSeconds(30));
        tracks.Upsert(first);
        tracks.Upsert(second);
        var playback = provider.GetRequiredService<PlaybackService>();
        playback.PlayTracks([first, second], 0);
        Assert.Equal(firstPath, engine.Loaded);
        Assert.Equal(EngineState.Playing, engine.State);

        playback.Pause();
        Assert.Equal(EngineState.Paused, engine.State);
        playback.TogglePlayPause();
        Assert.Equal(EngineState.Playing, engine.State);
        playback.Seek(TimeSpan.FromSeconds(4));
        Assert.Equal(TimeSpan.FromSeconds(4), engine.Position);
        playback.SetVolume(1.4f);
        Assert.Equal(1f, engine.Volume);
        playback.SetMuted(true);
        Assert.True(engine.Muted);

        for (var secondMark = 1; secondMark <= 8; secondMark++)
        {
            engine.Position = TimeSpan.FromSeconds(secondMark);
            playback.GetSnapshot();
        }

        playback.Next();
        Assert.Equal(secondPath, engine.Loaded);
        var history = provider.GetRequiredService<MusicLibraryService>().GetRecent(5);
        Assert.Equal(first.Id, history.Single().Track!.Id);
        Assert.False(history.Single().Entry.Completed);

        engine.RaiseEnded();
        Assert.Equal(EngineState.Stopped, engine.State);
        playback.SetRepeat(RepeatMode.Track);
        playback.PlayTracks([first], 0);
        engine.RaiseEnded();
        Assert.Equal(EngineState.Playing, engine.State);
        Assert.Equal(TimeSpan.Zero, engine.Position);
    }

    [Fact]
    public void Missing_file_does_not_throw()
    {
        var engine = new FakeEngine();
        using var provider = Host(engine);
        var playback = provider.GetRequiredService<PlaybackService>();
        var missing = PersistenceTests.MakeTrack(Path.Combine(_root, "gone.wav"));
        playback.PlayTracks([missing], 0);
        Assert.Contains("Missing", playback.GetSnapshot().Error);
        Assert.Null(engine.Loaded);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch (IOException) { }
    }

    private ServiceProvider Host(FakeEngine engine)
    {
        var services = new ServiceCollection();
        services.AddCandyPlayer(new StorageOptions(_root));
        services.AddSingleton<IStartupRegistration, NoStartup>();
        services.AddSingleton<IAudioEngine>(engine);
        return services.BuildServiceProvider();
    }

    private static Track WithDuration(Track track, TimeSpan duration) => new()
    {
        Id = track.Id,
        FilePath = track.FilePath,
        ContentKey = track.ContentKey,
        FileSize = track.FileSize,
        ModifiedUtc = track.ModifiedUtc,
        Title = track.Title,
        Artist = track.Artist,
        Album = track.Album,
        AlbumArtist = track.AlbumArtist,
        Genre = track.Genre,
        Duration = duration,
        Format = track.Format,
        DateAddedUtc = track.DateAddedUtc,
        SearchText = track.SearchText
    };

    private sealed class NoStartup : IStartupRegistration
    {
        public void SetStartWithWindows(bool enabled) { }
    }

    private sealed class FakeEngine : IAudioEngine
    {
        public event EventHandler? Changed;
        public event EventHandler? Ended;
        public event EventHandler<string>? Failed;
        public EngineState State { get; private set; } = EngineState.Idle;
        public TimeSpan Position { get; set; }
        public TimeSpan Duration { get; set; } = TimeSpan.FromSeconds(30);
        public string? Error { get; private set; }
        public float Volume { get; set; } = 0.8f;
        public bool Muted { get; set; }
        public string? Loaded { get; private set; }

        public void Load(string path)
        {
            Loaded = path;
            Position = TimeSpan.Zero;
            State = EngineState.Stopped;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Play() { State = EngineState.Playing; Changed?.Invoke(this, EventArgs.Empty); }
        public void Pause() { State = EngineState.Paused; Changed?.Invoke(this, EventArgs.Empty); }
        public void Stop() { State = EngineState.Stopped; Changed?.Invoke(this, EventArgs.Empty); }
        public void Seek(TimeSpan position) => Position = position;
        public void SetDevice(string? deviceId) { }
        public void SetEqualizer(bool enabled, IReadOnlyList<float> gains) { }
        public void ReadVisualization(Span<float> spectrum, Span<float> waveform) { }
        public void RaiseEnded() => Ended?.Invoke(this, EventArgs.Empty);
        public void Dispose() { }
    }
}
