using Portal.AiHost.Core.Generation;

namespace Portal.AiHost.Core.Tests.Generation;

/// <summary>Learned upscale rate persistence: median threshold, sliding window, invalid inputs, restart survival and reset.</summary>
public sealed class UpscaleRateStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "upscale-rates-" + Guid.NewGuid().ToString("N")[..8]);

    public UpscaleRateStoreTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void Median_returns_null_until_minimum_samples_recorded()
    {
        var store = new UpscaleRateStore(_root);
        Assert.Null(store.Median("balanced", gpu: true));

        store.Record("balanced", gpu: true, 4.0);
        store.Record("balanced", gpu: true, 6.0);
        Assert.Null(store.Median("balanced", gpu: true));

        store.Record("balanced", gpu: true, 5.0);
        Assert.Equal(5.0, store.Median("balanced", gpu: true));
    }

    [Fact]
    public void Median_computes_exact_median_for_odd_and_even_counts()
    {
        var store = new UpscaleRateStore(_root);
        store.Record("fast", gpu: true, 10.0);
        store.Record("fast", gpu: true, 2.0);
        store.Record("fast", gpu: true, 6.0);
        Assert.Equal(6.0, store.Median("fast", gpu: true));

        store.Record("fast", gpu: true, 8.0);
        // Sorted: 2, 6, 8, 10 -> (6 + 8) / 2 = 7
        Assert.Equal(7.0, store.Median("fast", gpu: true));
    }

    [Fact]
    public void GetRate_uses_fallback_until_learned_then_uses_median()
    {
        var store = new UpscaleRateStore(_root);
        Assert.Equal(2.0, store.GetRate("balanced", gpu: true, (_, _) => 2.0));

        store.Record("balanced", gpu: true, 3.0);
        store.Record("balanced", gpu: true, 3.5);
        store.Record("balanced", gpu: true, 4.0);

        Assert.Equal(3.5, store.GetRate("balanced", gpu: true, (_, _) => 2.0));
        // Separate device bucket still uses fallback.
        Assert.Equal(0.25, store.GetRate("balanced", gpu: false, (_, _) => 0.25));
    }

    [Fact]
    public void Persists_across_restarts_and_keeps_sliding_window()
    {
        var store = new UpscaleRateStore(_root);
        for (var i = 1; i <= UpscaleRateStore.MaxSamples + 5; i++)
        {
            store.Record("fast", gpu: true, i);
        }

        // Last 20 values are 6..25 -> median is (15 + 16) / 2 = 15.5.
        var reloaded = new UpscaleRateStore(_root);
        Assert.Equal(15.5, reloaded.Median("fast", gpu: true));
    }

    [Fact]
    public void Ignores_invalid_rates_and_tiny_job_durations()
    {
        var store = new UpscaleRateStore(_root);
        store.Record("balanced", gpu: true, double.NaN);
        store.Record("balanced", gpu: true, double.PositiveInfinity);
        store.Record("balanced", gpu: true, 0);
        store.Record("balanced", gpu: true, -5);
        store.Record("balanced", gpu: true, 1001);
        store.RecordJob("balanced", gpu: true, 8.0, 0.005);
        store.RecordJob("balanced", gpu: true, 0, 2.0);

        Assert.Null(store.Median("balanced", gpu: true));

        store.RecordJob("balanced", gpu: true, 8.0, 2.0);  // 4.0 MP/s
        store.RecordJob("balanced", gpu: true, 12.0, 2.0); // 6.0 MP/s
        store.RecordJob("balanced", gpu: true, 10.0, 2.0); // 5.0 MP/s
        Assert.Equal(5.0, store.Median("balanced", gpu: true));
    }

    [Theory]
    [InlineData("{ not valid json")]
    [InlineData("""{"\uD800":[1.5]}""")]
    public void Corrupted_file_falls_back_cleanly_without_throwing(string text)
    {
        File.WriteAllText(Path.Combine(_root, UpscaleRateStore.FileName), text);
        var store = new UpscaleRateStore(_root);
        Assert.Null(store.Median("balanced", gpu: true));

        store.Record("balanced", gpu: true, 3.0);
        store.Record("balanced", gpu: true, 4.0);
        store.Record("balanced", gpu: true, 5.0);
        Assert.Equal(4.0, store.Median("balanced", gpu: true));
    }

    [Fact]
    public void Reset_clears_memory_and_deletes_rate_file()
    {
        var store = new UpscaleRateStore(_root);
        store.Record("best", gpu: true, 0.8);
        store.Record("best", gpu: true, 1.0);
        store.Record("best", gpu: true, 1.2);
        Assert.True(File.Exists(Path.Combine(_root, UpscaleRateStore.FileName)));

        store.Reset();
        Assert.Null(store.Median("best", gpu: true));
        Assert.False(File.Exists(Path.Combine(_root, UpscaleRateStore.FileName)));
    }
}
