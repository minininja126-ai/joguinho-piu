#if UNITY_INCLUDE_TESTS
using Kinesis.Core;
using NUnit.Framework;
using UnityEngine;

namespace Kinesis.EditorTests
{
    public class DisplayControllerTests
    {
        [Test]
        public void PendingDisplayChangeRevertsAutomaticallyAfterFifteenSecondsWithoutSaving()
        {
            var host = new GameObject("DisplayControllerRevertTest");
            try
            {
                var ctrl = host.AddComponent<DisplaySettingsController>();
                var settings = new UserSettings
                {
                    displayConfigured = true,
                    displayMode = DisplayModeSetting.FullScreenWindow,
                    displayWidth = 1920,
                    displayHeight = 1080
                };

                bool revertedFired = false;
                bool timedOutFlag = false;
                ctrl.OnDisplayReverted += (timedOut, _) =>
                {
                    revertedFired = true;
                    timedOutFlag = timedOut;
                };

                ctrl.BeginPendingDisplayChange(DisplayModeSetting.Windowed, 1280, 720, 0, 0, settings);
                Assert.IsTrue(ctrl.HasPendingConfirmation);
                Assert.AreEqual(DisplayModeSetting.FullScreenWindow, settings.displayMode, "Unconfirmed change must not mutate saved settings.");

                ctrl.TickPendingRevert(14.5f);
                Assert.IsTrue(ctrl.HasPendingConfirmation);
                Assert.IsFalse(revertedFired);

                ctrl.TickPendingRevert(0.6f);
                Assert.IsFalse(ctrl.HasPendingConfirmation);
                Assert.IsTrue(revertedFired);
                Assert.IsTrue(timedOutFlag);
                Assert.AreEqual(DisplayModeSetting.FullScreenWindow, settings.displayMode);
                Assert.AreEqual(1920, settings.displayWidth);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ConfirmingPendingDisplayChangeCommitsConfirmedPreferences()
        {
            var host = new GameObject("DisplayControllerConfirmTest");
            try
            {
                var ctrl = host.AddComponent<DisplaySettingsController>();
                var settings = new UserSettings();
                Assert.IsFalse(settings.displayConfigured);

                bool confirmedFired = false;
                ctrl.OnDisplayConfirmed += _ => confirmedFired = true;

                var applied = ctrl.BeginPendingDisplayChange(DisplayModeSetting.Windowed, 1280, 720, 0, 0, settings);
                Assert.IsTrue(ctrl.HasPendingConfirmation);
                Assert.IsFalse(settings.displayConfigured);

                ctrl.ConfirmPendingDisplayChange(settings);
                Assert.IsFalse(ctrl.HasPendingConfirmation);
                Assert.IsTrue(confirmedFired);
                Assert.IsTrue(settings.displayConfigured);
                Assert.AreEqual(applied.mode, settings.displayMode);
                Assert.AreEqual(applied.width, settings.displayWidth);
                Assert.AreEqual(applied.height, settings.displayHeight);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ManualRevertCancelsPendingConfirmationWithoutMutatingSettings()
        {
            var host = new GameObject("DisplayControllerManualRevertTest");
            try
            {
                var ctrl = host.AddComponent<DisplaySettingsController>();
                var settings = new UserSettings
                {
                    displayConfigured = true,
                    displayMode = DisplayModeSetting.FullScreenWindow,
                    displayWidth = 1920,
                    displayHeight = 1080
                };

                bool revertedFired = false;
                bool timedOutFlag = true;
                ctrl.OnDisplayReverted += (timedOut, _) =>
                {
                    revertedFired = true;
                    timedOutFlag = timedOut;
                };

                ctrl.BeginPendingDisplayChange(DisplayModeSetting.Windowed, 1280, 720, 0, 0, settings);
                ctrl.RevertPendingDisplayChange(timedOut: false);

                Assert.IsFalse(ctrl.HasPendingConfirmation);
                Assert.IsTrue(revertedFired);
                Assert.IsFalse(timedOutFlag);
                Assert.AreEqual(DisplayModeSetting.FullScreenWindow, settings.displayMode);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void StudyGraphicsGuardUiDisplaysMismatchAndProtectsBeforeBegin()
        {
            var host = new GameObject("StudyGuardUiTest");
            try
            {
                var ui = host.AddComponent<Kinesis.UI.AppUI>();
                var profile = new UserProfile();
                profile.settings.trainingFocus = TrainingFocus.Valorant;
                profile.settings.sessionDurationMinutes = 30;
                profile.settings.displayConfigured = true;
                profile.settings.displayMode = DisplayModeSetting.FullScreenWindow;
                profile.settings.displayWidth = 1920;
                profile.settings.displayHeight = 1080;
                profile.settings.targetFps = 330;

                var baseline = new GraphicsConditionRecord
                {
                    captured = true,
                    effectiveMode = DisplayModeSetting.FullScreenWindow,
                    effectiveWidth = 1920,
                    effectiveHeight = 1080,
                    effectiveRefreshNum = 165,
                    effectiveRefreshDen = 1,
                    effectiveRefreshHz = 165f,
                    targetFps = 330
                };
                Assert.IsTrue(IndividualStudy.Enroll(profile, SkillId.VAL_FLICK_CONFIRM, new System.DateTime(2026, 2, 1, 14, 0, 0, System.DateTimeKind.Utc), baseline));
                var run = IndividualStudy.Latest(profile);
                run.visits = 1;
                run.days.Add(new StudyDay
                {
                    visit = 1,
                    session = 1,
                    openTicks = new System.DateTime(2026, 2, 1, 14, 2, 0, System.DateTimeKind.Utc).Ticks,
                    closeTicks = new System.DateTime(2026, 2, 1, 14, 30, 0, System.DateTimeKind.Utc).Ticks,
                    outcome = StudyOutcome.Awaiting,
                    arm = StudyArm.Live
                });

                ui.Initialize(profile, "Teste", null, allowExternalModels: false);

                var mismatched = new GraphicsConditionRecord
                {
                    captured = true,
                    effectiveMode = DisplayModeSetting.Windowed,
                    effectiveWidth = 1280,
                    effectiveHeight = 720,
                    effectiveRefreshNum = 165,
                    effectiveRefreshDen = 1,
                    effectiveRefreshHz = 165f,
                    targetFps = 330
                };
                var guard = DisplaySettingsPolicy.EvaluatePreStartStudyGuard(profile, mismatched, new System.DateTime(2026, 2, 2, 14, 0, 0, System.DateTimeKind.Utc));
                Assert.IsTrue(guard.requiresDecision);

                bool backClicked = false;
                ui.OnStudyGuardBackClicked += () => backClicked = true;
                ui.ShowStudyGraphicsGuard(guard);

                var overlay = host.transform.Find("KinesisCanvas/StudyGraphicsGuardOverlay");
                Assert.IsNotNull(overlay);
                Assert.IsTrue(overlay.gameObject.activeSelf);

                var backBtn = System.Array.Find(ui.GetComponentsInChildren<UnityEngine.UI.Button>(true), b => b.name == "StudyGuardBackBtn");
                Assert.IsNotNull(backBtn);
                backBtn.onClick.Invoke();
                Assert.IsTrue(backClicked);

                ui.HideStudyGraphicsGuard();
                Assert.IsFalse(overlay.gameObject.activeSelf);
                // Pending return and visit counter must remain untouched!
                Assert.AreEqual(1, run.visits);
                Assert.AreEqual(StudyOutcome.Awaiting, run.Last.outcome);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
#endif
