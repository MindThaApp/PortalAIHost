using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Remote;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Remote;

/// <summary>Per-capability consent of paired devices and the shared route table (docs/client-mode-v1.md 5.7).</summary>
public sealed class DeviceCapabilityTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    // A devices.json written before capabilities existed: no denied_capabilities field.
    private const string OldFile = """
        {
          "schema_version": 1,
          "devices": [
            {
              "id": "dev_old",
              "name": "Old laptop",
              "public_key": "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE",
              "created_at": "2026-11-24T10:00:00+00:00",
              "model_control": true,
              "paused": false,
              "paused_apps": [],
              "priority_equal": false,
              "allowed_models": []
            },
            {
              "id": "dev_null",
              "name": "Null field",
              "public_key": "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAF",
              "created_at": "2026-11-24T10:00:00+00:00",
              "denied_capabilities": null
            }
          ]
        }
        """;

    [Theory]
    [InlineData("""{"devices":null}""", 0)]
    [InlineData("null", 0)]
    [InlineData("""{"devices":[null,{"id":null,"public_key":"k"},{"id":"dev_a","public_key":null},{"id":"dev_ok","public_key":"k","name":null}]}""", 1)]
    public void ADamagedDeviceFileKeepsTheReadableDevicesAndACopy(string json, int devices)
    {
        File.WriteAllText(Path.Combine(_dir.Path, DeviceStore.FileName), json);
        Assert.Equal(devices, new DeviceStore(_dir.Path).Count);

        var store = new DeviceStore(_dir.Path); // A second start makes no second copy.
        store.Add("Phone", [1, 2, 3]);
        Assert.Equal(json, File.ReadAllText(Assert.Single(Directory.GetFiles(_dir.Path, "*.bak"))));
        Assert.Equal(devices + 1, new DeviceStore(_dir.Path).Count);
    }

    [Theory]
    [InlineData("""{"devices":[{"id":"dev_a","public_key":"k"}],"devices":[]}""")]
    [InlineData("""{"devices":[{"id":"dev_a","public_key":"k","denied_capabilities":["chat"],"denied_capabilities":[]}]}""")]
    public void AKeyThatStandsThereTwiceTrustsNoDeviceAndKeepsACopy(string json)
    {
        File.WriteAllText(Path.Combine(_dir.Path, DeviceStore.FileName), json);
        var store = new DeviceStore(_dir.Path);
        Assert.Equal(0, store.Count);
        store.Add("Phone", [1, 2, 3]);
        Assert.Equal(json, File.ReadAllText(Assert.Single(Directory.GetFiles(_dir.Path, "*.bak"))));
    }

    [Fact]
    public void ADeviceFileThatIsLockedAtTheStartIsNeverReplaced()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows locks an open file for others.");
        var path = Path.Combine(_dir.Path, DeviceStore.FileName);
        File.WriteAllText(path, OldFile);
        DeviceStore store;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store = new DeviceStore(_dir.Path);
        }

        Assert.Equal(0, store.Count);
        Assert.Throws<IOException>(() => store.Add("Phone", [1, 2, 3]));
        Assert.Equal(0, store.Count);
        Assert.Equal(OldFile, File.ReadAllText(path));
    }

    [Fact]
    public void AnOldDeviceFileLoadsWithEveryCapabilityAllowed()
    {
        File.WriteAllText(Path.Combine(_dir.Path, DeviceStore.FileName), OldFile);
        var store = new DeviceStore(_dir.Path);

        var old = store.Find("dev_old")!;
        Assert.True(old.ModelControl);
        Assert.Empty(old.DeniedCapabilities);
        var nulled = store.Find("dev_null")!;
        Assert.NotNull(nulled.DeniedCapabilities);
        Assert.Empty(nulled.DeniedCapabilities);

        foreach (var (method, path) in new[]
        {
            ("POST", Routes.ChatCompletions), ("POST", Routes.Embeddings), ("POST", Routes.ImageJobs),
            ("POST", Routes.VideoJobs), ("POST", Routes.SpeechJobs), ("GET", Routes.Inbox), ("GET", Routes.Status),
        })
        {
            Assert.Null(DeviceGate.CheckCapability(old, method, path));
            Assert.Null(DeviceGate.CheckCapability(nulled, method, path));
        }

        // The old file is not rewritten just by loading it.
        Assert.DoesNotContain("denied_capabilities\": [", File.ReadAllText(Path.Combine(_dir.Path, DeviceStore.FileName)));
    }

    [Fact]
    public void ADeniedCapabilityIsSavedAndSurvivesAReload()
    {
        var store = new DeviceStore(_dir.Path);
        var d = store.Add("Phone", System.Security.Cryptography.RandomNumberGenerator.GetBytes(91));
        Assert.True(store.Update(d.Id, x => x.DeniedCapabilities = [DeviceCapabilities.Images]));

        var again = new DeviceStore(_dir.Path).Find(d.Id)!;
        Assert.Equal([DeviceCapabilities.Images], again.DeniedCapabilities);

        var refusal = DeviceGate.CheckCapability(again, "POST", Routes.ImageJobs)!;
        Assert.Equal(ErrorCodes.CapabilityNotAllowed, refusal.Code);
        Assert.Equal(DeviceCapabilities.Images, refusal.Capability);
        Assert.Null(refusal.RetryAfterMs);
        Assert.Equal(403, ErrorCatalog.Get(refusal.Code).HttpStatus);
        Assert.Null(DeviceGate.CheckCapability(again, "POST", Routes.VideoJobs));
        Assert.Null(DeviceGate.CheckCapability(again, "POST", Routes.ChatCompletions));

        // Copies never share the list with the stored device.
        again.DeniedCapabilities.Clear();
        Assert.Single(new DeviceStore(_dir.Path).Find(d.Id)!.DeniedCapabilities);
    }

    public static TheoryData<string, string, string> EachCapability => new()
    {
        { DeviceCapabilities.Chat, "POST", Routes.ChatCompletions },
        { DeviceCapabilities.Chat, "POST", Routes.Tokenize },
        { DeviceCapabilities.Chat, "POST", Routes.Warmup },
        { DeviceCapabilities.Embeddings, "POST", Routes.Embeddings },
        { DeviceCapabilities.Embeddings, "POST", Routes.Rerank },
        { DeviceCapabilities.Images, "POST", Routes.ImageJobs },
        { DeviceCapabilities.Images, "GET", Routes.ImageJobs + "/job_1/result" },
        { DeviceCapabilities.Images, "POST", Routes.ImageUpscales },
        { DeviceCapabilities.Images, "POST", Routes.VisionCaption },
        { DeviceCapabilities.Video, "POST", Routes.VideoJobs },
        { DeviceCapabilities.Video, "POST", Routes.VideoJoins },
        { DeviceCapabilities.Video, "GET", Routes.VideoUpscales },
        { DeviceCapabilities.Voice, "POST", Routes.SpeechJobs },
        { DeviceCapabilities.Voice, "GET", Routes.Voices },
        { DeviceCapabilities.Voice, "DELETE", Routes.Voices + "/v_1" },
        { DeviceCapabilities.Voice, "POST", Routes.AudioTranscriptions },
        { DeviceCapabilities.Voice, "POST", Routes.MusicJobs },
    };

    [Theory]
    [MemberData(nameof(EachCapability))]
    public void EachCapabilityRefusesItsRoutesAndOnlyThose(string capability, string method, string path)
    {
        var denied = new PairedDevice { Id = "dev_a", DeniedCapabilities = [capability] };
        Assert.Equal(capability, DeviceGate.CheckCapability(denied, method, path)?.Capability);

        var others = new PairedDevice { Id = "dev_b", DeniedCapabilities = [.. DeviceCapabilities.All.Where(c => c != capability)] };
        Assert.Null(DeviceGate.CheckCapability(others, method, path));
    }

    [Fact]
    public void UploadsAndEncodersNeedPicturesOrVideo()
    {
        var noImages = new PairedDevice { DeniedCapabilities = [DeviceCapabilities.Images] };
        var neither = new PairedDevice { DeniedCapabilities = [DeviceCapabilities.Images, DeviceCapabilities.Video] };
        Assert.Null(DeviceGate.CheckCapability(noImages, "POST", Routes.Uploads));
        Assert.Null(DeviceGate.CheckCapability(noImages, "GET", Routes.MediaEncoders));
        Assert.Equal(ErrorCodes.CapabilityNotAllowed, DeviceGate.CheckCapability(neither, "POST", Routes.Uploads)!.Code);
        Assert.Equal(ErrorCodes.CapabilityNotAllowed, DeviceGate.CheckCapability(neither, "GET", Routes.MediaEncoders)!.Code);
    }

    [Fact]
    public void RoutesWithoutACapabilityStayOpenWhenEverythingIsSwitchedOff()
    {
        var none = new PairedDevice { DeniedCapabilities = [.. DeviceCapabilities.All] };
        foreach (var (method, path) in new[]
        {
            ("GET", Routes.Ping), ("GET", Routes.Status), ("GET", Routes.Capabilities), ("GET", Routes.Models),
            ("GET", Routes.Health), ("GET", Routes.Performance), ("GET", Routes.Inbox), ("GET", Routes.EventsFeed),
            ("POST", Routes.AuthRequests), ("GET", Routes.AuthRequests + "/req_1"), ("DELETE", Routes.AuthToken),
            ("POST", Routes.EaseOff), ("DELETE", Routes.EaseOff), ("GET", Routes.Backends),
            ("GET", Routes.DeviceModels), ("POST", Routes.DeviceModelLoad), ("POST", Routes.DeviceModelUnload),
            ("GET", Routes.DevicePlacement), ("POST", Routes.DevicePlacement),
        })
        {
            Assert.Null(DeviceGate.CheckCapability(none, method, path));
        }
    }

    [Theory]
    [InlineData("GET", "/host/new-thing")]
    [InlineData("POST", "/v1/new-thing")]
    [InlineData("GET", "/v1/chat/completions")]
    [InlineData("PUT", "/host/status")]
    [InlineData("GET", "/")]
    [InlineData("GET", "/HOST/STATUS")]
    [InlineData("POST", "/host/inbox")]
    [InlineData("POST", "/host/auth/token")]
    public void AnUnlistedRouteFailsClosedForDevicesAndTools(string method, string path)
    {
        Assert.Equal(RouteClass.Unlisted, RouteCapabilities.Classify(method, path));
        var refusal = DeviceGate.CheckCapability(new PairedDevice(), method, path)!;
        Assert.Equal(ErrorCodes.NotFound, refusal.Code);
        Assert.False(RouteCapabilities.ToolMayCall(ToolScopes.All, method, path));
    }

    [Fact]
    public void ToolScopesKeepTheirMeaning()
    {
        bool Tool(string scope, string method, string path) => RouteCapabilities.ToolMayCall([scope], method, path);
        Assert.True(RouteCapabilities.ToolMayCall([], "GET", Routes.Status));
        Assert.True(Tool(ToolScopes.Chat, "POST", Routes.ChatCompletions));
        Assert.False(Tool(ToolScopes.Embeddings, "POST", Routes.ChatCompletions));
        Assert.True(Tool(ToolScopes.Embeddings, "POST", Routes.Rerank));
        Assert.True(Tool(ToolScopes.Images, "GET", Routes.ImageUpscales + "/u_1"));
        Assert.True(Tool(ToolScopes.Video, "POST", Routes.VideoJoins));
        Assert.True(Tool(ToolScopes.Video, "POST", Routes.Uploads));
        Assert.True(Tool(ToolScopes.Speech, "POST", Routes.SpeechJobs));

        // Never for tools, whatever the scopes.
        foreach (var (method, path) in new[]
        {
            ("POST", Routes.AudioTranscriptions), ("POST", Routes.VisionCaption), ("POST", Routes.FacesAnalyse),
            ("POST", Routes.MusicJobs), ("POST", Routes.EaseOff), ("GET", Routes.Backends), ("GET", Routes.Inbox),
            ("GET", Routes.EventsFeed), ("POST", Routes.DeviceModelLoad), ("DELETE", Routes.AuthToken),
        })
        {
            Assert.False(RouteCapabilities.ToolMayCall(ToolScopes.All, method, path), $"{method} {path}");
        }

        var grant = new ToolGrant("t", [ToolScopes.Chat], 60, 2, null);
        Assert.True(ToolRouteScopes.Allows(grant, "POST", Routes.Warmup));
        Assert.False(ToolRouteScopes.Allows(grant, "POST", Routes.ImageJobs));
    }
}
