namespace PortalAIHost.App.Services;

/// <summary>
/// Serializes KEEP modal dialogs (<see cref="SemaphoreSlim"/>(1,1)), validates a live host/root before
/// and after queuing, and contains exceptions so dialog failures never crash the application.
/// </summary>
public sealed class SerializedDialogGate : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<T> RunAsync<T>(
        Func<bool> isHostLive,
        Func<Task<T>> showAsync,
        T fallback)
    {
        ArgumentNullException.ThrowIfNull(isHostLive);
        ArgumentNullException.ThrowIfNull(showAsync);

        if (!isHostLive()) return fallback;
        await _gate.WaitAsync();
        try
        {
            if (!isHostLive()) return fallback;
            return await showAsync();
        }
        catch (Exception)
        {
            return fallback;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();
}
