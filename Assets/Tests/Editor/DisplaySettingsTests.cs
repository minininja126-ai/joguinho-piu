using System;
using System.Collections.Generic;
using System.IO;
using Kinesis.Core;
using NUnit.Framework;
using UnityEngine;

namespace Kinesis.Tests
{
    public class DisplaySettingsTests
    {
        private static readonly DateTime Epoch = new DateTime(2026, 2, 1, 14, 0, 0, DateTimeKind.Utc);

        private static List<DisplayModeOption> SampleMonitorModes() => new List<DisplayModeOption>
        {
            new DisplayModeOption(2560, 1440, 144, 1),
            new DisplayModeOption(2560, 1440, 120, 1),
            new DisplayModeOption(2560, 1440, 60, 1),
            new DisplayModeOption(1920, 1080, 144, 1),
            new DisplayModeOption(1920, 1080, 60, 1),
            new DisplayModeOption(1280, 720, 60, 1)
        };

        [Test]
        public void FirstLaunchUsesBorderlessNativeResolutionWithoutHardcodedHardware()
        {
            var settings = new UserSettings();
            Assert.IsFalse(settings.displayConfigured);
            Assert.IsFalse(settings.vsyncEnabled);

            var plan = DisplaySettingsPolicy.ResolveStartupPlan(
                settings,
                isStandaloneWindows: true,
                isBatchMode: false,
                isHeadless: false,
                isDiagnostics: false,
                args: new[] { "KinesisAim.exe" },
                nativeWidth: 2560,
                nativeHeight: 1440,
                nativeRefreshNum: 144,
                nativeRefreshDen: 1,
                supportedModes: SampleMonitorModes());

            Assert.IsTrue(plan.shouldApply);
            Assert.IsFalse(plan.recoveredFromIncompatible);
            Assert.AreEqual(DisplayModeSetting.FullScreenWindow, plan.mode);
            Assert.AreEqual(2560, plan.width);
            Assert.AreEqual(1440, plan.height);
            Assert.AreEqual(144.0, plan.RefreshHz, 0.01);
        }

        [TestCase(DisplayModeSetting.FullScreenWindow, 2560, 1440, 0, 0)]
        [TestCase(DisplayModeSetting.ExclusiveFullScreen, 1920, 1080, 144, 1)]
        [TestCase(DisplayModeSetting.Windowed, 1280, 720, 0, 0)]
        public void ConfirmedSavedDisplayPreferenceIsRespectedOnSubsequentLaunches(
            DisplayModeSetting mode, int w, int h, int rNum, int rDen)
        {
            var settings = new UserSettings
            {
                displayConfigured = true,
                displayMode = mode,
                displayWidth = w,
                displayHeight = h,
                displayRefreshNum = rNum,
                displayRefreshDen = rDen
            };

            var plan = DisplaySettingsPolicy.ResolveStartupPlan(
                settings,
                isStandaloneWindows: true,
                isBatchMode: false,
                isHeadless: false,
                isDiagnostics: false,
                args: new[] { "KinesisAim.exe" },
                nativeWidth: 2560,
                nativeHeight: 1440,
                nativeRefreshNum: 144,
                nativeRefreshDen: 1,
                supportedModes: SampleMonitorModes());

            Assert.IsTrue(plan.shouldApply);
            Assert.IsFalse(plan.recoveredFromIncompatible);
            Assert.AreEqual(mode, plan.mode);
            Assert.AreEqual(w, plan.width);
            Assert.AreEqual(h, plan.height);
            if (mode == DisplayModeSetting.ExclusiveFullScreen)
                Assert.AreEqual(144.0, plan.RefreshHz, 0.01);
        }

        [TestCase("-screen-fullscreen", "0")]
        [TestCase("-screen-fullscreen", "1")]
        [TestCase("-screen-width", "1280")]
        [TestCase("-screen-height", "720")]
        [TestCase("-popupwindow", "")]
        [TestCase("-window-mode", "exclusive")]
        [TestCase("-batchmode", "")]
        [TestCase("-nographics", "")]
        [TestCase("-kinesisVerify", "")]
        public void ExplicitCommandLineDisplayAndRunFlagsAreRespected(string flag, string value)
        {
            string[] args = string.IsNullOrEmpty(value)
                ? new[] { "KinesisAim.exe", flag }
                : new[] { "KinesisAim.exe", flag, value };

            Assert.IsTrue(DisplaySettingsPolicy.HasExplicitDisplayOverride(args));

            var plan = DisplaySettingsPolicy.ResolveStartupPlan(
                new UserSettings(),
                isStandaloneWindows: true,
                isBatchMode: false,
                isHeadless: false,
                isDiagnostics: false,
                args: args,
                nativeWidth: 2560,
                nativeHeight: 1440,
                nativeRefreshNum: 144,
                nativeRefreshDen: 1,
                supportedModes: SampleMonitorModes());

            Assert.IsFalse(plan.shouldApply);
        }

        [Test]
        public void EditorBatchHeadlessAndDiagnosticsNeverForceDisplayChange()
        {
            var s = new UserSettings();
            var modes = SampleMonitorModes();
            Assert.IsFalse(DisplaySettingsPolicy.ResolveStartupPlan(s, false, false, false, false, null, 1920, 1080, 60, 1, modes).shouldApply);
            Assert.IsFalse(DisplaySettingsPolicy.ResolveStartupPlan(s, true, true, false, false, null, 1920, 1080, 60, 1, modes).shouldApply);
            Assert.IsFalse(DisplaySettingsPolicy.ResolveStartupPlan(s, true, false, true, false, null, 1920, 1080, 60, 1, modes).shouldApply);
            Assert.IsFalse(DisplaySettingsPolicy.ResolveStartupPlan(s, true, false, false, true, null, 1920, 1080, 60, 1, modes).shouldApply);
        }

        [Test]
        public void SupportedResolutionsAndRefreshRatesDeduplicateAndSortDescending()
        {
            var raw = new List<DisplayModeOption>
            {
                new DisplayModeOption(1280, 720, 60, 1),
                new DisplayModeOption(1920, 1080, 60000, 1000),
                new DisplayModeOption(1920, 1080, 60010, 1000), // near-duplicate within 0.05 Hz
                new DisplayModeOption(1920, 1080, 240, 1),
                new DisplayModeOption(1920, 1080, 144, 1),
                new DisplayModeOption(320, 200, 60, 1) // below minimum
            };

            var res = DisplaySettingsPolicy.GetSupportedResolutions(raw, 1920, 1080);
            Assert.AreEqual(2, res.Count);
            Assert.AreEqual(1920, res[0].width);
            Assert.AreEqual(1280, res[1].width);

            var rates = DisplaySettingsPolicy.GetSupportedRefreshRates(raw, 1920, 1080, 240, 1);
            Assert.AreEqual(3, rates.Count);
            Assert.AreEqual(240.0, rates[0].RefreshHz, 0.05);
            Assert.AreEqual(144.0, rates[1].RefreshHz, 0.05);
            Assert.AreEqual(60.0, rates[2].RefreshHz, 0.05);
        }

        [Test]
        public void IncompatibleSavedDisplayConfigurationsRecoverSafely()
        {
            var modes = SampleMonitorModes();

            // 1. Unsupported exclusive resolution -> borderless native
            var badExclusive = DisplaySettingsPolicy.ValidateAndRecover(
                DisplayModeSetting.ExclusiveFullScreen, 3840, 2160, 240, 1,
                2560, 1440, 144, 1, modes);
            Assert.IsTrue(badExclusive.shouldApply);
            Assert.IsTrue(badExclusive.recoveredFromIncompatible);
            Assert.AreEqual(DisplayModeSetting.FullScreenWindow, badExclusive.mode);
            Assert.AreEqual(2560, badExclusive.width);
            Assert.AreEqual(1440, badExclusive.height);

            // 2. Unsupported exclusive refresh rate -> nearest supported refresh rate for that resolution
            var badHz = DisplaySettingsPolicy.ValidateAndRecover(
                DisplayModeSetting.ExclusiveFullScreen, 1920, 1080, 240, 1,
                2560, 1440, 144, 1, modes);
            Assert.IsTrue(badHz.shouldApply);
            Assert.IsTrue(badHz.recoveredFromIncompatible);
            Assert.AreEqual(DisplayModeSetting.ExclusiveFullScreen, badHz.mode);
            Assert.AreEqual(1920, badHz.width);
            Assert.AreEqual(144.0, badHz.RefreshHz, 0.01);

            // 3. Oversized window -> fits inside monitor
            var oversizedWin = DisplaySettingsPolicy.ValidateAndRecover(
                DisplayModeSetting.Windowed, 3840, 2160, 0, 0,
                2560, 1440, 144, 1, modes);
            Assert.IsTrue(oversizedWin.shouldApply);
            Assert.IsTrue(oversizedWin.recoveredFromIncompatible);
            Assert.AreEqual(DisplayModeSetting.Windowed, oversizedWin.mode);
            Assert.LessOrEqual(oversizedWin.width, 2560);
            Assert.LessOrEqual(oversizedWin.height, 1440);

            // 4. Invalid enum mode -> borderless native
            var badEnum = DisplaySettingsPolicy.ValidateAndRecover(
                (DisplayModeSetting)99, 1920, 1080, 0, 0,
                2560, 1440, 144, 1, modes);
            Assert.IsTrue(badEnum.recoveredFromIncompatible);
            Assert.AreEqual(DisplayModeSetting.FullScreenWindow, badEnum.mode);
        }

        [Test]
        public void TargetFpsNormalizationSupportsUnlimitedPresetsAndCustomClamping()
        {
            Assert.AreEqual(0, DisplaySettingsPolicy.NormalizeTargetFps(0));
            Assert.AreEqual(0, DisplaySettingsPolicy.NormalizeTargetFps(-50));
            Assert.AreEqual(30, DisplaySettingsPolicy.NormalizeTargetFps(12));
            Assert.AreEqual(144, DisplaySettingsPolicy.NormalizeTargetFps(144));
            Assert.AreEqual(240, DisplaySettingsPolicy.NormalizeTargetFps(240));
            Assert.AreEqual(1000, DisplaySettingsPolicy.NormalizeTargetFps(5000));
        }

        [Test]
        public void ProfileRepositoryPersistsDisplayAndVsyncSettingsWithoutInvalidRecovery()
        {
            string dir = Path.Combine(Path.GetTempPath(), "KinesisDispTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var repo = new ProfileRepository(dir);
                var profile = repo.LoadOrCreate();
                Assert.IsNull(repo.RecoveryNotice);
                profile.kovaaksImport.attempted = true;
                profile.settings.displayConfigured = true;
                profile.settings.displayMode = DisplayModeSetting.ExclusiveFullScreen;
                profile.settings.displayWidth = 1920;
                profile.settings.displayHeight = 1080;
                profile.settings.displayRefreshNum = 144;
                profile.settings.displayRefreshDen = 1;
                profile.settings.vsyncEnabled = true;
                profile.settings.targetFps = 180;
                repo.SaveProfile(profile);

                var reloaded = repo.LoadOrCreate();
                Assert.IsNull(repo.RecoveryNotice);
                Assert.IsTrue(reloaded.settings.displayConfigured);
                Assert.AreEqual(DisplayModeSetting.ExclusiveFullScreen, reloaded.settings.displayMode);
                Assert.AreEqual(1920, reloaded.settings.displayWidth);
                Assert.AreEqual(1080, reloaded.settings.displayHeight);
                Assert.AreEqual(144, reloaded.settings.displayRefreshNum);
                Assert.AreEqual(1, reloaded.settings.displayRefreshDen);
                Assert.IsTrue(reloaded.settings.vsyncEnabled);
                Assert.AreEqual(180, reloaded.settings.targetFps);
                Assert.AreEqual(0, Directory.GetFiles(dir, "*.invalid-*").Length);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void IndividualStudyDetectsRelevantGraphicsConfigChanges()
        {
            var baselineGfx = new GraphicsConditionRecord
            {
                captured = true,
                effectiveMode = DisplayModeSetting.ExclusiveFullScreen,
                effectiveWidth = 1920,
                effectiveHeight = 1080,
                effectiveRefreshNum = 165,
                effectiveRefreshDen = 1,
                effectiveRefreshHz = 165f,
                vsyncEnabled = false,
                targetFps = 330,
                displayConfigured = true
            };

            UserProfile MakeConfiguredStudy()
            {
                var p = new UserProfile();
                p.settings.sessionDurationMinutes = 20;
                p.settings.displayConfigured = true;
                p.settings.displayMode = DisplayModeSetting.ExclusiveFullScreen;
                p.settings.displayWidth = 1920;
                p.settings.displayHeight = 1080;
                p.settings.displayRefreshNum = 165;
                p.settings.displayRefreshDen = 1;
                p.settings.vsyncEnabled = false;
                p.settings.targetFps = 330;
                Assert.IsTrue(IndividualStudy.Enroll(p, SkillId.VAL_FLICK_CONFIRM, Epoch, baselineGfx));
                return p;
            }

            // VSync change -> mismatch
            var pVsync = MakeConfiguredStudy();
            pVsync.settings.vsyncEnabled = true;
            Assert.IsFalse(IndividualStudy.Matches(IndividualStudy.Latest(pVsync), pVsync.settings, baselineGfx));

            // Display mode change -> mismatch
            var pMode = MakeConfiguredStudy();
            pMode.settings.displayMode = DisplayModeSetting.Windowed;
            Assert.IsFalse(IndividualStudy.Matches(IndividualStudy.Latest(pMode), pMode.settings, baselineGfx));

            // Resolution change -> mismatch
            var pRes = MakeConfiguredStudy();
            pRes.settings.displayWidth = 1280;
            pRes.settings.displayHeight = 720;
            Assert.IsFalse(IndividualStudy.Matches(IndividualStudy.Latest(pRes), pRes.settings, baselineGfx));

            // Exclusive refresh rate change (165 Hz -> 60 Hz) -> mismatch
            var pHz = MakeConfiguredStudy();
            pHz.settings.displayRefreshNum = 60;
            pHz.settings.displayRefreshDen = 1;
            Assert.IsFalse(IndividualStudy.Matches(IndividualStudy.Latest(pHz), pHz.settings, baselineGfx));

            // Custom FPS target change -> mismatch
            var pFps = MakeConfiguredStudy();
            pFps.settings.targetFps = 144;
            Assert.IsFalse(IndividualStudy.Matches(IndividualStudy.Latest(pFps), pFps.settings, baselineGfx));

            // Explicit CLI windowed override -> mismatch when passed as effective session graphics
            var pCli = MakeConfiguredStudy();
            var cliOverride = new GraphicsConditionRecord
            {
                captured = true,
                effectiveMode = DisplayModeSetting.Windowed,
                effectiveWidth = 1280,
                effectiveHeight = 720,
                effectiveRefreshHz = 165f,
                vsyncEnabled = false,
                targetFps = 330,
                cliDisplayOverride = true
            };
            Assert.IsFalse(IndividualStudy.Matches(IndividualStudy.Latest(pCli), pCli.settings, cliOverride));
        }

        [Test]
        public void NaturalFpsFluctuationsVrrAndSameEffectiveConfirmDoNotInvalidateStudy()
        {
            var firstLaunchEff = new GraphicsConditionRecord
            {
                captured = true,
                effectiveMode = DisplayModeSetting.FullScreenWindow,
                effectiveWidth = 1920,
                effectiveHeight = 1080,
                effectiveRefreshNum = 165,
                effectiveRefreshDen = 1,
                effectiveRefreshHz = 165f,
                vsyncEnabled = false,
                targetFps = 330,
                displayConfigured = false,
                avgFpsObserved = 312f,
                onePercentLowFpsObserved = 215f
            };

            var p = new UserProfile();
            p.settings.sessionDurationMinutes = 20;
            Assert.IsTrue(IndividualStudy.Enroll(p, SkillId.VAL_FLICK_CONFIRM, Epoch, firstLaunchEff));
            var run = IndividualStudy.Latest(p);

            // Natural FPS drop and VRR micro-variation during session must NOT invalidate
            var noisyEff = new GraphicsConditionRecord
            {
                captured = true,
                effectiveMode = DisplayModeSetting.FullScreenWindow,
                effectiveWidth = 1920,
                effectiveHeight = 1080,
                effectiveRefreshNum = 16485,
                effectiveRefreshDen = 100,
                effectiveRefreshHz = 164.85f,
                vsyncEnabled = false,
                targetFps = 330,
                displayConfigured = false,
                avgFpsObserved = 148f,
                onePercentLowFpsObserved = 92f
            };
            Assert.IsTrue(IndividualStudy.Matches(run, p.settings, noisyEff));
            Assert.IsFalse(DisplaySettingsPolicy.HasRelevantGraphicsConfigChanged(firstLaunchEff, p.settings, noisyEff));

            // Confirming the exact same borderless native resolution does NOT break the study
            p.settings.displayConfigured = true;
            p.settings.displayMode = DisplayModeSetting.FullScreenWindow;
            p.settings.displayWidth = 1920;
            p.settings.displayHeight = 1080;
            Assert.IsTrue(IndividualStudy.Matches(run, p.settings, noisyEff));
            Assert.IsFalse(DisplaySettingsPolicy.HasRelevantGraphicsConfigChanged(firstLaunchEff, p.settings, noisyEff));

            // Small rational refresh difference in ExclusiveFullScreen (e.g. 164.96 vs 165.00 Hz) tolerated
            var pEx = new UserProfile();
            pEx.settings.sessionDurationMinutes = 20;
            pEx.settings.displayConfigured = true;
            pEx.settings.displayMode = DisplayModeSetting.ExclusiveFullScreen;
            pEx.settings.displayWidth = 1920;
            pEx.settings.displayHeight = 1080;
            pEx.settings.displayRefreshNum = 165;
            pEx.settings.displayRefreshDen = 1;
            Assert.IsTrue(IndividualStudy.Enroll(pEx, SkillId.OW_REACTIVE_STRAFE, Epoch));
            pEx.settings.displayRefreshNum = 16496;
            pEx.settings.displayRefreshDen = 100;
            Assert.IsTrue(IndividualStudy.Matches(IndividualStudy.Latest(pEx), pEx.settings));
        }

        [Test]
        public void SessionRecordPreservesEffectiveGraphicsConditionAcrossSerialization()
        {
            var rec = new SessionRecord
            {
                sessionIndex = 5,
                graphics = new GraphicsConditionRecord
                {
                    captured = true,
                    effectiveMode = DisplayModeSetting.ExclusiveFullScreen,
                    effectiveWidth = 1920,
                    effectiveHeight = 1080,
                    effectiveRefreshNum = 144,
                    effectiveRefreshDen = 1,
                    effectiveRefreshHz = 144f,
                    vsyncEnabled = false,
                    targetFps = 240,
                    avgFpsObserved = 238.5f,
                    onePercentLowFpsObserved = 198.2f
                }
            };

            var roundTrip = JsonUtility.FromJson<SessionRecord>(JsonUtility.ToJson(rec));
            Assert.IsNotNull(roundTrip.graphics);
            Assert.IsTrue(roundTrip.graphics.captured);
            Assert.AreEqual(DisplayModeSetting.ExclusiveFullScreen, roundTrip.graphics.effectiveMode);
            Assert.AreEqual(1920, roundTrip.graphics.effectiveWidth);
            Assert.AreEqual(1080, roundTrip.graphics.effectiveHeight);
            Assert.AreEqual(144f, roundTrip.graphics.effectiveRefreshHz, 0.01f);
            Assert.IsFalse(roundTrip.graphics.vsyncEnabled);
            Assert.AreEqual(240, roundTrip.graphics.targetFps);
            Assert.AreEqual(238.5f, roundTrip.graphics.avgFpsObserved, 0.01f);
        }

        private static GraphicsConditionRecord MakeEffective(
            int w = 1920, int h = 1080, int hzNum = 165, int hzDen = 1,
            DisplayModeSetting mode = DisplayModeSetting.FullScreenWindow,
            bool vsync = false, int targetFps = 330, bool uncertainHz = false, bool cliOverride = false) =>
            new GraphicsConditionRecord
            {
                captured = true,
                effectiveMode = mode,
                effectiveWidth = w,
                effectiveHeight = h,
                effectiveRefreshNum = uncertainHz ? 0 : hzNum,
                effectiveRefreshDen = uncertainHz ? 0 : hzDen,
                effectiveRefreshHz = uncertainHz ? 0f : (float)DisplaySettingsPolicy.ComputeRefreshHz(hzNum, hzDen),
                refreshRateUncertain = uncertainHz,
                vsyncEnabled = vsync,
                targetFps = targetFps,
                cliDisplayOverride = cliOverride
            };

        private static BlockResult MakeValidOpeningProbe(SkillId skill, int sessionIndex, DateTime at, UserSettings s) =>
            new BlockResult
            {
                role = BlockRole.DailyCalibration,
                skillId = skill,
                sessionIndex = sessionIndex,
                blockIndex = 0,
                durationSec = 65f,
                seed = 1901 + (int)skill * 101 + (sessionIndex - 1) % 4 * 421,
                completedFull = true,
                trainingMinutes = 30,
                sensitivity = s.owSensitivity,
                fov = s.fovHorizontal,
                timestampTicks = at.Ticks,
                kinematics = new KinematicSummary
                {
                    qualified = true,
                    firstClicks = 25,
                    firstAccuracy = 0.88f,
                    hitsPerSec = 2.0f,
                    eligibleSeconds = 60f,
                    firingSeconds = 50f,
                    timeOnTarget = 0.65f
                }
            };

        [TestCase(SkillId.VAL_FLICK_CONFIRM)]
        [TestCase(SkillId.OW_REACTIVE_STRAFE)]
        public void EffectiveDisplayDivergenceRejectedEvenWithSavedPreferenceAndNoCli(SkillId skill)
        {
            var baseline = MakeEffective(1920, 1080, 165, 1, DisplayModeSetting.FullScreenWindow);
            var windowed = MakeEffective(1280, 720, 165, 1, DisplayModeSetting.Windowed);
            var reduced60 = MakeEffective(1920, 1080, 60, 1, DisplayModeSetting.FullScreenWindow);
            var uncertain = MakeEffective(1920, 1080, 0, 0, DisplayModeSetting.FullScreenWindow, uncertainHz: true);

            UserProfile SetupSavedProfile(bool withPending)
            {
                var p = new UserProfile();
                p.settings.trainingFocus = skill == SkillId.VAL_FLICK_CONFIRM ? TrainingFocus.Valorant : TrainingFocus.Overwatch;
                p.settings.allowSensVariability = false;
                p.settings.sessionDurationMinutes = 30;
                p.settings.displayConfigured = true;
                p.settings.displayMode = DisplayModeSetting.FullScreenWindow;
                p.settings.displayWidth = 1920;
                p.settings.displayHeight = 1080;
                p.settings.targetFps = 330;
                Assert.IsTrue(IndividualStudy.Enroll(p, skill, Epoch, baseline));
                if (withPending)
                {
                    var r = IndividualStudy.Latest(p);
                    r.visits = 1;
                    r.days.Add(new StudyDay
                    {
                        visit = 1,
                        session = 1,
                        openTicks = Epoch.AddMinutes(2).Ticks,
                        closeTicks = Epoch.AddMinutes(30).Ticks,
                        outcome = StudyOutcome.Awaiting,
                        arm = StudyArm.Live
                    });
                }
                return p;
            }

            // 1. Direct policy checks with displayConfigured=true and cliDisplayOverride=false
            var pCheck = SetupSavedProfile(false);
            var rCheck = IndividualStudy.Latest(pCheck);
            Assert.IsTrue(DisplaySettingsPolicy.AreGraphicsSettingsEquivalentForStudy(rCheck, pCheck.settings, baseline));
            Assert.IsFalse(DisplaySettingsPolicy.HasRelevantGraphicsConfigChanged(baseline, pCheck.settings, baseline));

            Assert.IsFalse(DisplaySettingsPolicy.AreGraphicsSettingsEquivalentForStudy(rCheck, pCheck.settings, windowed));
            Assert.IsTrue(DisplaySettingsPolicy.HasRelevantGraphicsConfigChanged(baseline, pCheck.settings, windowed));

            Assert.IsFalse(DisplaySettingsPolicy.AreGraphicsSettingsEquivalentForStudy(rCheck, pCheck.settings, reduced60));
            Assert.IsTrue(DisplaySettingsPolicy.HasRelevantGraphicsConfigChanged(baseline, pCheck.settings, reduced60));

            Assert.IsFalse(DisplaySettingsPolicy.AreGraphicsSettingsEquivalentForStudy(rCheck, pCheck.settings, uncertain));
            Assert.IsTrue(DisplaySettingsPolicy.HasRelevantGraphicsConfigChanged(baseline, pCheck.settings, uncertain));

            // 2. Exclusive 144Hz -> Borderless 165Hz rejected
            var pEx = new UserProfile();
            pEx.settings.trainingFocus = pCheck.settings.trainingFocus;
            pEx.settings.sessionDurationMinutes = 30;
            pEx.settings.displayConfigured = true;
            pEx.settings.displayMode = DisplayModeSetting.ExclusiveFullScreen;
            pEx.settings.displayWidth = 1920;
            pEx.settings.displayHeight = 1080;
            pEx.settings.displayRefreshNum = 144;
            pEx.settings.displayRefreshDen = 1;
            var exEff = MakeEffective(1920, 1080, 144, 1, DisplayModeSetting.ExclusiveFullScreen);
            Assert.IsTrue(IndividualStudy.Enroll(pEx, skill, Epoch, exEff));
            Assert.IsFalse(DisplaySettingsPolicy.AreGraphicsSettingsEquivalentForStudy(IndividualStudy.Latest(pEx), pEx.settings, baseline));

            // 3. Full Begin + Opening with pending return: control passes, windowed and 60Hz rejected without draw
            void RunScenario(GraphicsConditionRecord eff, bool expectMatch, StudyOutcome expectedPriorOutcome, int expectedDraws)
            {
                var p = SetupSavedProfile(true);
                var r = IndividualStudy.Latest(p);
                var at = Epoch.AddDays(1);
                var plan = new SessionPlan { sessionIndex = 2, individualStudy = true, studyTarget = skill };
                plan.blocks.Add(new BlockSpec { role = BlockRole.AdaptiveCore, skillId = skill, durationSec = 90f });
                var session = new SessionRecord
                {
                    sessionIndex = 2,
                    trainingFocus = p.settings.trainingFocus,
                    sensVariabilityEnabled = false,
                    graphics = eff
                };
                IndividualStudy.Begin(p, plan, session, at.AddMinutes(1), eff);
                var probe = MakeValidOpeningProbe(skill, 2, at.AddMinutes(3), p.settings);
                session.blockResults.Add(probe);
                IndividualStudy.Opening(p, plan, session, probe, () => true);

                Assert.AreEqual(expectMatch, IndividualStudy.Matches(r, p.settings, eff));
                Assert.AreEqual(expectedPriorOutcome, r.days[0].outcome);
                Assert.AreEqual(expectedDraws, r.days.Count);
            }

            RunScenario(baseline, expectMatch: true, expectedPriorOutcome: StudyOutcome.Measured, expectedDraws: 2);
            RunScenario(windowed, expectMatch: false, expectedPriorOutcome: StudyOutcome.Settings, expectedDraws: 1);
            RunScenario(reduced60, expectMatch: false, expectedPriorOutcome: StudyOutcome.Settings, expectedDraws: 1);
            RunScenario(uncertain, expectMatch: false, expectedPriorOutcome: StudyOutcome.Settings, expectedDraws: 1);
        }

        [Test]
        public void TransientNoiseVrrFocusLossAndMinimizationDoNotTriggerPersistentChange()
        {
            var settings = new UserSettings
            {
                displayConfigured = true,
                displayMode = DisplayModeSetting.FullScreenWindow,
                displayWidth = 1920,
                displayHeight = 1080,
                vsyncEnabled = false,
                targetFps = 330
            };
            var baseline = MakeEffective(1920, 1080, 165, 1, DisplayModeSetting.FullScreenWindow);
            var monitor = new DisplaySettingsPolicy.DisplayStabilityMonitor();
            monitor.Reset(baseline);

            // Single transient windowed reading then back to baseline -> must NOT trigger
            var windowed = MakeEffective(1280, 720, 165, 1, DisplayModeSetting.Windowed);
            Assert.IsFalse(monitor.Observe(settings, windowed, isFocused: true, isMinimized: false, hasPendingConfirmation: false, deltaSeconds: 0.5f));
            Assert.IsFalse(monitor.Observe(settings, baseline, isFocused: true, isMinimized: false, hasPendingConfirmation: false, deltaSeconds: 0.5f));
            Assert.AreEqual(0, monitor.DivergentSampleCount);

            // Focus loss, minimization, and pending 15s preview -> must all be ignored
            for (int i = 0; i < 6; i++)
            {
                Assert.IsFalse(monitor.Observe(settings, windowed, isFocused: false, isMinimized: false, hasPendingConfirmation: false, deltaSeconds: 0.5f));
                Assert.IsFalse(monitor.Observe(settings, MakeEffective(0, 0, 165, 1, DisplayModeSetting.Windowed), isFocused: true, isMinimized: true, hasPendingConfirmation: false, deltaSeconds: 0.5f));
                Assert.IsFalse(monitor.Observe(settings, windowed, isFocused: true, isMinimized: false, hasPendingConfirmation: true, deltaSeconds: 0.5f));
            }
            Assert.IsFalse(monitor.ConfirmedChange);

            // VRR rounding (164.70 Hz vs 165.00 Hz) + natural FPS drop -> must NOT trigger
            var vrrAndFpsDrop = MakeEffective(1920, 1080, 16470, 100, DisplayModeSetting.FullScreenWindow);
            vrrAndFpsDrop.avgFpsObserved = 122f;
            vrrAndFpsDrop.onePercentLowFpsObserved = 78f;
            for (int i = 0; i < 6; i++)
                Assert.IsFalse(monitor.Observe(settings, vrrAndFpsDrop, isFocused: true, isMinimized: false, hasPendingConfirmation: false, deltaSeconds: 0.5f));
            Assert.IsFalse(monitor.ConfirmedChange);
        }

        [Test]
        public void PersistentExternalChangeDuringSessionIsDetectedAndInvalidatesStudyFinish()
        {
            var settings = new UserSettings
            {
                trainingFocus = TrainingFocus.Valorant,
                sessionDurationMinutes = 30,
                displayConfigured = true,
                displayMode = DisplayModeSetting.FullScreenWindow,
                displayWidth = 1920,
                displayHeight = 1080,
                vsyncEnabled = false,
                targetFps = 330
            };
            var baseline = MakeEffective(1920, 1080, 165, 1, DisplayModeSetting.FullScreenWindow);
            var monitor = new DisplaySettingsPolicy.DisplayStabilityMonitor();
            monitor.Reset(baseline);

            var sustained60 = MakeEffective(1920, 1080, 60, 1, DisplayModeSetting.FullScreenWindow);
            Assert.IsFalse(monitor.Observe(settings, sustained60, true, false, false, 0.5f));
            Assert.IsFalse(monitor.Observe(settings, sustained60, true, false, false, 0.5f));
            Assert.IsTrue(monitor.Observe(settings, sustained60, true, false, false, 0.5f));
            Assert.IsTrue(monitor.ConfirmedChange);

            // Also verify IndividualStudy.Finish rejects day if graphicsConfigChangesDuringSession > 0
            var p = new UserProfile { settings = settings };
            Assert.IsTrue(IndividualStudy.Enroll(p, SkillId.VAL_FLICK_CONFIRM, Epoch, baseline));
            var r = IndividualStudy.Latest(p);
            r.visits = 1;
            r.days.Add(new StudyDay
            {
                visit = 1,
                session = 1,
                openTicks = Epoch.AddMinutes(1).Ticks,
                planned = 90f,
                arm = StudyArm.Live,
                outcome = StudyOutcome.Started
            });
            var session = new SessionRecord
            {
                sessionIndex = 1,
                studyVisit = 1,
                individualStudy = true,
                finishedPlan = true,
                trainingFocus = TrainingFocus.Valorant,
                graphics = MakeEffective(1920, 1080, 165, 1, DisplayModeSetting.FullScreenWindow)
            };
            session.graphics.graphicsConfigChangesDuringSession = 1;
            IndividualStudy.Finish(p, session, Epoch.AddMinutes(30));
            Assert.AreEqual(StudyOutcome.Incomplete, r.Last.outcome);
        }

        [TestCase(SkillId.VAL_FLICK_CONFIRM)]
        [TestCase(SkillId.OW_REACTIVE_STRAFE)]
        public void PreStartStudyGuardProtectsEntryBeforeBeginWithoutConsumingVisit(SkillId skill)
        {
            var baseline = MakeEffective(1920, 1080, 165, 1, DisplayModeSetting.FullScreenWindow);
            var p = new UserProfile();
            p.settings.trainingFocus = skill == SkillId.VAL_FLICK_CONFIRM ? TrainingFocus.Valorant : TrainingFocus.Overwatch;
            p.settings.sessionDurationMinutes = 30;
            p.settings.displayConfigured = true;
            p.settings.displayMode = DisplayModeSetting.FullScreenWindow;
            p.settings.displayWidth = 1920;
            p.settings.displayHeight = 1080;
            p.settings.targetFps = 330;
            Assert.IsTrue(IndividualStudy.Enroll(p, skill, Epoch, baseline));
            var r = IndividualStudy.Latest(p);
            r.visits = 1;
            r.days.Add(new StudyDay
            {
                visit = 1,
                session = 1,
                openTicks = Epoch.AddMinutes(2).Ticks,
                closeTicks = Epoch.AddMinutes(30).Ticks,
                outcome = StudyOutcome.Awaiting,
                arm = StudyArm.Live
            });

            // Control -> no guard needed
            var okGuard = DisplaySettingsPolicy.EvaluatePreStartStudyGuard(p, baseline, Epoch.AddDays(1));
            Assert.IsFalse(okGuard.requiresDecision);

            // External Windowed -> guard blocks BEFORE Begin, offers restore, leaves visits=1 & Awaiting untouched
            var winGuard = DisplaySettingsPolicy.EvaluatePreStartStudyGuard(p, MakeEffective(1280, 720, 165, 1, DisplayModeSetting.Windowed), Epoch.AddDays(1));
            Assert.IsTrue(winGuard.requiresDecision);
            Assert.IsTrue(winGuard.canAutoRestore);
            Assert.AreEqual(1, r.visits);
            Assert.AreEqual(StudyOutcome.Awaiting, r.Last.outcome);

            // External monitor 60 Hz in Borderless -> guard blocks BEFORE Begin, cannot auto-restore Windows Hz, leaves visits=1 & Awaiting untouched
            var hzGuard = DisplaySettingsPolicy.EvaluatePreStartStudyGuard(p, MakeEffective(1920, 1080, 60, 1, DisplayModeSetting.FullScreenWindow), Epoch.AddDays(1));
            Assert.IsTrue(hzGuard.requiresDecision);
            Assert.IsFalse(hzGuard.canAutoRestore);
            Assert.AreEqual(1, r.visits);
            Assert.AreEqual(StudyOutcome.Awaiting, r.Last.outcome);
        }
    }
}
