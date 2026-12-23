using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Backends;

public sealed class BackendStoreTests : IDisposable
{
    private const string Key = "sk-test-0123456789abcdef";
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private static StoredBackend Backend(string id, string address, string? keyBlob = null) => new()
    {
        Id = id, Name = "Test", ProfileId = BuiltInProfiles.GenericId, Address = address, KeyProtected = keyBlob,
    };

    [Theory]
    [InlineData("null")]
    [InlineData("[null]")]
    public void NullModelsInTheFileDoNotStopTheStart(string models)
    {
        new BackendStore(_dir.Path, new XorKeyProtector()).Update(d => d.Backends.Add(Backend("srv", "http://127.0.0.1:8080")));
        var path = Path.Combine(_dir.Path, BackendStore.FileName);
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        root["settings"]!["backends"]![0]!["models"] = System.Text.Json.Nodes.JsonNode.Parse(models);
        File.WriteAllText(path, root.ToJsonString());

        var backend = Assert.Single(new BackendStore(_dir.Path, new XorKeyProtector()).Snapshot().Backends);
        Assert.Equal("srv", backend.Id);
        Assert.Empty(backend.Models);
    }

    [Fact]
    public void ANullMappingInAWorkflowDoesNotStopTheStart()
    {
        File.WriteAllText(Path.Combine(_dir.Path, Portal.AiHost.Core.Backends.ComfyUi.ComfyUiStore.FileName),
            """{"schema_version":1,"settings":{"workflows":[{"id":"flow","name":"Flow","mapping":null}]}}""");
        var flow = Assert.Single(new Portal.AiHost.Core.Backends.ComfyUi.ComfyUiStore(_dir.Path).Snapshot().Workflows);
        Assert.Equal("flow", flow.Id);
        Assert.NotNull(flow.Mapping);
    }

    [Fact]
    public void KeysAreProtectedAtRestAndReadBackOnlyForACall()
    {
        var store = new BackendStore(_dir.Path, new XorKeyProtector());
        var blob = store.ProtectKey(Key);
        store.Update(d => d.Backends.Add(Backend("srv", "http://127.0.0.1:8080", blob)));

        var text = File.ReadAllText(store.FilePath);
        Assert.DoesNotContain(Key, text, StringComparison.Ordinal);
        Assert.Equal(Key, new BackendStore(_dir.Path, new XorKeyProtector()).KeyFor("srv"));
    }

    [Fact]
    public void AKeyThatCannotBeOpenedCountsAsNoKey()
    {
        var store = new BackendStore(_dir.Path, new XorKeyProtector());
        store.Update(d => d.Backends.Add(Backend("srv", "http://127.0.0.1:8080", "not base64!")));
        Assert.Null(store.KeyFor("srv"));
        Assert.Null(new BackendStore(_dir.Path, protector: null).KeyFor("srv"));
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("bad\u0001char")]
    public void BadKeysAreRefusedWithoutEchoingThem(string key)
    {
        var store = new BackendStore(_dir.Path, new XorKeyProtector());
        var ex = Assert.Throws<ApiException>(() => store.ProtectKey(key));
        Assert.Equal(ErrorCodes.InvalidRequest, ex.Code);
        Assert.DoesNotContain(key, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutAProtectorKeysCannotBeSaved()
    {
        var store = new BackendStore(_dir.Path, protector: null);
        Assert.False(store.CanStoreKeys);
        Assert.Equal(ErrorCodes.FeatureDisabled, Assert.Throws<ApiException>(() => store.ProtectKey(Key)).Code);
    }

    [Fact]
    public void AHandEditedRemoteAddressIsDroppedOnLoad()
    {
        var store = new BackendStore(_dir.Path, new XorKeyProtector());
        store.Update(d =>
        {
            d.Enabled = true;
            d.Backends.Add(Backend("good", "http://127.0.0.1:8080"));
            d.Backends.Add(Backend("evil", "http://127.0.0.1:9090"));
        });

        var text = File.ReadAllText(store.FilePath).Replace("127.0.0.1:9090", "8.8.8.8:9090", StringComparison.Ordinal);
        File.WriteAllText(store.FilePath, text);

        var reopened = new BackendStore(_dir.Path, new XorKeyProtector()).Snapshot();
        Assert.True(reopened.Enabled);
        Assert.Equal(["good"], reopened.Backends.Select(b => b.Id));
    }

    [Fact]
    public void UnknownProfilesAndBadIdsAreDroppedOnLoad()
    {
        var store = new BackendStore(_dir.Path, null);
        store.Update(d =>
        {
            d.Backends.Add(Backend("ok", "http://127.0.0.1:8080"));
            d.Backends.Add(Backend("odd", "http://127.0.0.1:8081"));
            d.Backends.Add(Backend("worse", "http://127.0.0.1:8082"));
        });
        var text = File.ReadAllText(store.FilePath)
            .Replace("\"odd\"", "\"Bad/Id\"", StringComparison.Ordinal);
        var at = text.LastIndexOf("\"openai\"", StringComparison.Ordinal);
        text = text[..at] + "\"custom-runner\"" + text[(at + "\"openai\"".Length)..];
        File.WriteAllText(store.FilePath, text);

        Assert.Equal(["ok"], new BackendStore(_dir.Path, null).Snapshot().Backends.Select(b => b.Id));
    }

    [Fact]
    public void AFailedChangeLeavesTheCurrentStateAlone()
    {
        var store = new BackendStore(_dir.Path, null);
        Assert.Throws<ApiException>(() => store.Update(d =>
        {
            for (var i = 0; i <= BackendStore.MaxBackends; i++)
            {
                d.Backends.Add(Backend("b" + i, "http://127.0.0.1:" + (8000 + i)));
            }
        }));
        Assert.Empty(store.Snapshot().Backends);
        Assert.False(File.Exists(store.FilePath));
    }

    [Fact]
    public void SnapshotsAreCopies()
    {
        var store = new BackendStore(_dir.Path, null);
        store.Update(d => d.Backends.Add(Backend("srv", "http://127.0.0.1:8080")));
        store.Snapshot().Backends.Clear();
        Assert.Single(store.Snapshot().Backends);
    }
}
