using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Backends.OpenCode;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Backends.Hub;

public sealed class OpenCodeBackendTests
{
    private sealed class FakeServer(OpenCodeProbeOutcome outcome) : IOpenCodeServer
    {
        public List<(string Folder, string Task)> Started { get; } = [];
        public Task<OpenCodeProbeOutcome> ProbeAsync(CancellationToken ct) => Task.FromResult(outcome);

        public Task StartJobAsync(string workFolder, string task, CancellationToken ct)
        {
            Started.Add((workFolder, task));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeLocator(bool installed) : IOpenCodeInstallLocator
    {
        public bool IsInstalled() => installed;
    }

    private static BackendStateCard Card(bool enabled, bool installed, bool folder, OpenCodeProbeOutcome o) =>
        OpenCodeStateModel.Evaluate(new OpenCodeFacts(enabled, installed, folder, o));

    [Theory]
    [InlineData(false, true, true, OpenCodeProbeOutcome.NotChecked, OpenCodeStates.Disabled, BackendFix.TurnOn)]
    [InlineData(true, true, true, OpenCodeProbeOutcome.BadAddress, OpenCodeStates.BadAddress, BackendFix.ChangeAddress)]
    [InlineData(true, false, true, OpenCodeProbeOutcome.NoAnswer, OpenCodeStates.NotInstalled, BackendFix.OpenInstallPage)]
    [InlineData(true, true, false, OpenCodeProbeOutcome.Answered, OpenCodeStates.NoProjectsFolder, BackendFix.ChangeAddress)]
    [InlineData(true, true, true, OpenCodeProbeOutcome.NoAnswer, OpenCodeStates.NotRunning, BackendFix.CheckAgain)]
    [InlineData(true, true, true, OpenCodeProbeOutcome.WrongApp, OpenCodeStates.WrongApp, BackendFix.ChangeAddress)]
    [InlineData(true, true, true, OpenCodeProbeOutcome.NotChecked, OpenCodeStates.NotChecked, BackendFix.CheckAgain)]
    [InlineData(true, true, true, OpenCodeProbeOutcome.Answered, OpenCodeStates.Ready, BackendFix.None)]
    public void State_and_fix(bool enabled, bool installed, bool folder, OpenCodeProbeOutcome o, string state, BackendFix fix)
    {
        var card = Card(enabled, installed, folder, o);
        Assert.Equal(state, card.State);
        Assert.Equal(fix, card.Fix);
        Assert.Equal(state == OpenCodeStates.Ready, card.CanUse);
    }

    [Fact]
    public void Status_lines_are_all_different()
    {
        var lines = new[]
        {
            Card(false, true, true, OpenCodeProbeOutcome.NotChecked), Card(true, true, true, OpenCodeProbeOutcome.BadAddress),
            Card(true, false, true, OpenCodeProbeOutcome.NoAnswer), Card(true, true, false, OpenCodeProbeOutcome.Answered),
            Card(true, true, true, OpenCodeProbeOutcome.NoAnswer), Card(true, true, true, OpenCodeProbeOutcome.WrongApp),
            Card(true, true, true, OpenCodeProbeOutcome.NotChecked), Card(true, true, true, OpenCodeProbeOutcome.Answered),
        }.Select(c => c.StatusLine).ToArray();
        Assert.Equal(lines.Length, lines.Distinct().Count());
    }

    [Fact]
    public void Locator_finds_program_on_path()
    {
        using var dir = new TempDir();
        Assert.False(new PathOpenCodeLocator(dir.Path).IsInstalled());
        File.WriteAllText(dir.File("opencode.cmd"), "");
        Assert.True(new PathOpenCodeLocator(dir.Path).IsInstalled());
    }

    private static (OpenCodeBackend Backend, FakeServer Server, string Source, string Jobs) Setup(TempDir dir, OpenCodeProbeOutcome o = OpenCodeProbeOutcome.Answered)
    {
        var source = Path.Combine(dir.Path, "proj");
        Directory.CreateDirectory(Path.Combine(source, "src"));
        Directory.CreateDirectory(Path.Combine(source, "node_modules"));
        File.WriteAllText(Path.Combine(source, "src", "a.txt"), "original");
        File.WriteAllText(Path.Combine(source, "node_modules", "skip.txt"), "x");
        var jobs = Path.Combine(dir.Path, "jobs");
        var server = new FakeServer(o);
        var backend = new OpenCodeBackend(new OpenCodeOptions { Enabled = true, JobsFolder = jobs }, server, new FakeLocator(true));
        return (backend, server, source, jobs);
    }

    [Fact]
    public async Task Job_needs_ready_state()
    {
        using var dir = new TempDir();
        var (b, server, source, _) = Setup(dir);
        var r = await b.StartJobAsync(new OpenCodeJobRequest(source, "fix", new OpenCodeApproval(source, DateTimeOffset.UtcNow)), default);
        Assert.Equal(OpenCodeRefusal.NotReady, r.Refusal);
        Assert.Empty(server.Started);
    }

    [Fact]
    public async Task Job_needs_approval_for_the_same_folder()
    {
        using var dir = new TempDir();
        var (b, server, source, _) = Setup(dir);
        await b.RefreshAsync(default);
        Assert.Equal(OpenCodeRefusal.NoApproval, (await b.StartJobAsync(new OpenCodeJobRequest(source, "fix", null), default)).Refusal);
        var other = new OpenCodeApproval(dir.Path, DateTimeOffset.UtcNow);
        Assert.Equal(OpenCodeRefusal.NoApproval, (await b.StartJobAsync(new OpenCodeJobRequest(source, "fix", other), default)).Refusal);
        var old = new OpenCodeApproval(source, DateTimeOffset.UtcNow.AddHours(-1));
        Assert.Equal(OpenCodeRefusal.NoApproval, (await b.StartJobAsync(new OpenCodeJobRequest(source, "fix", old), default)).Refusal);
        Assert.Empty(server.Started);
    }

    [Fact]
    public async Task Approved_job_runs_on_a_copy_and_leaves_the_original_alone()
    {
        using var dir = new TempDir();
        var (b, server, source, jobs) = Setup(dir);
        await b.RefreshAsync(default);
        var req = new OpenCodeJobRequest(source, "fix it", new OpenCodeApproval(source, DateTimeOffset.UtcNow));
        var first = await b.StartJobAsync(req, default);
        var second = await b.StartJobAsync(req, default);
        Assert.True(first.Started);
        Assert.NotEqual(first.Plan!.WorkFolder, second.Plan!.WorkFolder);
        Assert.StartsWith(jobs, first.Plan.WorkFolder);
        Assert.EndsWith("proj (2)", second.Plan.WorkFolder);
        Assert.Equal("original", File.ReadAllText(Path.Combine(first.Plan.WorkFolder, "src", "a.txt")));
        Assert.False(Directory.Exists(Path.Combine(first.Plan.WorkFolder, "node_modules")));
        Assert.Equal("original", File.ReadAllText(Path.Combine(source, "src", "a.txt")));
        Assert.Equal(2, server.Started.Count);
        Assert.All(server.Started, s => Assert.NotEqual(source, s.Folder));
    }

    [Fact]
    public async Task Refuses_job_folder_inside_source_and_empty_task_and_too_large()
    {
        using var dir = new TempDir();
        var (_, server, source, _) = Setup(dir);
        var inside = new OpenCodeBackend(new OpenCodeOptions { Enabled = true, JobsFolder = Path.Combine(source, "jobs") }, server, new FakeLocator(true));
        await inside.RefreshAsync(default);
        var ap = new OpenCodeApproval(source, DateTimeOffset.UtcNow);
        Assert.Equal(OpenCodeRefusal.BadSource, (await inside.StartJobAsync(new OpenCodeJobRequest(source, "x", ap), default)).Refusal);

        var small = new OpenCodeBackend(new OpenCodeOptions { Enabled = true, JobsFolder = Path.Combine(dir.Path, "j2"), MaxFiles = 0 }, server, new FakeLocator(true));
        await small.RefreshAsync(default);
        Assert.Equal(OpenCodeRefusal.BadTask, (await small.StartJobAsync(new OpenCodeJobRequest(source, " ", ap), default)).Refusal);
        Assert.Equal(OpenCodeRefusal.TooLarge, (await small.StartJobAsync(new OpenCodeJobRequest(source, "x", ap), default)).Refusal);
        Assert.Empty(server.Started);
    }

    [Fact]
    public async Task Refuses_a_drive_root()
    {
        using var dir = new TempDir();
        var (b, _, _, _) = Setup(dir);
        await b.RefreshAsync(default);
        var root = Path.GetPathRoot(dir.Path)!;
        var r = await b.StartJobAsync(new OpenCodeJobRequest(root, "x", new OpenCodeApproval(root, DateTimeOffset.UtcNow)), default);
        Assert.Equal(OpenCodeRefusal.BadSource, r.Refusal);
    }
}
