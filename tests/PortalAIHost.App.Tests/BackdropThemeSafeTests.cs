using PortalAIHost.App.Services;
using Xunit;

namespace PortalAIHost.App.Tests;

/// <summary>
/// Source contracts ensuring windows keep their active backdrop when material kind is unchanged,
/// never recreate Mica/Acrylic on colour or theme notifications, and guard callbacks against a closed window.
/// </summary>
public sealed class BackdropThemeSafeTests
{
    private static string AppDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "PortalAIHost.App");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("PortalAIHost.App folder not found above test output.");
    }

    private static string ReadAppFile(params string[] relativeParts) =>
        File.ReadAllText(Path.Combine([AppDir(), .. relativeParts]));

    [Theory]
    [InlineData("MainWindow.xaml.cs")]
    [InlineData("WelcomeWindow.xaml.cs")]
    [InlineData("TrayPopupWindow.xaml.cs")]
    public void Windows_delegate_backdrop_changes_to_WindowBackdrop_ApplyIfChanged(string fileName)
    {
        var code = ReadAppFile(fileName);

        Assert.Contains("WindowBackdrop.ApplyIfChanged(", code, StringComparison.Ordinal);
        Assert.DoesNotContain("new MicaBackdrop(", code, StringComparison.Ordinal);
        Assert.DoesNotContain("new Microsoft.UI.Xaml.Media.MicaBackdrop(", code, StringComparison.Ordinal);
        Assert.DoesNotContain("new DesktopAcrylicBackdrop(", code, StringComparison.Ordinal);
        Assert.DoesNotContain("new Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop(", code, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindow_subscribes_and_unsubscribes_ColorValuesChanged_and_guards_closed_state()
    {
        var code = ReadAppFile("MainWindow.xaml.cs");

        Assert.Contains("_uiSettings.ColorValuesChanged += OnColorValuesChanged;", code, StringComparison.Ordinal);
        Assert.Contains("_uiSettings.ColorValuesChanged -= OnColorValuesChanged;", code, StringComparison.Ordinal);
        Assert.DoesNotContain("_uiSettings.ColorValuesChanged += (_, _) =>", code, StringComparison.Ordinal);

        var onColorIdx = code.IndexOf("private void OnColorValuesChanged(", StringComparison.Ordinal);
        Assert.True(onColorIdx >= 0, "Expected named OnColorValuesChanged handler.");
        var onColorBlock = code.Substring(onColorIdx, Math.Min(450, code.Length - onColorIdx));
        Assert.Contains("if (_closed) return;", onColorBlock, StringComparison.Ordinal);
        Assert.Contains("!_closed && !FlyoutWindowTeardown.IsBackdropSuspended(this)", onColorBlock, StringComparison.Ordinal);

        var applyIdx = code.IndexOf("public void Apply(AppearancePrefs prefs)", StringComparison.Ordinal);
        Assert.True(applyIdx >= 0, "Expected Apply(AppearancePrefs prefs).");
        var applyBlock = code.Substring(applyIdx, Math.Min(350, code.Length - applyIdx));
        Assert.Contains("if (_closed) return;", applyBlock, StringComparison.Ordinal);

        var titleBarIdx = code.IndexOf("private void ApplyTitleBarColours()", StringComparison.Ordinal);
        Assert.True(titleBarIdx >= 0, "Expected ApplyTitleBarColours.");
        var titleBarBlock = code.Substring(titleBarIdx, Math.Min(200, code.Length - titleBarIdx));
        Assert.Contains("_closed", titleBarBlock, StringComparison.Ordinal);

        var captionIdx = code.IndexOf("private void UpdateCaptionRegions()", StringComparison.Ordinal);
        Assert.True(captionIdx >= 0, "Expected UpdateCaptionRegions.");
        var captionBlock = code.Substring(captionIdx, Math.Min(200, code.Length - captionIdx));
        Assert.Contains("_closed", captionBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void WelcomeWindow_guards_closed_state_for_appearance_and_titlebar()
    {
        var code = ReadAppFile("WelcomeWindow.xaml.cs");

        var titleBarIdx = code.IndexOf("private void ApplyTitleBarColours()", StringComparison.Ordinal);
        Assert.True(titleBarIdx >= 0, "Expected ApplyTitleBarColours.");
        var titleBarBlock = code.Substring(titleBarIdx, Math.Min(200, code.Length - titleBarIdx));
        Assert.Contains("_closed", titleBarBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void WindowBackdrop_helper_checks_closed_suspended_and_material_change_before_assigning()
    {
        var code = ReadAppFile("Services", "WindowBackdrop.cs");

        Assert.Contains("isClosed ||", code, StringComparison.Ordinal);
        Assert.Contains("FlyoutWindowTeardown.IsBackdropSuspended(window)", code, StringComparison.Ordinal);
        Assert.Contains("AppearanceMath.NeedsBackdropSwap(", code, StringComparison.Ordinal);
        Assert.Contains("MicaBackdrop => MaterialChoice.Mica", code, StringComparison.Ordinal);
        Assert.Contains("DesktopAcrylicBackdrop => MaterialChoice.Acrylic", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(MaterialChoice.Mica, false, MaterialChoice.Mica)]
    [InlineData(MaterialChoice.Acrylic, false, MaterialChoice.Acrylic)]
    [InlineData(MaterialChoice.Solid, false, MaterialChoice.Solid)]
    [InlineData(MaterialChoice.Mica, true, MaterialChoice.Solid)]
    [InlineData(MaterialChoice.Acrylic, true, MaterialChoice.Solid)]
    [InlineData(MaterialChoice.Solid, true, MaterialChoice.Solid)]
    public void EffectiveMaterial_forces_solid_only_under_high_contrast_or_solid_choice(
        MaterialChoice requested,
        bool highContrast,
        MaterialChoice expected)
    {
        Assert.Equal(expected, AppearanceMath.EffectiveMaterial(requested, highContrast));
    }

    [Theory]
    [InlineData(MaterialChoice.Mica, MaterialChoice.Mica, false, false)]
    [InlineData(MaterialChoice.Acrylic, MaterialChoice.Acrylic, false, false)]
    [InlineData(MaterialChoice.Solid, MaterialChoice.Solid, false, false)]
    [InlineData(MaterialChoice.Solid, MaterialChoice.Mica, true, false)]
    [InlineData(MaterialChoice.Solid, MaterialChoice.Acrylic, true, false)]
    [InlineData(MaterialChoice.Mica, MaterialChoice.Acrylic, false, true)]
    [InlineData(MaterialChoice.Acrylic, MaterialChoice.Mica, false, true)]
    [InlineData(MaterialChoice.Mica, MaterialChoice.Solid, false, true)]
    [InlineData(MaterialChoice.Solid, MaterialChoice.Mica, false, true)]
    [InlineData(MaterialChoice.Mica, MaterialChoice.Mica, true, true)]
    [InlineData(MaterialChoice.Acrylic, MaterialChoice.Acrylic, true, true)]
    public void NeedsBackdropSwap_keeps_existing_backdrop_unless_effective_material_changes(
        MaterialChoice currentKind,
        MaterialChoice desiredMaterial,
        bool highContrast,
        bool expectedSwap)
    {
        Assert.Equal(expectedSwap, AppearanceMath.NeedsBackdropSwap(currentKind, desiredMaterial, highContrast));
    }
}
