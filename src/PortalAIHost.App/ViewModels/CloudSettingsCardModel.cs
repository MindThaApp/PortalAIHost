using System.Globalization;
using Portal.AiHost.Core.Cloud;
using Portal.AiHost.Core.CloudSettings;

namespace PortalAIHost.App.ViewModels;

/// <summary>Short texts the card model adds to the host's own sentences. The window passes localized ones.</summary>
public sealed record CloudCardTexts(
    string KeySaved,
    string NoKeySaved,
    string TypeKeyFirst,
    string NoKeyToClear,
    string NothingToSave,
    string BadEndpoint,
    string BadAmount)
{
    public static CloudCardTexts English { get; } = new(
        "Key saved",
        "No key saved",
        "Type the key first.",
        "No key is saved.",
        "Nothing has changed.",
        "Use letters, digits, dashes and underscores only.",
        "Use 0.01 or more, and 30 to 3600 seconds.");
}

/// <summary>What the user has typed into the card but not saved yet. The key itself is never held, only whether the box has text.</summary>
public sealed record CloudCardDraft(bool KeyHasText, string Endpoint, string MaxJob, string MaxDay, string Idle, string MaxMonth = "10")
{
    /// <summary>A draft that equals what is saved, so nothing is pending.</summary>
    public static CloudCardDraft Of(CloudSettingsAnswer a) => new(false, a.EndpointId, Money(a.MaxJobUsd), Money(a.MaxDayUsd),
        a.IdleCancelSeconds.ToString(CultureInfo.InvariantCulture), Money(a.MonthlyCapUsd));

    public static string Money(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>
/// What the "Cloud rendering" card binds to, worked out from the state model's view and the saved values. A plain class:
/// no window types, so every state is unit tested. A control that cannot work now is off and carries its reason (the tooltip).
/// </summary>
public sealed class CloudSettingsCardModel
{
    /// <summary>Null while the host gave no answer (not running, or still loading).</summary>
    public CloudBackendState? State { get; private init; }

    public string StatusLine { get; private init; } = "";
    public CloudPrimaryAction PrimaryAction { get; private init; }
    public string PrimaryLabel { get; private init; } = "";
    public bool ShowPrimary => PrimaryAction != CloudPrimaryAction.None;

    public bool SwitchOn { get; private init; }
    public bool SwitchEnabled { get; private init; }
    public string? SwitchReason { get; private init; }

    public string KeyStatusText { get; private init; } = "";
    public bool KeyBoxEnabled { get; private init; }
    public string? KeyReason { get; private init; }
    public bool CanSaveKey { get; private init; }
    public string? SaveKeyReason { get; private init; }
    public bool CanClearKey { get; private init; }
    public string? ClearKeyReason { get; private init; }

    public string EndpointId { get; private init; } = "";
    public bool EndpointBoxEnabled { get; private init; }
    public string? EndpointReason { get; private init; }
    public bool CanSaveEndpoint { get; private init; }
    public string? SaveEndpointReason { get; private init; }

    public string MaxJobText { get; private init; } = "";
    public string MaxDayText { get; private init; } = "";
    public string MaxMonthText { get; private init; } = "";
    public bool MaxMonthEnabled { get; private init; }
    public string IdleText { get; private init; } = "";
    public bool CapsEnabled { get; private init; }
    public string? CapsReason { get; private init; }
    public bool CanSaveCaps { get; private init; }
    public string? SaveCapsReason { get; private init; }

    public bool CanTest { get; private init; }
    public string? TestReason { get; private init; }

    /// <summary>Works out the card for one answer of the host and the draft typed so far.</summary>
    public static CloudSettingsCardModel From(CloudSettingsAnswer answer, CloudCardDraft draft, CloudCardTexts? texts = null)
    {
        texts ??= CloudCardTexts.English;
        var v = answer.View;

        var keyBox = v.KeyBox.Enabled;
        var endpointBox = v.EndpointBox.Enabled;
        var caps = v.CapBoxes.Enabled;
        var monthBoxOn = caps && v.State != CloudBackendState.LedgerUnavailable;

        var saveKeyReason = !keyBox ? v.KeyBox.DisabledReason : draft.KeyHasText ? null : texts.TypeKeyFirst;
        var clearKeyReason = !keyBox ? v.KeyBox.DisabledReason : answer.HasKey ? null : texts.NoKeyToClear;

        string? saveEndpointReason = null;
        if (!endpointBox)
        {
            saveEndpointReason = v.EndpointBox.DisabledReason;
        }
        else if (!IsValidEndpoint(draft.Endpoint))
        {
            saveEndpointReason = texts.BadEndpoint;
        }
        else if (string.Equals(draft.Endpoint.Trim(), answer.EndpointId, StringComparison.Ordinal))
        {
            saveEndpointReason = texts.NothingToSave;
        }

        string? saveCapsReason = null;
        if (!caps)
        {
            saveCapsReason = v.CapBoxes.DisabledReason;
        }
        else if (!TryAmount(draft.MaxJob, 1000, out var job) || !TryAmount(draft.MaxDay, 10000, out var day) || !TryIdle(draft.Idle, out var idle)
                 || !TryAmount(draft.MaxMonth, 1_000_000, out var month))
        {
            saveCapsReason = texts.BadAmount;
        }
        else if (!monthBoxOn && !SameMoney(month, answer.MonthlyCapUsd))
        {
            saveCapsReason = v.StatusLine; // the shared monthly cap cannot be saved while the spend record is unusable: the one honest line
        }
        else if (Same(job, answer.MaxJobUsd) && Same(day, answer.MaxDayUsd) && idle == answer.IdleCancelSeconds && SameMoney(month, answer.MonthlyCapUsd))
        {
            saveCapsReason = texts.NothingToSave;
        }

        return new CloudSettingsCardModel
        {
            State = v.State,
            StatusLine = v.StatusLine,
            PrimaryAction = v.PrimaryAction,
            PrimaryLabel = v.PrimaryLabel,
            SwitchOn = answer.Enabled,
            SwitchEnabled = v.EnableSwitch.Enabled,
            SwitchReason = v.EnableSwitch.Enabled ? null : v.EnableSwitch.DisabledReason,
            KeyStatusText = answer.HasKey ? texts.KeySaved : texts.NoKeySaved,
            KeyBoxEnabled = keyBox,
            KeyReason = keyBox ? null : v.KeyBox.DisabledReason,
            CanSaveKey = saveKeyReason is null,
            SaveKeyReason = saveKeyReason,
            CanClearKey = clearKeyReason is null,
            ClearKeyReason = clearKeyReason,
            EndpointId = answer.EndpointId,
            EndpointBoxEnabled = endpointBox,
            EndpointReason = endpointBox ? null : v.EndpointBox.DisabledReason,
            CanSaveEndpoint = saveEndpointReason is null,
            SaveEndpointReason = saveEndpointReason,
            MaxJobText = CloudCardDraft.Money(answer.MaxJobUsd),
            MaxDayText = CloudCardDraft.Money(answer.MaxDayUsd),
            MaxMonthText = CloudCardDraft.Money(answer.MonthlyCapUsd),
            MaxMonthEnabled = monthBoxOn,
            IdleText = answer.IdleCancelSeconds.ToString(CultureInfo.InvariantCulture),
            CapsEnabled = caps,
            CapsReason = caps ? null : v.CapBoxes.DisabledReason,
            CanSaveCaps = saveCapsReason is null,
            SaveCapsReason = saveCapsReason,
            CanTest = v.TestButton.Enabled,
            TestReason = v.TestButton.Enabled ? null : v.TestButton.DisabledReason,
        };
    }

    /// <summary>The card while the host has not answered: every control is off, with the one honest reason.</summary>
    public static CloudSettingsCardModel NoAnswer(string line, CloudCardTexts? texts = null)
    {
        texts ??= CloudCardTexts.English;
        return new CloudSettingsCardModel
        {
            State = null,
            StatusLine = line,
            PrimaryAction = CloudPrimaryAction.None,
            PrimaryLabel = "",
            SwitchReason = line,
            KeyStatusText = texts.NoKeySaved,
            KeyReason = line,
            SaveKeyReason = line,
            ClearKeyReason = line,
            EndpointReason = line,
            SaveEndpointReason = line,
            MaxJobText = CloudCardDraft.Money(CloudRenderSettings.DefaultMaxJobUsd),
            MaxDayText = CloudCardDraft.Money(CloudRenderSettings.DefaultMaxDayUsd),
            MaxMonthText = CloudCardDraft.Money(10),
            IdleText = CloudRenderSettings.DefaultIdleCancelSeconds.ToString(CultureInfo.InvariantCulture),
            CapsReason = line,
            SaveCapsReason = line,
            TestReason = line,
        };
    }

    public static bool IsValidEndpoint(string? text)
    {
        var t = (text ?? "").Trim();
        return t.Length <= 64 && t.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    }

    public static bool TryAmount(string? text, double max, out double value)
    {
        value = 0;
        var t = (text ?? "").Trim().Replace(',', '.');
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value) && value >= 0.01 && value <= max;
    }

    public static bool TryIdle(string? text, out int value) =>
        int.TryParse((text ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value) && value is >= 30 and <= 3600;

    /// <summary>Amounts the box shows with two decimals: a cap of 7.505 shown as 7.51 is not an edit.</summary>
    public static bool SameMoney(double typed, double stored) =>
        Math.Abs(typed - double.Parse(CloudCardDraft.Money(stored), CultureInfo.InvariantCulture)) < 0.005; // compared with what the box shows: a one-cent edit is an edit

    private static bool Same(double a, double b) => Math.Abs(a - b) < 0.0001;
}
