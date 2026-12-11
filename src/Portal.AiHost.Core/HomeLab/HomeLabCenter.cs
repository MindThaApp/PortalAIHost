using Portal.AiHost.Contracts.Control;

namespace Portal.AiHost.Core.HomeLab;

/// <summary>
/// The host side of the HomeLab tab: the saved list (<see cref="HomeLabStore"/>) and the checks
/// (<see cref="HomeLabMonitor"/>) behind the three control messages. The window never touches either directly.
/// </summary>
public sealed class HomeLabCenter : IAsyncDisposable
{
    private readonly HomeLabStore _store;
    private readonly HomeLabMonitor _monitor;
    private readonly IDisposable? _owned;
    private string? _loadError;

    public HomeLabCenter(HomeLabStore store, HomeLabMonitor monitor, IDisposable? owned = null)
    {
        _store = store;
        _owned = owned;
        _monitor = monitor;
        var loaded = store.Load();
        _loadError = loaded.Error;
        monitor.SetServices(loaded.Services);
    }

    public HomeLabMonitor Monitor => _monitor;

    /// <summary>Starts the schedule. Not called under a test data root, so tests never probe anything.</summary>
    public void Start() => _monitor.Start();

    public HomeLabListing List() => ToListing(_monitor.Snapshot(), _loadError);

    /// <summary>Validates and saves the whole list, then hands it to the monitor. Throws <see cref="HomeLabException"/> for a bad service.</summary>
    public HomeLabListing Save(IReadOnlyList<HomeLabServiceInfo> services)
    {
        var list = services.Select(FromInfo).ToList();
        // The window never sees fields it does not know; they stay with the service they belong to.
        var known = _monitor.Snapshot().ToDictionary(x => x.Service.Id, x => x.Service.Extra, StringComparer.Ordinal);
        foreach (var s in list)
        {
            if (known.TryGetValue(s.Id, out var extra))
            {
                s.Extra = extra;
            }
        }
        _store.Save(list);
        _loadError = null;
        _monitor.SetServices(list);
        return List();
    }

    public async Task<HomeLabListing> ProbeNowAsync(CancellationToken ct)
    {
        await _monitor.ProbeNowAsync(ct).ConfigureAwait(false);
        return List();
    }

    public async ValueTask DisposeAsync()
    {
        await _monitor.DisposeAsync().ConfigureAwait(false);
        _owned?.Dispose();
    }

    private static HomeLabService FromInfo(HomeLabServiceInfo i) => new()
    {
        Id = (i.Id ?? "").Trim(),
        Name = (i.Name ?? "").Trim(),
        Group = (i.Group ?? "").Trim(),
        Probe = (i.Probe ?? "").Trim().ToLowerInvariant(),
        Address = (i.Address ?? "").Trim(),
        Port = i.Port,
        ExpectText = string.IsNullOrEmpty(i.ExpectText) ? null : i.ExpectText,
        OutsideHome = i.OutsideHome,
    };

    internal static HomeLabListing ToListing(IReadOnlyList<HomeLabStatus> statuses, string? loadError) => new()
    {
        LoadError = loadError,
        Services = statuses.Select(s => new HomeLabServiceStatusInfo
        {
            Service = new HomeLabServiceInfo
            {
                Id = s.Service.Id,
                Name = s.Service.Name,
                Group = s.Service.Group,
                Probe = s.Service.Probe,
                Address = s.Service.Address,
                Port = s.Service.Port,
                ExpectText = s.Service.ExpectText,
                OutsideHome = s.Service.OutsideHome,
            },
            State = s.State.ToString().ToLowerInvariant(),
            LastCheck = s.LastCheck,
            LastUp = s.LastUp,
            RoundTripMs = s.RoundTripMs,
            LastError = s.LastError,
        }).ToList(),
    };
}
