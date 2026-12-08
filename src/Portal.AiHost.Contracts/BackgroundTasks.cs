namespace Portal.AiHost.Contracts;

/// <summary>
/// Helpers for observing fire-and-forget background tasks so exceptions never leak as
/// <see cref="TaskScheduler.UnobservedTaskException"/> and operation-only breadcrumbs can be recorded safely.
/// </summary>
public static class BackgroundTasks
{
    /// <summary>Optional sink invoked with an operation name (never a path or PII).</summary>
    public static Action<string>? OnBreadcrumb { get; set; }

    /// <summary>Optional sink invoked when a fire-and-forget background task faults with a non-OOM exception.</summary>
    public static Action<string, Exception>? OnFault { get; set; }

    /// <summary>Records an operation-name breadcrumb (never a file path or PII).</summary>
    public static void Breadcrumb(string operation)
    {
        if (!string.IsNullOrWhiteSpace(operation))
        {
            OnBreadcrumb?.Invoke(operation);
        }
    }

    /// <summary>
    /// Attaches a continuation that observes any fault on <paramref name="task"/> so it is never left unobserved,
    /// and emits an operation-name-only breadcrumb.
    /// </summary>
    public static void Observe(this Task task, string operation)
    {
        ArgumentNullException.ThrowIfNull(task);
        Breadcrumb(operation);
        if (task.IsCompleted)
        {
            ObserveCompleted(task, operation);
            return;
        }

        _ = task.ContinueWith(
            static (t, state) => ObserveCompleted(t, (string)state!),
            operation,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>
    /// Runs <paramref name="work"/> on the thread pool while catching and observing non-OOM exceptions and
    /// emitting operation-name breadcrumbs.
    /// </summary>
    public static Task RunObserved(string operation, Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        Breadcrumb(operation);
        return Task.Run(async () =>
        {
            try
            {
                await work().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Breadcrumb(operation + ":" + ex.GetType().Name);
                OnFault?.Invoke(operation, ex);
            }
        });
    }

    private static void ObserveCompleted(Task task, string operation)
    {
        if (task.IsFaulted && task.Exception is { } agg)
        {
            var inner = agg.Flatten().InnerException ?? agg;
            if (inner is not OutOfMemoryException)
            {
                Breadcrumb(operation + ":" + inner.GetType().Name);
                OnFault?.Invoke(operation, inner);
            }
        }
    }
}
