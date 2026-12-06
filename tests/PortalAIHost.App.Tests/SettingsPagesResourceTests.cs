using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PortalAIHost.App.Tests;

/// <summary>Guards the Settings home and its topic pages: every control has text, and the page names exist in every language.</summary>
public class SettingsPagesResourceTests
{
    private static readonly string AppDir = FindAppDir();

    private static string FindAppDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "PortalAIHost.App");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("App folder not found above the test output.");
    }

    private static Dictionary<string, string> Load(string lang) =>
        XDocument.Load(Path.Combine(AppDir, "Strings", lang, "Resources.resw")).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");

    private static IEnumerable<string> SettingsXamlFiles() =>
        Directory.GetFiles(Path.Combine(AppDir, "Pages", "Settings"), "*.xaml")
            .Append(Path.Combine(AppDir, "Pages", "SettingsPage.xaml"));

    [Fact]
    public void The_settings_pages_are_the_seven_topics()
    {
        var files = Directory.GetFiles(Path.Combine(AppDir, "Pages", "Settings"), "*Settings.xaml").Select(f => Path.GetFileNameWithoutExtension(f)!).OrderBy(n => n).ToArray();
        Assert.Equal(["AiSettings", "DevicesSettings", "LookSettings", "ModelsSettings", "PrivacySettings", "SpeedSettings", "ToolsSettings", "WorksWithSettings"], files);
    }

    [Fact]
    public void Every_control_on_the_settings_pages_has_text()
    {
        var keys = Load("en-US").Keys.ToList();
        var missing = new List<string>();
        foreach (var file in SettingsXamlFiles())
        {
            foreach (Match m in Regex.Matches(File.ReadAllText(file), "x:Uid=\"([^\"]+)\""))
            {
                var uid = m.Groups[1].Value;
                if (!keys.Any(k => k.StartsWith(uid + ".", StringComparison.Ordinal))) missing.Add(Path.GetFileName(file) + ": " + uid);
            }
        }
        Assert.Empty(missing);
    }

    [Theory]
    [InlineData("Ai")]
    [InlineData("Speed")]
    [InlineData("Models")]
    [InlineData("Devices")]
    [InlineData("Look")]
    [InlineData("Privacy")]
    [InlineData("Tools")]
    [InlineData("WorksWith")]
    public void Each_topic_has_a_title_and_a_tip_in_every_language(string page)
    {
        foreach (var lang in Directory.GetDirectories(Path.Combine(AppDir, "Strings")).Select(Path.GetFileName))
        {
            if (lang is null || lang.StartsWith("qps", StringComparison.OrdinalIgnoreCase)) continue;
            var strings = Load(lang);
            Assert.False(string.IsNullOrWhiteSpace(strings[$"SettingsPage{page}Title.Text"]), lang);
            Assert.False(string.IsNullOrWhiteSpace(strings[$"SettingsPage{page}.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText"]), lang);
            Assert.Equal(strings[$"SettingsPage{page}.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText"],
                strings[$"SettingsPage{page}.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip"]);
        }
    }

    [Fact]
    public void The_two_corrected_help_texts_no_longer_carry_the_old_meaning()
    {
        var en = Load("en-US");
        var replace = en["SettingsAllowReplace.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText"];
        var busy = en["SettingsEaseOffAppBusy.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText"];
        Assert.DoesNotContain("pairing", replace, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("model", replace, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("free memory", busy, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("priority", busy, StringComparison.OrdinalIgnoreCase);
    }
}
