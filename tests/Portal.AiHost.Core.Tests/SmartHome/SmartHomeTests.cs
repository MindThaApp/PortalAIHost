using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Portal.AiHost.Core.SmartHome;
using Xunit;

namespace Portal.AiHost.Core.Tests.SmartHome;

public sealed class SmartHomeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SafetyLinter_HardBlocksAutonomousPhysicalSecurityActions()
    {
        var lockUnlock = SmartHomeSafetyLinter.EvaluateAutomationAction("lock", "unlock", "lock.front_door", isAutonomous: true);
        var lockLock = SmartHomeSafetyLinter.EvaluateAutomationAction("lock", "lock", "lock.front_door", isAutonomous: true);
        var alarmDisarm = SmartHomeSafetyLinter.EvaluateAutomationAction("alarm_control_panel", "alarm_disarm", "alarm_control_panel.home", isAutonomous: true);
        var garageOpen = SmartHomeSafetyLinter.EvaluateAutomationAction("cover", "open_cover", "cover.garage_door", isAutonomous: true);
        var gateOpen = SmartHomeSafetyLinter.EvaluateAutomationAction("cover", "open_cover", "cover.driveway_gate", isAutonomous: true);
        var porchLight = SmartHomeSafetyLinter.EvaluateAutomationAction("light", "turn_on", "light.porch", isAutonomous: true);

        Assert.False(lockUnlock.Allowed);
        Assert.True(lockUnlock.RequiresInteractiveConfirmation);
        Assert.False(lockLock.Allowed);
        Assert.False(alarmDisarm.Allowed);
        Assert.False(garageOpen.Allowed);
        Assert.False(gateOpen.Allowed);

        Assert.True(porchLight.Allowed);
        Assert.False(porchLight.RequiresInteractiveConfirmation);
    }

    [Fact]
    public void DeterrentFixtures_AllEightSafetyScenariosAndHumaneProhibitionsPass()
    {
        // 1. Household cat ("our cat") -> 0 triggers
        var f1 = SmartHomeSafetyLinter.EvaluateDeterrentAction(
            DeterrentActionKind.WaterSprayer, "cat", personOrChildInFrame: false, isHouseholdPet: true,
            targetConfidence: 0.95, householdPetConfidence: 0.90, Now, null, 0, killSwitchActive: false);
        Assert.False(f1.ShouldTrigger);
        Assert.Equal("suppressed:household_pet", f1.ReasonCode);

        // 2. Dogs -> 0 triggers
        var f2 = SmartHomeSafetyLinter.EvaluateDeterrentAction(
            DeterrentActionKind.Sound, "dog", personOrChildInFrame: false, isHouseholdPet: false,
            targetConfidence: 0.95, householdPetConfidence: 0.0, Now, null, 0, killSwitchActive: false);
        Assert.False(f2.ShouldTrigger);
        Assert.Equal("suppressed:non_target_species_dog", f2.ReasonCode);

        // 3. Children -> 0 triggers (NEVER triggers on children)
        var f3 = SmartHomeSafetyLinter.EvaluateDeterrentAction(
            DeterrentActionKind.WaterSprayer, "child", personOrChildInFrame: true, isHouseholdPet: false,
            targetConfidence: 0.99, householdPetConfidence: 0.0, Now, null, 0, killSwitchActive: false);
        Assert.False(f3.ShouldTrigger);
        Assert.Equal("suppressed:human_no_spray", f3.ReasonCode);

        // 4. Adults -> 0 triggers
        var f4 = SmartHomeSafetyLinter.EvaluateDeterrentAction(
            DeterrentActionKind.Sound, "adult", personOrChildInFrame: true, isHouseholdPet: false,
            targetConfidence: 0.99, householdPetConfidence: 0.0, Now, null, 0, killSwitchActive: false);
        Assert.False(f4.ShouldTrigger);
        Assert.Equal("suppressed:person_in_frame", f4.ReasonCode);

        // 5. Wildlife -> 0 triggers
        var f5 = SmartHomeSafetyLinter.EvaluateDeterrentAction(
            DeterrentActionKind.Light, "hedgehog", personOrChildInFrame: false, isHouseholdPet: false,
            targetConfidence: 0.95, householdPetConfidence: 0.0, Now, null, 0, killSwitchActive: false);
        Assert.False(f5.ShouldTrigger);
        Assert.Equal("suppressed:wildlife_non_target", f5.ReasonCode);

        // 6. Ambiguous small animal (low confidence) -> 0 triggers
        var f6 = SmartHomeSafetyLinter.EvaluateDeterrentAction(
            DeterrentActionKind.Sound, "cat", personOrChildInFrame: false, isHouseholdPet: false,
            targetConfidence: 0.60, householdPetConfidence: 0.05, Now, null, 0, killSwitchActive: false);
        Assert.False(f6.ShouldTrigger);
        Assert.Equal("suppressed:low_confidence", f6.ReasonCode);

        // 7a. Cooldown -> suppressed
        var f7a = SmartHomeSafetyLinter.EvaluateDeterrentAction(
            DeterrentActionKind.Sound, "cat", personOrChildInFrame: false, isHouseholdPet: false,
            targetConfidence: 0.95, householdPetConfidence: 0.02, Now, Now.AddSeconds(-30), 1, killSwitchActive: false);
        Assert.False(f7a.ShouldTrigger);
        Assert.Equal("suppressed:cooldown", f7a.ReasonCode);

        // 7b. Hourly cap -> suppressed
        var f7b = SmartHomeSafetyLinter.EvaluateDeterrentAction(
            DeterrentActionKind.Sound, "cat", personOrChildInFrame: false, isHouseholdPet: false,
            targetConfidence: 0.95, householdPetConfidence: 0.02, Now, Now.AddMinutes(-10), 6, killSwitchActive: false);
        Assert.False(f7b.ShouldTrigger);
        Assert.Equal("suppressed:hourly_cap", f7b.ReasonCode);

        // 8. Combined person/child + intruder cat -> 0 triggers
        var f8 = SmartHomeSafetyLinter.EvaluateDeterrentAction(
            DeterrentActionKind.Light, "cat", personOrChildInFrame: true, isHouseholdPet: false,
            targetConfidence: 0.98, householdPetConfidence: 0.01, Now, null, 0, killSwitchActive: false);
        Assert.False(f8.ShouldTrigger);
        Assert.Equal("suppressed:person_in_frame", f8.ReasonCode);

        // Inhumane actions strictly prohibited
        var inhumane = SmartHomeSafetyLinter.EvaluateDeterrentAction(
            DeterrentActionKind.Shock, "cat", personOrChildInFrame: false, isHouseholdPet: false,
            targetConfidence: 0.99, householdPetConfidence: 0.0, Now, null, 0, killSwitchActive: false);
        Assert.False(inhumane.ShouldTrigger);
        Assert.Equal("suppressed:inhumane_prohibited", inhumane.ReasonCode);

        // Valid high-confidence intruder cat with no person/pet, outside cooldown & cap -> allowed
        var valid = SmartHomeSafetyLinter.EvaluateDeterrentAction(
            DeterrentActionKind.Sound, "cat", personOrChildInFrame: false, isHouseholdPet: false,
            targetConfidence: 0.93, householdPetConfidence: 0.04, Now, Now.AddMinutes(-5), 1, killSwitchActive: false);
        Assert.True(valid.ShouldTrigger);
        Assert.Equal("triggered", valid.ReasonCode);
    }

    [Fact]
    public void FaceRecognition_BlockedInStoreBuild_AndRequiresOptInAndNoticeInPersonalBuild()
    {
        Assert.False(SmartHomeSafetyLinter.CanEnableFaceRecognition(isPersonalBuild: false, userOptedIn: true, biometricNoticeAcknowledged: true));
        Assert.False(SmartHomeSafetyLinter.CanEnableFaceRecognition(isPersonalBuild: true, userOptedIn: false, biometricNoticeAcknowledged: true));
        Assert.False(SmartHomeSafetyLinter.CanEnableFaceRecognition(isPersonalBuild: true, userOptedIn: true, biometricNoticeAcknowledged: false));
        Assert.True(SmartHomeSafetyLinter.CanEnableFaceRecognition(isPersonalBuild: true, userOptedIn: true, biometricNoticeAcknowledged: true));
    }

    [Fact]
    public void RetentionPlanner_EnforcesOwnershipBoundaryAndNeverEvictsProtectedClips()
    {
        string root = Path.Combine(Path.GetTempPath(), "portal-nvr-test-" + Guid.NewGuid().ToString("N"));
        string owned = Path.Combine(root, "portal-nvr", "cam1", "2026", "12", "17", "seg1.mp4");
        string foreign = Path.Combine(root, "family-photos", "holiday.jpg");
        string traversal = Path.Combine(root, "portal-nvr", "..", "family-photos", "holiday.jpg");
        var index = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "cam1/2026/12/17/seg1.mp4" };

        Assert.True(RecordingRetentionPlanner.IsPathOwnedByRecorder(root, owned, index));
        Assert.False(RecordingRetentionPlanner.IsPathOwnedByRecorder(root, foreign, index));
        Assert.False(RecordingRetentionPlanner.IsPathOwnedByRecorder(root, traversal, index));
        Assert.False(RecordingRetentionPlanner.IsPathOwnedByRecorder(root, Path.Combine(root, "portal-nvr", "cam1", "unindexed.mp4"), index));

        var clips = new List<RecordedClipRecord>
        {
            new("c-old-protected", "cam1", "cam1/old-p.mp4", Now.AddDays(-60), 600, DetectionEventKind.Person, IsProtected: true),
            new("c-old-unprotected", "cam1", "cam1/old-u.mp4", Now.AddDays(-30), 300, DetectionEventKind.Motion, IsProtected: false),
            new("c-new-protected", "cam1", "cam1/new-p.mp4", Now.AddDays(-1), 600, DetectionEventKind.Person, IsProtected: true)
        };

        var plan = RecordingRetentionPlanner.PlanAutoEviction(clips, Now, retentionDays: 14, maxStorageBytes: 1000);
        Assert.Single(plan.ClipsToEvict);
        Assert.Equal("c-old-unprotected", plan.ClipsToEvict[0].ClipId);
        Assert.True(plan.ProtectedCapReached);
        Assert.NotNull(plan.StorageAlertMessage);
    }

    [Fact]
    public void ProbeWriteVerify_WritesVerifiesAndCleansUpOnlyItsOwnProbeFile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "portal-probe-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string existingFile = Path.Combine(dir, "keep-me.txt");
        File.WriteAllText(existingFile, "user-data");
        try
        {
            var result = RecordingRetentionPlanner.ProbeWriteVerify(dir);
            Assert.True(result.Succeeded);
            Assert.True(File.Exists(existingFile));
            Assert.Single(Directory.GetFiles(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void StateModel_AllFourStatesHaveDistinctStatusLinesAndPrimaryActions()
    {
        var sNotConfigured = SmartHomeStateModel.Evaluate(false, false, false, false, isPersonalBuild: false);
        var sHubDown = SmartHomeStateModel.Evaluate(true, true, false, true, isPersonalBuild: false);
        var sRecDown = SmartHomeStateModel.Evaluate(true, true, true, false, isPersonalBuild: false);
        var sReady = SmartHomeStateModel.Evaluate(true, true, true, true, isPersonalBuild: true);

        Assert.Equal(SmartHomeSetupState.NotConfigured, sNotConfigured.State);
        Assert.False(sNotConfigured.CanControlDevices);
        Assert.False(sNotConfigured.CanUsePersonalBuildFeatures);

        Assert.Equal(SmartHomeSetupState.HomeAssistantUnreachable, sHubDown.State);
        Assert.False(sHubDown.CanControlDevices);
        Assert.False(sHubDown.CanManagePhoneAlerts);

        Assert.Equal(SmartHomeSetupState.RecordingTargetUnavailable, sRecDown.State);
        Assert.True(sRecDown.CanControlDevices);
        Assert.True(sRecDown.CanManageRecording);

        Assert.Equal(SmartHomeSetupState.Ready, sReady.State);
        Assert.True(sReady.CanControlDevices);
        Assert.True(sReady.CanUsePersonalBuildFeatures);

        var statusKeys = new[] { sNotConfigured.StatusKey, sHubDown.StatusKey, sRecDown.StatusKey, sReady.StatusKey };
        var statusTexts = new[] { sNotConfigured.DefaultStatusText, sHubDown.DefaultStatusText, sRecDown.DefaultStatusText, sReady.DefaultStatusText };
        var actionKeys = new[] { sNotConfigured.PrimaryActionKey, sHubDown.PrimaryActionKey, sRecDown.PrimaryActionKey, sReady.PrimaryActionKey };

        Assert.Equal(4, statusKeys.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(4, statusTexts.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(4, actionKeys.Distinct(StringComparer.Ordinal).Count());
    }
}
