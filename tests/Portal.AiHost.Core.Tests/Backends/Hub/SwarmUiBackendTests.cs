using System.Net;
using System.Text;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Backends.SwarmUi;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Backends.Hub;

public sealed class SwarmUiBackendTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, (HttpStatusCode, byte[])> answer) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Paths.Add(request.RequestUri!.AbsolutePath);
            var (status, body) = answer(request);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(body) });
        }
    }

    private static byte[] Json(string s) => Encoding.UTF8.GetBytes(s);

    private static (HttpStatusCode, byte[]) Swarm(HttpRequestMessage r) => r.RequestUri!.AbsolutePath switch
    {
        "/API/GetNewSession" => (HttpStatusCode.OK, Json("{\"session_id\":\"abc\"}")),
        "/API/ListModels" => (HttpStatusCode.OK, Json("{\"files\":[{\"name\":\"sdxl.safetensors\"}],\"folders\":[]}")),
        "/API/GenerateText2Image" => (HttpStatusCode.OK, Json("{\"images\":[\"View/local/raw/2026-12-18/a.png\"]}")),
        "/View/local/raw/2026-12-18/a.png" => (HttpStatusCode.OK, [1, 2, 3]),
        _ => (HttpStatusCode.NotFound, []),
    };

    private static SwarmUiBackend Make(TempDir dir, Func<HttpRequestMessage, (HttpStatusCode, byte[])> answer, bool enabled = true)
    {
        var store = new SwarmUiStore(dir.Path);
        store.Update(d => d.Enabled = enabled);
        return new SwarmUiBackend(store, new SwarmUiBackendOptions { Handler = new FakeHandler(answer) });
    }

    [Fact]
    public async Task Ready_when_session_and_models_answer()
    {
        using var dir = new TempDir();
        using var b = Make(dir, Swarm);
        var card = await b.RefreshAsync(default);
        Assert.Equal(SwarmUiStates.Ready, card.State);
    }

    [Fact]
    public async Task Disabled_never_touches_the_network()
    {
        using var dir = new TempDir();
        var handler = new FakeHandler(Swarm);
        var store = new SwarmUiStore(dir.Path);
        using var b = new SwarmUiBackend(store, new SwarmUiBackendOptions { Handler = handler });
        var card = await b.RefreshAsync(default);
        Assert.Equal(SwarmUiStates.Disabled, card.State);
        Assert.Empty(handler.Paths);
    }

    [Fact]
    public async Task Other_app_json_without_session_is_wrong_app()
    {
        using var dir = new TempDir();
        using var b = Make(dir, _ => (HttpStatusCode.OK, Json("{\"hello\":1}")));
        Assert.Equal(SwarmUiStates.WrongApp, (await b.RefreshAsync(default)).State);
    }

    [Fact]
    public async Task Not_found_page_is_wrong_app()
    {
        using var dir = new TempDir();
        using var b = Make(dir, _ => (HttpStatusCode.NotFound, Json("nope")));
        Assert.Equal(SwarmUiStates.WrongApp, (await b.RefreshAsync(default)).State);
    }

    [Fact]
    public async Task Forbidden_is_access_refused()
    {
        using var dir = new TempDir();
        using var b = Make(dir, _ => (HttpStatusCode.Forbidden, []));
        Assert.Equal(SwarmUiStates.AccessRefused, (await b.RefreshAsync(default)).State);
    }

    [Fact]
    public async Task No_models_state()
    {
        using var dir = new TempDir();
        using var b = Make(dir, r => r.RequestUri!.AbsolutePath == "/API/ListModels" ? (HttpStatusCode.OK, Json("{\"files\":[]}")) : Swarm(r));
        Assert.Equal(SwarmUiStates.NoModels, (await b.RefreshAsync(default)).State);
    }

    [Fact]
    public async Task Unreadable_model_list_is_its_own_state()
    {
        using var dir = new TempDir();
        using var b = Make(dir, r => r.RequestUri!.AbsolutePath == "/API/ListModels" ? (HttpStatusCode.OK, Json("[]")) : Swarm(r));
        Assert.Equal(SwarmUiStates.ModelListFailed, (await b.RefreshAsync(default)).State);
    }

    [Fact]
    public async Task Missing_install_folder_with_no_answer_is_not_installed()
    {
        using var dir = new TempDir();
        var store = new SwarmUiStore(dir.Path);
        store.Update(d => { d.Enabled = true; d.InstallFolder = dir.File("nothing-here"); });
        var refused = new FakeHandler(_ => throw new HttpRequestException("refused"));
        using var b = new SwarmUiBackend(store, new SwarmUiBackendOptions { Handler = refused });
        Assert.Equal(SwarmUiStates.NotInstalled, (await b.RefreshAsync(default)).State);
    }

    [Fact]
    public async Task Found_install_folder_with_no_answer_is_not_running()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("launch-windows.bat"), "");
        var store = new SwarmUiStore(dir.Path);
        store.Update(d => { d.Enabled = true; d.InstallFolder = dir.Path; });
        using var b = new SwarmUiBackend(store, new SwarmUiBackendOptions { Handler = new FakeHandler(_ => throw new HttpRequestException("refused")) });
        Assert.Equal(SwarmUiStates.NotRunning, (await b.RefreshAsync(default)).State);
    }

    [Fact]
    public async Task Generate_returns_bytes_and_needs_ready_and_listed_model()
    {
        using var dir = new TempDir();
        using var b = Make(dir, Swarm);
        var notReady = await Assert.ThrowsAsync<ApiException>(() => b.GenerateAsync("sdxl.safetensors", "a tree", null, 1, 512, 512, 20, 7, default));
        Assert.Equal(ErrorCodes.BackendUnavailable, notReady.Code);
        await b.RefreshAsync(default);
        var wrongModel = await Assert.ThrowsAsync<ApiException>(() => b.GenerateAsync("other", "a tree", null, 1, 512, 512, 20, 7, default));
        Assert.Equal(ErrorCodes.ModelNotInstalled, wrongModel.Code);
        var file = await b.GenerateAsync("sdxl.safetensors", "a tree", null, 1, 512, 512, 20, 7, default);
        Assert.Equal(new byte[] { 1, 2, 3 }, file.Bytes);
        Assert.Equal("png", file.Extension);
    }

    [Fact]
    public async Task Generate_refuses_a_path_that_climbs_out()
    {
        using var dir = new TempDir();
        using var b = Make(dir, r => r.RequestUri!.AbsolutePath == "/API/GenerateText2Image"
            ? (HttpStatusCode.OK, Json("{\"images\":[\"View/../secret.png\"]}")) : Swarm(r));
        await b.RefreshAsync(default);
        await Assert.ThrowsAsync<ApiException>(() => b.GenerateAsync("sdxl.safetensors", "x", null, 1, 512, 512, 20, 7, default));
    }

    [Fact]
    public async Task Generate_refuses_out_of_range_values()
    {
        using var dir = new TempDir();
        using var b = Make(dir, Swarm);
        await b.RefreshAsync(default);
        var ex = await Assert.ThrowsAsync<ApiException>(() => b.GenerateAsync("sdxl.safetensors", "x", null, 1, 99999, 512, 20, 7, default));
        Assert.Equal(ErrorCodes.InvalidRequest, ex.Code);
    }

    [Fact]
    public void Bad_stored_address_falls_back_to_default()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File(SwarmUiStore.FileName), "{\"schema_version\":1,\"data\":{\"url\":\"http://8.8.8.8:7801\"}}");
        Assert.NotNull(new SwarmUiStore(dir.Path).Snapshot().Url);
    }
}
