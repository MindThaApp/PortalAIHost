namespace Portal.AiHost.Core.Backends.SwarmUi;

/// <summary>What one look at SwarmUI's address found.</summary>
public enum SwarmUiProbeOutcome
{
    /// <summary>Not looked at yet.</summary>
    NotChecked,

    /// <summary>SwarmUI answered the session call with a session id.</summary>
    Answered,

    /// <summary>Nothing answered on the address (connection refused or timed out).</summary>
    NoAnswer,

    /// <summary>Something answered, but not the way SwarmUI does (another app on that port, an error page).</summary>
    WrongApp,

    /// <summary>It answered 401 or 403: access needs a sign-in on SwarmUI's own page.</summary>
    AccessRefused,

    /// <summary>It answered like SwarmUI, but the model list could not be read.</summary>
    ModelListFailed,

    /// <summary>The saved address is not a valid loopback or LAN address.</summary>
    BadAddress,
}

/// <summary>Whether SwarmUI's install folder (set by the user, optional) holds SwarmUI.</summary>
public enum SwarmUiInstall
{
    /// <summary>No folder was set, or the address is another PC: nothing to check.</summary>
    Unknown,
    Found,
    Missing,
}

/// <summary>Everything the status line is built from. Pure data, so every state is unit-tested.</summary>
public sealed record SwarmUiFacts(bool Enabled, SwarmUiInstall Install, SwarmUiProbeOutcome Outcome, int ModelCount);

/// <summary>The states SwarmUI can be shown in.</summary>
public static class SwarmUiStates
{
    public const string Disabled = "disabled";
    public const string NotInstalled = "not_installed";
    public const string NotChecked = "not_checked";
    public const string NotRunning = "not_running";
    public const string WrongApp = "wrong_app";
    public const string AccessRefused = "access_refused";
    public const string BadAddress = "bad_address";
    public const string ModelListFailed = "model_list_failed";
    public const string NoModels = "no_models";
    public const string Ready = "ready";
}

/// <summary>Maps the facts to the card: one status line, one fix, and whether generating works now.</summary>
public static class SwarmUiStateModel
{
    public static BackendStateCard Evaluate(SwarmUiFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (!facts.Enabled)
        {
            return new(SwarmUiStates.Disabled, "SwarmUI is turned off.", BackendFix.TurnOn, "Turn on",
                "Turn SwarmUI on so the host can send it image jobs.", false);
        }

        if (facts.Outcome == SwarmUiProbeOutcome.BadAddress)
        {
            return new(SwarmUiStates.BadAddress, "The saved SwarmUI address is not valid.", BackendFix.ChangeAddress, "Change address",
                "Use http://127.0.0.1:7801 or an address on your local network.", false);
        }

        if (facts.Outcome == SwarmUiProbeOutcome.NoAnswer && facts.Install == SwarmUiInstall.Missing)
        {
            return new(SwarmUiStates.NotInstalled, "SwarmUI was not found in the folder you chose.", BackendFix.OpenInstallPage, "Get SwarmUI",
                "Opens the SwarmUI download page. Install it, then check again. You can also choose a different folder.", false);
        }

        return facts.Outcome switch
        {
            SwarmUiProbeOutcome.NoAnswer => new(SwarmUiStates.NotRunning, "SwarmUI is not running: nothing answers on its address.",
                BackendFix.CheckAgain, "Check again", "Start SwarmUI on this PC, wait until its page loads, then check again.", false),
            SwarmUiProbeOutcome.WrongApp => new(SwarmUiStates.WrongApp, "Another app answers on that address, not SwarmUI.",
                BackendFix.ChangeAddress, "Change address", "Enter the address SwarmUI shows when it starts (usually port 7801).", false),
            SwarmUiProbeOutcome.AccessRefused => new(SwarmUiStates.AccessRefused, "SwarmUI refused access: it asks for a sign-in.",
                BackendFix.OpenAppPage, "Open SwarmUI", "Opens SwarmUI's own page so you can sign in or change its access settings.", false),
            SwarmUiProbeOutcome.ModelListFailed => new(SwarmUiStates.ModelListFailed, "SwarmUI is running but its model list could not be read.",
                BackendFix.CheckAgain, "Check again", "Look again. If it keeps failing, open SwarmUI and check that it finished loading.", false),
            SwarmUiProbeOutcome.Answered when facts.ModelCount <= 0 => new(SwarmUiStates.NoModels, "SwarmUI is running but has no image models.",
                BackendFix.OpenAppPage, "Open SwarmUI", "Opens SwarmUI's own page where you can add a model, then check again.", false),
            SwarmUiProbeOutcome.Answered => new(SwarmUiStates.Ready,
                facts.ModelCount == 1 ? "SwarmUI is ready with 1 image model." : $"SwarmUI is ready with {facts.ModelCount} image models.",
                BackendFix.None, "", "", true),
            _ => new(SwarmUiStates.NotChecked, "SwarmUI has not been checked yet.", BackendFix.CheckAgain, "Check now",
                "Look for SwarmUI on the saved address.", false),
        };
    }
}
