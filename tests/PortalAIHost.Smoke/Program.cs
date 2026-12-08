using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Portal.AiHost.Platform.Windows.Pipes;

namespace PortalAIHost.Smoke;

/// <summary>
/// Headless smoke test of a shipped (extracted Store package) Portal AI Host: runs the Service exe from its own folder
/// against a marked test data root, and checks the public HTTP API (status, capabilities, vision models, embeddings,
/// uploads, limits), the listening sockets and the clean shutdown. Last stdout line (and last result-file line) is
/// SMOKE PASS or SMOKE FAIL n.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        string? Get(string n) { var i = Array.IndexOf(args, n); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var service = Get("--service");
        var data = Get("--data");
        var outFile = Get("--out");
        if (service is null || data is null || outFile is null)
        {
            Console.Error.WriteLine("usage: PortalAIHost.Smoke --service <PortalAIHost.Service.exe> --data <new data root folder under %TEMP%> --out <result file> [--version-prefix 1.0.12]");
            return 2;
        }

        var smoke = new Smoke(Path.GetFullPath(service), Path.GetFullPath(data), Get("--version-prefix") ?? "1.0.12");
        var failures = smoke.RunAsync().GetAwaiter().GetResult();
        var last = failures == 0 ? "SMOKE PASS" : "SMOKE FAIL " + failures.ToString(CultureInfo.InvariantCulture);
        smoke.Line(last);
        File.WriteAllText(outFile, smoke.Report);
        return failures == 0 ? 0 : 1;
    }
}

internal sealed class Smoke(string serviceExe, string dataRoot, string versionPrefix)
{
    private const string Marker = ".portal-ai-host-test-root";
    private const string TestRootVar = "PORTALAIHOST_TEST_DATA_ROOT";
    private readonly StringBuilder _log = new();
    private readonly string _serviceDir = Path.GetDirectoryName(serviceExe)!;
    private int _fail;
    private HttpClient _http = null!;

    public string Report => _log.ToString();

    public void Line(string s)
    {
        _log.AppendLine(s);
        Console.WriteLine(s);
    }

    private void Check(string name, bool ok, string detail)
    {
        if (!ok) _fail++;
        Line($"{(ok ? "PASS" : "FAIL")} {name}: {detail}");
    }

    private sealed record Reply(int Status, JsonNode? Json, string Raw, double Ms)
    {
        public string? Code => Json?["error"]?["code"]?.GetValue<string>();
    }

    public async Task<int> RunAsync()
    {
        Process? host = null;
        ControlPipeClient? pipe = null;
        var createdRoot = false;
        List<(string Path, long Len)> before = [];
        try
        {
            if (!File.Exists(serviceExe)) { Check("setup", false, "service exe not found: " + serviceExe); return _fail; }
            if (Directory.Exists(dataRoot) && Directory.EnumerateFileSystemEntries(dataRoot).Any())
            {
                Check("setup", false, "data root is not empty: " + dataRoot);
                return _fail;
            }

            Directory.CreateDirectory(dataRoot);
            File.WriteAllText(Path.Combine(dataRoot, Marker), "smoke data root");
            createdRoot = true;
            before = Snapshot(_serviceDir);

            var psi = new ProcessStartInfo(serviceExe) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = _serviceDir };
            psi.Environment[TestRootVar] = dataRoot;
            var pipeName = ControlPipe.NameForCurrentUser("test-" + Hash(Path.GetFullPath(dataRoot)));
            var started = Stopwatch.StartNew();
            host = Process.Start(psi)!;
            pipe = await ControlPipeClient.ConnectAsync(pipeName, TimeSpan.FromSeconds(60));
            string? baseUrl = null;
            for (var i = 0; i < 120 && baseUrl is null; i++)
            {
                baseUrl = (await pipe.GetStatusAsync()).BaseUrl;
                if (baseUrl is null) await Task.Delay(500);
            }

            if (baseUrl is null) { Check("1 start", false, "host reported no base url"); return _fail; }
            _http = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromMinutes(3) };
            var port = new Uri(baseUrl).Port;

            // ---- 1 start and ping
            var ping = await SendAsync("GET", "/host/ping", null);
            Check("1a start+ping", ping.Status == 200 && port is >= 41890 and <= 41899,
                $"pid {host.Id}, {baseUrl}, ping {ping.Status} after {started.Elapsed.TotalSeconds:F1}s");

            // ---- apps and tokens, approved over the admin pipe
            using var approveCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var approver = Task.Run(async () =>
            {
                try
                {
                    while (!approveCts.IsCancellationRequested)
                    {
                        foreach (var p in (await pipe.ListApprovalsAsync(approveCts.Token)).Pending) await pipe.ApproveAsync(p.RequestId, approveCts.Token);
                        await Task.Delay(300, approveCts.Token);
                    }
                }
                catch (OperationCanceledException) { }
            });
            var tokenA = await GetTokenAsync("com.portalsmoke.a", "Smoke A");
            var tokenB = await GetTokenAsync("com.portalsmoke.b", "Smoke B");
            approveCts.Cancel();
            await approver;
            Check("2a token", tokenA is not null && tokenB is not null, "two apps approved via the admin pipe");
            if (tokenA is null || tokenB is null) return _fail;

            var status = await SendAsync("GET", "/host/status", tokenA);
            var version = status.Json?["host_version"]?.GetValue<string>() ?? "";
            Check("1b host_version", status.Status == 200 && version.StartsWith(versionPrefix, StringComparison.Ordinal), $"host_version={version}");
            var cap = await SendAsync("GET", "/host/capabilities", tokenA);
            var sf1 = status.Json?["serves_from"]?.GetValue<string>();
            var sf2 = cap.Json?["serves_from"]?.GetValue<string>();
            Check("1c serves_from", sf1 == "this_pc" && sf2 == "this_pc", $"status={sf1} capabilities={sf2}");
            var hasMode = status.Json is JsonObject so && so.ContainsKey("mode") || cap.Json is JsonObject co && co.ContainsKey("mode");
            Check("1d no mode field", !hasMode, hasMode ? "a mode field is present" : "absent on status and capabilities");

            // ---- 2 capabilities and models
            var endpoints = (cap.Json?["endpoints"] as JsonArray)?.Select(e => e?.GetValue<string>() ?? "").ToList() ?? [];
            Check("2b vision.embed listed", endpoints.Contains("vision.embed"), "endpoints: " + string.Join(",", endpoints));
            Check("2c faces.analyse absent", !endpoints.Contains("faces.analyse"), endpoints.Contains("faces.analyse") ? "faces.analyse is listed" : "not listed");
            var models = await SendAsync("GET", "/host/vision/models", tokenA);
            var list = (models.Json as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
            var siglip = list.Where(m => m["task"]?.GetValue<string>() == "embed" &&
                (m["id"]?.GetValue<string>() ?? "").Contains("siglip", StringComparison.OrdinalIgnoreCase)).ToList();
            var nonComm = list.Where(m => m["licence_class"]?.GetValue<string>() == "non_commercial").Select(m => m["id"]?.GetValue<string>()).ToList();
            var desc = string.Join(", ", list.Select(m => $"{m["id"]}:{m["task"]}:{m["licence_class"]}"));
            Check("2d vision models", models.Status == 200 && siglip.Count == 1 && siglip[0]["licence_class"]?.GetValue<string>() == "commercial_ok" && nonComm.Count == 0,
                $"{models.Status} [{desc}]");

            // ---- 3 text embeddings
            var t = await EmbedAsync(tokenA, [Text("a dog"), Text("a photo of a dog"), Text("a car")]);
            var tv = t.Vectors;
            Check("3a text vectors", t.Reply.Status == 200 && tv.Count == 3 && tv.All(v => v.Length == 768 && Math.Abs(Norm(v) - 1) <= 0.01),
                $"{t.Reply.Status} count={tv.Count} dim={(tv.Count > 0 ? tv[0].Length : 0)} norms={string.Join("/", tv.Select(v => Norm(v).ToString("F4", CultureInfo.InvariantCulture)))} {t.Reply.Ms:F0}ms (cold)");
            if (tv.Count == 3)
            {
                var near = Dot(tv[0], tv[1]);
                var far = Dot(tv[0], tv[2]);
                Check("3b text similarity", near > far, $"cos(dog, photo of a dog)={near:F3} > cos(dog, car)={far:F3}");
            }

            var m2 = await EmbedAsync(tokenA, [Text("ein Hund"), Text("a dog"), Text("a car")]);
            if (m2.Vectors.Count == 3)
            {
                var near = Dot(m2.Vectors[0], m2.Vectors[1]);
                var far = Dot(m2.Vectors[0], m2.Vectors[2]);
                Check("3c multilingual", near > far, $"cos(ein Hund, a dog)={near:F3} > cos(ein Hund, a car)={far:F3} {m2.Reply.Ms:F0}ms");
            }
            else
            {
                Check("3c multilingual", false, $"{m2.Reply.Status} {Trim(m2.Reply.Raw)}");
            }

            // ---- 4 pictures
            var red = await UploadAsync(tokenA, Png(256, 256, 255, 0, 0));
            var blue = await UploadAsync(tokenA, Png(256, 256, 0, 0, 255));
            Check("4a uploads", red.Json?["id"] is not null && blue.Json?["id"] is not null, $"red {red.Status} {red.Ms:F0}ms, blue {blue.Status} {blue.Ms:F0}ms");
            var redId = red.Json?["id"]?.GetValue<string>() ?? "";
            var blueId = blue.Json?["id"]?.GetValue<string>() ?? "";
            var words = await EmbedAsync(tokenA, [Text("red"), Text("blue")]);
            var ri = await EmbedAsync(tokenA, [Upload(redId)]);
            var bi = await EmbedAsync(tokenA, [Upload(blueId)]);
            if (words.Vectors.Count == 2 && ri.Vectors.Count == 1 && bi.Vectors.Count == 1)
            {
                var rr = Dot(ri.Vectors[0], words.Vectors[0]);
                var rb = Dot(ri.Vectors[0], words.Vectors[1]);
                var bb = Dot(bi.Vectors[0], words.Vectors[1]);
                var br = Dot(bi.Vectors[0], words.Vectors[0]);
                Check("4b red picture", rr > rb && ri.Vectors[0].Length == 768, $"cos(red img,'red')={rr:F3} > cos(red img,'blue')={rb:F3}; embed {ri.Reply.Ms:F0}ms");
                Check("4c blue picture", bb > br, $"cos(blue img,'blue')={bb:F3} > cos(blue img,'red')={br:F3}; embed {bi.Reply.Ms:F0}ms");
            }
            else
            {
                Check("4b/4c pictures", false, $"words {words.Reply.Status} {Trim(words.Reply.Raw)}; red {ri.Reply.Status} {Trim(ri.Reply.Raw)}; blue {bi.Reply.Status} {Trim(bi.Reply.Raw)}");
            }

            // Warm timing: the same text call again, and the picture call again.
            var warmT = await EmbedAsync(tokenA, [Text("a dog"), Text("a photo of a dog"), Text("a car")]);
            var warmI = await EmbedAsync(tokenA, [Upload(redId)]);
            Line($"INFO timings: text cold {t.Reply.Ms:F0}ms warm {warmT.Reply.Ms:F0}ms; picture first {ri.Reply.Ms:F0}ms warm {warmI.Reply.Ms:F0}ms");

            // ---- 5 faces
            var faces = await SendAsync("POST", "/host/faces/analyse", tokenA, Json(new JsonObject { ["upload_id"] = redId }));
            Check("5 faces.analyse not installed", faces.Status is 404 or 503 && faces.Code is "model_not_installed" or "engine_missing",
                $"{faces.Status} code={faces.Code} {Trim(faces.Raw)}");

            // ---- 6 limits
            var items33 = new JsonArray();
            for (var i = 0; i < 33; i++) items33.Add(new JsonObject { ["text"] = "x" + i.ToString(CultureInfo.InvariantCulture) });
            var tooMany = await SendAsync("POST", "/host/vision/embed", tokenA, Json(new JsonObject { ["items"] = items33 }));
            Check("6a 33 items", tooMany.Status == 400 && tooMany.Code == "invalid_request", $"{tooMany.Status} code={tooMany.Code}");
            var both = await SendAsync("POST", "/host/vision/embed", tokenA,
                Json(new JsonObject { ["items"] = new JsonArray(new JsonObject { ["upload_id"] = redId, ["text"] = "red" }) }));
            Check("6b upload_id and text", both.Status == 400 && both.Code == "invalid_request", $"{both.Status} code={both.Code}");
            var other = await SendAsync("POST", "/host/vision/embed", tokenB, Json(new JsonObject { ["items"] = new JsonArray(Upload(redId)) }));
            Check("6c another app's upload", other.Status == 404 && other.Code == "not_found", $"{other.Status} code={other.Code}");

            // ---- 7 sockets (the vision helper has run by now)
            var pids = OwnPids();
            var listeners = Listeners(pids);
            var wild = listeners.Where(l => !(System.Net.IPAddress.TryParse(l.Address.Trim('[', ']'), out var ip) && System.Net.IPAddress.IsLoopback(ip))).ToList();
            var procs = string.Join(", ", pids.Select(p => $"{p.Value}:{p.Key}"));
            Check("7 sockets", wild.Count == 0 && listeners.Count > 0,
                $"processes [{procs}] listening [{string.Join(", ", listeners.Select(l => $"{l.Process}:{l.Address}:{l.Port}"))}]");

            // ---- 8 shutdown
            try { await pipe.QuitAsync(); } catch (Exception ex) when (ex is IOException or ControlPipeException or ObjectDisposedException) { }
            var exited = host.WaitForExit(30000);
            await Task.Delay(3000);
            var left = ProcessesUnder(_serviceDir);
            foreach (var p in left) { try { p.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { } }
            Check("8a shutdown", exited && left.Count == 0, $"host exited={exited}; processes left under the package folder: {left.Count}");
            var after = Snapshot(_serviceDir);
            var added = after.Select(a => a.Path).Except(before.Select(b => b.Path), StringComparer.OrdinalIgnoreCase).ToList();
            var strays = Directory.EnumerateFileSystemEntries(dataRoot, "*", SearchOption.AllDirectories)
                .Where(e => new FileInfo(e).Attributes.HasFlag(FileAttributes.ReparsePoint)).ToList();
            var dataFiles = Directory.EnumerateFiles(dataRoot, "*", SearchOption.AllDirectories).Count();
            Check("8b files", added.Count == 0 && strays.Count == 0,
                $"new files in the package folder: {added.Count}{(added.Count > 0 ? " (" + string.Join("; ", added.Take(5)) + ")" : "")}; links in data root: {strays.Count}; data root files: {dataFiles}");
        }
        catch (Exception ex)
        {
            Check("driver", false, ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            if (pipe is not null) await pipe.DisposeAsync();
            if (host is { HasExited: false }) { try { host.Kill(true); } catch (InvalidOperationException) { } }
            foreach (var p in ProcessesUnder(_serviceDir)) { try { p.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { } }
            _http?.Dispose();
            if (createdRoot) TryDeleteRoot(dataRoot);
        }

        return _fail;
    }

    // ---- HTTP helpers ------------------------------------------------------------------------------------------

    private async Task<Reply> SendAsync(string method, string path, string? token, byte[]? body = null, string contentType = "application/json")
    {
        using var req = new HttpRequestMessage(new HttpMethod(method), path);
        if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            req.Content = new ByteArrayContent(body);
            req.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        }

        var sw = Stopwatch.StartNew();
        using var resp = await _http.SendAsync(req);
        var raw = await resp.Content.ReadAsStringAsync();
        sw.Stop();
        JsonNode? json = null;
        try { json = raw.Length > 0 ? JsonNode.Parse(raw) : null; } catch (System.Text.Json.JsonException) { }
        return new Reply((int)resp.StatusCode, json, raw, sw.Elapsed.TotalMilliseconds);
    }

    private static byte[] Json(JsonNode n) => Encoding.UTF8.GetBytes(n.ToJsonString());

    private async Task<string?> GetTokenAsync(string appId, string name)
    {
        var created = await SendAsync("POST", "/host/auth/requests", null,
            Json(new JsonObject { ["app_id"] = appId, ["app_name"] = name, ["reason"] = "smoke test" }));
        var id = created.Json?["request_id"]?.GetValue<string>();
        if (id is null) return null;
        for (var i = 0; i < 40; i++)
        {
            var r = await SendAsync("GET", "/host/auth/requests/" + Uri.EscapeDataString(id) + "?wait_ms=2000", null);
            if (r.Json?["status"]?.GetValue<string>() == "approved") return r.Json["token"]?.GetValue<string>();
            if (r.Json?["status"]?.GetValue<string>() is "denied" or "expired") return null;
        }

        return null;
    }

    private Task<Reply> UploadAsync(string token, byte[] png) => SendAsync("POST", "/host/uploads", token, png, "image/png");

    private static JsonObject Text(string t) => new() { ["text"] = t };

    private static JsonObject Upload(string id) => new() { ["upload_id"] = id };

    private async Task<(Reply Reply, List<float[]> Vectors)> EmbedAsync(string token, JsonObject[] items)
    {
        var arr = new JsonArray();
        foreach (var i in items) arr.Add(i.DeepClone());
        var r = await SendAsync("POST", "/host/vision/embed", token, Json(new JsonObject { ["items"] = arr }));
        var vectors = new List<float[]>();
        if (r.Status == 200 && r.Json?["vectors"] is JsonArray vs)
        {
            foreach (var v in vs.OfType<JsonObject>().OrderBy(v => v["index"]?.GetValue<int>() ?? 0))
            {
                var bytes = Convert.FromBase64String(v["embedding"]?.GetValue<string>() ?? "");
                var f = new float[bytes.Length / 4];
                for (var i = 0; i < f.Length; i++) f[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(i * 4, 4));
                vectors.Add(f);
            }
        }

        return (r, vectors);
    }

    private static double Dot(float[] a, float[] b)
    {
        double s = 0;
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++) s += (double)a[i] * b[i];
        return s;
    }

    private static double Norm(float[] a) => Math.Sqrt(Dot(a, a));

    private static string Trim(string s) => s.Length <= 160 ? s : s[..160];

    // ---- PNG ---------------------------------------------------------------------------------------------------

    private static byte[] Png(int w, int h, byte r, byte g, byte b)
    {
        using var raw = new MemoryStream();
        for (var y = 0; y < h; y++)
        {
            raw.WriteByte(0);
            for (var x = 0; x < w; x++) { raw.WriteByte(r); raw.WriteByte(g); raw.WriteByte(b); }
        }

        using var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true)) zs.Write(raw.ToArray());
        using var o = new MemoryStream();
        o.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(0), (uint)w);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), (uint)h);
        ihdr[8] = 8; ihdr[9] = 2;
        Chunk(o, "IHDR", ihdr);
        Chunk(o, "IDAT", z.ToArray());
        Chunk(o, "IEND", []);
        return o.ToArray();
    }

    private static void Chunk(Stream o, string type, byte[] data)
    {
        var len = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length);
        o.Write(len);
        var body = new byte[4 + data.Length];
        Encoding.ASCII.GetBytes(type, 0, 4, body, 0);
        data.CopyTo(body, 4);
        o.Write(body);
        var crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(body));
        o.Write(crc);
    }

    private static uint Crc32(byte[] data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            c ^= b;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        }

        return ~c;
    }

    // ---- processes and sockets ---------------------------------------------------------------------------------

    /// <summary>Processes whose image sits inside the package folder (matched by full image path, never by name alone).</summary>
    private static List<Process> ProcessesUnder(string dir)
    {
        var own = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var list = new List<Process>();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                var path = p.MainModule?.FileName;
                if (path is not null && path.StartsWith(own, StringComparison.OrdinalIgnoreCase)) list.Add(p);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        }

        return list;
    }

    private Dictionary<int, string> OwnPids() => ProcessesUnder(_serviceDir).ToDictionary(p => p.Id, p => p.ProcessName);

    private static List<(string Process, string Address, int Port)> Listeners(Dictionary<int, string> pids)
    {
        var result = new List<(string, string, int)>();
        using var ns = Process.Start(new ProcessStartInfo("netstat", "-ano -p TCP") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var v4 = ns.StandardOutput.ReadToEnd();
        ns.WaitForExit();
        using var ns6 = Process.Start(new ProcessStartInfo("netstat", "-ano -p TCPv6") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var v6 = ns6.StandardOutput.ReadToEnd();
        ns6.WaitForExit();
        var rx = new Regex(@"^\s*TCP\s+(?<addr>\S+):(?<port>\d+)\s+\S+\s+LISTENING\s+(?<pid>\d+)\s*$", RegexOptions.Multiline);
        foreach (Match m in rx.Matches(v4 + "\n" + v6))
        {
            var pid = int.Parse(m.Groups["pid"].Value, CultureInfo.InvariantCulture);
            if (pids.TryGetValue(pid, out var name)) result.Add((name, m.Groups["addr"].Value, int.Parse(m.Groups["port"].Value, CultureInfo.InvariantCulture)));
        }

        return result;
    }

    private static List<(string Path, long Len)> Snapshot(string dir) =>
        [.. Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Select(f => (f, new FileInfo(f).Length))];

    private static string Hash(string full) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full.ToUpperInvariant())))[..16];

    /// <summary>Deletes only a folder this run created: under %TEMP%, holding the marker.</summary>
    private static void TryDeleteRoot(string root)
    {
        var full = Path.GetFullPath(root);
        if (File.Exists(Path.Combine(full, Marker)) && full.StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase))
        {
            try { Directory.Delete(full, recursive: true); } catch (IOException) { }
        }
    }
}
