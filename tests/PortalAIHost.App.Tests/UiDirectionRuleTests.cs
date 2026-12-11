using PortalAIHost.App.Services;

namespace PortalAIHost.App.Tests;

public class UiDirectionRuleTests
{
    [Theory]
    [InlineData("ar")]
    [InlineData("ar-SA")]
    [InlineData("ar-EG")]
    [InlineData("AR-sa")]
    public void Arabic_is_right_to_left(string language) => Assert.True(UiDirectionRule.IsRightToLeft(language));

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("ru-RU")]
    [InlineData("fr-FR")]
    [InlineData("he-IL")]
    [InlineData("arn-CL")]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    public void Others_are_left_to_right(string? language) => Assert.False(UiDirectionRule.IsRightToLeft(language));

    [Fact]
    public void ResolveLanguage_prefers_explicit_override_over_system_and_culture()
    {
        Assert.Equal("ar-SA", UiDirectionRule.ResolveLanguage("ar-SA", "de-DE", "en-US", "fr-FR"));
        Assert.Equal("de-DE", UiDirectionRule.ResolveLanguage(null, "de-DE", "en-US", "fr-FR"));
        Assert.Equal("en-US", UiDirectionRule.ResolveLanguage("", "", "en-US", "fr-FR"));
        Assert.Equal("fr-FR", UiDirectionRule.ResolveLanguage(null, null, null, "fr-FR"));
        Assert.Null(UiDirectionRule.ResolveLanguage(null, " ", "", null));
    }
}
