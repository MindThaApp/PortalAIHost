using Portal.AiHost.Core.Routing;
using Portal.AiHost.Core.Tests.Support;
using Xunit;

namespace Portal.AiHost.Core.Tests.Routing;

/// <summary>The policy, cap and spend file is money data: a file the Host cannot understand is never written over.</summary>
public sealed class CloudSpendStoreGuardTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string FilePath => Path.Combine(_dir.Path, CloudSpendStore.FileName);

    [Fact]
    public void A_newer_file_is_unusable_kept_with_a_backup_and_never_overwritten()
    {
        const string newer = """{"schema_version":7,"policy":"cloud_first","monthly_cap":42,"spend":{"2026-12":{"runpod":3.5}},"future_field":{"a":1}}""";
        File.WriteAllText(FilePath, newer);

        var store = new CloudSpendStore(_dir.Path);
        store.SetMonthlyCap(5);
        store.SetPolicy(RoutingPolicy.LocalOnly);
        store.Record("runpod", 1m);

        Assert.False(store.LedgerUsable);
        Assert.Equal("newer version", store.UnusableReason);
        Assert.Equal(newer, File.ReadAllText(FilePath));
        Assert.Single(Directory.GetFiles(_dir.Path, "*.unreadable*.bak*"));
    }

    [Theory]
    [InlineData("""{"schema_version":1,"monthly_cap":42,"spend":null}""")]
    [InlineData("""{"schema_version":1,"monthly_cap":42,"spend":{"2026-12":{"runpod":9}},"spend":{}}""")]
    [InlineData("""{"schema_version":1,"monthly_cap":42,"spend":{"2026-12":{"runpod":9,"runpod":1}}}""")]
    public void A_record_that_hides_spend_is_damaged_and_never_replaced(string json)
    {
        File.WriteAllText(FilePath, json);

        var store = new CloudSpendStore(_dir.Path);
        store.Record("runpod", 2m);

        Assert.Equal("damaged", store.UnusableReason);
        Assert.Equal(json, File.ReadAllText(FilePath));
    }

    [Fact]
    public void A_damaged_file_is_unusable_and_stays_on_disk_until_the_owner_fixes_it()
    {
        File.WriteAllText(FilePath, "{ not json");

        var store = new CloudSpendStore(_dir.Path);
        store.Record("runpod", 2m);

        Assert.False(store.LedgerUsable);
        Assert.Equal("damaged", store.UnusableReason);
        Assert.Equal("{ not json", File.ReadAllText(FilePath));

        File.Delete(FilePath);
        store.Reload();
        Assert.True(store.LedgerUsable);
        store.Record("runpod", 2m);
        Assert.True(File.Exists(FilePath));
    }

    [Fact]
    public void Fields_a_newer_version_added_survive_when_this_version_saves_a_current_file()
    {
        File.WriteAllText(FilePath, """{"schema_version":1,"policy":"local_first","monthly_cap":10,"spend":{},"added_later":{"x":true}}""");

        var store = new CloudSpendStore(_dir.Path);
        Assert.True(store.LedgerUsable);
        store.SetMonthlyCap(12);

        var text = File.ReadAllText(FilePath);
        Assert.Contains("added_later", text);
        Assert.Contains("12", text);
    }

    [Fact]
    public void A_null_month_is_a_damaged_file_not_a_crash_and_the_cap_is_not_reported_saved()
    {
        File.WriteAllText(FilePath, """{"schema_version":1,"policy":"local_first","monthly_cap":10,"spend":{"2026-12":null}}""");

        var store = new CloudSpendStore(_dir.Path);

        Assert.Equal("damaged", store.UnusableReason);
        Assert.False(store.SetMonthlyCap(5));
        Assert.Equal(0m, store.SpentThisMonth());
    }

    [Fact]
    public void A_damaged_file_is_copied_once_and_never_replaced_even_after_many_checks()
    {
        File.WriteAllText(FilePath, "{ not json");
        var store = new CloudSpendStore(_dir.Path);
        store.Reload();
        store.Reload();
        store.SetPolicy(RoutingPolicy.CloudFirst);

        Assert.Single(Directory.GetFiles(_dir.Path, "*.unreadable.bak*"));
        Assert.Equal("{ not json", File.ReadAllText(FilePath));
    }
}
