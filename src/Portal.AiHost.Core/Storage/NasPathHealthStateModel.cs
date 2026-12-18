namespace Portal.AiHost.Core.Storage;

/// <summary>Explicit health states for the NAS path-mapping UI.</summary>
public enum NasPathHealthState
{
    NotConfigured,
    InvalidMapping,
    ShareUnreachable,
    RemoteMountUnreachable,
    ReadOnlyWarning,
    Healthy,
}

/// <summary>Single primary action that fixes or verifies the current NAS mapping state.</summary>
public enum NasPathPrimaryAction
{
    None,
    AddMapping,
    FixMapping,
    RetryCheck,
    TestMapping,
}

/// <summary>Inputs used to evaluate <see cref="NasPathHealthStateModel"/>.</summary>
public sealed record NasPathHealthSnapshot(
    int MappingCount,
    bool HasInvalidMapping,
    string? ValidationError,
    bool WindowsShareReachable,
    bool RemoteMountReachable,
    bool IsReadOnlyShare);

/// <summary>
/// Explicit, unit-tested health state model for NAS path-reference mappings.
/// Every state exposes one honest status line naming the real cause, one primary action with a short 1-3 word label,
/// and disabled-reason tooltips for controls that cannot run in the current state.
/// </summary>
public sealed record NasPathHealthViewState(
    NasPathHealthState State,
    string StatusLine,
    NasPathPrimaryAction PrimaryAction,
    string PrimaryActionLabel,
    string PrimaryActionTooltip,
    bool CanUsePathReference,
    bool CanAddMapping,
    bool CanTestMapping,
    bool CanRemoveMapping,
    string? TestDisabledReason,
    string? RemoveDisabledReason);

public static class NasPathHealthStateModel
{
    public static NasPathHealthViewState Evaluate(NasPathHealthSnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s);

        if (s.MappingCount <= 0)
        {
            return new NasPathHealthViewState(
                NasPathHealthState.NotConfigured,
                "No NAS path mappings are configured yet.",
                NasPathPrimaryAction.AddMapping,
                "Add mapping",
                "Map a Windows share to a remote NAS mount so large media is referenced without copying.",
                CanUsePathReference: false,
                CanAddMapping: true,
                CanTestMapping: false,
                CanRemoveMapping: false,
                TestDisabledReason: "Add a NAS path mapping before testing.",
                RemoveDisabledReason: "No NAS path mappings to remove.");
        }

        if (s.HasInvalidMapping)
        {
            var detail = string.IsNullOrWhiteSpace(s.ValidationError)
                ? "One or more NAS path mappings have invalid paths."
                : $"Invalid NAS path mapping: {s.ValidationError}";
            return new NasPathHealthViewState(
                NasPathHealthState.InvalidMapping,
                detail,
                NasPathPrimaryAction.FixMapping,
                "Fix mapping",
                "Correct the Windows share or remote mount path format.",
                CanUsePathReference: false,
                CanAddMapping: true,
                CanTestMapping: false,
                CanRemoveMapping: true,
                TestDisabledReason: "Fix invalid mapping paths before testing.",
                RemoveDisabledReason: null);
        }

        if (!s.WindowsShareReachable)
        {
            return new NasPathHealthViewState(
                NasPathHealthState.ShareUnreachable,
                "Windows NAS share is currently unreachable.",
                NasPathPrimaryAction.RetryCheck,
                "Retry check",
                "Check whether the Windows network share is online and accessible.",
                CanUsePathReference: false,
                CanAddMapping: true,
                CanTestMapping: true,
                CanRemoveMapping: true,
                TestDisabledReason: null,
                RemoveDisabledReason: null);
        }

        if (!s.RemoteMountReachable)
        {
            return new NasPathHealthViewState(
                NasPathHealthState.RemoteMountUnreachable,
                "Remote server cannot reach the mapped NAS mount.",
                NasPathPrimaryAction.RetryCheck,
                "Retry check",
                "Verify the remote mount point is mounted on the media server.",
                CanUsePathReference: false,
                CanAddMapping: true,
                CanTestMapping: true,
                CanRemoveMapping: true,
                TestDisabledReason: null,
                RemoveDisabledReason: null);
        }

        if (s.IsReadOnlyShare)
        {
            return new NasPathHealthViewState(
                NasPathHealthState.ReadOnlyWarning,
                "NAS share is read-only; source media is referenced in place and outputs stay local.",
                NasPathPrimaryAction.TestMapping,
                "Test mapping",
                "Verify path translation between Windows and the remote mount.",
                CanUsePathReference: true,
                CanAddMapping: true,
                CanTestMapping: true,
                CanRemoveMapping: true,
                TestDisabledReason: null,
                RemoveDisabledReason: null);
        }

        return new NasPathHealthViewState(
            NasPathHealthState.Healthy,
            $"NAS path-reference mode is active ({s.MappingCount} mapping(s) verified).",
            NasPathPrimaryAction.TestMapping,
            "Test mapping",
            "Verify path translation between Windows and the remote mount.",
            CanUsePathReference: true,
            CanAddMapping: true,
            CanTestMapping: true,
            CanRemoveMapping: true,
            TestDisabledReason: null,
            RemoveDisabledReason: null);
    }
}
