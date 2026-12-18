using CandyPlayer.Domain.Audio;
using CandyPlayer.Domain.Library;
using CandyPlayer.Domain.Playback;
using CandyPlayer.Domain.Settings;

namespace CandyPlayer.Tests;

public class DomainTests
{
    [Fact]
    public void Search_ignores_case_and_punctuation()
    {
        var document = TextMatch.Normalize("It's All Right — Blue.Monday");
        Assert.True(TextMatch.Matches(document, "its all"));
        Assert.True(TextMatch.Matches(document, "BLUE monday"));
        Assert.False(TextMatch.Matches(document, "blue missing"));
        Assert.False(TextMatch.Matches(document, "   "));
    }

    [Fact]
    public void Playback_stop_ignores_pause_and_keeps_a_mid_track_glitch_off_the_natural_end_path()
    {
        Assert.Equal(PlaybackStopKind.Ignore, PlaybackStop.Classify(stopRequested: true, EngineState.Playing, TimeSpan.Zero, TimeSpan.FromMinutes(3), false));
        Assert.Equal(PlaybackStopKind.Ignore, PlaybackStop.Classify(false, EngineState.Paused, TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(3), false));
        Assert.Equal(PlaybackStopKind.DeviceGlitch, PlaybackStop.Classify(false, EngineState.Playing, TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(3), false));
        Assert.Equal(PlaybackStopKind.NaturalEnd, PlaybackStop.Classify(false, EngineState.Playing, TimeSpan.FromMinutes(3) - TimeSpan.FromMilliseconds(200), TimeSpan.FromMinutes(3), false));
        Assert.Equal(PlaybackStopKind.Failure, PlaybackStop.Classify(false, EngineState.Playing, TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(3), true));
    }

    [Fact]
    public void Sample_math_replaces_non_finite_values()
    {
        var samples = new[] { 0.2f, float.NaN, float.PositiveInfinity, 4f, -2f };
        SampleMath.Sanitize(samples, 0f, 1f);
        Assert.Equal([0.2f, 0f, 0f, 1f, 0f], samples);
    }

    [Fact]
    public void Spectrum_bar_uses_a_decibel_scale_so_normal_music_is_visible()
    {
        Assert.Equal(0f, SampleMath.SpectrumBar(0f));
        Assert.Equal(1f, SampleMath.SpectrumBar(0.5f), 2);
        Assert.InRange(SampleMath.SpectrumBar(0.0625f), 0.45f, 0.85f);
        Assert.Equal(0f, SampleMath.SpectrumBar(float.NaN));
    }

    [Fact]
    public void Sort_orders_by_album_then_track_number()
    {
        var tracks = new[]
        {
            Sample("b", album: "Second", number: 1),
            Sample("a", album: "First", number: 2),
            Sample("c", album: "First", number: 1)
        };

        var sorted = TrackSorting.Apply(tracks, TrackSort.Album).Select(track => track.Title).ToArray();
        Assert.Equal(["c", "a", "b"], sorted);
    }

    [Fact]
    public void Listening_does_not_count_a_seek_or_a_bare_start()
    {
        var session = new ListeningSession();
        session.Start(Guid.NewGuid(), TimeSpan.FromMinutes(3));
        session.Advance(TimeSpan.FromSeconds(1));
        session.Advance(TimeSpan.FromSeconds(40));
        session.Advance(TimeSpan.FromSeconds(41));
        Assert.Equal(TimeSpan.FromSeconds(2), session.Listened);
        Assert.False(ListenCompletion.ShouldStore(session.Listened, session.Duration, false));
        Assert.False(ListenCompletion.IsCompleted(TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(3), false));
        Assert.True(ListenCompletion.IsCompleted(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(30), true));
        Assert.False(ListenCompletion.IsCompleted(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30), true));
    }

    [Fact]
    public void Queue_preserves_visible_order_when_shuffled()
    {
        var queue = new QueueManager(seed: 7);
        var entries = Enumerable.Range(0, 6).Select(i => Entry(i)).ToArray();
        queue.Replace(entries, 2);
        queue.SetShuffle(true);

        Assert.Equal(entries.Select(entry => entry.Title), queue.Items.Select(entry => entry.Title));
        Assert.Equal(entries[2].TrackId, queue.Current!.TrackId);
        Assert.Equal(5, queue.UpNext.Count);
        Assert.DoesNotContain(queue.UpNext, item => item.TrackId == entries[2].TrackId);
    }

    [Fact]
    public void Repeat_track_restarts_only_on_natural_completion()
    {
        var queue = new QueueManager();
        queue.Replace([Entry(0), Entry(1)], 0);
        queue.SetRepeat(RepeatMode.Track);

        var natural = queue.Next(naturalCompletion: true);
        Assert.True(natural.RestartedCurrent);
        Assert.Equal(0, natural.VisibleIndex);

        var manual = queue.Next(naturalCompletion: false);
        Assert.False(manual.RestartedCurrent);
        Assert.Equal(1, manual.VisibleIndex);
    }

    [Fact]
    public void Repeat_queue_wraps_and_shuffle_does_not_repeat_the_same_track_immediately()
    {
        var queue = new QueueManager(seed: 3);
        queue.SetShuffle(true);
        queue.SetRepeat(RepeatMode.Queue);
        queue.Replace([Entry(0), Entry(1), Entry(2), Entry(3)], 0);
        var first = queue.Current!.TrackId;
        QueueEntry? last = null;
        for (var i = 0; i < 3; i++)
            last = queue.Next(true).Entry;
        var wrapped = queue.Next(true).Entry!;
        Assert.NotEqual(last!.TrackId, wrapped.TrackId);
        Assert.NotEqual(Guid.Empty, first);
    }

    [Fact]
    public void Removing_and_reordering_keeps_the_current_track()
    {
        var queue = new QueueManager();
        queue.Replace([Entry(0), Entry(1), Entry(2)], 1);
        Assert.False(queue.RemoveAt(0));
        Assert.Equal("1", queue.Current!.Title);
        queue.Move(0, 1);
        Assert.Equal("1", queue.Current.Title);
        Assert.Equal(["2", "1"], queue.Items.Select(item => item.Title));
    }

    [Fact]
    public void Equalizer_presets_are_distinct_and_clamped()
    {
        Assert.Equal(8, EqualizerPresets.All.Count);
        Assert.Equal("Bass Boost", EqualizerPresets.Match(EqualizerPresets.ByName("Bass Boost")));
        var clamped = EqualizerBands.Clamp([40f, -40f]);
        Assert.Equal(EqualizerBands.MaxGainDb, clamped[0]);
        Assert.Equal(EqualizerBands.MinGainDb, clamped[1]);
        Assert.Equal(EqualizerBands.Count, clamped.Length);
    }

    [Fact]
    public void Shortcut_conflicts_are_reported()
    {
        var shortcuts = ShortcutBinding.CreateDefaults();
        Assert.Empty(ShortcutRules.FindConflicts(shortcuts));
        shortcuts[0].Modifiers = shortcuts[4].Modifiers;
        shortcuts[0].VirtualKey = shortcuts[4].VirtualKey;
        Assert.NotEmpty(ShortcutRules.FindConflicts(shortcuts));
    }

    [Fact]
    public void Paths_match_under_a_folder_without_treating_a_prefix_as_a_parent()
    {
        var folder = Path.Combine(Path.GetTempPath(), "Music");
        var inside = Path.Combine(folder, "Album", "song.mp3");
        var sibling = Path.Combine(Path.GetTempPath(), "Musical", "song.mp3");
        Assert.True(TrackIdentity.IsUnderFolder(inside, folder));
        Assert.False(TrackIdentity.IsUnderFolder(sibling, folder));
    }

    private static Track Sample(string title, string album, int number) => new()
    {
        Id = Guid.NewGuid(),
        FilePath = title + ".wav",
        ContentKey = title,
        FileSize = 1,
        ModifiedUtc = DateTime.UnixEpoch,
        Title = title,
        Artist = "Artist",
        Album = album,
        AlbumArtist = "Artist",
        Genre = "",
        Duration = TimeSpan.FromSeconds(10),
        TrackNumber = number,
        Format = "WAV",
        DateAddedUtc = DateTime.UnixEpoch,
        SearchText = title
    };

    private static QueueEntry Entry(int index) =>
        new(Guid.NewGuid(), index + ".wav", index.ToString(), "Artist", "Album", null, TimeSpan.FromSeconds(30));
}
