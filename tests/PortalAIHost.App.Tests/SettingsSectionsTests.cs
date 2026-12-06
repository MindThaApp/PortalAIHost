using PortalAIHost.App.Services;

namespace PortalAIHost.App.Tests;

public class SettingsSectionsTests
{
    [Theory]
    [InlineData("speed", "speed", null)]
    [InlineData("speed/easeoff", "speed", "easeoff")]
    [InlineData("Devices/Pair", "devices", "pair")]
    [InlineData("performance", "speed", "performance")]
    [InlineData("appearance", "look", null)]
    [InlineData("media", "models", "media")]
    [InlineData("privacy/", "privacy", null)]
    [InlineData("nonsense", null, null)]
    [InlineData("", null, null)]
    [InlineData(null, null, null)]
    public void Reads_pages_anchors_and_old_names(string? section, string? page, string? anchor)
    {
        Assert.Equal((page, anchor), SettingsSections.Parse(section));
    }

    [Fact]
    public void Every_page_name_parses_to_itself()
    {
        foreach (var page in SettingsSections.Pages) Assert.Equal((page, (string?)null), SettingsSections.Parse(page));
    }

    [Fact]
    public void The_Settings_link_from_the_health_check_still_opens_the_speed_page()
    {
        var (tag, section) = PageArgs.Split("settings/performance");
        Assert.Equal("settings", tag);
        Assert.Equal(SettingsSections.Speed, SettingsSections.Parse(section).Page);
    }
}
