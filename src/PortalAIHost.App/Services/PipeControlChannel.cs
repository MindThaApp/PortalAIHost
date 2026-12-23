using System.Text.Json;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Platform.Windows.Pipes;
using Windows.ApplicationModel;

namespace PortalAIHost.App.Services;

/// <summary>Pipe name the host uses for this run: the real one, or the test-root one when a test data root is set.</summary>
public static class HostPipeName
{
    public const string TestRootVariable = "PORTALAIHOST_TEST_DATA_ROOT";
    public const string TestRootMarker = ".portal-ai-host-test-root";

    /// <summary>
    /// Same rule as the host (HostPaths): a test root gives a pipe of its own. A test root that is missing or not
    /// marked fails closed with a name no host listens on, so a test window never reaches the real host.
    /// </summary>
    public static string ForThisRun(Func<string, string?>? env = null)
    {
        var root = (env ?? Environment.GetEnvironmentVariable)(TestRootVariable);
        if (root is null)
        {
            return ControlPipe.NameForCurrentUser();
        }

        if (TryResolveMarkedTestRoot(root) is not { } full)
        {
            return ControlPipe.NameForCurrentUser("test-refused");
        }

        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(full.ToUpperInvariant())))[..16];
        return ControlPipe.NameForCurrentUser("test-" + hash);
    }

    /// <summary>Returns the validated, marked test root path when valid, or null.</summary>
    public static string? TryResolveMarkedTestRoot(string? root)
    {
        if (string.IsNullOrEmpty(root) || !Path.IsPathFullyQualified(root))
        {
            return null;
        }

        var full = Path.GetFullPath(root);
        return Directory.Exists(full) && File.Exists(Path.Combine(full, TestRootMarker)) ? full : null;
    }
}

/// <summary>Opens the current user's control pipe with a short timeout.</summary>
public sealed class PipeControlChannelFactory : IControlChannelFactory
{
    private const int ErrorFileNotFound = 2;
    private readonly string _pipeName;
    private readonly TimeSpan _timeout;

    public PipeControlChannelFactory(string? pipeName = null, TimeSpan? timeout = null)
    {
        _pipeName = pipeName ?? HostPipeName.ForThisRun();
        _timeout = timeout ?? TimeSpan.FromMilliseconds(400);
    }

    public async Task<IControlChannel?> TryConnectAsync(CancellationToken ct)
    {
        if (!WaitNamedPipeW(@"\\.\pipe\" + _pipeName, 1)
            && System.Runtime.InteropServices.Marshal.GetLastPInvokeError() == ErrorFileNotFound)
        {
            return null;
        }

        try
        {
            var client = await ControlPipeClient.ConnectAsync(_pipeName, _timeout, ct).ConfigureAwait(false);
            return new PipeControlChannel(client);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool WaitNamedPipeW(string name, uint nTimeOut);
}

/// <summary><see cref="IControlChannel"/> over <see cref="ControlPipeClient"/>.</summary>
public sealed class PipeControlChannel : IControlChannel
{
    private readonly ControlPipeClient _client;
    private readonly object _sync = new();
    private Action? _disconnected;
    private bool _isDisconnected;

    public PipeControlChannel(ControlPipeClient client)
    {
        _client = client;
        _client.EventReceived += (_, e) => EventReceived?.Invoke(e);
        _client.Disconnected += (_, _) => OnDisconnected();
        if (!_client.IsConnected)
        {
            OnDisconnected(); // the pipe broke before this channel listened
        }
    }

    public event Action<ControlEnvelope>? EventReceived;

    /// <summary>Raised once. A handler added after the connection ended runs straight away, so no end is missed.</summary>
    public event Action? Disconnected
    {
        add
        {
            bool already;
            lock (_sync)
            {
                already = _isDisconnected;
                if (!already)
                {
                    _disconnected += value;
                }
            }

            if (already)
            {
                value?.Invoke();
            }
        }
        remove
        {
            lock (_sync)
            {
                _disconnected -= value;
            }
        }
    }

    private void OnDisconnected()
    {
        Action? handlers;
        lock (_sync)
        {
            if (_isDisconnected)
            {
                return;
            }

            _isDisconnected = true;
            handlers = _disconnected;
            _disconnected = null;
        }

        handlers?.Invoke();
    }

    public async Task<ControlEnvelope> ExchangeAsync(string type, JsonElement? payload, CancellationToken ct)
    {
        try
        {
            return await _client.ExchangeAsync(type, payload, ct).ConfigureAwait(false);
        }
        catch (ControlPipeException ex)
        {
            throw new HostRequestException(ex.Code, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            throw new HostUnavailableException();
        }
    }

    public ValueTask DisposeAsync() => _client.DisposeAsync();
}

/// <summary>Start with Windows through the package's StartupTask. Unpackaged runs report "unavailable".</summary>
public sealed class WindowsStartupControl : IStartupControl
{
    /// <summary>TaskId of the windows.startupTask extension in the package manifest.</summary>
    public const string TaskId = "PortalAIHostStartup";

    public async Task<string> GetStateAsync()
    {
        var task = await FindAsync().ConfigureAwait(false);
        return task is null ? StartupStates.Unavailable : Map(task.State);
    }

    public async Task<string> SetEnabledAsync(bool enabled)
    {
        var task = await FindAsync().ConfigureAwait(false);
        if (task is null)
        {
            return StartupStates.Unavailable;
        }

        if (enabled)
        {
            // Windows refuses (and shows nothing) when the user turned it off in Task Manager; the state says so.
            return Map(await task.RequestEnableAsync());
        }

        task.Disable();
        return Map(task.State);
    }

    private static async Task<StartupTask?> FindAsync()
    {
        if (!IsPackaged())
        {
            return null;
        }

        try
        {
            return await StartupTask.GetAsync(TaskId);
        }
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return null; // The manifest has no startup task with this id.
        }
    }

    private static bool IsPackaged()
    {
        try
        {
            return Package.Current is not null;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static string Map(StartupTaskState s) => s switch
    {
        StartupTaskState.Enabled => StartupStates.Enabled,
        StartupTaskState.DisabledByUser => StartupStates.DisabledByUser,
        StartupTaskState.DisabledByPolicy => StartupStates.DisabledByPolicy,
        StartupTaskState.EnabledByPolicy => StartupStates.EnabledByPolicy,
        _ => StartupStates.Disabled,
    };
}
