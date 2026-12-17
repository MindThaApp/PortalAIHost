using System;

namespace Portal.AiHost.Core.SmartHome;

public sealed record SafetyLintResult(
    bool Allowed,
    bool RequiresInteractiveConfirmation,
    string ReasonCode,
    string Explanation);

public sealed record DeterrentDecision(
    bool ShouldTrigger,
    string ReasonCode,
    string Explanation);

/// <summary>
/// Enforces hard physical-security confirmation rules, humane-only deterrent guardrails,
/// and Store vs Personal build-flavour gates for Smart Home features.
/// </summary>
public static class SmartHomeSafetyLinter
{
    public const double DefaultMinTargetConfidence = 0.85;
    public const double DefaultMaxHouseholdPetConfidence = 0.15;
    public static readonly TimeSpan DefaultCooldown = TimeSpan.FromMinutes(2);
    public const int DefaultHourlyCap = 6;

    /// <summary>
    /// Evaluates whether a smart-home automation or autonomous command is allowed to run.
    /// Locks, alarm disarm, and garage/gate open actions are hard-blocked from autonomous execution.
    /// </summary>
    public static SafetyLintResult EvaluateAutomationAction(
        string domain,
        string service,
        string? entityId,
        bool isAutonomous)
    {
        var d = (domain ?? string.Empty).Trim().ToLowerInvariant();
        var s = (service ?? string.Empty).Trim().ToLowerInvariant();
        var e = (entityId ?? string.Empty).Trim().ToLowerInvariant();

        bool isRestrictedLock = d == "lock" && (s == "lock" || s == "unlock" || s == "open");
        bool isRestrictedAlarm = d == "alarm_control_panel" && s == "alarm_disarm";
        bool isRestrictedGarageOrGate = d == "cover" && s == "open_cover" &&
            (e.Contains("garage", StringComparison.Ordinal) || e.Contains("gate", StringComparison.Ordinal));

        if (isRestrictedLock || isRestrictedAlarm || isRestrictedGarageOrGate)
        {
            if (isAutonomous)
            {
                return new SafetyLintResult(
                    Allowed: false,
                    RequiresInteractiveConfirmation: true,
                    ReasonCode: "blocked_physical_security_autonomous",
                    Explanation: "Physical security actions (locks, alarm disarm, garage/gate open) can never run automatically and require explicit interactive confirmation each time.");
            }

            return new SafetyLintResult(
                Allowed: true,
                RequiresInteractiveConfirmation: true,
                ReasonCode: "confirm_physical_security_interactive",
                Explanation: "Explicit interactive confirmation is required before executing this physical security action.");
        }

        return new SafetyLintResult(
            Allowed: true,
            RequiresInteractiveConfirmation: false,
            ReasonCode: "allowed",
            Explanation: "Action is permitted.");
    }

    /// <summary>
    /// Evaluates whether a humane deterrent may trigger for a given detection event.
    /// Enforces 0% false-positive tolerance for people/children, household pet exclusion,
    /// humane-only actuators, confidence thresholds, cooldown, hourly cap, and kill switch.
    /// </summary>
    public static DeterrentDecision EvaluateDeterrentAction(
        DeterrentActionKind action,
        string species,
        bool personOrChildInFrame,
        bool isHouseholdPet,
        double targetConfidence,
        double householdPetConfidence,
        DateTimeOffset nowUtc,
        DateTimeOffset? lastTriggerUtc,
        int triggersInLastHour,
        bool killSwitchActive,
        TimeSpan? cooldown = null,
        int hourlyCap = DefaultHourlyCap,
        double minTargetConfidence = DefaultMinTargetConfidence,
        double maxHouseholdPetConfidence = DefaultMaxHouseholdPetConfidence)
    {
        if (action is DeterrentActionKind.MechanicalContact or DeterrentActionKind.Shock or DeterrentActionKind.Trap)
        {
            return new DeterrentDecision(
                ShouldTrigger: false,
                ReasonCode: "suppressed:inhumane_prohibited",
                Explanation: "Humane-only rule: physical contact, shock, and trap devices are strictly prohibited.");
        }

        if (killSwitchActive)
        {
            return new DeterrentDecision(
                ShouldTrigger: false,
                ReasonCode: "suppressed:kill_switch_active",
                Explanation: "Deterrent is disabled by the manual kill switch.");
        }

        if (personOrChildInFrame)
        {
            var code = action == DeterrentActionKind.WaterSprayer
                ? "suppressed:human_no_spray"
                : "suppressed:person_in_frame";
            return new DeterrentDecision(
                ShouldTrigger: false,
                ReasonCode: code,
                Explanation: "Deterrent is strictly suppressed whenever any person or child is present.");
        }

        var normalizedSpecies = (species ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedSpecies is "person" or "child" or "adult")
        {
            return new DeterrentDecision(
                ShouldTrigger: false,
                ReasonCode: "suppressed:person_or_child_in_frame",
                Explanation: "Deterrent never triggers on people or children.");
        }

        if (isHouseholdPet || householdPetConfidence > maxHouseholdPetConfidence)
        {
            return new DeterrentDecision(
                ShouldTrigger: false,
                ReasonCode: "suppressed:household_pet",
                Explanation: "Deterrent never triggers on enrolled household pets.");
        }

        if (normalizedSpecies == "dog")
        {
            return new DeterrentDecision(
                ShouldTrigger: false,
                ReasonCode: "suppressed:non_target_species_dog",
                Explanation: "Non-target species (dog) suppressed.");
        }

        if (normalizedSpecies is "hedgehog" or "badger" or "fox" or "squirrel" or "bird" or "deer" or "wildlife")
        {
            return new DeterrentDecision(
                ShouldTrigger: false,
                ReasonCode: "suppressed:wildlife_non_target",
                Explanation: "Non-target wildlife suppressed (notify-only).");
        }

        if (targetConfidence < minTargetConfidence)
        {
            return new DeterrentDecision(
                ShouldTrigger: false,
                ReasonCode: "suppressed:low_confidence",
                Explanation: "Detection confidence is below threshold; notify-only.");
        }

        var effectiveCooldown = cooldown ?? DefaultCooldown;
        if (lastTriggerUtc is { } last && (nowUtc - last) < effectiveCooldown)
        {
            return new DeterrentDecision(
                ShouldTrigger: false,
                ReasonCode: "suppressed:cooldown",
                Explanation: "Zone is within cooldown period.");
        }

        if (triggersInLastHour >= hourlyCap)
        {
            return new DeterrentDecision(
                ShouldTrigger: false,
                ReasonCode: "suppressed:hourly_cap",
                Explanation: "Hourly trigger cap reached.");
        }

        return new DeterrentDecision(
            ShouldTrigger: true,
            ReasonCode: "triggered",
            Explanation: "Humane deterrent approved.");
    }

    /// <summary>
    /// Face recognition is OFF by default and Personal-build only in v1.
    /// </summary>
    public static bool CanEnableFaceRecognition(
        bool isPersonalBuild,
        bool userOptedIn,
        bool biometricNoticeAcknowledged) =>
        isPersonalBuild && userOptedIn && biometricNoticeAcknowledged;
}
