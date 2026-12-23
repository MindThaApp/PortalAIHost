using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Dashboard;
using Portal.AiHost.Core.Planning;
using Portal.AiHost.Engine;

namespace PortalAIHost.Service;

// Dashboard metrics (docs/design/dashboard-core.md): local numbers only, admin pipe only.
public sealed partial class HostShell
{
    private DashboardService? _dashboard;
    private ITimer? _dashboardTimer;
    private bool _dashboardUnified;
    private bool _dashboardUnifiedRead;

    /// <summary>The dashboard (admin pipe only), or null under a test data root and before it is created.</summary>
    public DashboardService? Dashboard => _dashboard;

    /// <summary>Creates the store, collects from the engines and starts the 5 second timer. Not started under a test data root.</summary>
    private void StartDashboard(string root)
    {
        if (_o.Paths.TestMode && !_o.DashboardInTestMode)
        {
            return;
        }

        try
        {
            var store = new DashboardStore(root);
            var sampler = new DashboardSampler(store, _o.UsageProbe, LoadedEngines);
            _dashboard = new DashboardService(root, store, sampler,
                liveSource: LiveSource, displayName: (id, _) => (_catalogue ?? _o.Catalogue)?.FirstOrDefault(e => e.Id == id)?.DisplayName);
            store.RecordServiceStart();
            foreach (var sup in _o.Supervisors.Values)
            {
                if (sup is not EngineSupervisor engine)
                {
                    continue;
                }

                var kind = engine.Kind;
                engine.IdleUnloaded += (_, e) => store.RecordIdleUnload(kind, e.ModelId, e.ExitLagMs);
                engine.CrashRecorded += (_, e) =>
                {
                    store.RecordEngineCrash(kind, e.ModelId);
                    if (e.WillRetry)
                    {
                        store.RecordEngineRetry(kind, e.ModelId);
                    }
                };
                engine.BackendFallback += (_, _) => store.RecordBackendFallback(kind, engine.Current?.ModelId);
            }

            _dashboardTimer = TimeProvider.System.CreateTimer(_ => _dashboard?.Tick(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _dashboard = null; // metrics are optional: the host runs without them
        }
    }

    private IReadOnlyList<DashboardLoadedEngine> LoadedEngines() =>
        _o.Supervisors.Values
            .Where(s => s.State == EngineState.Ready && s.Current is not null)
            .Select(s => new DashboardLoadedEngine(s.Kind, s.Current!.ModelId, (s as IEngineProcess)?.ProcessId))
            .ToList();

    private DashboardLiveSource LiveSource()
    {
        if (!_dashboardUnifiedRead)
        {
            _dashboardUnifiedRead = true;
            if (_startupHardware is { } cached)
            {
                _dashboardUnified = PerformanceModel.BestGpuProfile(cached) is { IsUnifiedMemory: true };
            }
            else if (_o.Hardware is { } probe)
            {
                try
                {
                    _dashboardUnified = PerformanceModel.BestGpuProfile(probe.ProbeAsync(CancellationToken.None).GetAwaiter().GetResult()) is { IsUnifiedMemory: true };
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                {
                    _dashboardUnified = false;
                }
            }
        }

        var pressure = _gpuPressure?.Current;
        return new DashboardLiveSource(pressure?.GpuUtilisationPercent, pressure?.State ?? GpuPressureStates.Unknown, _dashboardUnified);
    }

    /// <summary>Stops the timer and writes the last numbers (host shutdown).</summary>
    private void StopDashboard()
    {
        _dashboardTimer?.Dispose();
        _dashboardTimer = null;
        _dashboard?.Dispose();
    }
}
