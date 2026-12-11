using Portal.AiHost.Core.Music;
using Portal.AiHost.Core.Tests.Models;

namespace Portal.AiHost.Core.Tests.Music;

/// <summary>Waveform peaks, learned rates and "Clear music results", without a server.</summary>
public sealed class MusicAudioPipelineTests : IDisposable
{
    private readonly TestRoot _root = new();

    public void Dispose() => _root.Dispose();

    [Fact]
    public void Peaks_follow_the_loudness_of_each_slice()
    {
        var path = Path.Combine(_root.Path, "p.wav");
        // 1 s mono at 8 kHz: the first half quiet (0.1), the second half loud (0.8).
        var samples = new float[8000];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = i < 4000 ? 0.1f : -0.8f;
        }

        MusicAudio.WriteFloatWav(path, samples, 8000, 1);
        var peaks = MusicAudio.Peaks(path, 10, CancellationToken.None);
        Assert.Equal(10, peaks.Count);
        Assert.All(peaks.Take(5), p => Assert.Equal(0.1f, p, 3));
        Assert.All(peaks.Skip(5), p => Assert.Equal(0.8f, p, 3));
    }

    [Fact]
    public void Peaks_ignore_bad_samples_and_never_exceed_one()
    {
        var path = Path.Combine(_root.Path, "bad.wav");
        MusicAudio.WriteFloatWav(path, [float.NaN, 3f, float.PositiveInfinity, 0.2f], 8000, 1);
        Assert.All(MusicAudio.Peaks(path, 4, CancellationToken.None), p => Assert.InRange(p, 0f, 1f));
    }

    [Fact]
    public void Learned_rates_need_five_jobs_use_the_median_and_survive_a_restart()
    {
        var store = new MusicRateStore(_root.Path);
        foreach (var r in new[] { 0.5, 0.3, 9.0, 0.4 })
        {
            store.Record("m", r);
        }

        Assert.Null(store.Median("m"));
        store.Record("m", 0.45);
        Assert.Equal(0.45, store.Median("m"));
        Assert.Equal(0.45, new MusicRateStore(_root.Path).Median("m")); // read back from the file
        Assert.Null(new MusicRateStore(_root.Path).Median("other"));
    }

    [Fact]
    public void Learned_rates_keep_only_the_last_twenty_and_refuse_nonsense()
    {
        var store = new MusicRateStore(_root.Path);
        for (var i = 0; i < 30; i++)
        {
            store.Record("m", i < 10 ? 100 : 1.0);
        }

        store.Record("m", double.NaN);
        store.Record("m", -1);
        store.Record("m", 0);
        Assert.Equal(1.0, store.Median("m")); // the first ten (100) fell out
    }

    [Fact]
    public void A_damaged_rates_file_means_no_samples_not_a_failure()
    {
        File.WriteAllText(Path.Combine(_root.Path, "music-rates.json"), "{ not json");
        var store = new MusicRateStore(_root.Path);
        Assert.Null(store.Median("m"));
        store.Record("m", 1);
        Assert.Null(store.Median("m"));
    }

    [Fact]
    public void Clear_results_deletes_only_the_Hosts_own_result_names_and_can_keep_recent_ones()
    {
        var output = new MusicOutputFolder(_root.Path);
        var when = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        const string job = "mus_0123456789abcdef0123456789abcdef";
        Directory.CreateDirectory(output.MusicFolder);
        Directory.CreateDirectory(output.StemsFolder);
        var own = Path.Combine(output.MusicFolder, MusicOutputFolder.ResultName(job, "mix", "wav", when));
        var recent = Path.Combine(output.StemsFolder, MusicOutputFolder.ResultName(job, "vocals", "wav", when));
        File.WriteAllText(own, "1234");
        File.WriteAllText(recent, "12");
        var mine = Path.Combine(output.MusicFolder, "my song.wav");
        File.WriteAllText(mine, "keep");
        var sub = Directory.CreateDirectory(Path.Combine(output.MusicFolder, "album"));
        var inSub = Path.Combine(sub.FullName, MusicOutputFolder.ResultName(job, "mix", "wav", when));
        File.WriteAllText(inSub, "keep");
        var now = DateTimeOffset.UtcNow;
        File.SetLastWriteTimeUtc(own, now.UtcDateTime.AddDays(-10));
        File.SetLastWriteTimeUtc(recent, now.UtcDateTime.AddHours(-1));

        Assert.Equal((2, 6L), output.CountResults());
        Assert.True(File.Exists(own) && File.Exists(recent));
        Assert.Equal((1, 4L), output.ClearResults(TimeSpan.FromDays(7), now));
        Assert.False(File.Exists(own));
        Assert.True(File.Exists(recent));
        Assert.Equal((1, 2L), output.ClearResults(null, now));
        Assert.False(File.Exists(recent));
        Assert.True(File.Exists(mine));
        Assert.True(File.Exists(inSub));
        Assert.Equal((0, 0L), output.ClearResults(null, now));
    }
}
