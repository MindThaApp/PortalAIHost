using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.HomeLab;
using Portal.AiHost.Core.Notifications;

namespace Portal.AiHost.Core.Tests.HomeLab;

public sealed class HomeLabCenterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "homelab-center-" + Guid.NewGuid().ToString("N"));
    private readonly List<HomeLabCenter> _made = [];

    public HomeLabCenterTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        foreach (var c in _made)
        {
            c.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        try
        {
            Directory.Delete(_dir, recursive: true); // the test's own temp folder
        }
        catch (IOException)
        {
        }
    }

    private sealed class UpProbe : IHomeLabProbe
    {
        public Task<HomeLabProbeResult> ProbeAsync(HomeLabService service, TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult(HomeLabProbeResult.Up(TimeSpan.FromMilliseconds(7)));
    }

    private HomeLabCenter Make()
    {
        var c = new HomeLabCenter(new HomeLabStore(_dir), new HomeLabMonitor(new UpProbe()));
        _made.Add(c);
        return c;
    }

    private static HomeLabServiceInfo Info(string id, string name = "Media") =>
        new() { Id = id, Name = name, Group = "media", Probe = "http", Address = "http://media.example.test:8096" };

    [Fact]
    public async Task Save_stores_the_list_and_probe_now_fills_the_state()
    {
        var c = Make();
        Assert.Empty(c.List().Services);
        var saved = c.Save([Info("a"), Info("b", "Books")]);
        Assert.Equal(2, saved.Services.Count);
        Assert.Equal("unknown", saved.Services[0].State);
        var after = await c.ProbeNowAsync(CancellationToken.None);
        Assert.All(after.Services, s => Assert.Equal("up", s.State));
        Assert.Equal(7, after.Services[0].RoundTripMs);
        var again = Make();
        Assert.Equal(["a", "b"], again.List().Services.Select(s => s.Service.Id).ToArray());
    }

    [Fact]
    public void A_bad_service_is_refused_and_the_old_list_stays()
    {
        var c = Make();
        c.Save([Info("a")]);
        var bad = Info("b");
        bad.Address = "https://www.example.com";
        var ex = Assert.Throws<HomeLabException>(() => c.Save([Info("a"), bad]));
        Assert.Equal(HomeLabProblem.NotHome, ex.Problem);
        Assert.Single(c.List().Services);
    }

    [Fact]
    public void Unknown_fields_stay_with_their_service_when_the_window_saves()
    {
        var path = Path.Combine(_dir, HomeLabStore.FileName);
        File.WriteAllText(path,
            "{\"version\":1,\"services\":[{\"id\":\"a\",\"name\":\"A\",\"probe\":\"http\",\"address\":\"http://media.example.test\",\"icon\":\"film\"}]}");
        var c = Make();
        var info = c.List().Services[0].Service;
        info.Name = "Renamed";
        c.Save([info]);
        Assert.Contains("\"icon\": \"film\"", File.ReadAllText(path));
    }

    [Fact]
    public void A_rejected_file_shows_a_load_error_and_is_left_untouched()
    {
        var path = Path.Combine(_dir, HomeLabStore.FileName);
        File.WriteAllText(path, "{\"version\":1,\"services\":[],\"password\":\"x\"}");
        var before = File.ReadAllBytes(path);
        var c = Make();
        Assert.NotNull(c.List().LoadError);
        Assert.Empty(c.List().Services);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void A_service_going_down_raises_one_toast_for_the_homelab_page()
    {
        var shown = new List<ToastRequest>();
        var center = new NotificationCenter(new DelegateNotifier(r => { shown.Add(r); return true; }), () => new HostSettings(), () => false);
        var events = new NotificationEvents(center);
        Assert.Equal(NotifyOutcome.Shown, events.OnHomeLabDown("Media server"));
        var toast = Assert.Single(shown);
        Assert.Equal("homelab", toast.Page);
        Assert.Contains("Media server", toast.Body);
        Assert.Equal(NotifyOutcome.RateLimited, events.OnHomeLabDown("Media server"));
    }
}
