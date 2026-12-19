using System;
using System.Collections;
using System.Collections.Generic;
using Kinesis.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Kinesis
{
    public sealed class DisplaySettingsController : MonoBehaviour
    {
        public event Action<float, DisplayApplyPlan> OnPendingCountdownTick;
        public event Action<DisplayApplyPlan> OnDisplayConfirmed;
        public event Action<bool, DisplayApplyPlan> OnDisplayReverted;

        public bool CliDisplayOverride { get; private set; }
        public string RecoveryNotice { get; private set; } = "";
        public bool HasPendingConfirmation { get; private set; }
        public float PendingRemainingSec { get; private set; }
        public DisplayApplyPlan PendingTarget { get; private set; }

        private bool _startupApplied;
        private bool _startupLoggedUnfocused;
        private bool _focusCheckLogged;
        private DisplayApplyPlan _revertTarget;
        private int _lastReportedWholeSecond = -1;

        public static DisplayModeSetting ToSetting(FullScreenMode mode)
        {
            switch (mode)
            {
                case FullScreenMode.ExclusiveFullScreen: return DisplayModeSetting.ExclusiveFullScreen;
                case FullScreenMode.Windowed: return DisplayModeSetting.Windowed;
                default: return DisplayModeSetting.FullScreenWindow;
            }
        }

        public static FullScreenMode ToUnityMode(DisplayModeSetting mode)
        {
            switch (mode)
            {
                case DisplayModeSetting.ExclusiveFullScreen: return FullScreenMode.ExclusiveFullScreen;
                case DisplayModeSetting.Windowed: return FullScreenMode.Windowed;
                default: return FullScreenMode.FullScreenWindow;
            }
        }

        public List<DisplayModeOption> QueryHardwareModes()
        {
            var list = new List<DisplayModeOption>();
            Resolution[] res = Screen.resolutions;
            if (res != null)
            {
                for (int i = 0; i < res.Length; i++)
                {
                    RefreshRate rr = res[i].refreshRateRatio;
                    int num = rr.numerator > int.MaxValue ? int.MaxValue : (int)rr.numerator;
                    int den = rr.denominator > int.MaxValue ? int.MaxValue : (int)rr.denominator;
                    list.Add(new DisplayModeOption(res[i].width, res[i].height, num, den));
                }
            }
            return list;
        }

        public void QueryCurrentMonitor(out int width, out int height, out int refreshNum, out int refreshDen)
        {
            DisplayInfo info = Screen.mainWindowDisplayInfo;
            width = info.width;
            height = info.height;
            refreshNum = info.refreshRate.numerator > int.MaxValue ? int.MaxValue : (int)info.refreshRate.numerator;
            refreshDen = info.refreshRate.denominator > int.MaxValue ? int.MaxValue : (int)info.refreshRate.denominator;

            if (width < DisplaySettingsPolicy.MinWidth || height < DisplaySettingsPolicy.MinHeight)
            {
                Resolution cur = Screen.currentResolution;
                width = cur.width;
                height = cur.height;
                if (refreshNum <= 0 || refreshDen <= 0)
                {
                    refreshNum = cur.refreshRateRatio.numerator > int.MaxValue ? int.MaxValue : (int)cur.refreshRateRatio.numerator;
                    refreshDen = cur.refreshRateRatio.denominator > int.MaxValue ? int.MaxValue : (int)cur.refreshRateRatio.denominator;
                }
            }
        }

        public List<DisplayModeOption> GetSupportedResolutions()
        {
            QueryCurrentMonitor(out int mw, out int mh, out _, out _);
            return DisplaySettingsPolicy.GetSupportedResolutions(QueryHardwareModes(), mw, mh);
        }

        public List<DisplayModeOption> GetSupportedRefreshRates(int width, int height)
        {
            QueryCurrentMonitor(out _, out _, out int rNum, out int rDen);
            return DisplaySettingsPolicy.GetSupportedRefreshRates(QueryHardwareModes(), width, height, rNum, rDen);
        }

        public void ApplyStartupOnce(UserSettings settings, bool isDiagnostics)
        {
            if (_startupApplied) return;
            _startupApplied = true;

            string[] args = Environment.GetCommandLineArgs();
            CliDisplayOverride = DisplaySettingsPolicy.HasExplicitDisplayOverride(args);
            bool isHeadless = SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            bool isStandaloneWindows = true;
#else
            bool isStandaloneWindows = false;
#endif
            if (!isStandaloneWindows || Application.isBatchMode || isHeadless || isDiagnostics)
                return;

            QueryCurrentMonitor(out int mw, out int mh, out int mNum, out int mDen);
            List<DisplayModeOption> modes = QueryHardwareModes();

            DisplayModeSetting initialMode = ToSetting(Screen.fullScreenMode);
            int initialW = Screen.width;
            int initialH = Screen.height;
            double initialHz = DisplaySettingsPolicy.ComputeRefreshHz(mNum, mDen);

            DisplayApplyPlan plan = DisplaySettingsPolicy.ResolveStartupPlan(
                settings,
                isStandaloneWindows,
                Application.isBatchMode,
                isHeadless,
                isDiagnostics,
                args,
                mw,
                mh,
                mNum,
                mDen,
                modes);

            if (plan.recoveredFromIncompatible)
            {
                RecoveryNotice = plan.recoveryReason;
                Debug.LogWarning("[KinesisDisplay] recovery: " + RecoveryNotice);
            }

            bool appliedChange = false;
            if (plan.shouldApply && DisplaySettingsPolicy.NeedsResolutionChange(initialMode, initialW, initialH, initialHz, plan))
            {
                ApplyDisplayPlanNow(plan);
                appliedChange = true;
            }

            StartCoroutine(LogStabilizedStartup(initialMode, initialW, initialH, plan, appliedChange, settings));
        }

        public DisplayApplyPlan BeginPendingDisplayChange(
            DisplayModeSetting mode,
            int width,
            int height,
            int refreshNum,
            int refreshDen,
            UserSettings confirmedSettings)
        {
            QueryCurrentMonitor(out int mw, out int mh, out int mNum, out int mDen);
            List<DisplayModeOption> modes = QueryHardwareModes();

            if (!HasPendingConfirmation)
            {
                _revertTarget = BuildCurrentRevertSnapshot(confirmedSettings, mw, mh, mNum, mDen, modes);
            }

            DisplayApplyPlan plan = DisplaySettingsPolicy.ValidateAndRecover(
                mode, width, height, refreshNum, refreshDen,
                mw, mh, mNum, mDen, modes);

            if (plan.recoveredFromIncompatible)
            {
                RecoveryNotice = plan.recoveryReason;
                Debug.LogWarning("[KinesisDisplay] recovery: " + RecoveryNotice);
            }

            PendingTarget = plan;
            HasPendingConfirmation = true;
            PendingRemainingSec = DisplaySettingsPolicy.ConfirmTimeoutSeconds;
            _lastReportedWholeSecond = Mathf.CeilToInt(PendingRemainingSec);

            if (plan.shouldApply)
                ApplyDisplayPlanNow(plan);

            Debug.Log($"[KinesisDisplay] pending target={plan.mode} {plan.width}x{plan.height}@{plan.RefreshHz:0.##}Hz timeout={DisplaySettingsPolicy.ConfirmTimeoutSeconds:0}s");
            OnPendingCountdownTick?.Invoke(PendingRemainingSec, PendingTarget);
            return plan;
        }

        public void ConfirmPendingDisplayChange(UserSettings settings)
        {
            if (!HasPendingConfirmation || settings == null) return;
            DisplayApplyPlan confirmed = PendingTarget;
            settings.displayConfigured = true;
            settings.displayMode = confirmed.mode;
            settings.displayWidth = confirmed.width;
            settings.displayHeight = confirmed.height;
            if (confirmed.mode == DisplayModeSetting.ExclusiveFullScreen && confirmed.refreshNum > 0 && confirmed.refreshDen > 0)
            {
                settings.displayRefreshNum = confirmed.refreshNum;
                settings.displayRefreshDen = confirmed.refreshDen;
            }
            else
            {
                settings.displayRefreshNum = 0;
                settings.displayRefreshDen = 0;
            }

            HasPendingConfirmation = false;
            PendingRemainingSec = 0f;
            _lastReportedWholeSecond = -1;
            RecoveryNotice = "";

            Debug.Log($"[KinesisDisplay] confirmed mode={confirmed.mode} res={confirmed.width}x{confirmed.height} hz={confirmed.RefreshHz:0.##}");
            StartCoroutine(LogStabilizedTransition("confirmed", confirmed));
            OnDisplayConfirmed?.Invoke(confirmed);
        }

        public void RevertPendingDisplayChange(bool timedOut = false)
        {
            if (!HasPendingConfirmation) return;
            DisplayApplyPlan revert = _revertTarget;
            HasPendingConfirmation = false;
            PendingRemainingSec = 0f;
            _lastReportedWholeSecond = -1;

            if (revert.shouldApply)
                ApplyDisplayPlanNow(revert);

            Debug.Log($"[KinesisDisplay] reverted timeout={timedOut} restored={revert.mode} {revert.width}x{revert.height}@{revert.RefreshHz:0.##}Hz");
            StartCoroutine(LogStabilizedTransition(timedOut ? "reverted-timeout" : "reverted-manual", revert));
            OnDisplayReverted?.Invoke(timedOut, revert);
        }

        public void TickPendingRevert(float unscaledDt)
        {
            if (!HasPendingConfirmation) return;
            PendingRemainingSec -= Math.Max(0f, unscaledDt);
            if (PendingRemainingSec <= 0f)
            {
                RevertPendingDisplayChange(timedOut: true);
                return;
            }
            int sec = Mathf.CeilToInt(PendingRemainingSec);
            if (sec != _lastReportedWholeSecond)
            {
                _lastReportedWholeSecond = sec;
                OnPendingCountdownTick?.Invoke(PendingRemainingSec, PendingTarget);
            }
        }

        public GraphicsConditionRecord CaptureEffectiveGraphicsCondition(UserSettings settings)
        {
            QueryCurrentMonitor(out _, out _, out int rNum, out int rDen);
            Resolution cur = Screen.currentResolution;
            if (Screen.fullScreenMode == FullScreenMode.ExclusiveFullScreen && cur.refreshRateRatio.denominator > 0)
            {
                rNum = cur.refreshRateRatio.numerator > int.MaxValue ? int.MaxValue : (int)cur.refreshRateRatio.numerator;
                rDen = cur.refreshRateRatio.denominator > int.MaxValue ? int.MaxValue : (int)cur.refreshRateRatio.denominator;
            }
            bool reliableHz = DisplaySettingsPolicy.TryGetReliableRefreshHz(rNum, rDen, 0f, false, out double hz);
            return new GraphicsConditionRecord
            {
                captured = true,
                effectiveMode = ToSetting(Screen.fullScreenMode),
                effectiveWidth = Screen.width,
                effectiveHeight = Screen.height,
                effectiveRefreshNum = reliableHz ? rNum : 0,
                effectiveRefreshDen = reliableHz ? rDen : 0,
                effectiveRefreshHz = reliableHz ? (float)hz : 0f,
                refreshRateUncertain = !reliableHz,
                vsyncEnabled = settings != null && settings.vsyncEnabled,
                targetFps = settings != null ? settings.targetFps : 0,
                cliDisplayOverride = CliDisplayOverride,
                displayConfigured = settings != null && settings.displayConfigured
            };
        }

        public DisplayApplyPlan RestoreDisplayForStudy(IndividualRun run, UserSettings settings)
        {
            if (run == null || settings == null) return new DisplayApplyPlan { shouldApply = false };
            settings.vsyncEnabled = run.vsync;
            settings.targetFps = run.fps;

            QueryCurrentMonitor(out int mw, out int mh, out int mNum, out int mDen);
            List<DisplayModeOption> modes = QueryHardwareModes();
            int targetW = run.displayWidth >= DisplaySettingsPolicy.MinWidth ? run.displayWidth : mw;
            int targetH = run.displayHeight >= DisplaySettingsPolicy.MinHeight ? run.displayHeight : mh;

            DisplayApplyPlan plan = DisplaySettingsPolicy.ValidateAndRecover(
                run.displayMode, targetW, targetH, run.displayRefreshNum, run.displayRefreshDen,
                mw, mh, mNum, mDen, modes);

            if (plan.shouldApply)
            {
                ApplyDisplayPlanNow(plan);
                if (!plan.recoveredFromIncompatible)
                {
                    settings.displayConfigured = true;
                    settings.displayMode = plan.mode;
                    settings.displayWidth = plan.width;
                    settings.displayHeight = plan.height;
                    if (plan.mode == DisplayModeSetting.ExclusiveFullScreen && plan.refreshNum > 0 && plan.refreshDen > 0)
                    {
                        settings.displayRefreshNum = plan.refreshNum;
                        settings.displayRefreshDen = plan.refreshDen;
                    }
                    else
                    {
                        settings.displayRefreshNum = 0;
                        settings.displayRefreshDen = 0;
                    }
                }
            }

            Debug.Log($"[KinesisDisplay] study-restore target={plan.mode} {plan.width}x{plan.height}@{plan.RefreshHz:0.##}Hz recovered={plan.recoveredFromIncompatible}");
            return plan;
        }

        public void NotifyApplicationFocus(bool focused)
        {
            // Strictly read-only diagnostic check when startup completed unfocused; never re-applies SetResolution on focus.
            if (focused && _startupLoggedUnfocused && !_focusCheckLogged)
            {
                _focusCheckLogged = true;
                StartCoroutine(LogReadOnlyFocusCheck());
            }
        }

        private DisplayApplyPlan BuildCurrentRevertSnapshot(
            UserSettings confirmedSettings,
            int mw,
            int mh,
            int mNum,
            int mDen,
            List<DisplayModeOption> modes)
        {
            if (confirmedSettings != null && confirmedSettings.displayConfigured)
            {
                return DisplaySettingsPolicy.ValidateAndRecover(
                    confirmedSettings.displayMode,
                    confirmedSettings.displayWidth,
                    confirmedSettings.displayHeight,
                    confirmedSettings.displayRefreshNum,
                    confirmedSettings.displayRefreshDen,
                    mw, mh, mNum, mDen, modes);
            }

            DisplayModeSetting curMode = ToSetting(Screen.fullScreenMode);
            int w = Screen.width >= DisplaySettingsPolicy.MinWidth ? Screen.width : mw;
            int h = Screen.height >= DisplaySettingsPolicy.MinHeight ? Screen.height : mh;
            return new DisplayApplyPlan
            {
                shouldApply = w >= DisplaySettingsPolicy.MinWidth && h >= DisplaySettingsPolicy.MinHeight,
                mode = curMode,
                width = w,
                height = h,
                refreshNum = mNum,
                refreshDen = mDen
            };
        }

        private static void ApplyDisplayPlanNow(DisplayApplyPlan plan)
        {
            FullScreenMode unityMode = ToUnityMode(plan.mode);
            if (plan.mode == DisplayModeSetting.ExclusiveFullScreen && plan.refreshNum > 0 && plan.refreshDen > 0)
            {
                var rate = new RefreshRate { numerator = (uint)plan.refreshNum, denominator = (uint)plan.refreshDen };
                Screen.SetResolution(plan.width, plan.height, unityMode, rate);
            }
            else if (plan.mode == DisplayModeSetting.FullScreenWindow && plan.refreshNum > 0 && plan.refreshDen > 0)
            {
                var rate = new RefreshRate { numerator = (uint)plan.refreshNum, denominator = (uint)plan.refreshDen };
                Screen.SetResolution(plan.width, plan.height, unityMode, rate);
            }
            else
            {
                Screen.SetResolution(plan.width, plan.height, unityMode);
            }
        }

        private IEnumerator LogStabilizedStartup(
            DisplayModeSetting initialMode,
            int initialW,
            int initialH,
            DisplayApplyPlan plan,
            bool appliedChange,
            UserSettings settings)
        {
            yield return null;
            if (appliedChange)
            {
                float deadline = Time.realtimeSinceStartup + 3.0f;
                while (Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                    if (ToSetting(Screen.fullScreenMode) == plan.mode &&
                        Screen.width == plan.width &&
                        Screen.height == plan.height)
                    {
                        yield return null;
                        yield return null;
                        break;
                    }
                }
            }
            else
            {
                yield return null;
            }

            QueryCurrentMonitor(out int mw, out int mh, out int mNum, out int mDen);
            double mHz = DisplaySettingsPolicy.ComputeRefreshHz(mNum, mDen);
            double curHz = Screen.currentResolution.refreshRateRatio.denominator > 0
                ? Screen.currentResolution.refreshRateRatio.value
                : mHz;
            bool focusedNow = Application.isFocused;
            if (!focusedNow) _startupLoggedUnfocused = true;
            Debug.Log(
                $"[KinesisDisplay] startup cliOverride={CliDisplayOverride} applied={appliedChange} focused={focusedNow} " +
                $"initial={initialMode} {initialW}x{initialH} " +
                $"target={plan.mode} {plan.width}x{plan.height}@{plan.RefreshHz:0.##}Hz " +
                $"final={ToSetting(Screen.fullScreenMode)} {Screen.width}x{Screen.height}@{curHz:0.##}Hz " +
                $"monitor={mw}x{mh}@{mHz:0.##}Hz vsync={QualitySettings.vSyncCount} targetFps={Application.targetFrameRate} " +
                $"configured={(settings != null && settings.displayConfigured)} recovered={plan.recoveredFromIncompatible}");
        }

        private IEnumerator LogReadOnlyFocusCheck()
        {
            float deadline = Time.realtimeSinceStartup + 0.6f;
            while (Time.realtimeSinceStartup < deadline)
                yield return null;
            QueryCurrentMonitor(out int mw, out int mh, out int mNum, out int mDen);
            double mHz = DisplaySettingsPolicy.ComputeRefreshHz(mNum, mDen);
            double curHz = Screen.currentResolution.refreshRateRatio.denominator > 0
                ? Screen.currentResolution.refreshRateRatio.value
                : mHz;
            Debug.Log(
                $"[KinesisDisplay] focus-check focused={Application.isFocused} " +
                $"effective={ToSetting(Screen.fullScreenMode)} {Screen.width}x{Screen.height}@{curHz:0.##}Hz " +
                $"monitor={mw}x{mh}@{mHz:0.##}Hz vsync={QualitySettings.vSyncCount} targetFps={Application.targetFrameRate}");
        }

        private IEnumerator LogStabilizedTransition(string tag, DisplayApplyPlan plan)
        {
            float elapsed = 0f;
            while (elapsed < 2.0f)
            {
                yield return null;
                elapsed += Time.unscaledDeltaTime;
                if (ToSetting(Screen.fullScreenMode) == plan.mode &&
                    Screen.width == plan.width &&
                    Screen.height == plan.height)
                {
                    yield return null;
                    yield return null;
                    break;
                }
            }
            double curHz = Screen.currentResolution.refreshRateRatio.denominator > 0
                ? Screen.currentResolution.refreshRateRatio.value
                : 0.0;
            Debug.Log($"[KinesisDisplay] {tag} effective={ToSetting(Screen.fullScreenMode)} {Screen.width}x{Screen.height}@{curHz:0.##}Hz vsync={QualitySettings.vSyncCount} targetFps={Application.targetFrameRate}");
        }
    }
}
