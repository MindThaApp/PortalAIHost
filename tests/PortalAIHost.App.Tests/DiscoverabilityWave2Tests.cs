using System.Text.Json;
using Portal.AiHost.Contracts;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

/// <summary>The "New" tags, the What's new cards and the MCP card (personal build only).</summary>
public class DiscoverabilityWave2Tests
{
    private static string AppDir()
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

    // ---- the New tag

    [Fact]
    public void The_new_tag_shows_only_for_the_release_the_whats_new_page_covers()
    {
        Assert.True(NewBadgeRule.IsNew(Links.WhatsNewVersion));
        Assert.False(NewBadgeRule.IsNew("1.0.10"));
        Assert.False(NewBadgeRule.IsNew(null));
        Assert.False(NewBadgeRule.IsNew(""));
        // Tagged features carry the release they arrived in, so a later WhatsNewVersion hides them without edits.
        Assert.Equal(Links.WhatsNewVersion, NewBadgeRule.Release);
    }

    [Theory]
    [InlineData(SettingsSections.WorksWith, true)]
    [InlineData(SettingsSections.Tools, true)]
    [InlineData(SettingsSections.Speed, false)]
    [InlineData(SettingsSections.Privacy, false)]
    public void Only_the_new_topics_carry_the_tag(string page, bool tagged) =>
        Assert.Equal(tagged, NewBadgeRule.SinceForPage(page) is not null);

    [Fact]
    public void The_new_tag_has_a_name_with_new_in_it_and_a_high_contrast_branch()
    {
        var xaml = File.ReadAllText(Path.Combine(AppDir(), "Controls", "NewBadge.xaml"));
        Assert.Contains("x:Key=\"HighContrast\"", xaml);
        var resw = File.ReadAllText(Path.Combine(AppDir(), "Strings", "en-US", "Resources.resw"));
        Assert.Matches(@"NewBadgeRoot\.\[using:Microsoft\.UI\.Xaml\.Automation\]AutomationProperties\.Name"" xml:space=""preserve""><value>New</value>", resw);
        Assert.Contains("name=\"Vm_NewBadgeName\" xml:space=\"preserve\"><value>New: {0}</value>", resw);
    }

    [Fact]
    public void The_music_card_and_the_mcp_card_carry_the_tag_for_this_release()
    {
        var models = File.ReadAllText(Path.Combine(AppDir(), "Pages", "Settings", "ModelsSettings.xaml"));
        var tools = File.ReadAllText(Path.Combine(AppDir(), "Pages", "Settings", "ToolsSettings.xaml"));
        Assert.Contains($"<ctl:NewBadge Since=\"{NewBadgeRule.Release}\" />", models);
        Assert.Contains($"<ctl:NewBadge Since=\"{NewBadgeRule.Release}\" />", tools);
    }

    // ---- What's new

    [Fact]
    public void Whats_new_lists_the_works_with_page_and_tool_calls_and_in_the_personal_build_mcp()
    {
        var personal = new WhatsNewViewModel(new KeyStrings(), includeMcp: true).Cards;
        Assert.Contains(personal, c => c.Title == "Vm_Wn24Title" && c.Page == "settings/works-with");
        Assert.Contains(personal, c => c.Title == "Vm_Wn25Title");
        Assert.Contains(personal, c => c.Title == "Vm_Wn26Title" && c.Page == "settings/tools/mcp");
        var store = new WhatsNewViewModel(new KeyStrings(), includeMcp: false).Cards;
        Assert.DoesNotContain(store, c => c.Title == "Vm_Wn26Title");
        Assert.Contains(store, c => c.Title == "Vm_Wn24Title");
    }

    [Fact]
    public void Whats_new_lists_the_homelab_tab_for_both_builds()
    {
        foreach (var mcp in new[] { true, false })
            Assert.Contains(new WhatsNewViewModel(new KeyStrings(), includeMcp: mcp).Cards, c => c.Title == "Vm_Wn31Title" && c.Page == "homelab");
    }

    // ---- the MCP card

    [Fact]
    public void The_config_has_the_path_and_a_token_placeholder_but_never_a_token()
    {
        var json = McpCardViewModel.BuildConfig(@"C:\Apps\Host\portal-ai-host-mcp.exe");
        using var doc = JsonDocument.Parse(json);
        var server = doc.RootElement.GetProperty("mcpServers").GetProperty("portal-ai-host");
        Assert.Equal(@"C:\Apps\Host\portal-ai-host-mcp.exe", server.GetProperty("command").GetString());
        Assert.Equal(McpCardViewModel.TokenPlaceholder, server.GetProperty("env").GetProperty(McpCardViewModel.TokenVariable).GetString());
        Assert.DoesNotContain("pah_", json, StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_program_still_gives_a_valid_snippet_with_a_placeholder_path()
    {
        using var doc = JsonDocument.Parse(McpCardViewModel.BuildConfig(null));
        var command = doc.RootElement.GetProperty("mcpServers").GetProperty("portal-ai-host").GetProperty("command").GetString();
        Assert.Equal(McpCardViewModel.PlaceholderPath, command);
    }

    [Fact]
    public void The_card_says_where_the_program_is_or_that_it_comes_with_the_personal_build()
    {
        var found = new McpCardViewModel(new KeyStrings(), @"C:\x\portal-ai-host-mcp.exe", _ => { }, () => Task.CompletedTask);
        Assert.True(found.Found);
        Assert.Equal(@"Vm_McpFound:C:\x\portal-ai-host-mcp.exe", found.PathLine);
        var missing = new McpCardViewModel(new KeyStrings(), null, _ => { }, () => Task.CompletedTask);
        Assert.False(missing.Found);
        Assert.Equal("Vm_McpMissing", missing.PathLine);
    }

    [Fact]
    public void The_program_is_found_next_to_the_app_only_when_it_is_there()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mcp-card-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.Null(McpCardViewModel.FindExe(dir));
            var exe = Path.Combine(dir, McpCardViewModel.ExeName);
            File.WriteAllBytes(exe, []);
            Assert.Equal(exe, McpCardViewModel.FindExe(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true); // the folder this test just made
        }
    }

    [Fact]
    public void Copy_config_puts_the_snippet_on_the_clipboard_and_says_so_and_the_token_button_starts_the_flow()
    {
        string? copied = null;
        var created = 0;
        var vm = new McpCardViewModel(new KeyStrings(), @"C:\x\portal-ai-host-mcp.exe", s => copied = s, () => { created++; return Task.CompletedTask; });
        vm.CopyConfigCommand.Execute(null);
        Assert.Equal(McpCardViewModel.BuildConfig(vm.ExePath), copied);
        Assert.Equal("Vm_McpCopied", vm.CopyNote);
        vm.CreateTokenCommand.Execute(null);
        Assert.Equal(1, created);
    }

    [Fact]
    public async Task Create_token_for_mcp_opens_the_dialog_with_chat_and_embeddings_ticked_and_the_user_still_approves()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var dialogs = new ScriptedToolDialogs { Approve = false };
        HashSet<string>? seen = null;
        string? name = null;
        dialogs.Fill = d => { seen = [.. d.Scopes]; name = d.Name; };
        var vm = new ToolAccessViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, dialogs);
        await vm.LoadAsync();
        vm.Enabled = true;
        await vm.CreateForAsync("MCP", McpCardViewModel.Scopes);
        Assert.Equal(1, dialogs.CreateShown);
        Assert.Equal(new HashSet<string> { ToolScopes.Chat, ToolScopes.Embeddings }, seen);
        Assert.Equal("MCP", name);
        Assert.Empty(rig.Host.ToolCreateCalls); // cancelled in the dialog: nothing was made
    }

    [Fact]
    public void The_mcp_search_entry_is_personal_only_and_left_out_of_a_store_search()
    {
        var entry = Assert.Single(SettingsSearchIndex.Entries, e => e.Anchor == "mcp");
        Assert.True(entry.PersonalOnly);
        Assert.Equal(SettingsSections.Tools, entry.Page);
        Assert.Contains(new SettingsSearch(new KeyStrings(), storeBuild: false).All, h => h.Anchor == "mcp");
        Assert.DoesNotContain(new SettingsSearch(new KeyStrings(), storeBuild: true).All, h => h.Anchor == "mcp");
    }

    [Fact]
    public void The_mcp_card_is_not_created_in_the_store_build_and_the_store_script_sets_the_switch()
    {
        var xaml = File.ReadAllText(Path.Combine(AppDir(), "Pages", "Settings", "ToolsSettings.xaml"));
        Assert.Contains("x:Load=\"{x:Bind ShowMcp}\"", xaml);
        var csproj = File.ReadAllText(Path.Combine(AppDir(), "PortalAIHost.App.csproj"));
        Assert.Contains("STORE_BUILD", csproj);
        var script = File.ReadAllText(Path.Combine(AppDir(), "..", "..", "scripts", "build-msix.ps1"));
        Assert.Contains("-p:StoreBuild=", script);
    }
}
