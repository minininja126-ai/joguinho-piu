using System;
using System.Collections.Generic;
using System.Globalization;
using Kinesis.Core;
using UnityEngine;
using UnityEngine.UI;

namespace Kinesis.UI
{
    using M = UIStyleKit.Mineral;

    public partial class AppUI
    {
        public event Action<DisplayModeSetting, int, int, int, int> OnDisplayApplyRequested;
        public event Action OnDisplayConfirmClicked;
        public event Action OnDisplayRevertClicked;
        public event Action OnStudyGuardRestoreClicked;
        public event Action OnStudyGuardBackClicked;
        public event Action OnStudyGuardTrainOutsideClicked;
        public Func<GraphicsConditionRecord> GetEffectiveGraphicsCondition;
        public Func<DisplaySettingsController> GetDisplayController;

        private GameObject _displayOverlay;
        private GameObject _displayConfirmOverlay;
        private GameObject _studyGuardOverlay;
        private Text _studyGuardReason;
        private Text _studyGuardDetails;
        private Button _studyGuardRestoreBtn;
        private readonly Button[] _displayModeBtns = new Button[3];
        private Text _displayResText;
        private Text _displayHzText;
        private Button _displayHzPrevBtn;
        private Button _displayHzNextBtn;
        private MineralControl _vsyncToggle;
        private Text _displayDraft, _displayApplied, _fpsError, _displayResult;
        private float _nextDisplayRead;
        private readonly Button[] _fpsPresetBtns = new Button[4];
        private InputField _customFpsInput;
        private Text _displayEffectiveStatus;
        private Text _displayRecoveryNotice;
        private Button _displayApplyBtn;
        private Text _displayConfirmInfo;
        private Text _displayConfirmTimer;

        private List<DisplayModeOption> _resOptions = new List<DisplayModeOption>();
        private List<DisplayModeOption> _hzOptions = new List<DisplayModeOption>();
        private DisplayModeSetting _draftMode = DisplayModeSetting.FullScreenWindow;
        private int _draftResIdx;
        private int _draftHzIdx;

        private void BuildDisplaySettingsModal(Transform overlayRoot)
        {
            var page = PreferencePage(overlayRoot, "DisplaySettingsOverlay", _settingsDrawer.transform,
                "PREFERÊNCIAS    /    VÍDEO", "Vídeo e desempenho", "CloseDisplaySettings",
                () => _displayOverlay.SetActive(false), out _displayOverlay);

            var screen = PreferenceCard(page, new Rect(32, 112, 716, 464), "Tela");
            Menu.Label(screen, new Rect(260, 20, 424, 44), "CONFIRMAÇÃO EM 15 S", M.Type.Note, M.Warning, TextAnchor.MiddleRight, true);
            string[] modeNames = { "Sem bordas", "Exclusiva", "Janela" };
            for (int i = 0; i < _displayModeBtns.Length; i++)
            {
                var mode = (DisplayModeSetting)i;
                _displayModeBtns[i] = PreferenceButton(screen, new Rect(32 + i * 220, 100, 212, 56),
                    "DispMode_" + i, modeNames[i], () =>
                    {
                        _draftMode = mode;
                        RebuildHzOptionsForDraft();
                        RefreshDisplayDraftVisuals();
                    }, M.ActionKind.Choice);
            }

            Menu.Label(screen, new Rect(32, 180, 188, 56), "Resolução", M.Type.Body, M.Ink);
            PreferenceButton(screen, new Rect(228, 180, 56, 56), "DispResPrev", "‹", () => StepDraftResolution(-1));
            _displayResText = Menu.Label(screen, new Rect(292, 180, 328, 56), "", M.Type.Body, M.Ink, TextAnchor.MiddleCenter, true);
            PreferenceButton(screen, new Rect(628, 180, 56, 56), "DispResNext", "›", () => StepDraftResolution(1));

            Menu.Label(screen, new Rect(32, 252, 188, 56), "Frequência", M.Type.Body, M.Ink);
            _displayHzPrevBtn = PreferenceButton(screen, new Rect(228, 252, 56, 56), "DispHzPrev", "‹", () => StepDraftRefresh(-1));
            _displayHzText = Menu.Label(screen, new Rect(292, 252, 328, 56), "", M.Type.Body, M.Ink, TextAnchor.MiddleCenter, true);
            _displayHzNextBtn = PreferenceButton(screen, new Rect(628, 252, 56, 56), "DispHzNext", "›", () => StepDraftRefresh(1));

            Menu.Label(screen, new Rect(32, 316, 652, 52), "Sem confirmação, a tela volta ao estado anterior.", M.Type.Body, M.Quiet);
            _displayApplyBtn = Menu.Action(screen, new Rect(32, 376, 652, 60), "Aplicar ajustes de tela", M.ActionKind.Primary);
            _displayApplyBtn.name = "DisplayApplyBtn";
            _displayApplyBtn.onClick.AddListener(() =>
            {
                if (_resOptions.Count == 0) return;
                DisplayModeOption r = _resOptions[Mathf.Clamp(_draftResIdx, 0, _resOptions.Count - 1)];
                int num = 0, den = 0;
                if (_draftMode == DisplayModeSetting.ExclusiveFullScreen && _hzOptions.Count > 0)
                {
                    DisplayModeOption hz = _hzOptions[Mathf.Clamp(_draftHzIdx, 0, _hzOptions.Count - 1)];
                    num = hz.refreshNum;
                    den = hz.refreshDen;
                }
                OnDisplayApplyRequested?.Invoke(_draftMode, r.width, r.height, num, den);
            });

            var performance = PreferenceCard(page, new Rect(772, 112, 716, 464), "Desempenho");
            Menu.Label(performance, new Rect(340, 20, 344, 44), "APLICAÇÃO IMEDIATA", M.Type.Note, M.Action, TextAnchor.MiddleRight, true);
            _vsyncToggle = PreferenceSwitch(performance, new Rect(32, 100, 652, 56), "VsyncToggle",
                "Sincronização vertical (VSync)", () => _profile.settings.vsyncEnabled, on =>
                {
                    _profile.settings.vsyncEnabled = on;
                    OnSettingsChanged?.Invoke();
                    RefreshDisplayEffectiveStatus();
                });
            Menu.Label(performance, new Rect(32, 180, 652, 40), "Limite de quadros (FPS)", M.Type.Body, M.Ink);
            int[] presets = DisplaySettingsPolicy.FpsPresets;
            for (int i = 0; i < presets.Length; i++)
            {
                int fps = presets[i];
                _fpsPresetBtns[i] = PreferenceButton(performance, new Rect(32 + i * 164, 228, 156, 56),
                    "FpsPreset_" + fps, fps <= 0 ? "Livre" : fps.ToString(CultureInfo.InvariantCulture),
                    () => ApplyFpsLimitFromUi(fps), M.ActionKind.Choice);
            }
            Menu.Label(performance, new Rect(32, 308, 420, 56), "Personalizado", M.Type.Body, M.Ink);
            _fpsError = Menu.Label(performance, new Rect(288, 364, 396, 32), "", M.Type.Note, M.Error, TextAnchor.MiddleRight);
            _customFpsInput = Menu.Field(performance, new Rect(460, 308, 224, 56), "0", 0,
                s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) ? "" : "Digite um número inteiro.", _fpsError);
            _customFpsInput.name = "FpsCustomInput";
            _customFpsInput.onEndEdit.AddListener(text =>
            {
                if (!_customFpsInput.wasCanceled && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                    ApplyFpsLimitFromUi(parsed);
                else
                    RefreshFpsControls();
            });
            Menu.Label(performance, new Rect(32, 392, 652, 48),
                $"Use {DisplaySettingsPolicy.MinCustomFps} a {DisplaySettingsPolicy.MaxCustomFps} FPS ou 0 para livre. Enter aplica o valor.",
                M.Type.Body, M.Quiet);

            var status = Menu.Box(page, "DispStatusCard", new Rect(32, 600, 1456, 264));
            Menu.Paint(status, M.Surface, M.Face);
            Text Line(string caption, int y, Color ink)
            {
                Menu.Label(status, new Rect(32, y, 168, 44), caption, M.Type.Body, ink, strong: true);
                return Menu.Label(status, new Rect(208, y, 1216, 44), "", M.Type.Body, M.Ink);
            }
            _displayDraft = Line("Rascunho", 16, M.Warning);
            _displayApplied = Line("Aplicado", 64, M.Quiet);
            _displayEffectiveStatus = Line("Efetivo", 112, M.Action);
            Menu.Paint(Menu.Box(status, "Line", new Rect(32, 172, 1392, 1)), M.Divider);
            _displayRecoveryNotice = Menu.Label(status, new Rect(32, 184, 1044, 64), "", M.Type.Body, M.Quiet);
            _displayResult = Menu.Label(status, new Rect(1088, 184, 336, 64), "", M.Type.Body, M.Action, TextAnchor.MiddleRight, true);

            _displayConfirmOverlay = CreatePanel("DisplayConfirmOverlay", overlayRoot, M.Ground);
            _displayConfirmOverlay.SetActive(false);
            var confirm = PreferenceCard(_displayConfirmOverlay.transform, new Rect(0, 0, 832, 368), "Manter os ajustes de tela?");
            confirm.anchorMin = confirm.anchorMax = confirm.pivot = Vector2.one * .5f;
            confirm.gameObject.AddComponent<CanvasGroup>();
            _displayConfirmInfo = Menu.Label(confirm, new Rect(32, 92, 768, 64), "", M.Type.Section, M.Ink, TextAnchor.MiddleCenter);
            _displayConfirmTimer = Menu.Label(confirm, new Rect(32, 160, 768, 68), "", M.Type.Section, M.Warning, TextAnchor.MiddleCenter);
            Menu.Label(confirm, new Rect(32, 220, 768, 36), "O limite de FPS e o VSync serão mantidos.", M.Type.Body, M.Quiet, TextAnchor.MiddleCenter);
            void Revert() => OnDisplayRevertClicked?.Invoke();
            var revert = PreferenceButton(confirm, new Rect(32, 276, 376, 60), "DisplayRevertBtn", "Reverter agora", Revert);
            PreferenceButton(confirm, new Rect(424, 276, 376, 60), "DisplayConfirmBtn", "Confirmar",
                () => OnDisplayConfirmClicked?.Invoke(), M.ActionKind.Primary);
            _displayConfirmOverlay.AddComponent<PreferenceLayer>().Bind(confirm, page, revert, Revert);

            // 8. Guard modal before Begin when active Individual Study has graphics/settings mismatch
            Transform canvasRoot = _canvas != null ? _canvas.transform : overlayRoot;
            _studyGuardOverlay = CreatePanel("StudyGraphicsGuardOverlay", canvasRoot, new Color(0f, 0.012f, 0.030f, 0.92f));
            var guardCard = CreateCard("StudyGuardCard", _studyGuardOverlay.transform, PanelCard,
                new Vector2(0.20f, 0.24f), new Vector2(0.80f, 0.76f), borderAlpha: 0.38f);
            UIStyleKit.AddLeftAccentBar(guardCard.transform, AccentAmber, 4f);

            CreateText("StudyGuardTitle", guardCard.transform, "Condições gráficas diferentes do Estudo Individual", 24, FontStyle.Bold, TextPrimary,
                new Vector2(0.05f, 0.80f), new Vector2(0.95f, 0.94f), TextAnchor.MiddleLeft);
            _studyGuardReason = CreateText("StudyGuardReason", guardCard.transform, "", 16, FontStyle.Normal, AccentAmber,
                new Vector2(0.05f, 0.62f), new Vector2(0.95f, 0.79f), TextAnchor.MiddleLeft);
            var detailBox = CreateCard("StudyGuardDetailsBox", guardCard.transform, BgDark,
                new Vector2(0.05f, 0.30f), new Vector2(0.95f, 0.60f), rounded: true, borderAlpha: 0.24f);
            _studyGuardDetails = CreateText("StudyGuardDetails", detailBox.transform, "", 15, FontStyle.Normal, TextPrimary,
                new Vector2(0.03f, 0.08f), new Vector2(0.97f, 0.92f), TextAnchor.MiddleLeft);

            _studyGuardRestoreBtn = CreateButton("StudyGuardRestoreBtn", guardCard.transform, "Restaurar e iniciar", AccentCyan, BgDark, 16,
                new Vector2(0.05f, 0.08f), new Vector2(0.35f, 0.22f), pill: true);
            _studyGuardRestoreBtn.onClick.AddListener(() => OnStudyGuardRestoreClicked?.Invoke());

            Button guardBackBtn = CreateButton("StudyGuardBackBtn", guardCard.transform, "Voltar ao início", AccentBlue, TextPrimary, 16,
                new Vector2(0.37f, 0.08f), new Vector2(0.65f, 0.22f), pill: true);
            guardBackBtn.onClick.AddListener(() => OnStudyGuardBackClicked?.Invoke());

            Button guardOutsideBtn = CreateButton("StudyGuardTrainOutsideBtn", guardCard.transform, "Treinar fora do estudo", PanelSoft, TextPrimary, 15,
                new Vector2(0.67f, 0.08f), new Vector2(0.95f, 0.22f), pill: true);
            guardOutsideBtn.onClick.AddListener(() => OnStudyGuardTrainOutsideClicked?.Invoke());

            _studyGuardOverlay.SetActive(false);
        }

        public void ShowStudyGraphicsGuard(DisplaySettingsPolicy.StudyStartGuardResult guard)
        {
            if (_studyGuardOverlay == null || guard == null) return;
            if (_studyGuardReason != null) _studyGuardReason.text = guard.reasonPt;
            if (_studyGuardDetails != null)
                _studyGuardDetails.text = $"Estudo ativo espera:\n  {guard.expectedSummaryPt}\n\nCondição atual:\n  {guard.currentSummaryPt}";
            if (_studyGuardRestoreBtn != null) _studyGuardRestoreBtn.gameObject.SetActive(guard.canAutoRestore);
            _studyGuardOverlay.SetActive(true);
        }

        public void HideStudyGraphicsGuard()
        {
            if (_studyGuardOverlay != null) _studyGuardOverlay.SetActive(false);
        }

        private void OpenDisplaySettingsModal()
        {
            _displayResult.text = "";
            SyncDisplayDraftFromCurrent();
            if (_displayOverlay != null) _displayOverlay.SetActive(true);
        }

        public void SyncDisplayDraftFromCurrent()
        {
            var ctrl = GetDisplayController?.Invoke();
            if (ctrl != null)
            {
                _resOptions = ctrl.GetSupportedResolutions();
            }
            else
            {
                _resOptions = new List<DisplayModeOption> { new DisplayModeOption(Screen.width, Screen.height) };
            }

            if (_profile != null && _profile.settings.displayConfigured)
            {
                _draftMode = _profile.settings.displayMode;
                SelectResolutionOption(_profile.settings.displayWidth, _profile.settings.displayHeight);
            }
            else
            {
                _draftMode = DisplaySettingsController.ToSetting(Screen.fullScreenMode);
                SelectResolutionOption(Screen.width, Screen.height);
            }

            RebuildHzOptionsForDraft();
            if (_profile != null && _profile.settings.displayConfigured && _profile.settings.displayRefreshNum > 0 && _profile.settings.displayRefreshDen > 0)
            {
                SelectRefreshOption(DisplaySettingsPolicy.ComputeRefreshHz(_profile.settings.displayRefreshNum, _profile.settings.displayRefreshDen));
            }

            if (_vsyncToggle != null && _profile != null)
                _vsyncToggle.SelectChoice(_profile.settings.vsyncEnabled);

            RefreshDisplayDraftVisuals();
            RefreshFpsControls();
            RefreshDisplayEffectiveStatus();
        }

        public void ShowDisplayConfirmCountdown(float remainingSec, DisplayApplyPlan plan)
        {
            if (_displayConfirmOverlay == null) return;
            _displayConfirmOverlay.SetActive(true);
            string hzText = plan.mode == DisplayModeSetting.ExclusiveFullScreen && plan.RefreshHz > 0
                ? $"  •  {plan.RefreshHz:0.##} Hz"
                : "";
            if (_displayConfirmInfo != null)
                _displayConfirmInfo.text = $"{DisplaySettingsPolicy.FormatModePt(plan.mode)}  •  {plan.width} × {plan.height}{hzText}";
            if (_displayConfirmTimer != null)
                _displayConfirmTimer.text = $"Revertendo automaticamente em {Mathf.Max(0, Mathf.CeilToInt(remainingSec))} s";
        }

        public void HideDisplayConfirmOverlay(DisplayApplyPlan? restoredPlan = null)
        {
            if (_displayConfirmOverlay != null) _displayConfirmOverlay.SetActive(false);
            _displayResult.text = restoredPlan.HasValue ? "Ajustes revertidos" : "Ajustes confirmados";
            _displayResult.color = restoredPlan.HasValue ? M.Warning : M.Action;
            if (restoredPlan.HasValue && restoredPlan.Value.shouldApply)
            {
                var p = restoredPlan.Value;
                var ctrl = GetDisplayController?.Invoke();
                _resOptions = ctrl != null ? ctrl.GetSupportedResolutions() : new List<DisplayModeOption> { new DisplayModeOption(p.width, p.height) };
                _draftMode = p.mode;
                SelectResolutionOption(p.width, p.height);
                RebuildHzOptionsForDraft();
                if (p.RefreshHz > 0.0) SelectRefreshOption(p.RefreshHz);
                RefreshDisplayDraftVisuals();
                RefreshFpsControls();
                RefreshDisplayEffectiveStatus();
            }
            else
            {
                SyncDisplayDraftFromCurrent();
            }
        }

        private void SelectResolutionOption(int width, int height)
        {
            _draftResIdx = 0;
            for (int i = 0; i < _resOptions.Count; i++)
            {
                if (_resOptions[i].width == width && _resOptions[i].height == height)
                {
                    _draftResIdx = i;
                    return;
                }
            }
        }

        private void SelectRefreshOption(double targetHz)
        {
            _draftHzIdx = 0;
            if (_hzOptions.Count == 0 || targetHz <= 0.0) return;
            double best = double.MaxValue;
            for (int i = 0; i < _hzOptions.Count; i++)
            {
                double diff = Math.Abs(_hzOptions[i].RefreshHz - targetHz);
                if (diff < best)
                {
                    best = diff;
                    _draftHzIdx = i;
                }
            }
        }

        private void RebuildHzOptionsForDraft()
        {
            var ctrl = GetDisplayController?.Invoke();
            if (_resOptions.Count > 0 && ctrl != null)
            {
                DisplayModeOption r = _resOptions[Mathf.Clamp(_draftResIdx, 0, _resOptions.Count - 1)];
                _hzOptions = ctrl.GetSupportedRefreshRates(r.width, r.height);
            }
            else
            {
                _hzOptions = new List<DisplayModeOption>();
            }
            if (_draftHzIdx >= _hzOptions.Count) _draftHzIdx = 0;
        }

        private void StepDraftResolution(int delta)
        {
            if (_resOptions.Count == 0) return;
            _draftResIdx = (_draftResIdx + delta + _resOptions.Count) % _resOptions.Count;
            RebuildHzOptionsForDraft();
            RefreshDisplayDraftVisuals();
        }

        private void StepDraftRefresh(int delta)
        {
            if (_draftMode != DisplayModeSetting.ExclusiveFullScreen || _hzOptions.Count == 0) return;
            _draftHzIdx = (_draftHzIdx + delta + _hzOptions.Count) % _hzOptions.Count;
            RefreshDisplayDraftVisuals();
        }

        private void RefreshDisplayDraftVisuals()
        {
            for (int i = 0; i < _displayModeBtns.Length; i++)
            {
                if (_displayModeBtns[i] == null) continue;
                bool active = (int)_draftMode == i;
                _displayModeBtns[i].GetComponent<MineralControl>().SelectChoice(active);
            }

            if (_displayResText != null)
            {
                if (_resOptions.Count > 0)
                {
                    var r = _resOptions[Mathf.Clamp(_draftResIdx, 0, _resOptions.Count - 1)];
                    _displayResText.text = $"{r.width} × {r.height}";
                }
                else
                {
                    _displayResText.text = $"{Screen.width} × {Screen.height}";
                }
            }

            bool exclusive = _draftMode == DisplayModeSetting.ExclusiveFullScreen;
            _displayHzPrevBtn.interactable = _displayHzNextBtn.interactable = exclusive && _hzOptions.Count > 1;
            _displayHzPrevBtn.GetComponent<MineralControl>().Render();
            _displayHzNextBtn.GetComponent<MineralControl>().Render();
            _displayApplyBtn.interactable = _resOptions.Count > 0;
            _displayApplyBtn.GetComponent<MineralControl>().Render();
            var rate = exclusive && _hzOptions.Count > 0
                ? _hzOptions[Mathf.Clamp(_draftHzIdx, 0, _hzOptions.Count - 1)] : default;
            _displayHzText.text = FormatRefresh(_draftMode, rate.refreshNum, rate.refreshDen);
            _displayHzText.color = exclusive && _hzOptions.Count > 0 ? M.Ink : M.Quiet;
            _displayDraft.text = $"{DisplaySettingsPolicy.FormatModePt(_draftMode)}    /    {_displayResText.text}    /    {_displayHzText.text}";
        }

        private static string FormatRefresh(DisplayModeSetting mode, int num, int den)
        {
            if (mode != DisplayModeSetting.ExclusiveFullScreen) return "Herdada da área de trabalho";
            return DisplaySettingsPolicy.TryGetReliableRefreshHz(num, den, 0, false, out double hz) ? $"{hz:0.##} Hz" : "Frequência incerta";
        }

        private void ApplyFpsLimitFromUi(int fps)
        {
            if (_profile == null) return;
            _profile.settings.targetFps = DisplaySettingsPolicy.NormalizeTargetFps(fps);
            RefreshFpsControls();
            OnSettingsChanged?.Invoke();
            RefreshDisplayEffectiveStatus();
        }

        private void RefreshFpsControls()
        {
            if (_profile == null) return;
            int cur = _profile.settings.targetFps;
            if (_fpsLabel != null)
                _fpsLabel.text = cur <= 0 ? "FPS: Livre" : $"FPS: {cur}";

            int[] presets = DisplaySettingsPolicy.FpsPresets;
            for (int i = 0; i < _fpsPresetBtns.Length && i < presets.Length; i++)
            {
                if (_fpsPresetBtns[i] == null) continue;
                bool active = cur == presets[i];
                _fpsPresetBtns[i].GetComponent<MineralControl>().SelectChoice(active);
            }

            if (_customFpsInput != null)
            {
                _customFpsInput.SetTextWithoutNotify(cur <= 0 ? "0" : cur.ToString(CultureInfo.InvariantCulture));
                _fpsError.text = "";
                var skin = _customFpsInput.GetComponent<MineralControl>();
                skin.invalid = false;
                skin.SelectChoice(Array.IndexOf(presets, cur) < 0);
            }
        }

        private void RefreshVisibleDisplay()
        {
            if (!_displayOverlay || !_displayOverlay.activeInHierarchy || _displayConfirmOverlay.activeSelf ||
                Time.unscaledTime < _nextDisplayRead) return;
            _nextDisplayRead = Time.unscaledTime + .5f;
            RefreshDisplayEffectiveStatus();
        }

        private void RefreshDisplayEffectiveStatus()
        {
            var settings = _profile.settings;
            _displayApplied.text = settings.displayConfigured
                ? $"{DisplaySettingsPolicy.FormatModePt(settings.displayMode)}    /    {settings.displayWidth} × {settings.displayHeight}    /    " +
                  FormatRefresh(settings.displayMode, settings.displayRefreshNum, settings.displayRefreshDen)
                : "Padrão de inicialização. Nenhum ajuste de tela confirmado.";
            var eff = GetEffectiveGraphicsCondition?.Invoke();
            if (eff != null && eff.captured)
            {
                bool reliable = DisplaySettingsPolicy.TryGetReliableRefreshHz(eff.effectiveRefreshNum, eff.effectiveRefreshDen,
                    eff.effectiveRefreshHz, eff.refreshRateUncertain, out double hz);
                string rate = reliable ? $"{hz:0.##} Hz" : "Frequência incerta";
                string limit = eff.targetFps <= 0 ? "Limite livre" : $"Limite de {eff.targetFps} FPS";
                _displayEffectiveStatus.text = $"{DisplaySettingsPolicy.FormatModePt(eff.effectiveMode)}    /    " +
                    $"{eff.effectiveWidth} × {eff.effectiveHeight}    /    {rate}    /    VSync {(eff.vsyncEnabled ? "ligado" : "desligado")}    /    {limit}";
            }
            else
                _displayEffectiveStatus.text = $"{Screen.width} × {Screen.height}    /    Frequência incerta";

            var ctrl = GetDisplayController?.Invoke();
            bool recovered = !string.IsNullOrEmpty(ctrl?.RecoveryNotice);
            _displayRecoveryNotice.color = recovered ? M.Warning : M.Quiet;
            _displayRecoveryNotice.text = recovered ? ctrl.RecoveryNotice : ctrl != null && ctrl.CliDisplayOverride
                ? "A linha de comando definiu os ajustes desta sessão."
                : "Alt+Enter alterna entre janela e tela cheia sem alterar os ajustes salvos.";
        }
    }
}
