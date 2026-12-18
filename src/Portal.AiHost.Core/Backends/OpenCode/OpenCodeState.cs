namespace Portal.AiHost.Core.Backends.OpenCode;

/// <summary>What one look at OpenCode found.</summary>
public enum OpenCodeProbeOutcome
{
    NotChecked,

    /// <summary>OpenCode's server answered the way OpenCode does.</summary>
    Answered,

    /// <summary>Nothing answers on the address.</summary>
    NoAnswer,

    /// <summary>Something answers, but it is not OpenCode.</summary>
    WrongApp,

    /// <summary>The saved address is not a valid loopback or LAN address.</summary>
    BadAddress,
}

/// <summary>Everything the status line is built from. Pure data, so every state is unit-tested.</summary>
public sealed record OpenCodeFacts(bool Enabled, bool Installed, bool ProjectsFolderSet, OpenCodeProbeOutcome Outcome);

public static class OpenCodeStates
{
    public const string Disabled = "disabled";
    public const string NotInstalled = "not_installed";
    public const string BadAddress = "bad_address";
    public const string NoProjectsFolder = "no_projects_folder";
    public const string NotChecked = "not_checked";
    public const string NotRunning = "not_running";
    public const string WrongApp = "wrong_app";
    public const string Ready = "ready";
}

/// <summary>Maps the facts to the card. A job can only start in the ready state.</summary>
public static class OpenCodeStateModel
{
    public static BackendStateCard Evaluate(OpenCodeFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (!facts.Enabled)
        {
            return new(OpenCodeStates.Disabled, "OpenCode jobs are turned off.", BackendFix.TurnOn, "Turn on",
                "Turn on OpenCode so coding jobs can be handed to it. Each job still asks for your approval.", false);
        }

        if (facts.Outcome == OpenCodeProbeOutcome.BadAddress)
        {
            return new(OpenCodeStates.BadAddress, "The saved OpenCode address is not valid.", BackendFix.ChangeAddress, "Change address",
                "Use an address on this PC or your local network, for example http://127.0.0.1:4096.", false);
        }

        if (!facts.Installed && facts.Outcome != OpenCodeProbeOutcome.Answered)
        {
            return new(OpenCodeStates.NotInstalled, "OpenCode is not installed on this PC.", BackendFix.OpenInstallPage, "Get OpenCode",
                "Opens the OpenCode install page. Install it, then check again.", false);
        }

        if (!facts.ProjectsFolderSet)
        {
            return new(OpenCodeStates.NoProjectsFolder, "No folder is set for OpenCode job copies.", BackendFix.ChangeAddress, "Choose folder",
                "Choose an empty folder the host may fill with copies of your projects. Your originals are never changed.", false);
        }

        return facts.Outcome switch
        {
            OpenCodeProbeOutcome.NoAnswer => new(OpenCodeStates.NotRunning, "OpenCode is installed but its server is not running.",
                BackendFix.CheckAgain, "Check again", "Start the OpenCode server in a terminal, then check again.", false),
            OpenCodeProbeOutcome.WrongApp => new(OpenCodeStates.WrongApp, "Another app answers on that address, not OpenCode.",
                BackendFix.ChangeAddress, "Change address", "Enter the address the OpenCode server prints when it starts.", false),
            OpenCodeProbeOutcome.Answered => new(OpenCodeStates.Ready, "OpenCode is ready. Each job runs on a copy and asks for approval first.",
                BackendFix.None, "", "", true),
            _ => new(OpenCodeStates.NotChecked, "OpenCode has not been checked yet.", BackendFix.CheckAgain, "Check now",
                "Look for the OpenCode server on the saved address.", false),
        };
    }
}
