using System;
using System.Collections.Generic;

namespace Kinesis.Core
{
    public struct DisplayModeOption
    {
        public int width;
        public int height;
        public int refreshNum;
        public int refreshDen;

        public DisplayModeOption(int width, int height, int refreshNum = 0, int refreshDen = 0)
        {
            this.width = width;
            this.height = height;
            this.refreshNum = refreshNum;
            this.refreshDen = refreshDen;
        }

        public double RefreshHz => DisplaySettingsPolicy.ComputeRefreshHz(refreshNum, refreshDen);
    }

    public struct DisplayApplyPlan
    {
        public bool shouldApply;
        public bool recoveredFromIncompatible;
        public string recoveryReason;
        public DisplayModeSetting mode;
        public int width;
        public int height;
        public int refreshNum;
        public int refreshDen;

        public double RefreshHz => DisplaySettingsPolicy.ComputeRefreshHz(refreshNum, refreshDen);
    }

    public static class DisplaySettingsPolicy
    {
        public const int MinWidth = 640;
        public const int MinHeight = 480;
        public const int MinCustomFps = 30;
        public const int MaxCustomFps = 1000;
        public const float ConfirmTimeoutSeconds = 15f;
        public const double RefreshToleranceHz = 0.50;
        public const double RefreshDedupToleranceHz = 0.05;
        public const double MinReliableRefreshHz = 20.0;
        public const double MaxReliableRefreshHz = 1000.0;
        public const float PersistentChangeMinSeconds = 1.5f;
        public const int PersistentChangeMinSamples = 3;

        public static readonly int[] FpsPresets = { 165, 240, 330, 0 };

        public static double ComputeRefreshHz(int num, int den)
        {
            if (num <= 0 || den <= 0) return 0.0;
            return (double)num / den;
        }

        public static bool IsValidMode(DisplayModeSetting mode) =>
            mode == DisplayModeSetting.FullScreenWindow ||
            mode == DisplayModeSetting.ExclusiveFullScreen ||
            mode == DisplayModeSetting.Windowed;

        public static int NormalizeTargetFps(int fps)
        {
            if (fps <= 0) return 0;
            if (fps < MinCustomFps) return MinCustomFps;
            if (fps > MaxCustomFps) return MaxCustomFps;
            return fps;
        }

        public static bool HasExplicitDisplayOverride(string[] args)
        {
            if (args == null || args.Length == 0) return false;
            for (int i = 0; i < args.Length; i++)
            {
                string raw = args[i];
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string arg = raw.Trim();
                int eq = arg.IndexOf('=');
                string key = eq >= 0 ? arg.Substring(0, eq) : arg;

                if (string.Equals(key, "-screen-fullscreen", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(key, "-screen-width", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(key, "-screen-height", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(key, "-popupwindow", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(key, "-window-mode", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(key, "-batchmode", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(key, "-nographics", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(key, "-kinesisVerify", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public static List<DisplayModeOption> GetSupportedResolutions(
            IReadOnlyList<DisplayModeOption> hardwareModes,
            int nativeWidth,
            int nativeHeight)
        {
            var unique = new List<DisplayModeOption>();
            void TryAdd(int w, int h)
            {
                if (w < MinWidth || h < MinHeight) return;
                for (int i = 0; i < unique.Count; i++)
                {
                    if (unique[i].width == w && unique[i].height == h) return;
                }
                unique.Add(new DisplayModeOption(w, h));
            }

            if (hardwareModes != null)
            {
                for (int i = 0; i < hardwareModes.Count; i++)
                    TryAdd(hardwareModes[i].width, hardwareModes[i].height);
            }
            TryAdd(nativeWidth, nativeHeight);

            unique.Sort((a, b) =>
            {
                long areaCmp = ((long)b.width * b.height).CompareTo((long)a.width * a.height);
                if (areaCmp != 0) return (int)areaCmp;
                int wCmp = b.width.CompareTo(a.width);
                return wCmp != 0 ? wCmp : b.height.CompareTo(a.height);
            });
            return unique;
        }

        public static List<DisplayModeOption> GetSupportedRefreshRates(
            IReadOnlyList<DisplayModeOption> hardwareModes,
            int width,
            int height,
            int nativeRefreshNum,
            int nativeRefreshDen)
        {
            var rates = new List<DisplayModeOption>();
            void TryAdd(int num, int den)
            {
                double hz = ComputeRefreshHz(num, den);
                if (hz < 20.0 || hz > 1000.0) return;
                for (int i = 0; i < rates.Count; i++)
                {
                    if (Math.Abs(rates[i].RefreshHz - hz) <= RefreshDedupToleranceHz) return;
                }
                rates.Add(new DisplayModeOption(width, height, num, den));
            }

            if (hardwareModes != null)
            {
                for (int i = 0; i < hardwareModes.Count; i++)
                {
                    var m = hardwareModes[i];
                    if (m.width == width && m.height == height)
                        TryAdd(m.refreshNum, m.refreshDen);
                }
            }
            if (rates.Count == 0)
                TryAdd(nativeRefreshNum, nativeRefreshDen);

            rates.Sort((a, b) => b.RefreshHz.CompareTo(a.RefreshHz));
            return rates;
        }

        public static DisplayApplyPlan ResolveStartupPlan(
            UserSettings settings,
            bool isStandaloneWindows,
            bool isBatchMode,
            bool isHeadless,
            bool isDiagnostics,
            string[] args,
            int nativeWidth,
            int nativeHeight,
            int nativeRefreshNum,
            int nativeRefreshDen,
            IReadOnlyList<DisplayModeOption> supportedModes)
        {
            if (!isStandaloneWindows || isBatchMode || isHeadless || isDiagnostics || HasExplicitDisplayOverride(args))
                return new DisplayApplyPlan { shouldApply = false };

            if (nativeWidth < MinWidth || nativeHeight < MinHeight)
            {
                var resolutions = GetSupportedResolutions(supportedModes, 0, 0);
                if (resolutions.Count > 0)
                {
                    nativeWidth = resolutions[0].width;
                    nativeHeight = resolutions[0].height;
                }
                else
                {
                    return new DisplayApplyPlan { shouldApply = false };
                }
            }

            if (settings == null || !settings.displayConfigured)
            {
                return new DisplayApplyPlan
                {
                    shouldApply = true,
                    recoveredFromIncompatible = false,
                    recoveryReason = "",
                    mode = DisplayModeSetting.FullScreenWindow,
                    width = nativeWidth,
                    height = nativeHeight,
                    refreshNum = nativeRefreshNum > 0 && nativeRefreshDen > 0 ? nativeRefreshNum : 0,
                    refreshDen = nativeRefreshNum > 0 && nativeRefreshDen > 0 ? nativeRefreshDen : 0
                };
            }

            return ValidateAndRecover(
                settings.displayMode,
                settings.displayWidth,
                settings.displayHeight,
                settings.displayRefreshNum,
                settings.displayRefreshDen,
                nativeWidth,
                nativeHeight,
                nativeRefreshNum,
                nativeRefreshDen,
                supportedModes);
        }

        public static DisplayApplyPlan ValidateAndRecover(
            DisplayModeSetting requestedMode,
            int requestedWidth,
            int requestedHeight,
            int requestedRefreshNum,
            int requestedRefreshDen,
            int nativeWidth,
            int nativeHeight,
            int nativeRefreshNum,
            int nativeRefreshDen,
            IReadOnlyList<DisplayModeOption> supportedModes)
        {
            int safeNativeNum = nativeRefreshNum > 0 && nativeRefreshDen > 0 ? nativeRefreshNum : 0;
            int safeNativeDen = nativeRefreshNum > 0 && nativeRefreshDen > 0 ? nativeRefreshDen : 0;

            DisplayApplyPlan FallbackBorderless(string reason) => new DisplayApplyPlan
            {
                shouldApply = nativeWidth >= MinWidth && nativeHeight >= MinHeight,
                recoveredFromIncompatible = true,
                recoveryReason = reason,
                mode = DisplayModeSetting.FullScreenWindow,
                width = nativeWidth,
                height = nativeHeight,
                refreshNum = safeNativeNum,
                refreshDen = safeNativeDen
            };

            if (!IsValidMode(requestedMode))
                return FallbackBorderless("Modo de tela salvo inválido; restaurado para tela cheia sem bordas nativa.");

            var resolutions = GetSupportedResolutions(supportedModes, nativeWidth, nativeHeight);
            bool hasSupportedList = supportedModes != null && supportedModes.Count > 0;
            bool isNativeSize = requestedWidth == nativeWidth && requestedHeight == nativeHeight;
            bool isKnownResolution = isNativeSize || resolutions.Exists(r => r.width == requestedWidth && r.height == requestedHeight);

            if (requestedMode == DisplayModeSetting.FullScreenWindow)
            {
                bool invalidSize = requestedWidth < MinWidth || requestedHeight < MinHeight ||
                    (nativeWidth >= MinWidth && requestedWidth > nativeWidth) ||
                    (nativeHeight >= MinHeight && requestedHeight > nativeHeight) ||
                    (hasSupportedList && !isKnownResolution);
                if (invalidSize)
                    return FallbackBorderless("Resolução salva incompatível com o monitor atual; restaurada resolução nativa sem bordas.");

                return new DisplayApplyPlan
                {
                    shouldApply = true,
                    recoveredFromIncompatible = false,
                    recoveryReason = "",
                    mode = DisplayModeSetting.FullScreenWindow,
                    width = requestedWidth,
                    height = requestedHeight,
                    refreshNum = safeNativeNum,
                    refreshDen = safeNativeDen
                };
            }

            if (requestedMode == DisplayModeSetting.Windowed)
            {
                bool invalidWindow = requestedWidth < MinWidth || requestedHeight < MinHeight ||
                    (nativeWidth >= MinWidth && requestedWidth > nativeWidth) ||
                    (nativeHeight >= MinHeight && requestedHeight > nativeHeight);
                if (invalidWindow)
                {
                    for (int i = 0; i < resolutions.Count; i++)
                    {
                        var r = resolutions[i];
                        if (r.width <= nativeWidth && r.height <= nativeHeight && (r.width < nativeWidth || r.height < nativeHeight))
                        {
                            return new DisplayApplyPlan
                            {
                                shouldApply = true,
                                recoveredFromIncompatible = true,
                                recoveryReason = "Tamanho de janela salvo incompatível com o monitor; ajustado para resolução suportada.",
                                mode = DisplayModeSetting.Windowed,
                                width = r.width,
                                height = r.height,
                                refreshNum = safeNativeNum,
                                refreshDen = safeNativeDen
                            };
                        }
                    }
                    return FallbackBorderless("Tamanho de janela salvo incompatível; restaurado para tela cheia sem bordas nativa.");
                }

                return new DisplayApplyPlan
                {
                    shouldApply = true,
                    recoveredFromIncompatible = false,
                    recoveryReason = "",
                    mode = DisplayModeSetting.Windowed,
                    width = requestedWidth,
                    height = requestedHeight,
                    refreshNum = safeNativeNum,
                    refreshDen = safeNativeDen
                };
            }

            // ExclusiveFullScreen
            if (requestedWidth < MinWidth || requestedHeight < MinHeight || (hasSupportedList && !isKnownResolution))
                return FallbackBorderless("Resolução exclusiva salva incompatível com o monitor atual; restaurada tela cheia sem bordas nativa.");

            var rates = GetSupportedRefreshRates(supportedModes, requestedWidth, requestedHeight, nativeRefreshNum, nativeRefreshDen);
            double reqHz = ComputeRefreshHz(requestedRefreshNum, requestedRefreshDen);
            if (rates.Count > 0)
            {
                if (reqHz <= 0.0)
                {
                    return new DisplayApplyPlan
                    {
                        shouldApply = true,
                        recoveredFromIncompatible = false,
                        recoveryReason = "",
                        mode = DisplayModeSetting.ExclusiveFullScreen,
                        width = requestedWidth,
                        height = requestedHeight,
                        refreshNum = rates[0].refreshNum,
                        refreshDen = rates[0].refreshDen
                    };
                }

                DisplayModeOption best = rates[0];
                double bestDiff = Math.Abs(best.RefreshHz - reqHz);
                for (int i = 1; i < rates.Count; i++)
                {
                    double diff = Math.Abs(rates[i].RefreshHz - reqHz);
                    if (diff < bestDiff)
                    {
                        best = rates[i];
                        bestDiff = diff;
                    }
                }

                bool recoveredRate = bestDiff > RefreshToleranceHz;
                return new DisplayApplyPlan
                {
                    shouldApply = true,
                    recoveredFromIncompatible = recoveredRate,
                    recoveryReason = recoveredRate ? "Frequência exclusiva salva indisponível neste monitor; ajustada para a frequência suportada mais próxima." : "",
                    mode = DisplayModeSetting.ExclusiveFullScreen,
                    width = requestedWidth,
                    height = requestedHeight,
                    refreshNum = best.refreshNum,
                    refreshDen = best.refreshDen
                };
            }

            return new DisplayApplyPlan
            {
                shouldApply = true,
                recoveredFromIncompatible = false,
                recoveryReason = "",
                mode = DisplayModeSetting.ExclusiveFullScreen,
                width = requestedWidth,
                height = requestedHeight,
                refreshNum = reqHz > 0.0 ? requestedRefreshNum : safeNativeNum,
                refreshDen = reqHz > 0.0 ? requestedRefreshDen : safeNativeDen
            };
        }

        public static bool NeedsResolutionChange(
            DisplayModeSetting currentMode,
            int currentWidth,
            int currentHeight,
            double currentRefreshHz,
            DisplayApplyPlan plan)
        {
            if (!plan.shouldApply) return false;
            if (currentMode != plan.mode || currentWidth != plan.width || currentHeight != plan.height)
                return true;
            if (plan.mode == DisplayModeSetting.ExclusiveFullScreen)
            {
                double targetHz = plan.RefreshHz;
                if (targetHz > 0.0 && currentRefreshHz > 0.0 && Math.Abs(currentRefreshHz - targetHz) > RefreshToleranceHz)
                    return true;
            }
            return false;
        }

        public static bool TryGetReliableRefreshHz(int num, int den, float fallbackHz, bool uncertain, out double hz)
        {
            hz = 0.0;
            if (uncertain) return false;
            double candidate = ComputeRefreshHz(num, den);
            if (candidate <= 0.0 && fallbackHz > 0f && !float.IsNaN(fallbackHz) && !float.IsInfinity(fallbackHz))
                candidate = fallbackHz;
            if (candidate < MinReliableRefreshHz || candidate > MaxReliableRefreshHz)
                return false;
            hz = candidate;
            return true;
        }

        public static void CaptureStudyGraphicsLock(IndividualRun run, UserSettings settings, GraphicsConditionRecord effective = null)
        {
            if (run == null || settings == null) return;
            run.vsync = settings.vsyncEnabled;
            run.graphicsLocked = true;

            bool hasEffective = effective != null && effective.captured &&
                effective.effectiveWidth >= MinWidth && effective.effectiveHeight >= MinHeight;

            if (hasEffective)
            {
                run.displayMode = effective.effectiveMode;
                run.displayWidth = effective.effectiveWidth;
                run.displayHeight = effective.effectiveHeight;
                if (TryGetReliableRefreshHz(effective.effectiveRefreshNum, effective.effectiveRefreshDen, effective.effectiveRefreshHz, effective.refreshRateUncertain, out double effHz))
                {
                    if (effective.effectiveRefreshNum > 0 && effective.effectiveRefreshDen > 0)
                    {
                        run.displayRefreshNum = effective.effectiveRefreshNum;
                        run.displayRefreshDen = effective.effectiveRefreshDen;
                    }
                    else
                    {
                        run.displayRefreshNum = (int)Math.Round(effHz * 100.0);
                        run.displayRefreshDen = 100;
                    }
                }
                else
                {
                    run.displayRefreshNum = 0;
                    run.displayRefreshDen = 0;
                }
                return;
            }

            run.displayMode = settings.displayMode;
            run.displayWidth = settings.displayConfigured ? settings.displayWidth : 0;
            run.displayHeight = settings.displayConfigured ? settings.displayHeight : 0;
            if (settings.displayConfigured && settings.displayMode == DisplayModeSetting.ExclusiveFullScreen &&
                TryGetReliableRefreshHz(settings.displayRefreshNum, settings.displayRefreshDen, 0f, false, out _))
            {
                run.displayRefreshNum = settings.displayRefreshNum;
                run.displayRefreshDen = settings.displayRefreshDen;
            }
            else
            {
                run.displayRefreshNum = 0;
                run.displayRefreshDen = 0;
            }
        }

        public static bool AreGraphicsSettingsEquivalentForStudy(
            IndividualRun run,
            UserSettings settings,
            GraphicsConditionRecord effective = null)
        {
            if (run == null || settings == null) return false;
            if (settings.vsyncEnabled != run.vsync) return false;
            if (!run.graphicsLocked) return true;

            bool hasEffective = effective != null && effective.captured &&
                effective.effectiveWidth >= MinWidth && effective.effectiveHeight >= MinHeight;

            if (!hasEffective && !settings.displayConfigured)
            {
                // Without a live runtime display snapshot or explicit user display settings,
                // only VSync (checked above) and targetFps (checked in IndividualStudy.Matches) apply.
                return true;
            }

            bool runHasHz = TryGetReliableRefreshHz(run.displayRefreshNum, run.displayRefreshDen, 0f, false, out double runHz);

            if (hasEffective)
            {
                if (effective.vsyncEnabled != run.vsync) return false;
                if (effective.effectiveMode != run.displayMode) return false;
                if (run.displayWidth > 0 && run.displayHeight > 0 &&
                    (effective.effectiveWidth != run.displayWidth || effective.effectiveHeight != run.displayHeight))
                    return false;

                bool effHasHz = TryGetReliableRefreshHz(effective.effectiveRefreshNum, effective.effectiveRefreshDen, effective.effectiveRefreshHz, effective.refreshRateUncertain, out double effHz);
                if (runHasHz)
                {
                    // Do not invent a nominal refresh rate if the OS/driver did not supply a reliable one.
                    if (!effHasHz) return false;
                    if (Math.Abs(effHz - runHz) > RefreshToleranceHz) return false;
                }
            }

            if (settings.displayConfigured)
            {
                if (settings.displayMode != run.displayMode) return false;
                if (run.displayWidth > 0 && run.displayHeight > 0 && settings.displayWidth > 0 && settings.displayHeight > 0 &&
                    (settings.displayWidth != run.displayWidth || settings.displayHeight != run.displayHeight))
                    return false;
                if (run.displayWidth == 0 && !hasEffective && settings.displayWidth > 0 && settings.displayHeight > 0)
                    return false;
                if (settings.displayMode == DisplayModeSetting.ExclusiveFullScreen && runHasHz &&
                    TryGetReliableRefreshHz(settings.displayRefreshNum, settings.displayRefreshDen, 0f, false, out double cfgHz) &&
                    Math.Abs(cfgHz - runHz) > RefreshToleranceHz)
                    return false;
            }

            return true;
        }

        public static bool HasRelevantGraphicsConfigChanged(
            GraphicsConditionRecord sessionStart,
            UserSettings currentSettings,
            GraphicsConditionRecord currentEffective = null)
        {
            if (sessionStart == null || !sessionStart.captured || currentSettings == null) return false;
            if (currentSettings.vsyncEnabled != sessionStart.vsyncEnabled) return true;
            if (currentSettings.targetFps != sessionStart.targetFps) return true;

            bool startHasHz = TryGetReliableRefreshHz(sessionStart.effectiveRefreshNum, sessionStart.effectiveRefreshDen, sessionStart.effectiveRefreshHz, sessionStart.refreshRateUncertain, out double startHz);
            bool hasEffective = currentEffective != null && currentEffective.captured &&
                currentEffective.effectiveWidth >= MinWidth && currentEffective.effectiveHeight >= MinHeight;

            if (hasEffective)
            {
                if (currentEffective.vsyncEnabled != sessionStart.vsyncEnabled) return true;
                if (currentEffective.effectiveMode != sessionStart.effectiveMode) return true;
                if (sessionStart.effectiveWidth > 0 && sessionStart.effectiveHeight > 0 &&
                    (currentEffective.effectiveWidth != sessionStart.effectiveWidth || currentEffective.effectiveHeight != sessionStart.effectiveHeight))
                    return true;
                if (startHasHz)
                {
                    bool curHasHz = TryGetReliableRefreshHz(currentEffective.effectiveRefreshNum, currentEffective.effectiveRefreshDen, currentEffective.effectiveRefreshHz, currentEffective.refreshRateUncertain, out double curHz);
                    if (!curHasHz || Math.Abs(curHz - startHz) > RefreshToleranceHz) return true;
                }
            }

            if (currentSettings.displayConfigured)
            {
                if (currentSettings.displayMode != sessionStart.effectiveMode) return true;
                if (currentSettings.displayWidth > 0 && sessionStart.effectiveWidth > 0 &&
                    (currentSettings.displayWidth != sessionStart.effectiveWidth || currentSettings.displayHeight != sessionStart.effectiveHeight))
                    return true;
                if (currentSettings.displayMode == DisplayModeSetting.ExclusiveFullScreen && startHasHz &&
                    TryGetReliableRefreshHz(currentSettings.displayRefreshNum, currentSettings.displayRefreshDen, 0f, false, out double cfgHz) &&
                    Math.Abs(cfgHz - startHz) > RefreshToleranceHz)
                    return true;
            }

            return false;
        }

        public sealed class StudyStartGuardResult
        {
            public bool requiresDecision;
            public bool canAutoRestore;
            public string reasonPt = "";
            public string expectedSummaryPt = "";
            public string currentSummaryPt = "";
        }

        public static StudyStartGuardResult EvaluatePreStartStudyGuard(
            UserProfile profile,
            GraphicsConditionRecord effective,
            DateTime now)
        {
            var res = new StudyStartGuardResult();
            if (profile == null || profile.settings == null) return res;
            var run = IndividualStudy.Latest(profile);
            if (run == null || run.status != StudyStatus.Active) return res;
            if (now.Ticks - run.start > TimeSpan.FromDays(IndividualStudy.MaxDays).Ticks) return res;
            if (IndividualStudy.Matches(run, profile.settings, effective)) return res;

            res.requiresDecision = true;
            bool runHasHz = TryGetReliableRefreshHz(run.displayRefreshNum, run.displayRefreshDen, 0f, false, out double runHz);
            string runHzStr = runHasHz ? $" @ {runHz:0.##} Hz" : "";
            string runResStr = run.displayWidth > 0 && run.displayHeight > 0 ? $"{run.displayWidth}×{run.displayHeight}" : "resolução original";
            string runFpsStr = run.fps <= 0 ? "FPS Livre" : $"{run.fps} FPS";
            res.expectedSummaryPt = $"{FormatModePt(run.displayMode)} • {runResStr}{runHzStr} • {(run.vsync ? "VSync Ligado" : "VSync Desligado")} • {runFpsStr}";

            bool hasEff = effective != null && effective.captured && effective.effectiveWidth >= MinWidth && effective.effectiveHeight >= MinHeight;
            bool effHasHz = hasEff && TryGetReliableRefreshHz(effective.effectiveRefreshNum, effective.effectiveRefreshDen, effective.effectiveRefreshHz, effective.refreshRateUncertain, out double effHz);
            double curHzVal = effHasHz ? ComputeRefreshHz(effective.effectiveRefreshNum, effective.effectiveRefreshDen) : 0.0;
            if (effHasHz && curHzVal <= 0.0) curHzVal = effective.effectiveRefreshHz;
            string curHzStr = effHasHz ? $" @ {curHzVal:0.##} Hz" : (hasEff && effective.refreshRateUncertain ? " (taxa nominal incerta)" : "");
            string curModeStr = hasEff ? FormatModePt(effective.effectiveMode) : FormatModePt(profile.settings.displayMode);
            string curResStr = hasEff ? $"{effective.effectiveWidth}×{effective.effectiveHeight}" : (profile.settings.displayWidth > 0 ? $"{profile.settings.displayWidth}×{profile.settings.displayHeight}" : "atual");
            string curFpsStr = profile.settings.targetFps <= 0 ? "FPS Livre" : $"{profile.settings.targetFps} FPS";
            res.currentSummaryPt = $"{curModeStr} • {curResStr}{curHzStr} • {(profile.settings.vsyncEnabled ? "VSync Ligado" : "VSync Desligado")} • {curFpsStr}";

            bool externalMonitorHzMismatch = hasEff && runHasHz &&
                run.displayMode != DisplayModeSetting.ExclusiveFullScreen &&
                (!effHasHz || Math.Abs(curHzVal - runHz) > RefreshToleranceHz);
            bool nonGraphicsMismatch = !IndividualStudy.Supports(profile.settings, run.target) ||
                IndividualStudy.Minutes(profile.settings) != run.minutes ||
                profile.settings.trainingFocus != run.focus ||
                Math.Abs(profile.settings.owSensitivity - run.sensitivity) >= .001f ||
                Math.Abs(profile.settings.fovHorizontal - run.fov) >= .01f ||
                Math.Abs(profile.settings.adsSensScale - run.ads) >= .001f ||
                Math.Abs(profile.settings.effectiveDpi - run.dpi) >= .01f ||
                (profile.settings.botModelName ?? "") != (run.model ?? "");

            res.canAutoRestore = !nonGraphicsMismatch && !externalMonitorHzMismatch &&
                (effective == null || !effective.cliDisplayOverride);

            if (hasEff && effective.refreshRateUncertain && runHasHz)
                res.reasonPt = "O sistema não informou uma taxa nominal confiável do monitor para validar o Estudo Individual.";
            else if (externalMonitorHzMismatch)
                res.reasonPt = "A frequência atual do monitor diverge da registrada no Estudo Individual. Ajuste no Windows antes de treinar ou treine fora do estudo.";
            else if (nonGraphicsMismatch)
                res.reasonPt = "As configurações atuais de treino/mira divergem do Estudo Individual ativo.";
            else
                res.reasonPt = "As condições gráficas atuais divergem das registradas no Estudo Individual ativo. Nenhuma visita foi consumida.";

            return res;
        }

        public sealed class DisplayStabilityMonitor
        {
            private GraphicsConditionRecord _baseline;
            private int _divergentSamples;
            private float _divergentSeconds;

            public bool ConfirmedChange { get; private set; }
            public int DivergentSampleCount => _divergentSamples;
            public float DivergentDurationSec => _divergentSeconds;

            public void Reset(GraphicsConditionRecord baseline)
            {
                _baseline = baseline;
                _divergentSamples = 0;
                _divergentSeconds = 0f;
                ConfirmedChange = false;
            }

            public bool Observe(
                UserSettings settings,
                GraphicsConditionRecord sample,
                bool isFocused,
                bool isMinimized,
                bool hasPendingConfirmation,
                float deltaSeconds)
            {
                if (ConfirmedChange) return true;
                if (_baseline == null || !_baseline.captured || settings == null) return false;
                // Ignore transient non-focused, minimized, or unconfirmed preview states.
                if (!isFocused || isMinimized || hasPendingConfirmation) return false;
                if (sample == null || !sample.captured || sample.effectiveWidth < MinWidth || sample.effectiveHeight < MinHeight)
                    return false;

                if (!HasRelevantGraphicsConfigChanged(_baseline, settings, sample))
                {
                    _divergentSamples = 0;
                    _divergentSeconds = 0f;
                    return false;
                }

                _divergentSamples++;
                _divergentSeconds += Math.Max(0f, deltaSeconds);
                if (_divergentSamples >= PersistentChangeMinSamples && _divergentSeconds >= PersistentChangeMinSeconds)
                {
                    ConfirmedChange = true;
                    return true;
                }
                return false;
            }
        }

        public static string FormatModePt(DisplayModeSetting mode)
        {
            switch (mode)
            {
                case DisplayModeSetting.ExclusiveFullScreen: return "Tela Cheia Exclusiva";
                case DisplayModeSetting.Windowed: return "Modo Janela";
                default: return "Tela Cheia Sem Bordas";
            }
        }
    }
}
