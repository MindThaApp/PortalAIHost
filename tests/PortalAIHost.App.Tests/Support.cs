using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

internal sealed class InlineDispatcher : IUiDispatcher
{
    public void Post(Action action) => action();
}

/// <summary>Returns the key plus its arguments, so tests can check which text was chosen.</summary>
internal sealed class KeyStrings : IStrings
{
    public string Get(string key) => key;
    public string Format(string key, params object[] args) => args.Length == 0 ? key : key + ":" + string.Join("|", args);
}

internal sealed class ScriptedDialogs : IDialogService
{
    public bool Answer { get; set; }
    public int Asked { get; private set; }

    /// <summary>When filled, each question takes the next answer; after that <see cref="Answer"/> applies.</summary>
    public Queue<bool> Script { get; } = new();

    public List<string> ConfirmTexts { get; } = new();
    public List<string> Bodies { get; } = new();
    public List<bool> DefaultConfirms { get; } = new();

    public Task<bool> ConfirmAsync(string title, string body, string confirmText, string cancelText) =>
        ConfirmAsync(title, body, confirmText, cancelText, defaultConfirm: false);

    public Task<bool> ConfirmAsync(string title, string body, string confirmText, string cancelText, bool defaultConfirm)
    {
        Asked++;
        ConfirmTexts.Add(confirmText);
        Bodies.Add(body);
        DefaultConfirms.Add(defaultConfirm);
        return Task.FromResult(Script.Count > 0 ? Script.Dequeue() : Answer);
    }
}

internal sealed class MemoryState : IAppState
{
    private readonly Dictionary<string, ModelProfileTier> _profiles = new(StringComparer.Ordinal);
    public bool FirstRunDone { get; private set; }
    public void MarkFirstRunDone() => FirstRunDone = true;
    public AppearancePrefs Appearance { get; private set; } = AppearancePrefs.Default;
    public void SaveAppearance(AppearancePrefs prefs) => Appearance = prefs;
    public string? LastSeenVersion { get; private set; }
    public void MarkVersionSeen(string version) => LastSeenVersion = version;
    public bool SendCrashReports { get; private set; } = true;
    public bool CrashReportsReadFailed { get; private set; }
    public void SimulateCrashReportsReadFailed()
    {
        SendCrashReports = false;
        CrashReportsReadFailed = true;
    }
    public void SaveSendCrashReports(bool on)
    {
        SendCrashReports = on;
        CrashReportsReadFailed = false;
    }
    public IReadOnlyDictionary<string, ModelProfileTier> ModelProfiles => _profiles;
    public event Action? ModelProfilesChanged;
    public void SaveModelProfile(string capability, ModelProfileTier tier)
    {
        _profiles[Services.ModelProfiles.NormalizeCapability(capability)] = tier;
        ModelProfilesChanged?.Invoke();
    }
}

internal sealed class RecordingAppearance : IAppearanceApplier
{
    public List<AppearancePrefs> Applied { get; } = new();
    public void Apply(AppearancePrefs prefs) => Applied.Add(prefs);
}

internal sealed class Rig : IDisposable
{
    public Rig(FakeScenario scenario, bool launcherSucceeds = false)
    {
        Host = new FakeHostControl(scenario, autoTick: false);
        Launcher = new FakeHostLauncher(Host, launcherSucceeds);
        State = new MemoryState();
        Shell = new ShellViewModel(Host, Launcher, new InlineDispatcher(), Strings, State);
    }

    public FakeHostControl Host { get; }
    public FakeHostLauncher Launcher { get; }
    public MemoryState State { get; }
    public ShellViewModel Shell { get; }
    public KeyStrings Strings { get; } = new();
    public InlineDispatcher Ui { get; } = new();
    public ScriptedDialogs Dialogs { get; } = new();

    public void Dispose()
    {
        Shell.Dispose();
        Host.Dispose();
    }
}
