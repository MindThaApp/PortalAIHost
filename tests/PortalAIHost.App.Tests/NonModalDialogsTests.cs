using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class NonModalDialogsTests
{
    private static string AppDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "PortalAIHost.App");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("PortalAIHost.App folder not found above test output.");
    }

    [Fact]
    public void Only_the_three_KEEP_ContentDialogs_remain_in_PortalAIHost_App()
    {
        var appDir = AppDir();
        var files = Directory.EnumerateFiles(appDir, "*.*", SearchOption.AllDirectories)
            .Where(p => (p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
                        && !p.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase)
                        && !p.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var instantiations = new List<string>();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            var rel = Path.GetRelativePath(appDir, file).Replace('\\', '/');
            var count = Regex.Matches(text, @"\bnew\s+ContentDialog\b|<ContentDialog\b").Count;
            for (var i = 0; i < count; i++)
            {
                instantiations.Add(rel);
            }
        }

        // Exactly 3 KEEP ContentDialogs in AppServices.cs; 0 CONVERT dialogs. The third is the cloud-render confirmation: it
        // charges the owner's money, so it must stay a blocking, modal yes/no that nothing else can answer (the owner's explicit
        // confirmation is the one thing that releases the spend; a non-modal toast could be missed or dismissed by other UI).
        Assert.Equal(3, instantiations.Count);
        Assert.All(instantiations, rel => Assert.Equal("Services/AppServices.cs", rel));
    }

    [Fact]
    public void Dialog_services_never_use_blocking_Thread_Sleep_for_clipboard()
    {
        var appDir = AppDir();
        foreach (var rel in new[]
        {
            "Services/AppServices.cs",
            "Services/SafeClipboard.cs",
            "Services/SafeClipboardPolicy.cs",
            "Services/WinUiDialogService.Client.cs",
            "Services/WinUiDialogService.NonModal.cs",
            "Services/WinUiDialogService.Tools.cs",
            "Services/WinUiDialogService.WorksWith.cs",
        })
        {
            var text = File.ReadAllText(Path.Combine(appDir, rel));
            Assert.DoesNotContain("Thread.Sleep", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task SerializedDialogGate_queues_callers_and_never_overlaps()
    {
        using var gate = new SerializedDialogGate();
        var active = 0;
        var maxActive = 0;
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var t1 = gate.RunAsync(
            () => true,
            async () =>
            {
                var now = Interlocked.Increment(ref active);
                maxActive = Math.Max(maxActive, now);
                firstEntered.TrySetResult();
                await releaseFirst.Task;
                Interlocked.Decrement(ref active);
                return true;
            },
            fallback: false);

        await firstEntered.Task;

        var secondStarted = false;
        var t2 = gate.RunAsync(
            () => true,
            () =>
            {
                secondStarted = true;
                var now = Interlocked.Increment(ref active);
                maxActive = Math.Max(maxActive, now);
                Interlocked.Decrement(ref active);
                return Task.FromResult(true);
            },
            fallback: false);

        await Task.Delay(40);
        Assert.False(secondStarted);

        releaseFirst.TrySetResult();
        Assert.True(await t1);
        Assert.True(await t2);
        Assert.True(secondStarted);
        Assert.Equal(1, maxActive);
    }

    [Fact]
    public async Task SerializedDialogGate_validates_live_root_before_and_after_queuing_and_contains_exceptions()
    {
        using var gate = new SerializedDialogGate();

        // Pre-wait invalid root returns fallback without invoking showAsync.
        var invoked = false;
        var deadBefore = await gate.RunAsync(() => false, () => { invoked = true; return Task.FromResult(true); }, fallback: false);
        Assert.False(deadBefore);
        Assert.False(invoked);

        // Post-wait root becoming invalid while queued returns fallback without invoking showAsync.
        var live = true;
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var t1 = gate.RunAsync(() => live, async () =>
        {
            firstEntered.TrySetResult();
            await releaseFirst.Task;
            return "ok";
        }, fallback: "none");

        await firstEntered.Task;
        var queuedCalled = false;
        var t2 = gate.RunAsync(() => live, () => { queuedCalled = true; return Task.FromResult("ok2"); }, fallback: "none");
        live = false;
        releaseFirst.TrySetResult();

        Assert.Equal("ok", await t1);
        Assert.Equal("none", await t2);
        Assert.False(queuedCalled);

        // Exception inside showAsync returns fallback and releases the gate for later dialogs.
        live = true;
        var failed = await gate.RunAsync<bool?>(() => live, () => throw new COMException("detached", unchecked((int)0x80004005)), fallback: null);
        Assert.Null(failed);

        var recovered = await gate.RunAsync(() => live, () => Task.FromResult(true), fallback: false);
        Assert.True(recovered);
    }

    [Fact]
    public async Task SafeClipboardPolicy_retries_non_blocking_and_handles_busy_errors()
    {
        var attempts = 0;
        var delays = new List<int>();
        var ok = await SafeClipboardPolicy.RunWithRetryAsync(
            () =>
            {
                attempts++;
                if (attempts < 3) throw new COMException("CLIPBRD_E_CANT_OPEN");
                return true;
            },
            maxAttempts: 3,
            retryDelayMs: 40,
            delay: ms =>
            {
                delays.Add(ms);
                return Task.CompletedTask;
            });

        Assert.True(ok);
        Assert.Equal(3, attempts);
        Assert.Equal([40, 40], delays);

        var fail = await SafeClipboardPolicy.RunWithRetryAsync(
            () => throw new UnauthorizedAccessException("denied"),
            maxAttempts: 2,
            retryDelayMs: 25,
            delay: _ => Task.CompletedTask);
        Assert.False(fail);

        var readNull = await SafeClipboardPolicy.ReadSafelyAsync<string>(
            () => throw new InvalidOperationException("busy"),
            maxAttempts: 2,
            retryDelayMs: 10,
            delay: _ => Task.CompletedTask);
        Assert.Null(readNull);
    }

    [Fact]
    public async Task Client_fallback_prompt_raises_once_and_persists_local_or_none_choice()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        rig.Host.ClientMode = true;
        rig.Host.SavedPairing = true;
        rig.Host.ClientLinkState = "unreachable";
        rig.Host.FallbackPromptPending = true;

        var raised = 0;
        rig.Shell.ClientLink.FallbackPromptRequested += () => raised++;
        await rig.Shell.ClientLink.RefreshAsync();

        Assert.Equal(1, raised);
        await rig.Shell.ClientLink.AnswerFallbackPromptAsync(useLaptopModel: true);
        Assert.Contains("promptshown", rig.Host.ClientCalls);
        Assert.Equal(ClientFallbackModes.Local, rig.Host.ClientFallbackValue);
    }
}
