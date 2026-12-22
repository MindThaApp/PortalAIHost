using System.Net;
using System.Text;
using Portal.AppDirectory;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class AppDirectoryTests
{
    [Fact]
    public void EmbeddedCatalogParsesExcludesSelfAndHidesNonLiveApps()
    {
        var catalog = AppDirectoryCatalog.LoadEmbedded();
        Assert.Equal(10, catalog.AllEntries.Count);

        var visible = catalog.GetVisibleApps();
        var ids = visible.Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.DoesNotContain("ai-host", ids);
        Assert.DoesNotContain("media-studio", ids);
        Assert.DoesNotContain("music-portal", ids);
        Assert.DoesNotContain("takeoff", ids);
        Assert.DoesNotContain("portal-plans", ids);

        Assert.Equal(
            ["ai-portal", "voice-portal", "meeting-portal", "files-portal", "pdf-portal-editor"],
            visible.Select(a => a.Id).ToArray());
        Assert.All(visible, entry => Assert.True(entry.Live));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{not-json}")]
    [InlineData("""{"version":2,"apps":[]}""")]
    [InlineData("""{"version":1,"apps":[]}""")]
    [InlineData("""{"version":1,"apps":[{"id":"a","name":"A","taglineKey":"k","live":true,"storeProductId":"bad","packageFamilyName":"p"}]}""")]
    [InlineData("""{"version":1,"apps":[{"id":"a","name":"A","taglineKey":"k","live":true,"storeProductId":"9MZHL2ZB3P2S","protocolUri":"http://evil"}]}""")]
    [InlineData("""{"version":1,"apps":[{"id":"a","name":"A","taglineKey":"k","live":true,"storeProductId":"9MZHL2ZB3P2S","appAlias":"..\\bad.exe"}]}""")]
    [InlineData("""{"version":1,"apps":[{"id":"a","name":"A","taglineKey":"k","live":true,"storeProductId":"9MZHL2ZB3P2S","packageFamilyName":"p"},{"id":"a","name":"B","taglineKey":"k2","live":true,"storeProductId":"9N0SH8H0TH2D","packageFamilyName":"q"}]}""")]
    public void TryParseRejectsInvalidCatalogPayloads(string? json)
    {
        var ok = AppDirectoryCatalog.TryParse(json, out var catalog, out var error);
        Assert.False(ok);
        Assert.Null(catalog);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void StoreUriFormattingValidatesProductId()
    {
        Assert.Equal("ms-windows-store://pdp/?ProductId=9MZHL2ZB3P2S", AppDirectoryStoreUri.Format("9mzhl2zb3p2s"));
        Assert.False(AppDirectoryStoreUri.TryFormat("", out _));
        Assert.False(AppDirectoryStoreUri.TryFormat("invalid-id", out _));
        Assert.Throws<ArgumentException>(() => AppDirectoryStoreUri.Format("short"));
    }

    [Fact]
    public void ExecutionAliasProbeResolvesSafeWindowsAppsPath()
    {
        var path = AppExecutionAliasProbe.ResolveWindowsAppsPath("voiceportal.exe", @"C:\Users\Test\AppData\Local");
        Assert.Equal(Path.Combine(@"C:\Users\Test\AppData\Local", "Microsoft", "WindowsApps", "voiceportal.exe"), path);
        Assert.True(AppExecutionAliasProbe.IsAliasPresent("voiceportal.exe", @"C:\Users\Test\AppData\Local", p => p == path));
        Assert.False(AppExecutionAliasProbe.IsAliasPresent(@"..\evil.exe", @"C:\Users\Test\AppData\Local", _ => true));
        Assert.False(AppExecutionAliasProbe.IsAliasPresent("notepad.txt", @"C:\Users\Test\AppData\Local", _ => true));
    }

    [Fact]
    public async Task BackgroundRefreshRequiresHttpsAndFallsBackSilentlyOnErrors()
    {
        var embedded = AppDirectoryCatalog.LoadEmbedded();

        var httpRejected = new AppDirectoryRefreshService(
            new HttpClient(new StubHandler((_, _) => throw new InvalidOperationException("Must not call HTTP"))),
            endpoint: "http://mindthaapp.github.io/portal-ai-host/suite-apps.json");
        Assert.Same(embedded, await httpRejected.RefreshAsync(embedded));

        var foreignHostRejected = new AppDirectoryRefreshService(
            new HttpClient(new StubHandler((_, _) => throw new InvalidOperationException("Must not call disallowed host"))),
            endpoint: "https://example.com/suite-apps.json");
        Assert.Same(embedded, await foreignHostRejected.RefreshAsync(embedded));

        var offlineFallback = new AppDirectoryRefreshService(
            new HttpClient(new StubHandler((_, _) => throw new HttpRequestException("offline"))));
        Assert.Same(embedded, await offlineFallback.RefreshAsync(embedded));

        var invalidJsonFallback = new AppDirectoryRefreshService(
            new HttpClient(new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"version":999,"apps":[]}""", Encoding.UTF8, "application/json"),
            })));
        Assert.Same(embedded, await invalidJsonFallback.RefreshAsync(embedded));

        var validUpdateJson = """
        {
          "version": 1,
          "apps": [
            {
              "id": "ai-portal",
              "name": "AI Portal",
              "taglineKey": "AppDir_Tagline_AiPortal",
              "tagline": "Private chat.",
              "storeProductId": "9MZHL2ZB3P2S",
              "packageFamilyName": "34458MindtheApp.AIPortal_24e29cj9741rt",
              "live": true,
              "categories": ["chat"],
              "triggers": ["chat"],
              "sortOrder": 1
            },
            {
              "id": "media-studio",
              "name": "Media Studio",
              "taglineKey": "AppDir_Tagline_MediaStudio",
              "tagline": "Media.",
              "storeProductId": "9P0N8KSPCFMM",
              "packageFamilyName": "34458MindtheApp.AIPortal-MediaStudio_24e29cj9741rt",
              "live": false,
              "categories": ["image"],
              "triggers": ["image"],
              "sortOrder": 2
            }
          ]
        }
        """;
        var validRefresh = new AppDirectoryRefreshService(
            new HttpClient(new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(validUpdateJson, Encoding.UTF8, "application/json"),
            })));
        var refreshed = await validRefresh.RefreshAsync(embedded);
        Assert.NotSame(embedded, refreshed);
        Assert.Single(refreshed.GetVisibleApps());
        Assert.Equal("ai-portal", refreshed.GetVisibleApps()[0].Id);
    }

    [Fact]
    public async Task SuiteAppService_does_not_fetch_remote_directory_automatically_by_default()
    {
        var called = 0;
        var refresher = new AppDirectoryRefreshService(new HttpClient(new StubHandler((_, _) =>
        {
            called++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        })));
        var service = new SuiteAppService(AppDirectoryCatalog.LoadEmbedded(), new FakeSuiteAppPlatform(), new MemoryAppSuggestionDismissalStore(), refresher);

        await service.EnsureDetectedAsync();
        await Task.Delay(50);

        Assert.Equal(0, called);
    }

    [Fact]
    public void DismissalStorePersistsAcrossReloadAndResets()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pah-appdir-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store1 = new FileAppSuggestionDismissalStore(dir);
            Assert.False(store1.IsDismissed("ai-portal"));
            store1.Dismiss("ai-portal");
            store1.Dismiss("voice-portal");
            Assert.True(store1.IsDismissed("ai-portal"));

            var store2 = new FileAppSuggestionDismissalStore(dir);
            Assert.True(store2.IsDismissed("ai-portal"));
            Assert.True(store2.IsDismissed("voice-portal"));
            Assert.False(store2.IsDismissed("files-portal"));

            store2.Reset();
            var store3 = new FileAppSuggestionDismissalStore(dir);
            Assert.Empty(store3.DismissedIds);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task SuiteAppsViewModelDetectsInstalledAndLaunchesOrOpensStore()
    {
        var platform = new FakeSuiteAppPlatform("ai-portal");
        var dismissals = new MemoryAppSuggestionDismissalStore();
        var service = new SuiteAppService(AppDirectoryCatalog.LoadEmbedded(), platform, dismissals);
        using var vm = new SuiteAppsViewModel(service, new InlineDispatcher(), new KeyStrings());

        await vm.LoadAsync();

        Assert.Equal(5, vm.Apps.Count);
        Assert.DoesNotContain(vm.Apps, a => a.Id is "ai-host" or "media-studio" or "music-portal" or "takeoff" or "portal-plans");

        var aiPortal = vm.Apps.First(a => a.Id == "ai-portal");
        var voicePortal = vm.Apps.First(a => a.Id == "voice-portal");
        Assert.True(aiPortal.IsInstalled);
        Assert.Equal("Vm_SuiteAppInstalledOpen", aiPortal.ActionLabel);
        Assert.False(voicePortal.IsInstalled);
        Assert.Equal("Vm_SuiteAppGetInStore", voicePortal.ActionLabel);

        await aiPortal.ActivateCommand.ExecuteAsync(null);
        await voicePortal.ActivateCommand.ExecuteAsync(null);
        Assert.Equal(["ai-portal"], platform.LaunchedAppIds);
        Assert.Equal(["9MVVMWKL15WS"], platform.OpenedStoreIds);
    }

    [Fact]
    public async Task HomeViewModelRespectsDensityAndHidesLiveFalseApps()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        await rig.Shell.InitializeAsync();
        var platform = new FakeSuiteAppPlatform("ai-portal");
        var service = new SuiteAppService(AppDirectoryCatalog.LoadEmbedded(), platform, new MemoryAppSuggestionDismissalStore());

        rig.State.SaveAppearance(new AppearancePrefs { Density = DensityChoice.Compact });
        using var compactHome = new HomeViewModel(rig.Shell, rig.Ui, rig.Strings, suiteApps: service);
        await compactHome.LoadAsync();
        Assert.True(compactHome.ShowCompanionCard);
        Assert.Equal(2, compactHome.CompanionApps.Count);

        rig.State.SaveAppearance(new AppearancePrefs { Density = DensityChoice.Comfortable });
        using var stdHome = new HomeViewModel(rig.Shell, rig.Ui, rig.Strings, suiteApps: service);
        await stdHome.LoadAsync();
        Assert.Equal(3, stdHome.CompanionApps.Count);

        rig.State.SaveAppearance(new AppearancePrefs { Density = DensityChoice.Spacious });
        using var comfyHome = new HomeViewModel(rig.Shell, rig.Ui, rig.Strings, suiteApps: service);
        await comfyHome.LoadAsync();
        Assert.Equal(4, comfyHome.CompanionApps.Count);
        Assert.All(comfyHome.CompanionApps, row => Assert.True(row.Id != "ai-host"));
    }

    [Fact]
    public async Task ContextualSuggestionsFilterNonLiveTriggersAndPersistDismissal()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        await rig.Shell.InitializeAsync();
        var dismissals = new MemoryAppSuggestionDismissalStore();
        var service = new SuiteAppService(AppDirectoryCatalog.LoadEmbedded(), new FakeSuiteAppPlatform(), dismissals);

        using var tryItVm = new TryItViewModel(rig.Shell, rig.Ui, rig.Strings, service);
        Assert.True(tryItVm.ContextualApps.HasSuggestions);
        Assert.Contains(tryItVm.ContextualApps.Items, i => i.Id == "ai-portal");
        tryItVm.ContextualApps.Items[0].DismissCommand.Execute(null);
        Assert.False(tryItVm.ContextualApps.HasSuggestions);
        Assert.True(dismissals.IsDismissed("ai-portal"));

        using var modelsVm = new ModelsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, suiteApps: service);
        await modelsVm.LoadAsync();
        // Image & Video triggers must produce 0 suggestions while Media Studio is live=false.
        Assert.Equal("image", ModelsViewModel.MapCategoryToTrigger("image"));
        Assert.Equal("video", ModelsViewModel.MapCategoryToTrigger("video"));
        modelsVm.ContextualApps.SetTrigger("image");
        Assert.False(modelsVm.ContextualApps.HasSuggestions);
        modelsVm.ContextualApps.SetTrigger("video");
        Assert.False(modelsVm.ContextualApps.HasSuggestions);

        // Vision/Search surfaces live companion apps (Files Portal / PDF Portal Editor).
        Assert.Equal("files", ModelsViewModel.MapCategoryToTrigger("vision"));
        modelsVm.ContextualApps.SetTrigger("vision");
        Assert.True(modelsVm.ContextualApps.HasSuggestions);
        Assert.All(modelsVm.ContextualApps.Items, item => Assert.True(item.Id is "files-portal" or "pdf-portal-editor"));

        // Compact density hides inline contextual description to avoid clutter.
        rig.State.SaveAppearance(new AppearancePrefs { Density = DensityChoice.Compact });
        modelsVm.ContextualApps.Refresh();
        Assert.False(modelsVm.ContextualApps.ShowDescription);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request, cancellationToken));
    }
}
