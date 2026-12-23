using PortalAIHost.App.Services;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class WindowAppearanceTests
{
    [Theory]
    [InlineData(MaterialChoice.Mica)]
    [InlineData(MaterialChoice.Acrylic)]
    [InlineData(MaterialChoice.Solid)]
    public void High_contrast_never_gets_a_see_through_material(MaterialChoice material) =>
        Assert.Equal(BackdropKind.None, WindowAppearanceRules.BackdropFor(highContrast: true, material));

    [Fact]
    public void Without_high_contrast_the_chosen_material_is_used()
    {
        Assert.Equal(BackdropKind.Mica, WindowAppearanceRules.BackdropFor(false, MaterialChoice.Mica));
        Assert.Equal(BackdropKind.Acrylic, WindowAppearanceRules.BackdropFor(false, MaterialChoice.Acrylic));
        Assert.Equal(BackdropKind.None, WindowAppearanceRules.BackdropFor(false, MaterialChoice.Solid));
    }

    [Theory]
    [InlineData(ThemeChoice.System)]
    [InlineData(ThemeChoice.Light)]
    [InlineData(ThemeChoice.Dark)]
    public void High_contrast_ignores_a_forced_light_or_dark_theme(ThemeChoice theme) =>
        Assert.Equal(ThemeMode.Default, WindowAppearanceRules.ThemeFor(highContrast: true, theme));

    [Fact]
    public void Without_high_contrast_the_chosen_theme_is_used()
    {
        Assert.Equal(ThemeMode.Light, WindowAppearanceRules.ThemeFor(false, ThemeChoice.Light));
        Assert.Equal(ThemeMode.Dark, WindowAppearanceRules.ThemeFor(false, ThemeChoice.Dark));
        Assert.Equal(ThemeMode.Default, WindowAppearanceRules.ThemeFor(false, ThemeChoice.System));
    }
}
