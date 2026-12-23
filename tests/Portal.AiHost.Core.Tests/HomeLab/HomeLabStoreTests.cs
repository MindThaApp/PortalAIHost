using System.Text;
using Portal.AiHost.Core.HomeLab;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.Tests.HomeLab;

public sealed class HomeLabStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "homelab-store-" + Guid.NewGuid().ToString("N"));

    public HomeLabStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true); // the test's own temp folder
        }
        catch (IOException)
        {
        }
    }

    private string FilePath => Path.Combine(_dir, HomeLabStore.FileName);

    private static HomeLabService Svc(string id, string name = "Media server", string address = "http://media.example.test:8096") =>
        new() { Id = id, Name = name, Group = "media", Probe = HomeLabProbeKinds.Http, Address = address };

    [Fact]
    public void A_missing_file_is_an_empty_list()
    {
        var r = new HomeLabStore(_dir).Load();
        Assert.Equal(HomeLabLoadState.Missing, r.State);
        Assert.Empty(r.Services);
    }

    [Fact]
    public void A_key_that_stands_there_twice_is_a_rejected_file()
    {
        const string Json = """{"version":1,"services":[],"services":[]}""";
        File.WriteAllText(FilePath, Json);
        var r = new HomeLabStore(_dir).Load();
        Assert.NotEqual(HomeLabLoadState.Loaded, r.State);
        Assert.Empty(r.Services);
        Assert.Equal(Json, File.ReadAllText(FilePath));
    }

    [Fact]
    public void The_list_round_trips()
    {
        var store = new HomeLabStore(_dir);
        var tcp = new HomeLabService { Id = "t", Name = "NAS", Group = "storage", Probe = HomeLabProbeKinds.Tcp, Address = "192.0.2.10", Port = 445 };
        var web = Svc("w");
        web.ExpectText = "ok";
        store.Save([web, tcp]);
        var r = new HomeLabStore(_dir).Load();
        Assert.Equal(HomeLabLoadState.Loaded, r.State);
        Assert.Equal(["w", "t"], r.Services.Select(s => s.Id).ToArray());
        Assert.Equal("ok", r.Services[0].ExpectText);
        Assert.Equal(445, r.Services[1].Port);
        Assert.Equal("192.0.2.10", r.Services[1].Address);
    }

    [Fact]
    public void Only_homelab_json_is_written_in_the_folder()
    {
        new HomeLabStore(_dir).Save([Svc("a")]);
        Assert.Equal([HomeLabStore.FileName], Directory.GetFiles(_dir).Select(p => Path.GetFileName(p) ?? "").ToArray());
    }

    [Fact]
    public void A_failed_write_leaves_the_old_file_intact()
    {
        var store = new HomeLabStore(_dir);
        store.Save([Svc("a", "First")]);
        var before = File.ReadAllBytes(FilePath);
        var failing = new HomeLabStore(_dir, (path, bytes) =>
            AtomicFile.Write(path, stream =>
            {
                stream.Write(bytes, 0, bytes.Length / 2);
                throw new IOException("disk full");
            }));
        Assert.Throws<IOException>(() => failing.Save([Svc("a", "Second")]));
        Assert.Equal(before, File.ReadAllBytes(FilePath));
        Assert.Equal([HomeLabStore.FileName], Directory.GetFiles(_dir).Select(p => Path.GetFileName(p) ?? "").ToArray());
    }

    [Fact]
    public void A_service_that_breaks_a_rule_writes_nothing()
    {
        var store = new HomeLabStore(_dir);
        store.Save([Svc("a")]);
        var before = File.ReadAllBytes(FilePath);
        var bad = Svc("b");
        bad.Name = "";
        var ex = Assert.Throws<HomeLabException>(() => store.Save([Svc("a"), bad]));
        Assert.Equal(HomeLabProblem.NoName, ex.Problem);
        Assert.Equal(before, File.ReadAllBytes(FilePath));
    }

    [Theory]
    [InlineData("password")]
    [InlineData("Token")]
    [InlineData("api_key")]
    [InlineData("key")]
    [InlineData("client-secret")]
    public void A_file_with_a_secret_looking_field_is_rejected_and_left_alone(string field)
    {
        var json = "{\"version\":1,\"services\":[{\"id\":\"a\",\"name\":\"A\",\"probe\":\"http\",\"address\":\"http://media.example.test\",\"" + field + "\":\"x\"}]}";
        File.WriteAllText(FilePath, json, new UTF8Encoding(false));
        var before = File.ReadAllBytes(FilePath);
        var r = new HomeLabStore(_dir).Load();
        Assert.Equal(HomeLabLoadState.Rejected, r.State);
        Assert.Empty(r.Services);
        Assert.Equal(before, File.ReadAllBytes(FilePath));
    }

    [Fact]
    public void A_secret_looking_field_at_the_top_level_is_rejected()
    {
        File.WriteAllText(FilePath, "{\"version\":1,\"services\":[],\"password\":\"x\"}");
        Assert.Equal(HomeLabLoadState.Rejected, new HomeLabStore(_dir).Load().State);
    }

    [Fact]
    public void Saving_a_service_with_a_secret_looking_extra_field_is_refused()
    {
        var store = new HomeLabStore(_dir);
        var s = Svc("a");
        s.Extra = new System.Text.Json.Nodes.JsonObject { ["token"] = "abc" };
        var ex = Assert.Throws<HomeLabException>(() => store.Save([s]));
        Assert.Equal(HomeLabProblem.SecretField, ex.Problem);
        Assert.False(File.Exists(FilePath));
    }

    [Theory]
    [InlineData("http://user:pw@media.example.test/")]
    [InlineData("http://media.example.test/status?token=abc")]
    [InlineData("http://media.example.test/status?api_key=abc")]
    public void An_address_with_a_password_or_token_is_refused(string address)
    {
        var ex = Assert.Throws<HomeLabException>(() => new HomeLabStore(_dir).Save([Svc("a", address: address)]));
        Assert.Equal(HomeLabProblem.SecretInAddress, ex.Problem);
    }

    [Fact]
    public void Fields_this_version_does_not_know_survive_a_load_and_a_save()
    {
        File.WriteAllText(FilePath,
            "{\"version\":1,\"theme\":{\"density\":\"cozy\"},\"services\":[" +
            "{\"id\":\"a\",\"name\":\"A\",\"probe\":\"http\",\"address\":\"http://media.example.test\",\"icon\":\"film\",\"tags\":[\"x\",\"y\"]}]}");
        var store = new HomeLabStore(_dir);
        var loaded = store.Load();
        Assert.Equal(HomeLabLoadState.Loaded, loaded.State);
        var list = loaded.Services.ToList();
        list.Add(Svc("b"));
        store.Save(list);
        var text = File.ReadAllText(FilePath);
        Assert.Contains("\"theme\"", text);
        Assert.Contains("\"density\": \"cozy\"", text);
        Assert.Contains("\"icon\": \"film\"", text);
        Assert.Contains("\"tags\"", text);
        var again = new HomeLabStore(_dir).Load();
        Assert.Equal(["a", "b"], again.Services.Select(s => s.Id).ToArray());
    }

    [Fact]
    public void A_file_that_is_not_json_is_rejected_not_thrown()
    {
        File.WriteAllText(FilePath, "not json {");
        var r = new HomeLabStore(_dir).Load();
        Assert.Equal(HomeLabLoadState.Rejected, r.State);
        Assert.NotNull(r.Error);
    }

    [Fact]
    public void A_service_with_an_invalid_field_in_the_file_rejects_the_file()
    {
        File.WriteAllText(FilePath, "{\"version\":1,\"services\":[{\"id\":\"a\",\"name\":\"A\",\"probe\":\"smtp\",\"address\":\"x\"}]}");
        Assert.Equal(HomeLabLoadState.Rejected, new HomeLabStore(_dir).Load().State);
    }

    [Fact]
    public void Duplicate_ids_are_refused()
    {
        Assert.Throws<HomeLabException>(() => new HomeLabStore(_dir).Save([Svc("a"), Svc("a", "Other")]));
    }

    // ---- addresses ----

    private static string Ip(params int[] parts) => string.Join('.', parts);

    [Fact]
    public void A_public_address_needs_the_outside_my_home_tick()
    {
        var s = new HomeLabService { Id = "p", Name = "Web", Probe = HomeLabProbeKinds.Http, Address = "https://www.example.com/status" };
        Assert.Equal(HomeLabProblem.NotHome, Assert.Throws<HomeLabException>(s.Validate).Problem);
        s.OutsideHome = true;
        s.Validate();
        var ip = new HomeLabService { Id = "q", Name = "Dns", Probe = HomeLabProbeKinds.Tcp, Address = Ip(8, 8, 8, 8), Port = 53 };
        Assert.Throws<HomeLabException>(ip.Validate);
        ip.OutsideHome = true;
        ip.Validate();
    }

    [Theory]
    [InlineData("nas")]
    [InlineData("nas.local")]
    [InlineData("media.example.test")]
    [InlineData("router.lan")]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("192.0.2.7")]
    [InlineData("198.51.100.7")]
    [InlineData("203.0.113.7")]
    public void Home_style_addresses_need_no_tick(string host)
    {
        Assert.True(HomeLabAddress.IsHomeAddress(host));
    }

    [Fact]
    public void Private_ranges_count_as_home()
    {
        Assert.True(HomeLabAddress.IsHomeAddress(Ip(10, 1, 2, 3)));
        Assert.True(HomeLabAddress.IsHomeAddress(Ip(172, 16, 0, 1)));
        Assert.True(HomeLabAddress.IsHomeAddress(Ip(172, 31, 255, 1)));
        Assert.False(HomeLabAddress.IsHomeAddress(Ip(172, 32, 0, 1)));
        Assert.True(HomeLabAddress.IsHomeAddress(Ip(192, 168, 1, 5)));
        Assert.True(HomeLabAddress.IsHomeAddress(Ip(169, 254, 1, 5)));
        Assert.True(HomeLabAddress.IsHomeAddress(Ip(100, 64, 0, 1)));
        Assert.False(HomeLabAddress.IsHomeAddress(Ip(100, 128, 0, 1)));
        Assert.True(HomeLabAddress.IsHomeAddress("fd12:3456::1"));
        Assert.True(HomeLabAddress.IsHomeAddress("fe80::1"));
        Assert.False(HomeLabAddress.IsHomeAddress("2606:4700::1111"));
        Assert.False(HomeLabAddress.IsHomeAddress("example.com"));
    }

    [Theory]
    [InlineData("tcp", "media.example.test", null)]
    [InlineData("tcp", "media.example.test", 70000)]
    [InlineData("http", "ftp://media.example.test", null)]
    [InlineData("http", "media.example.test", null)]
    [InlineData("ping", "media.example.test/path", null)]
    [InlineData("ssh", "media.example.test", 22)]
    public void Invalid_services_are_refused(string probe, string address, int? port)
    {
        var s = new HomeLabService { Id = "x", Name = "X", Probe = probe, Address = address, Port = port };
        Assert.Throws<HomeLabException>(s.Validate);
    }

    [Fact]
    public void The_any_address_is_refused()
    {
        var s = new HomeLabService { Id = "x", Name = "X", Probe = HomeLabProbeKinds.Ping, Address = string.Join(".", 0, 0, 0, 0) };
        Assert.Equal(HomeLabProblem.AnyAddress, Assert.Throws<HomeLabException>(s.Validate).Problem);
    }

    [Theory]
    [InlineData("password", true)]
    [InlineData("Authorization", true)]
    [InlineData("api-key", true)]
    [InlineData("key", true)]
    [InlineData("access_token", true)]
    [InlineData("name", false)]
    [InlineData("address", false)]
    [InlineData("expect_text", false)]
    [InlineData("outside_home", false)]
    [InlineData("port", false)]
    public void Secret_looking_names_are_recognised(string name, bool secret)
    {
        Assert.Equal(secret, HomeLabSecrets.LooksSecret(name));
    }
}
