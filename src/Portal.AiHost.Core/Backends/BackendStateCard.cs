namespace Portal.AiHost.Core.Backends;

/// <summary>The one fixing action a backend card offers in its current state.</summary>
public enum BackendFix
{
    /// <summary>Nothing to fix: the backend works.</summary>
    None,

    /// <summary>Turn the backend on in settings.</summary>
    TurnOn,

    /// <summary>Open the official install page.</summary>
    OpenInstallPage,

    /// <summary>Look again, once the user has started the app.</summary>
    CheckAgain,

    /// <summary>Change the saved address or folder.</summary>
    ChangeAddress,

    /// <summary>Open the app's own web page (sign in, add a model).</summary>
    OpenAppPage,
}

/// <summary>
/// What a status screen shows for one backend: one honest status line naming the real cause, one primary action, and
/// whether each control works right now. <see cref="FixHelp"/> is the hover text (and automation help text); nothing is
/// shown as a line under the button.
/// </summary>
public sealed record BackendStateCard(
    string State,
    string StatusLine,
    BackendFix Fix,
    string FixLabel,
    string FixHelp,
    bool CanUse);
