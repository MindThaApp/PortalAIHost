namespace Portal.AiHost.Core.Settings;

/// <summary>Result of evaluating a control selection or value change against the saved setting.</summary>
public readonly record struct SelectionChangeDecision<T>(bool ShouldWrite, T ValueToWrite);

/// <summary>Result of mapping a saved custom or known string value to a choice list.</summary>
public readonly record struct CustomChoiceResolution(int SelectedIndex, bool AddedCustom);

/// <summary>
/// Pure selection-change and custom-value preservation rules for settings controls.
/// </summary>
public static class SettingsSelectionPolicy
{
    /// <summary>Maps a saved enum index to a combo selection index, returning -1 for unmapped/custom values.</summary>
    public static int MapEnumIndexToDisplay(int rawSavedValue, int maxInclusiveIndex) =>
        rawSavedValue >= 0 && rawSavedValue <= maxInclusiveIndex ? rawSavedValue : -1;

    /// <summary>Decides whether a single appearance combo index change should persist.</summary>
    public static SelectionChangeDecision<int> DecideAppearanceIndexChange(
        bool isReady,
        int chosenIndex,
        int maxInclusiveIndex,
        int savedValue)
    {
        if (!isReady || chosenIndex < 0 || chosenIndex > maxInclusiveIndex || chosenIndex == savedValue)
        {
            return new(false, savedValue);
        }

        return new(true, chosenIndex);
    }

    /// <summary>Decides whether a performance preset selection change should apply preset limits and persist.</summary>
    public static SelectionChangeDecision<string> DecidePerformancePresetChange(
        bool isReady,
        string? savedPreset,
        int chosenIndex,
        IReadOnlyList<string> presetNames)
    {
        var current = savedPreset ?? "";
        if (!isReady || chosenIndex < 0 || chosenIndex >= presetNames.Count)
        {
            return new(false, current);
        }

        var chosen = presetNames[chosenIndex];
        if (string.Equals(chosen, current, StringComparison.OrdinalIgnoreCase))
        {
            return new(false, current);
        }

        return new(true, chosen);
    }

    /// <summary>Decides whether a string-backed combo selection change should persist without snapping custom values.</summary>
    public static SelectionChangeDecision<string> DecideStringChoiceChange(
        bool isReady,
        string? savedValue,
        string defaultValue,
        int chosenIndex,
        IReadOnlyList<string> choiceValues,
        StringComparison comparison = StringComparison.OrdinalIgnoreCase)
    {
        var current = string.IsNullOrEmpty(savedValue) ? defaultValue : savedValue;
        if (!isReady || chosenIndex < 0 || chosenIndex >= choiceValues.Count)
        {
            return new(false, current);
        }

        var chosen = choiceValues[chosenIndex];
        if (string.Equals(chosen, current, comparison))
        {
            return new(false, current);
        }

        return new(true, chosen);
    }

    /// <summary>Decides whether a nullable-int combo selection change (such as context or parallel slots) should persist.</summary>
    public static SelectionChangeDecision<int?> DecideNullableIntChoiceChange(
        bool isReady,
        int? savedValue,
        int chosenIndex,
        IReadOnlyList<int?> choiceValues)
    {
        if (!isReady || chosenIndex < 0 || chosenIndex >= choiceValues.Count)
        {
            return new(false, savedValue);
        }

        var chosen = choiceValues[chosenIndex];
        if (chosen == savedValue)
        {
            return new(false, savedValue);
        }

        return new(true, chosen);
    }

    /// <summary>Finds or appends a saved custom nullable-int value so it is shown as custom instead of snapping to Auto.</summary>
    public static CustomChoiceResolution ResolveNullableIntChoiceIndex(
        int? savedValue,
        IList<int?> choices)
    {
        var idx = choices.IndexOf(savedValue);
        if (idx >= 0)
        {
            return new(idx, false);
        }

        if (savedValue is not null)
        {
            choices.Add(savedValue);
            return new(choices.Count - 1, true);
        }

        return new(-1, false);
    }

    /// <summary>Decides whether a bounded integer combo selection (such as batch overnight hours) should persist.</summary>
    public static SelectionChangeDecision<int> DecideBoundedIntChange(
        bool isReady,
        int savedValue,
        int chosenValue,
        int minInclusive,
        int maxInclusive)
    {
        if (!isReady || chosenValue < minInclusive || chosenValue > maxInclusive || chosenValue == savedValue)
        {
            return new(false, savedValue);
        }

        return new(true, chosenValue);
    }

    /// <summary>Decides whether a finite floating-point slider/box change alters the normalized setting.</summary>
    public static SelectionChangeDecision<long> DecideFiniteLongChange(
        bool isReady,
        long savedNormalizedValue,
        double chosenValue,
        Func<double, long> normalize)
    {
        if (!isReady || !double.IsFinite(chosenValue))
        {
            return new(false, savedNormalizedValue);
        }

        var next = normalize(chosenValue);
        if (next == savedNormalizedValue)
        {
            return new(false, savedNormalizedValue);
        }

        return new(true, next);
    }

    /// <summary>Decides whether a toggle/checkbox boolean change differs from the saved value.</summary>
    public static SelectionChangeDecision<bool> DecideBoolChange(
        bool isReady,
        bool savedValue,
        bool chosenValue)
    {
        if (!isReady || chosenValue == savedValue)
        {
            return new(false, savedValue);
        }

        return new(true, chosenValue);
    }

    /// <summary>Decides whether a llama-server draft model selection change should persist.</summary>
    public static SelectionChangeDecision<string?> DecideLlamaDraftModelChange(
        bool isReady,
        string? savedDraftModelId,
        int chosenIndex,
        IReadOnlyList<string> draftModelIds)
    {
        var current = string.IsNullOrWhiteSpace(savedDraftModelId) ? null : savedDraftModelId;
        if (!isReady || chosenIndex < 0 || chosenIndex >= draftModelIds.Count)
        {
            return new(false, current);
        }

        var raw = draftModelIds[chosenIndex];
        var chosen = string.IsNullOrWhiteSpace(raw) ? null : raw;
        if (string.Equals(chosen, current, StringComparison.Ordinal))
        {
            return new(false, current);
        }

        return new(true, chosen);
    }

    /// <summary>Finds or appends a saved custom string identifier (such as draft model or media encoder) without snapping to Auto.</summary>
    public static CustomChoiceResolution ResolveCustomStringChoice(
        string? savedId,
        IList<string> ids,
        StringComparison comparison)
    {
        if (string.IsNullOrWhiteSpace(savedId))
        {
            return new(0, false);
        }

        for (var i = 0; i < ids.Count; i++)
        {
            if (string.Equals(ids[i], savedId, comparison))
            {
                return new(i, false);
            }
        }

        ids.Add(savedId);
        return new(ids.Count - 1, true);
    }

    /// <summary>Decides whether a media encoding quality slider value should persist.</summary>
    public static SelectionChangeDecision<int> DecideMediaQualityChange(
        bool isReady,
        int savedQuality,
        double chosenQuality)
    {
        if (!isReady || !double.IsFinite(chosenQuality))
        {
            return new(false, savedQuality);
        }

        var next = (int)Math.Round(Math.Clamp(chosenQuality, 1, 100));
        if (next == savedQuality)
        {
            return new(false, savedQuality);
        }

        return new(true, next);
    }

    /// <summary>Decides whether a media bitrate NumberBox value should persist.</summary>
    public static SelectionChangeDecision<int> DecideMediaBitrateChange(
        bool isReady,
        int savedBitrateKbps,
        double chosenBitrateKbps,
        int maxKbps)
    {
        if (!isReady || !double.IsFinite(chosenBitrateKbps))
        {
            return new(false, savedBitrateKbps);
        }

        var next = (int)Math.Round(Math.Clamp(chosenBitrateKbps, 500, maxKbps));
        if (next == savedBitrateKbps)
        {
            return new(false, savedBitrateKbps);
        }

        return new(true, next);
    }

    /// <summary>Decides whether a Home PC mode/fallback/relay combo change should send an RPC update.</summary>
    public static SelectionChangeDecision<string> DecideHomePcChoiceChange(
        bool isReady,
        string? savedValue,
        int chosenIndex,
        IReadOnlyList<string> values)
    {
        var current = savedValue ?? "";
        if (!isReady || chosenIndex < 0 || chosenIndex >= values.Count)
        {
            return new(false, current);
        }

        var chosen = values[chosenIndex];
        if (string.Equals(chosen, current, StringComparison.Ordinal))
        {
            return new(false, current);
        }

        return new(true, chosen);
    }
}
