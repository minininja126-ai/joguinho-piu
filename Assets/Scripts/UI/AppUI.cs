using System;
using System.Collections.Generic;
using System.Globalization;
using Kinesis.Audio;
using Kinesis.Core;
using UnityEngine;
using UnityEngine.UI;

namespace Kinesis.UI
{
    using M = UIStyleKit.Mineral;

    public partial class AppUI : MonoBehaviour
    {
        public event Action OnStartTrainingClicked;
        public event Action OnSkipRestClicked;
        public event Action OnExtendRestClicked;
        private Button _extendRestButton, _skipRestButton;
        private MineralControl _restToggle;
        public event Action OnResumeClicked;
        public event Action OnSkipBlockClicked;
        public event Action OnEndSessionSaveClicked;
        public event Action OnReturnHomeClicked;
        public event Action OnSettingsChanged;
        public event Action OnQuitClicked;
        public event Action<ExternalMatchRecord> OnMatchLogged;
        public event Action<int, int> OnCheckInChanged;

        private Font _font;
        private Font _semiBoldFont;
        private Font _displayFont;
        private Canvas _canvas;

        // Panels
        private GameObject _homePanel;
        private GameObject _settingsDrawer;
        private GameObject _hudPanel;
        private GameObject _restPanel;
        private GameObject _pausePanel;
        private GameObject _debriefPanel;
        private GameObject _progressPanel;
        private GameObject _matchLogDrawer;
        private Action<bool> _showMatchForm;

        // Home dynamic elements
        private Text _homeProfileSummary;
        private Text _homeSensReadout;
        private InputField _homeSensInput;
        private InputField _homeValSensInput;
        private MineralControl _homeVarToggle;
        private MineralControl _shotTracerToggle;
        private Text _homeRawInputBadge;
        private Button[] _preset;
        private Text _planCaption, _nextCheck;
        private RawImage _preview;
        private Image _timerFill;
        private readonly List<Image> _blocks = new List<Image>();
        private GameObject _customMinutesRow;
        private InputField _customMinutesInput;

        // Settings drawer elements
        private Text _crosshairLabel;
        private Slider _crosshairScaleSlider;
        private Slider _adsScaleSlider;
        private Text _adsScaleLabel, _scaleValue, _volumeValue;
        private Slider _volumeSlider;
        private Text _fpsLabel;
        private Text _colorBtnLabel;
        private readonly string[] _crosshairOptions = { "lmbSmolPlus", "lmbDot", "plus", "CircleOpen", "valCross", "owHalo" };
        private readonly string[] _colorOptions = { "#00FFF0", "#22FF66", "#FFFFFF", "#FFD43B", "#FF4D6D" };
        private readonly int[] _fpsOptions = { 165, 240, 330, 0 };

        // HUD elements
        private RawImage _crosshairImage;
        private GameObject _hitMarkerGroup;
        private readonly Image[] _hitMarkerTicks = new Image[4];
        private float _hitMarkerTimer;
        private GameObject _scopeOverlay;
        private Text _hudStatusText;
        private Text _hudSubBadge;
        private Text _hudHintText;
        private GameObject _hudCueBanner;
        private Text _hudCueBannerText;
        private float _hudCueTimer;
        private int _lastTimer = -1, _lastPercent = -1;
        private GameObject _counterStrafeBarRoot;
        private Image _counterStrafeFill;
        private Text _counterStrafeLabel;
        private GameObject _burstBarRoot;
        private Image _burstBarFill;
        private Text _burstBarLabel;

        // Rest overlay
        private Text _restCountdownText;
        private Text _restInsightText;
        private Text _restFatigueText, _emptyChart;
        private Text _restNextText;
        private Text _restCueText;

        // Pause quick controls
        private InputField _pauseSensInput;
        private Slider _pauseVolumeSlider;

        // Debrief
        private Text _debriefStatus;
        private ScrollRect _debriefScroll;

        // Progress
        private readonly GameObject[] _tabPages = new GameObject[8];
        private readonly Button[] _tabButtons = new Button[8];
        private ChartRenderer _historyPlot, _trajectory;
        private readonly Text[] _latest = new Text[3], _counts = new Text[3], _axisNames = new Text[59];
        private readonly Text[,] _cells = new Text[6, 8];
        private readonly List<string[]> _valueRows = new List<string[]>();
        private Text _windowText, _rateScale, _tablePage, _tableNote, _openingNote, _report;
        private Button _valuesPrev, _valuesNext;
        private readonly Button[] _views = new Button[3];
        private readonly RectTransform[] _sheets = new RectTransform[3];
        private int _valuesPage;
        private ScrollRect _reportScroll;
        private RectTransform _graphContent;
        private readonly List<Text[]> _skillCells = new List<Text[]>();
        private Text _dosePreview, _matchesText;
        private readonly Text[] _timedRows = new Text[5];
        private MineralControl _doseToggle;
        private Button _doseFocus, _doseClear;
        private Text _kinematicsListText;
        private Text _replayTitle, _diagnosis, _phaseLabel, _traceNote, _stopLabel;
        private Button _play, _mode, _previous, _next;
        private RectTransform _replayActualDot, _replayIdealDot, _phaseFill;
        private readonly List<FlickTraceRecord> _validTraces = new List<FlickTraceRecord>();
        private readonly List<int> _rankedTraceIndices = new List<int>();
        private int _rankedCursor, _excludedTraces, _shownPhase = -1;
        private bool _replayFocusMode = true, _replayPlaying = true;
        private float _replayPhase, _replayFocusBowY;

        // Optional F3 Hardware Telemetry Overlay
        private GameObject _telemetryPill;
        private Text _telemetryText;

        // Match log form
        private GameAxis _matchGameAxis = GameAxis.Valorant;
        private Text _matchGameBtnLabel;
        private InputField _matchAccInput;
        private InputField _matchHsInput;
        private Slider _matchFeelSlider;
        private Text _matchFeelLabel;

        private UserProfile _profile;
        private string _rawInputStatus = "";

        private static readonly Color BgDark = new Color(0.030f, 0.044f, 0.072f, 1f);
        private static readonly Color PanelCard = new Color(0.068f, 0.098f, 0.145f, 0.96f);
        private static readonly Color PanelSoft = new Color(0.105f, 0.148f, 0.212f, 1f);
        private static readonly Color BorderSubtle = new Color(0.32f, 0.45f, 0.62f, 0.24f);
        private static readonly Color AccentCyan = new Color(0.30f, 0.91f, 0.83f, 1f);
        private static readonly Color AccentBlue = new Color(0.14f, 0.32f, 0.57f, 1f);
        private static readonly Color AccentAmber = new Color(0.95f, 0.65f, 0.20f, 1f);
        private static readonly Color TextPrimary = new Color(0.94f, 0.96f, 0.99f, 1f);
        private static readonly Color TextMuted = new Color(0.64f, 0.70f, 0.78f, 1f);

        public void Initialize(UserProfile profile, string rawInputStatus, AudioManager audio = null, bool allowExternalModels = true)
        {
            _profile = profile;
            _rawInputStatus = rawInputStatus;
            _audio = audio;
            _allowExternalModels = allowExternalModels;
            _displayFont = UIStyleKit.DisplayFont;
            _semiBoldFont = UIStyleKit.SemiBoldFont;
            _font = UIStyleKit.BodyFont;

            var canvasGo = new GameObject("KinesisCanvas");
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 10;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            BuildHomeScreen(canvasGo.transform);
            BuildHudScreen(canvasGo.transform);
            BuildRestOverlay(canvasGo.transform);
            BuildPauseOverlay(canvasGo.transform);
            BuildDebriefScreen(canvasGo.transform);
            BuildProgressScreen(canvasGo.transform);
            BuildTelemetryOverlay(canvasGo.transform);

            ShowHome();
        }

        public void RefreshFromProfile()
        {
            if (_profile == null) return;

            if (_crosshairLabel != null) _crosshairLabel.text = "Mira  •  " + _profile.settings.crosshairName;
            RefreshFpsControls();
            if (_vsyncToggle != null) _vsyncToggle.SelectChoice(_profile.settings.vsyncEnabled);
            if (_restToggle != null) _restToggle.SelectChoice(!_profile.settings.fixedRestTimes);
            if (_shotTracerToggle != null)
                _shotTracerToggle.SelectChoice(_profile.settings.showShotTracers);
            if (_homeSensInput != null)
                _homeSensInput.SetTextWithoutNotify(_profile.settings.owSensitivity.ToString("0.00", CultureInfo.InvariantCulture));
            if (_homeValSensInput != null)
                _homeValSensInput.SetTextWithoutNotify((_profile.settings.owSensitivity * 0.0942857f).ToString("0.000", CultureInfo.InvariantCulture));
            if (_pauseSensInput != null)
                _pauseSensInput.SetTextWithoutNotify(_profile.settings.owSensitivity.ToString("0.00", CultureInfo.InvariantCulture));
            if (_volumeSlider != null)
                _volumeSlider.SetValueWithoutNotify(_profile.settings.masterVolume);
            if (_pauseVolumeSlider != null)
                _pauseVolumeSlider.SetValueWithoutNotify(_profile.settings.masterVolume);
            if (_crosshairScaleSlider != null)
                _crosshairScaleSlider.SetValueWithoutNotify(_profile.settings.crosshairScale);
            if (_adsScaleSlider != null)
                _adsScaleSlider.SetValueWithoutNotify(_profile.settings.adsSensScale);
            RefreshPreferenceValues();
            if (_customMinutesInput != null)
                _customMinutesInput.SetTextWithoutNotify(_profile.settings.customDurationMinutes.ToString(CultureInfo.InvariantCulture));

            UpdateSensReadout();
            UpdateCrosshairVisual();
            RefreshSoundPreferenceLabels();
            UpdateHomeSummaryCards();
        }

        private void UpdateSensReadout()
        {
            if (_profile == null) return;
            float ow = _profile.settings.owSensitivity;
            float val = ow * 0.0942857f;
            if (_homeSensInput != null)
                _homeSensInput.SetTextWithoutNotify(ow.ToString("0.00", CultureInfo.InvariantCulture));
            if (_homeValSensInput != null)
                _homeValSensInput.SetTextWithoutNotify(val.ToString("0.000", CultureInfo.InvariantCulture));
            if (_homeSensReadout != null)
            {
                float dpi = _profile.settings.effectiveDpi >= 100f ? _profile.settings.effectiveDpi : 800f;
                float cm360 = SensitivityScience.ComputeCm360(ow, dpi);
                _homeSensReadout.text = $"{cm360:0.0} cm/360  •  {dpi:0} DPI  •  FOV {_profile.settings.fovHorizontal:0}°";
            }
        }

        public void TriggerHitMarker(bool hit, bool isHeadshot, bool killed)
        {
            if (_hitMarkerGroup == null || !hit) return;
            Color c = killed ? AccentAmber : (isHeadshot ? new Color(1.0f, 0.36f, 0.28f, 1f) : AccentCyan);
            for (int i = 0; i < _hitMarkerTicks.Length; i++)
            {
                if (_hitMarkerTicks[i] != null) _hitMarkerTicks[i].color = c;
            }
            _hitMarkerTimer = killed ? 0.085f : 0.055f;
            _hitMarkerGroup.SetActive(true);
        }

        private void UpdateHomeSummaryCards()
        {
            if (_profile == null) return;
            HonestProgressReport rep = AdaptiveCoach.ComputeHonestProgressReport(_profile);
            SessionPlan preview = AdaptiveCoach.BuildSessionPlan(_profile, DateTime.UtcNow);

            DisplayPlan(preview,rep);
            if (_homeRawInputBadge != null)
                _homeRawInputBadge.text = $"Mouse: {_rawInputStatus}";
        }

        public void ShowHome()
        {
            SetActivePanels(home: true);
            RefreshFromProfile();
        }

        public void ShowHud(BlockSpec activeBlock = null)
        {
            SetActivePanels(hud: true);
            _lastTimer = _lastPercent = -1;
            UpdateCrosshairVisual();
            if (_hudCueBanner != null)
            {
                if (activeBlock != null && _profile != null)
                {
                    _hudCueBannerText.text = activeBlock.isBlindTest
                        ? "Teste cego ABBA/BAAB: clique naturalmente (sensibilidade oculta)."
                        : AdaptiveCoach.BuildAttentionalFocusCuePt(activeBlock, _profile.GetSkill(activeBlock.skillId));
                    _hudCueBanner.SetActive(true);
                    _hudCueTimer = 3.5f;
                }
                else
                {
                    _hudCueBanner.SetActive(false);
                    _hudCueTimer = 0f;
                }
            }
        }

        public void ShowRest(float remainingSec, string insightPt, BlockSpec nextBlock, FatigueReport fatigue = null, string recoveryMessage = "")
        {
            SetActivePanels(rest: true);
            bool blind = nextBlock != null && nextBlock.isBlindTest;
            _extendRestButton.gameObject.SetActive(!blind);
            var rect = _skipRestButton.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(blind ? 0.30f : 0.48f, 0.045f);
            rect.anchorMax = new Vector2(blind ? 0.70f : 0.88f, 0.145f);
            UpdateRestCountdown(remainingSec);
            if (_restInsightText != null)
                _restInsightText.text = string.IsNullOrEmpty(insightPt) ? "Bloco concluído." : insightPt;

            if (_restFatigueText != null)
            {
                if (!string.IsNullOrEmpty(recoveryMessage))
                {
                    _restFatigueText.gameObject.SetActive(true);
                    _restFatigueText.text = recoveryMessage;
                }
                else if (fatigue != null && !string.IsNullOrEmpty(fatigue.reasonPt))
                {
                    _restFatigueText.gameObject.SetActive(true);
                    _restFatigueText.text = fatigue.reasonPt;
                }
                else
                {
                    _restFatigueText.gameObject.SetActive(remainingSec > 10);
                    _restFatigueText.text = "Pausa longa   •   Solte o mouse e descanse os olhos";
                }
            }

            if (_restNextText != null && nextBlock != null)
            {
                if (nextBlock.isBlindTest)
                {
                    _restNextText.text = $"Próxima etapa ({nextBlock.blockIndex + 1}/{nextBlock.totalBlocks}): {nextBlock.focusReasonPt}";
                }
                else
                {
                    SkillMetadata meta = SkillCatalog.GetMeta(nextBlock.skillId);
                    string varStr = Math.Abs(nextBlock.sensMultiplier - 1.0f) > 0.02f
                        ? $"  •  Variação {nextBlock.sensMultiplier:0.00}x"
                        : "";
                    _restNextText.text = $"Próximo ({nextBlock.blockIndex + 1}/{nextBlock.totalBlocks}): {meta.NamePt} ({SkillCatalog.AxisLabelPt(nextBlock.gameAxis)}){varStr}    •    {TimeLabel(nextBlock.durationSec)}\n{nextBlock.focusReasonPt}";
                }
            }

            if (_restCueText != null && nextBlock != null && _profile != null)
            {
                _restCueText.text = nextBlock.isBlindTest
                    ? "Sensibilidade oculta. Foque apenas em clicar limpo e natural."
                    : AdaptiveCoach.BuildAttentionalFocusCuePt(nextBlock, _profile.GetSkill(nextBlock.skillId));
            }
        }

        public void UpdateRestCountdown(float remainingSec, int requestedSec = 0)
        {
            if (_restCountdownText != null)
                _restCountdownText.text = $"Intervalo   {Mathf.Max(0,Mathf.CeilToInt(remainingSec))} s" +
                    (requestedSec > 0 ? $"    •    extra pedido   {requestedSec} s" : "");
        }

        public void ShowPause()
        {
            SetActivePanels(hud: true, pause: true);
        }

        public void ShowDebrief(SessionRecord record)
        {
            SetActivePanels(debrief: true);
            string report = KinematicAnalyzer.GenerateSessionDebrief(record, _profile);
            var body = _debriefScroll.content;
            foreach (Transform child in body)
            {
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }
            _debriefStatus.text = record.finishedPlan ? "Plano concluído" : "Sessão parcial";
            _debriefStatus.color = record.finishedPlan ? M.Action : M.Warning;
            float y = 0;
            void Divider()
            {
                Menu.Paint(Menu.Box(body, "Divider", new Rect(40, y - 1, 1200, 1)), M.Divider);
            }
            void Note(string heading, string value, Color tone)
            {
                var message = Menu.Label(body, new Rect(308, y, 932, 56), value, M.Type.Body, tone);
                float height = Mathf.Max(60, message.preferredHeight + 24);
                message.rectTransform.sizeDelta = new Vector2(932, height);
                Menu.Label(body, new Rect(40, y, 260, height), heading, M.Type.Body, M.Quiet, strong: true);
                y += height;
                Divider();
            }
            void Compare(string name, string before, string after)
            {
                Menu.Label(body, new Rect(40, y, 560, 56), name, M.Type.Body, M.Ink);
                Menu.Label(body, new Rect(616, y, 292, 56), before, M.Type.Section, M.Ink, TextAnchor.MiddleRight);
                Menu.Label(body, new Rect(928, y, 312, 56), after, M.Type.Section, M.Ink, TextAnchor.MiddleRight);
                y += 56;
                Divider();
            }
            void Stat(int x, string label, string value)
            {
                Menu.Label(body, new Rect(x, 20, 560, 28), label, M.Type.Note, M.Quiet, strong: true);
                Menu.Label(body, new Rect(x, 48, 560, 56), value, M.Type.Number, M.Ink);
            }

            bool Valid(BlockResult b) => b.completedFull && !b.settingsChanged && !b.focusLostInterrupted && b.kinematics.qualified;
            int valid = record.blockResults.FindAll(Valid).Count;
            Stat(40, "DOSE ATIVA", $"{record.totalActiveSeconds / 60f:0.0} min");
            Stat(656, "BLOCOS VÁLIDOS", $"{valid} de {record.blockResults.Count}");
            Menu.Paint(Menu.Box(body, "Divider", new Rect(616, 24, 1, 76)), M.Divider);
            var rest = Menu.Label(body, new Rect(40, 108, 1200, 40), RestSchedule.Summary(record), M.Type.Body, M.Quiet);
            rest.rectTransform.sizeDelta = new Vector2(1200, Mathf.Max(40, rest.preferredHeight + 8));
            y = 124 + rest.rectTransform.rect.height;
            var header = Menu.Box(body, "Columns", new Rect(0, y, 1280, 48));
            Menu.Paint(header, M.Selection);
            Menu.Label(header, new Rect(40, 0, 560, 48), "MEDIDA DO DIA", M.Type.Note, M.Action, strong: true);
            Menu.Label(header, new Rect(616, 0, 292, 48), "ABERTURA", M.Type.Note, M.Action, TextAnchor.MiddleRight, true);
            Menu.Label(header, new Rect(928, 0, 312, 48), "ENCERRAMENTO", M.Type.Note, M.Action, TextAnchor.MiddleRight, true);
            y += 48;
            var opening = new Dictionary<SkillId, KinematicSummary>();
            bool paired = false;
            var context = new List<string>();
            foreach (var b in record.blockResults)
            {
                if (!Valid(b)) continue;
                var k = b.kinematics;
                if (b.role == BlockRole.DailyCalibration) opening[b.skillId] = k;
                else if (b.role == BlockRole.RetentionProbe && opening.TryGetValue(b.skillId, out var first))
                {
                    paired = true;
                    if (SkillCatalog.IsTrack(b.skillId))
                        Compare("Tempo no alvo", $"{first.timeOnTarget:P0}", $"{k.timeOnTarget:P0}");
                    else
                    {
                        Compare("Flick  /  acertos por segundo", $"{first.hitsPerSec:0.00}", $"{k.hitsPerSec:0.00}");
                        Compare("Flick  /  precisão", $"{first.firstAccuracy:P0}", $"{k.firstAccuracy:P0}");
                    }
                }
                else if (b.role == BlockRole.TransferCheck && b.transfer != null && b.transfer.complete)
                    context.Add(b.skillId == SkillId.VAL_REVEAL ?
                        $"Cobertura    {b.transfer.primary:0.00} acertos/s   •   {b.transfer.early} antecipações" :
                        $"Retomada visual    {b.transfer.primary:P0} de contato com disparo no primeiro segundo");
                else if (b.skillId == SkillId.VAL_REVEAL)
                    context.Add($"Cobertura    {k.preAimDeg:0.00}° de ajuste inicial   •   {k.falseStarts} antecipações");
                else if (b.skillId == SkillId.OW_REACQUIRE && k.recoveries > 0)
                    context.Add($"Retomada visual    {k.recoveryMs:0} ms em {k.recoveries} retornos");
            }
            if (!paired) Note("Comparação", "Sem comparações pareadas nesta sessão.", M.Quiet);
            foreach (string item in context) Note("Contexto", item, M.Ink);

            // Conservar a explicação, a fadiga e a reavaliação do Core sem interpretar números.
            var sections = report.Split(new[] { "\n\n" }, 3, StringSplitOptions.None);
            int split = sections.Length == 3 ? sections[2].LastIndexOf('\n') : -1;
            if (split < 0) Note("Relatório original", report, M.Ink);
            else
            {
                Note("Observações", sections[2].Substring(0, split), M.Ink);
                Note("Reavaliação", sections[2].Substring(split + 1), M.Warning);
            }
            body.sizeDelta = new Vector2(1280, y + 16);
            _debriefScroll.StopMovement();
            body.anchoredPosition = Vector2.zero;
        }

        public void ShowProgress()
        {
            SetActivePanels(progress: true);
            if (_matchLogDrawer.activeSelf) _showMatchForm(false);
            if (_rankDrawer != null) _rankDrawer.SetActive(false);
            PopulateProgressData();
            RefreshRankDisplay();
            SelectProgressTab(0);
        }

        public void UpdateHud(
            BlockSpec spec,
            float remainingSec,
            float accPreview,
            int kills,
            float moveSpeed,
            bool holdLmbHint,
            float burstHeat01 = 0f,
            bool isZoomed = false, string taskHint = "")
        {
            if (spec == null) return;
            SkillMetadata meta = SkillCatalog.GetMeta(spec.skillId);

            if (_timerFill != null) _timerFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(remainingSec / spec.durationSec),1f);
            int sec = Mathf.CeilToInt(remainingSec);
            int percent = Mathf.RoundToInt(accPreview*100);
            if (_hudStatusText != null && sec!=_lastTimer)
            {
                _lastTimer = sec;
                int mm = sec / 60;
                int ss = sec % 60;
                _hudStatusText.text = spec.isBlindTest
                    ? $"Teste Cego  •  Etapa {spec.blockIndex + 1}/{spec.totalBlocks}  •  {mm:00}:{ss:00}"
                    : $"Bloco {spec.blockIndex + 1}/{spec.totalBlocks}  •  {meta.NamePt} ({SkillCatalog.AxisLabelPt(spec.gameAxis)})  •  {mm:00}:{ss:00}";
            }

            if (_hudSubBadge != null && _lastPercent!=percent)
            {
                _lastPercent = percent;
                if (spec.isBlindTest)
                {
                    _hudSubBadge.text = $"{spec.focusReasonPt}    /    Acerto {percent}%";
                }
                else
                {
                    string role = spec.role == BlockRole.DailyCalibration ? "ABERTURA" :
                        spec.role == BlockRole.RetentionProbe ? "AVALIAÇÃO FINAL" :
                        spec.role == BlockRole.TransferCheck ? "APLICAÇÃO" :
                        spec.role == BlockRole.SkillCheck ? "TESTE ROTATIVO" :
                        spec.role == BlockRole.OverloadPush ? "RITMO RÁPIDO" :
                        spec.role == BlockRole.MotorVariability ? $"VARIAÇÃO  {spec.sensMultiplier:0.00}x" :
                        spec.challengeTier == ChallengeTier.Stretch ? "PRÁTICA  •  STRETCH" :
                        spec.challengeTier == ChallengeTier.Easy ? "PRÁTICA  •  CONSOLIDAÇÃO" : "PRÁTICA";
                    string metric = SkillCatalog.IsTrack(spec.skillId) ? "Contato" : "Acerto";
                    string limit = spec.deadlineMs > 0 ? $"    /    {spec.deadlineMs:0} ms por alvo" : "";
                    _hudSubBadge.text = $"{role}    /    {metric} {percent}%{limit}";
                }
            }

            if (_scopeOverlay != null)
                _scopeOverlay.SetActive(isZoomed);

            if (_hudHintText != null)
            {
                if (!string.IsNullOrEmpty(taskHint))
                {
                    _hudHintText.text = taskHint;
                    _hudHintText.gameObject.SetActive(true);
                }
                else if (spec.mode == ExerciseMode.AdsScopeClick && !isZoomed)
                {
                    _hudHintText.text = "Segure o Botão Direito (RMB) para Zoom ADS";
                    _hudHintText.gameObject.SetActive(true);
                }
                else if (spec.mode == ExerciseMode.ProjectileLead && kills == 0 && remainingSec > 68f)
                {
                    _hudHintText.text = "Antecipe o movimento do alvo (projétil tem tempo de voo)";
                    _hudHintText.gameObject.SetActive(true);
                }
                else if (holdLmbHint)
                {
                    _hudHintText.text = "Segure o Botão Esquerdo (LMB) para rastrear";
                    _hudHintText.gameObject.SetActive(true);
                }
                else
                {
                    _hudHintText.gameObject.SetActive(false);
                }
            }

            bool showStopBar = spec.mode == ExerciseMode.CounterStrafeClick || spec.mode == ExerciseMode.BurstRecoilClick;
            if (_counterStrafeBarRoot != null)
            {
                _counterStrafeBarRoot.SetActive(showStopBar);
                if (showStopBar && _counterStrafeFill != null)
                {
                    bool stopped = moveSpeed <= spec.botParams.requiredStopSpeed && !string.IsNullOrEmpty(taskHint)
                        && (taskHint.StartsWith("Parada") || taskHint.StartsWith("AGORA"));
                    float frac = Mathf.Clamp01(moveSpeed / 5.4f);
                    _counterStrafeFill.rectTransform.anchorMax = new Vector2(Mathf.Max(0.05f, frac), 1f);
                    _counterStrafeFill.color = stopped ? new Color(0.18f, 0.86f, 0.45f, 1f) : new Color(0.95f, 0.32f, 0.25f, 1f);
                    _counterStrafeLabel.text = stopped ? "PARADA VÁLIDA" : "AGUARDE";
                }
            }

            bool showBurstBar = spec.mode == ExerciseMode.BurstRecoilClick;
            if (_burstBarRoot != null)
            {
                _burstBarRoot.SetActive(showBurstBar);
                if (showBurstBar && _burstBarFill != null)
                {
                    _burstBarFill.rectTransform.anchorMax = new Vector2(Mathf.Max(0.04f, burstHeat01), 1f);
                    bool resetReady = burstHeat01 < 0.05f;
                    _burstBarFill.color = resetReady ? new Color(0.18f, 0.86f, 0.45f, 1f) : AccentAmber;
                    _burstBarLabel.text = resetReady ? "RECOIL RESETADO" : "AGUARDE RESET DO BURST";
                }
            }

            if (_hudCueTimer > 0f && _hudCueBanner != null)
            {
                _hudCueTimer -= Time.unscaledDeltaTime;
                if (_hudCueTimer <= 0f)
                    _hudCueBanner.SetActive(false);
            }

            if (_hitMarkerTimer > 0f && _hitMarkerGroup != null)
            {
                _hitMarkerTimer -= Time.unscaledDeltaTime;
                if (_hitMarkerTimer <= 0f)
                {
                    _hitMarkerGroup.SetActive(false);
                }
                else
                {
                    float alpha = Mathf.Clamp01(_hitMarkerTimer / 0.06f);
                    for (int i = 0; i < _hitMarkerTicks.Length; i++)
                    {
                        if (_hitMarkerTicks[i] != null)
                        {
                            Color tc = _hitMarkerTicks[i].color;
                            tc.a = alpha;
                            _hitMarkerTicks[i].color = tc;
                        }
                    }
                }
            }
        }

        private void SetActivePanels(bool home = false, bool hud = false, bool rest = false, bool pause = false, bool debrief = false, bool progress = false)
        {
            if (_homePanel != null) _homePanel.SetActive(home);
            if (_hudPanel != null) _hudPanel.SetActive(hud);
            if (_restPanel != null) _restPanel.SetActive(rest);
            if (_pausePanel != null) _pausePanel.SetActive(pause);
            if (_debriefPanel != null) _debriefPanel.SetActive(debrief);
            if (_progressPanel != null) _progressPanel.SetActive(progress);
        }

        private void UpdateCrosshairVisual()
        {
            if (_crosshairImage == null || _profile == null) return;
            Texture2D tex = Resources.Load<Texture2D>("Crosshairs/" + _profile.settings.crosshairName);
            if (tex == null) tex = Resources.Load<Texture2D>("Crosshairs/lmbSmolPlus");
            _crosshairImage.texture = tex;

            float size = tex != null ? Mathf.Max(14f, tex.width * _profile.settings.crosshairScale * 1.15f) : 22f;
            _crosshairImage.rectTransform.sizeDelta = new Vector2(size, size);

            if (ColorUtility.TryParseHtmlString(_profile.settings.crosshairColorHex, out Color c))
                _crosshairImage.color = c;
            else
                _crosshairImage.color = Color.cyan;
            if (_colorBtnLabel != null)
                _colorBtnLabel.color = _crosshairImage.color;
            if (_preview != null)
            {
                _preview.texture = _crosshairImage.texture;
                _preview.color = _crosshairImage.color;
                _preview.rectTransform.sizeDelta = _crosshairImage.rectTransform.sizeDelta * 1.1f;
            }
        }

        // ==================== UI BUILDERS ====================

        private static RectTransform PreferenceCard(Transform parent, Rect bounds, string title)
        {
            var card = Menu.Box(parent, title, bounds);
            Menu.Paint(card, M.Surface, M.Face);
            Menu.Label(card, new Rect(32, 20, bounds.width - 64, 44), title, M.Type.Section, M.Ink);
            Menu.Paint(Menu.Box(card, "Line", new Rect(32, 76, bounds.width - 64, 1)), M.Divider);
            return card;
        }

        private static Button PreferenceButton(Transform parent, Rect bounds, string name, string title,
            Action action, M.ActionKind kind = M.ActionKind.Secondary)
        {
            var button = Menu.Action(parent, bounds, title, kind);
            button.name = name;
            button.onClick.AddListener(() => action());
            return button;
        }

        private static MineralControl PreferenceSwitch(Transform parent, Rect bounds, string name, string title,
            Func<bool> read, Action<bool> write)
        {
            var button = Menu.Action(parent, bounds, title, M.ActionKind.Choice);
            button.name = name;
            var skin = button.GetComponent<MineralControl>();
            button.onClick.AddListener(() =>
            {
                write(!read());
                skin.SelectChoice(read());
            });
            return skin;
        }

        private static Slider PreferenceRange(Transform card, int y, string name, string title,
            float min, float max, out Text value, Action<float> change)
        {
            Menu.Label(card, new Rect(32, y, 480, 32), title, M.Type.Body, M.Ink);
            value = Menu.Label(card, new Rect(512, y, 172, 32), "", M.Type.Body, M.Action, TextAnchor.MiddleRight, true);
            var slider = Menu.Range(card, new Rect(32, y + 40, 652, 44), 0, 2, 0, "", value);
            slider.name = name;
            // B01 uses an integer readout. Preserve the original continuous preference ranges.
            slider.onValueChanged.RemoveAllListeners();
            slider.wholeNumbers = false;
            slider.minValue = min;
            slider.maxValue = max;
            slider.onValueChanged.AddListener(v => change(v));
            return slider;
        }

        private void RefreshPreferenceValues()
        {
            var settings = _profile.settings;
            _scaleValue.text = $"{settings.crosshairScale:0.00}×";
            _adsScaleLabel.text = $"{settings.adsSensScale:0.00}×";
            _volumeValue.text = settings.masterVolume <= 0 ? "Silenciado" : $"{settings.masterVolume * 100:0.#}%";
        }

        private RectTransform PreferencePage(Transform parent, string name, Transform below,
            string section, string title, string closeName, Action close, out GameObject overlay)
        {
            overlay = CreatePanel(name, parent, M.Ground);
            overlay.SetActive(false);
            var page = Menu.Box(overlay.transform, name + "Page", new Rect(0, 0, 1520, 896));
            page.anchorMin = page.anchorMax = page.pivot = Vector2.one * .5f;
            page.gameObject.AddComponent<CanvasGroup>();
            Menu.Label(page, new Rect(32, 0, 1100, 28), section, M.Type.Note, M.Action, strong: true);
            Menu.Label(page, new Rect(32, 28, 1200, 64), title, M.Type.Title, M.Ink);
            var back = PreferenceButton(page, new Rect(1304, 20, 184, 56), closeName, "Voltar", close);
            overlay.AddComponent<PreferenceLayer>().Bind(page, below, back, close);
            return page;
        }

        private void BuildPreferences()
        {
            GameObject shade = null;
            var page = PreferencePage(_homePanel.transform, "SettingsShade", _homePanel.transform.Find("HomeScroll"),
                "KINESIS AIM    /    TREINO", "Preferências", "CloseDrawer", () => shade.SetActive(false), out shade);
            _settingsDrawer = page.gameObject;
            _settingsDrawer.name = "SettingsDrawer";
            var aim = PreferenceCard(page, new Rect(32, 112, 716, 464), "Mira e zoom");
            var preview = Menu.Box(aim, "Preview", new Rect(32, 100, 180, 144));
            Menu.Paint(preview, M.Ground, M.Face);
            preview.gameObject.AddComponent<RectMask2D>();
            _preview = new GameObject("Mira", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            _preview.transform.SetParent(preview, false);
            _preview.raycastTarget = false;
            _crosshairLabel = Menu.Label(aim, new Rect(236, 100, 448, 40), "", M.Type.Body, M.Ink, strong: true);
            Menu.Label(aim, new Rect(236, 140, 448, 32), "Prévia ampliada em 10%", M.Type.Body, M.Quiet);
            PreferenceButton(aim, new Rect(236, 188, 216, 56), "CycleCh", "Trocar mira", () =>
            {
                int idx = Array.IndexOf(_crosshairOptions, _profile.settings.crosshairName);
                _profile.settings.crosshairName = _crosshairOptions[(idx + 1) % _crosshairOptions.Length];
                _crosshairLabel.text = "Mira  •  " + _profile.settings.crosshairName;
                UpdateCrosshairVisual();
                OnSettingsChanged?.Invoke();
            });
            var color = PreferenceButton(aim, new Rect(468, 188, 216, 56), "CycleCol", "Trocar cor", () =>
            {
                int idx = Array.IndexOf(_colorOptions, _profile.settings.crosshairColorHex);
                _profile.settings.crosshairColorHex = _colorOptions[(idx + 1) % _colorOptions.Length];
                UpdateCrosshairVisual();
                OnSettingsChanged?.Invoke();
            });
            _colorBtnLabel = Menu.Label(color.transform, new Rect(12, 0, 28, 56), "■", M.Type.Body, M.Ink, TextAnchor.MiddleCenter);
            _crosshairScaleSlider = PreferenceRange(aim, 264, "ChScaleSlider", "Escala da mira", .25f, 1.10f, out _scaleValue, v =>
            {
                _profile.settings.crosshairScale = v;
                RefreshPreferenceValues();
                UpdateCrosshairVisual();
                OnSettingsChanged?.Invoke();
            });
            _adsScaleSlider = PreferenceRange(aim, 360, "AdsScaleSlider", "Multiplicador de zoom (ADS)", .50f, 1.50f, out _adsScaleLabel, v =>
            {
                _profile.settings.adsSensScale = v;
                RefreshPreferenceValues();
                OnSettingsChanged?.Invoke();
            });

            var play = PreferenceCard(page, new Rect(32, 600, 716, 264), "Durante o treino");
            _restToggle = PreferenceSwitch(play, new Rect(32, 100, 652, 56), "RestToggle", "Antecipar pausas por desempenho",
                () => !_profile.settings.fixedRestTimes, on =>
                {
                    _profile.settings.fixedRestTimes = !on;
                    OnSettingsChanged?.Invoke();
                });
            _shotTracerToggle = PreferenceSwitch(play, new Rect(32, 176, 652, 56), "ShotTracerToggle", "Traçadores de disparos e erros",
                () => _profile.settings.showShotTracers, on =>
                {
                    _profile.settings.showShotTracers = on;
                    OnSettingsChanged?.Invoke();
                });

            BuildSoundPreferenceSection(page, shade.transform);
            BuildDisplaySettingsModal(shade.transform);
        }

        private void BuildHomeScreen(Transform root)
        {
            _homePanel = CreatePanel("HomePanel", root, M.Ground);
            var options = CreateTrainingConsole();
            InputField HomeField(Transform parent, Rect rect, string value, string name, Func<string, bool> valid)
            {
                var hint = Menu.Label(parent, new Rect(rect.x, rect.y - 32, rect.width, 28), "", M.Type.Note, M.Error, TextAnchor.MiddleRight);
                var field = Menu.Field(parent, rect, value, 0, s => valid(s) ? "" : "Inválido", hint);
                field.name = name;
                field.onEndEdit.AddListener(_ =>
                {
                    hint.text = "";
                    var skin = field.GetComponent<MineralControl>();
                    skin.invalid = false;
                    skin.Render();
                });
                return field;
            }

            _customMinutesRow = Menu.Box(options, "CustomMinutesRow", new Rect(496, 180, 160, 88)).gameObject;
            Menu.Label(_customMinutesRow.transform, new Rect(0, 0, 96, 28), "5–90 min", M.Type.Note, M.Quiet);
            _customMinutesInput = HomeField(_customMinutesRow.transform, new Rect(0, 36, 160, 52), "30", "CmInput",
                s => int.TryParse(s, out int minutes) && minutes >= 5 && minutes <= 90);
            _customMinutesInput.characterValidation = InputField.CharacterValidation.Integer;
            _customMinutesInput.onEndEdit.AddListener(val =>
            {
                if (int.TryParse(val, out int parsed))
                {
                    _profile.settings.customDurationMinutes = Mathf.Clamp(parsed, 5, 90);
                    UpdateHomeSummaryCards();
                    OnSettingsChanged?.Invoke();
                }
                _customMinutesInput.SetTextWithoutNotify(_profile.settings.customDurationMinutes.ToString(CultureInfo.InvariantCulture));
            });
            _customMinutesRow.SetActive(false);

            Menu.Label(options, new Rect(40, 304, 240, 44), "Sensibilidade", M.Type.Section, M.Ink);
            Menu.Label(options, new Rect(304, 304, 104, 28), "OVERWATCH", M.Type.Note, M.Quiet, strong: true);
            Menu.Label(options, new Rect(488, 304, 104, 28), "VALORANT", M.Type.Note, M.Quiet, strong: true);
            bool TrySensitivity(string s, out float value) =>
                float.TryParse(s.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && !float.IsNaN(value);
            _homeSensInput = HomeField(options, new Rect(304, 336, 168, 52), "1.60", "SensInput",
                s => TrySensitivity(s, out float v) && v >= 0.15f && v <= 25f);
            _homeSensInput.onEndEdit.AddListener(val =>
            {
                if (TrySensitivity(val, out float parsed))
                {
                    _profile.settings.owSensitivity = Mathf.Clamp(parsed, 0.15f, 25f);
                    UpdateSensReadout();
                    UpdateHomeSummaryCards();
                    OnSettingsChanged?.Invoke();
                }
                _homeSensInput.SetTextWithoutNotify(_profile.settings.owSensitivity.ToString("0.00", CultureInfo.InvariantCulture));
            });

            _homeValSensInput = HomeField(options, new Rect(488, 336, 168, 52), "0.151", "ValSensInput",
                s => TrySensitivity(s, out float v) && v > 0.005f);
            _homeValSensInput.onEndEdit.AddListener(val =>
            {
                if (TrySensitivity(val, out float parsedVal) && parsedVal > 0.005f)
                {
                    _profile.settings.owSensitivity = Mathf.Clamp(parsedVal / 0.0942857f, 0.15f, 25f);
                    UpdateSensReadout();
                    UpdateHomeSummaryCards();
                    OnSettingsChanged?.Invoke();
                }
                _homeValSensInput.SetTextWithoutNotify((_profile.settings.owSensitivity * 0.0942857f).ToString("0.000", CultureInfo.InvariantCulture));
            });

            _homeSensReadout = Menu.Label(options, new Rect(40, 348, 252, 64), "", M.Type.Note, M.Quiet);
            var variation = Menu.Action(options, new Rect(40, 424, 400, 52), "Experimento de sensibilidade ±8%", M.ActionKind.Choice);
            _homeVarToggle = variation.GetComponent<MineralControl>();
            _variationStatus = Menu.Label(options, new Rect(448, 424, 208, 52), "", M.Type.Body, M.Action, TextAnchor.MiddleRight);
            variation.onClick.AddListener(() =>
            {
                _profile.settings.allowSensVariability = !_profile.settings.allowSensVariability;
                UpdateHomeSummaryCards();
                OnSettingsChanged?.Invoke();
            });

            BuildPreferences();
            BuildSensLabDrawer(_homePanel.transform);
        }

        private void BuildHudScreen(Transform root)
        {
            _hudPanel = CreatePanel("HudPanel", root, Color.clear);

            // Subtle ADS Scope Vignette Overlay (edges darkened when zoomed)
            _scopeOverlay = CreatePanel("ScopeOverlay", _hudPanel.transform, Color.clear);
            CreateCard("ScopeTop", _scopeOverlay.transform, new Color(0f, 0f, 0f, 0.68f), new Vector2(0f, 0.86f), new Vector2(1f, 1f), rounded: false, borderAlpha: 0f);
            CreateCard("ScopeBot", _scopeOverlay.transform, new Color(0f, 0f, 0f, 0.68f), new Vector2(0f, 0f), new Vector2(1f, 0.14f), rounded: false, borderAlpha: 0f);
            CreateCard("ScopeLeft", _scopeOverlay.transform, new Color(0f, 0f, 0f, 0.68f), new Vector2(0f, 0.14f), new Vector2(0.22f, 0.86f), rounded: false, borderAlpha: 0f);
            CreateCard("ScopeRight", _scopeOverlay.transform, new Color(0f, 0f, 0f, 0.68f), new Vector2(0.78f, 0.14f), new Vector2(1f, 0.86f), rounded: false, borderAlpha: 0f);
            _scopeOverlay.SetActive(false);

            GameObject pill = CreateCard("TopPill", _hudPanel.transform, new Color(0.045f, 0.068f, 0.105f, 0.82f),
                new Vector2(0.24f, 0.912f), new Vector2(0.76f, 0.980f), borderAlpha: 0.28f);
            var bar = CreateCard("ClockBase", pill.transform, new Color(0.11f, 0.15f, 0.22f, 0.9f),
                new Vector2(0.015f, 0.02f), new Vector2(0.985f, 0.085f), pill: true, borderAlpha: 0f);
            _timerFill = CreateCard("Time", bar.transform, AccentCyan, Vector2.zero, Vector2.one, pill: true, borderAlpha: 0f).GetComponent<Image>();
            _hudStatusText = CreateText("HudStatus", pill.transform, "", 20, FontStyle.Bold, TextPrimary,
                new Vector2(0.03f, 0.44f), new Vector2(0.97f, 0.95f), TextAnchor.MiddleCenter);
            ApplyDisplayFont(_hudStatusText);
            _hudSubBadge = CreateText("HudBadge", pill.transform, "", 14, FontStyle.Normal, AccentCyan,
                new Vector2(0.03f, 0.08f), new Vector2(0.97f, 0.46f), TextAnchor.MiddleCenter);

            var chGo = new GameObject("Crosshair");
            chGo.transform.SetParent(_hudPanel.transform, false);
            _crosshairImage = chGo.AddComponent<RawImage>();
            _crosshairImage.raycastTarget = false;
            var chRt = _crosshairImage.rectTransform;
            chRt.anchorMin = new Vector2(0.5f, 0.5f);
            chRt.anchorMax = new Vector2(0.5f, 0.5f);
            chRt.anchoredPosition = Vector2.zero;
            chRt.sizeDelta = new Vector2(22f, 22f);

            // Clean radial 4-tick hitmarker centered outside crosshair gap (zero center visual clutter)
            _hitMarkerGroup = new GameObject("HitMarker");
            _hitMarkerGroup.transform.SetParent(_hudPanel.transform, false);
            var hmRt = _hitMarkerGroup.AddComponent<RectTransform>();
            hmRt.anchorMin = hmRt.anchorMax = new Vector2(0.5f, 0.5f);
            hmRt.sizeDelta = new Vector2(44f, 44f);
            Vector2[] offsets = { new Vector2(-11f, 11f), new Vector2(11f, 11f), new Vector2(-11f, -11f), new Vector2(11f, -11f) };
            float[] angles = { 45f, -45f, -45f, 45f };
            for (int t = 0; t < 4; t++)
            {
                var tickGo = new GameObject("Tick_" + t);
                tickGo.transform.SetParent(_hitMarkerGroup.transform, false);
                var tr = tickGo.AddComponent<RectTransform>();
                tr.anchorMin = tr.anchorMax = new Vector2(0.5f, 0.5f);
                tr.anchoredPosition = offsets[t];
                tr.sizeDelta = new Vector2(9f, 2.2f);
                tr.localRotation = Quaternion.Euler(0f, 0f, angles[t]);
                var img = tickGo.AddComponent<Image>();
                img.color = AccentCyan;
                img.raycastTarget = false;
                _hitMarkerTicks[t] = img;
            }
            _hitMarkerGroup.SetActive(false);

            _hudHintText = CreateText("HoldHint", _hudPanel.transform, "", 18, FontStyle.Bold, AccentAmber,
                new Vector2(0.21f, 0.18f), new Vector2(0.79f, 0.25f), TextAnchor.MiddleCenter);
            _hudHintText.gameObject.SetActive(false);

            _hudCueBanner = CreateCard("HudCueBanner", _hudPanel.transform, new Color(0.045f, 0.068f, 0.105f, 0.84f),
                new Vector2(0.22f, 0.840f), new Vector2(0.78f, 0.900f), borderAlpha: 0.25f);
            UIStyleKit.AddLeftAccentBar(_hudCueBanner.transform, AccentAmber, 3f);
            _hudCueBannerText = CreateText("HudCueTxt", _hudCueBanner.transform, "", 15, FontStyle.Bold, AccentAmber,
                new Vector2(0.04f, 0.05f), new Vector2(0.96f, 0.95f), TextAnchor.MiddleCenter);
            _hudCueBanner.SetActive(false);

            _counterStrafeBarRoot = CreateCard("CounterStrafeBar", _hudPanel.transform, new Color(0.06f, 0.09f, 0.13f, 0.84f),
                new Vector2(0.38f, 0.11f), new Vector2(0.62f, 0.15f), pill: true, borderAlpha: 0.24f);
            var fillGo = new GameObject("Fill");
            fillGo.transform.SetParent(_counterStrafeBarRoot.transform, false);
            _counterStrafeFill = fillGo.AddComponent<Image>();
            UIStyleKit.ApplyRoundedStyle(_counterStrafeFill, pill: true);
            _counterStrafeFill.rectTransform.anchorMin = new Vector2(0f, 0f);
            _counterStrafeFill.rectTransform.anchorMax = new Vector2(0.1f, 1f);
            _counterStrafeFill.rectTransform.offsetMin = Vector2.zero;
            _counterStrafeFill.rectTransform.offsetMax = Vector2.zero;
            _counterStrafeLabel = CreateText("CsLbl", _counterStrafeBarRoot.transform, "PARADO", 13, FontStyle.Bold, TextPrimary,
                new Vector2(0f, 0f), new Vector2(1f, 1f), TextAnchor.MiddleCenter);
            _counterStrafeBarRoot.SetActive(false);

            _burstBarRoot = CreateCard("BurstResetBar", _hudPanel.transform, new Color(0.06f, 0.09f, 0.13f, 0.84f),
                new Vector2(0.38f, 0.06f), new Vector2(0.62f, 0.095f), pill: true, borderAlpha: 0.24f);
            var bFillGo = new GameObject("Fill");
            bFillGo.transform.SetParent(_burstBarRoot.transform, false);
            _burstBarFill = bFillGo.AddComponent<Image>();
            UIStyleKit.ApplyRoundedStyle(_burstBarFill, pill: true);
            _burstBarFill.rectTransform.anchorMin = new Vector2(0f, 0f);
            _burstBarFill.rectTransform.anchorMax = new Vector2(0.05f, 1f);
            _burstBarFill.rectTransform.offsetMin = Vector2.zero;
            _burstBarFill.rectTransform.offsetMax = Vector2.zero;
            _burstBarLabel = CreateText("BurstLbl", _burstBarRoot.transform, "RECOIL RESETADO", 12, FontStyle.Bold, TextPrimary,
                new Vector2(0f, 0f), new Vector2(1f, 1f), TextAnchor.MiddleCenter);
            _burstBarRoot.SetActive(false);
        }

        private void BuildRestOverlay(Transform root)
        {
            _restPanel = CreatePanel("RestPanel", root, new Color(0.03f, 0.045f, 0.072f, 0.90f));
            GameObject card = CreateCard("RestCard", _restPanel.transform, PanelCard, new Vector2(0.18f, 0.19f), new Vector2(0.82f, 0.81f), borderAlpha: 0.30f);
            UIStyleKit.AddLeftAccentBar(card.transform, AccentCyan, 4f);

            _restCountdownText = CreateText("RestTimer", card.transform, "Intervalo (6s)", 38, FontStyle.Bold, AccentCyan,
                new Vector2(0.06f, 0.79f), new Vector2(0.94f, 0.94f), TextAnchor.MiddleCenter);
            ApplyDisplayFont(_restCountdownText);

            var insightCard = CreateCard("RestInsightCard", card.transform, PanelSoft, new Vector2(0.06f, 0.56f), new Vector2(0.94f, 0.77f), borderAlpha: 0.20f);
            _restInsightText = CreateText("RestInsight", insightCard.transform, "", 20, FontStyle.Normal, TextPrimary,
                new Vector2(0.04f, 0.08f), new Vector2(0.96f, 0.92f), TextAnchor.MiddleCenter);

            _restFatigueText = CreateText("RestFatigue", card.transform, "", 18, FontStyle.Bold, AccentAmber,
                new Vector2(0.06f, 0.485f), new Vector2(0.94f, 0.555f), TextAnchor.MiddleCenter);
            _restFatigueText.gameObject.SetActive(false);
            _restNextText = CreateText("RestNext", card.transform, "", 18, FontStyle.Normal, TextMuted,
                new Vector2(0.08f, 0.34f), new Vector2(0.92f, 0.485f), TextAnchor.MiddleCenter);

            GameObject cueBox = CreateCard("RestCueBox", card.transform, new Color(0.13f, 0.16f, 0.20f, 1f), new Vector2(0.06f, 0.18f), new Vector2(0.94f, 0.33f), borderAlpha: 0.25f);
            UIStyleKit.AddLeftAccentBar(cueBox.transform, AccentAmber, 3f);
            _restCueText = CreateText("RestCue", cueBox.transform, "", 17, FontStyle.Bold, AccentAmber,
                new Vector2(0.04f, 0.06f), new Vector2(0.96f, 0.94f), TextAnchor.MiddleCenter);

            _extendRestButton = CreateButton("ExtendRestBtn", card.transform, "Mais 15 s (R)", PanelSoft, AccentCyan, 17,
                new Vector2(0.12f, 0.045f), new Vector2(0.45f, 0.145f));
            _extendRestButton.onClick.AddListener(() =>
            {
                OnExtendRestClicked?.Invoke();
                // Avoid a second Submit when Space is used to end the interval.
                UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);
            });
            _skipRestButton = CreateButton("SkipRestBtn", card.transform, "Continuar (Espaço)", AccentBlue, TextPrimary, 17,
                new Vector2(0.48f, 0.045f), new Vector2(0.88f, 0.145f));
            _skipRestButton.onClick.AddListener(() => OnSkipRestClicked?.Invoke());
        }

        private void BuildPauseOverlay(Transform root)
        {
            _pausePanel = CreatePanel("PausePanel", root, new Color(0.025f, 0.036f, 0.058f, 0.86f));
            GameObject card = CreateCard("PauseCard", _pausePanel.transform, PanelCard, new Vector2(0.33f, 0.17f), new Vector2(0.67f, 0.83f), borderAlpha: 0.30f);

            var pTitle = CreateText("PauseTitle", card.transform, "Treino Pausado", 34, FontStyle.Bold, TextPrimary,
                new Vector2(0.08f, 0.84f), new Vector2(0.92f, 0.94f), TextAnchor.MiddleCenter);
            ApplyDisplayFont(pTitle);

            Button resumeBtn = CreateButton("ResumeBtn", card.transform, "    Continuar (Esc)", AccentCyan, BgDark, 20,
                new Vector2(0.10f, 0.69f), new Vector2(0.90f, 0.80f));
            UIStyleKit.AddButtonIcon(resumeBtn.transform, "play", BgDark, 18f, 0.25f);
            resumeBtn.onClick.AddListener(() => OnResumeClicked?.Invoke());

            Button skipBlockBtn = CreateButton("SkipBlkBtn", card.transform, "Pular Bloco Atual", PanelSoft, TextPrimary, 18,
                new Vector2(0.10f, 0.56f), new Vector2(0.90f, 0.66f));
            skipBlockBtn.onClick.AddListener(() => OnSkipBlockClicked?.Invoke());

            CreateText("PSensLbl", card.transform, "Sensibilidade OW:", 16, FontStyle.Normal, TextMuted,
                new Vector2(0.10f, 0.43f), new Vector2(0.55f, 0.51f), TextAnchor.MiddleLeft);
            _pauseSensInput = CreateInputField("PSensInp", card.transform, "1.60", new Vector2(0.58f, 0.43f), new Vector2(0.90f, 0.51f));
            _pauseSensInput.onEndEdit.AddListener(val =>
            {
                if (float.TryParse(val.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out float parsed) && !float.IsNaN(parsed))
                {
                    _profile.settings.owSensitivity = Mathf.Clamp(parsed, 0.15f, 25f);
                    UpdateSensReadout();
                    OnSettingsChanged?.Invoke();
                }
                _pauseSensInput.SetTextWithoutNotify(_profile.settings.owSensitivity.ToString("0.00", CultureInfo.InvariantCulture));
            });

            CreateText("SensNotice", card.transform, "Mudar a sensibilidade interrompe a comparação.", 14, FontStyle.Normal, AccentAmber,
                new Vector2(0.04f, 0.51f), new Vector2(0.96f, 0.56f), TextAnchor.MiddleCenter);
            CreateText("PVolLbl", card.transform, "Volume:", 16, FontStyle.Normal, TextMuted,
                new Vector2(0.10f, 0.32f), new Vector2(0.35f, 0.40f), TextAnchor.MiddleLeft);
            _pauseVolumeSlider = CreateSlider("PVolSld", card.transform, 0f, 1f, new Vector2(0.38f, 0.34f), new Vector2(0.90f, 0.385f));
            _pauseVolumeSlider.onValueChanged.AddListener(v =>
            {
                _profile.settings.masterVolume = v;
                OnSettingsChanged?.Invoke();
            });

            Button endSaveBtn = CreateButton("EndSaveBtn", card.transform, "Encerrar e Salvar Sessão", AccentBlue, TextPrimary, 18,
                new Vector2(0.10f, 0.18f), new Vector2(0.90f, 0.28f));
            endSaveBtn.onClick.AddListener(() => OnEndSessionSaveClicked?.Invoke());

            Button homeBtn = CreateButton("AbortHomeBtn", card.transform, "Voltar ao Início (Sem Salvar)", new Color(0.28f, 0.13f, 0.16f, 1f), TextPrimary, 16,
                new Vector2(0.10f, 0.05f), new Vector2(0.90f, 0.14f));
            homeBtn.onClick.AddListener(() => OnReturnHomeClicked?.Invoke());
        }

        private void BuildDebriefScreen(Transform root)
        {
            _debriefPanel = CreatePanel("DebriefPanel", root, M.Ground);
            var page = Menu.Box(_debriefPanel.transform, "Summary", new Rect(0, 0, 1280, 984));
            page.anchorMin = page.anchorMax = page.pivot = new Vector2(.5f, .5f);
            for (int i = 0; i < 2; i++)
            {
                var cut = Menu.Box(page, "Cut", new Rect(20 + i * 16, 26, 8, 44));
                cut.localRotation = Quaternion.Euler(0, 0, -20);
                Menu.Paint(cut, M.Action);
            }
            Menu.Label(page, new Rect(64, 0, 780, 96), "Resumo do treino", M.Type.Title, M.Ink);
            _debriefStatus = Menu.Label(page, new Rect(848, 0, 432, 96), "", M.Type.Section, M.Action, TextAnchor.MiddleRight);
            var view = Menu.Box(page, "Results", new Rect(0, 104, 1280, 784));
            Menu.Paint(view, M.Surface, M.Face, true);
            view.gameObject.AddComponent<RectMask2D>();
            _debriefScroll = view.gameObject.AddComponent<ScrollRect>();
            _debriefScroll.content = Menu.Box(view, "Rows", new Rect(0, 0, 1280, 0));
            _debriefScroll.horizontal = false;
            _debriefScroll.movementType = ScrollRect.MovementType.Clamped;
            _debriefScroll.scrollSensitivity = 52;

            Menu.Action(page, new Rect(0, 912, 628, 72), "Ver Progresso & Replay", icon: "trending-up")
                .onClick.AddListener(ShowProgress);
            Menu.Action(page, new Rect(652, 912, 628, 72), "Voltar ao Início", M.ActionKind.Primary)
                .onClick.AddListener(ShowHome);
            _debriefPanel.AddComponent<DebriefLayout>().Bind(page);
        }

        private void BuildProgressScreen(Transform root)
        {
            _progressPanel = CreatePanel("ProgressPanel", root, M.Ground);
            var page = Menu.Box(_progressPanel.transform, "Progress", new Rect(0, 0, 1600, 960));
            page.anchorMin = page.anchorMax = page.pivot = new Vector2(.5f, .5f);
            page.anchoredPosition = Vector2.zero;
            _progressPanel.AddComponent<ProgressLayout>().Bind(page);
            for (int i = 0; i < 3; i++)
            {
                var cut = Menu.Box(page, "Cut", new Rect(12 + i * 16, 20, 8, 44));
                cut.localEulerAngles = new Vector3(0, 0, -18);
                Menu.Paint(cut, M.Action);
            }
            Menu.Label(page, new Rect(68, 0, 760, 84), "Meu progresso", M.Type.Title, M.Ink);
            var logMatchBtn = Menu.Action(page, new Rect(1016, 8, 312, 68), "Registrar partida");
            logMatchBtn.name = "LogMatchBtn";
            var backBtn = Menu.Action(page, new Rect(1352, 8, 248, 68), "Início", icon: "arrow-left");
            backBtn.name = "ProgBack";
            backBtn.onClick.AddListener(ShowHome);

            string[] tabTitles = { "Evolução", "Trajetórias", "Habilidades", "Ritmo e partidas", "Como interpretar", "Entre dias", "Contextos", "Estudo" };
            int[] widths = { 176, 184, 192, 232, 240, 180, 172, 140 };
            int x = 0;
            for (int i = 0; i < _tabButtons.Length; i++)
            {
                int tabIdx = i;
                var tab = Menu.Action(page, new Rect(x, 104, widths[i], 64), tabTitles[i], M.ActionKind.Choice);
                tab.name = "TabBtn_" + i;
                tab.onClick.AddListener(() => SelectProgressTab(tabIdx));
                _tabButtons[i] = tab;
                x += widths[i] + 12;
                var panel = Menu.Box(page, "TabPage_" + i, new Rect(0, 192, 1600, 768));
                Menu.Paint(panel, M.Surface, M.Face, true);
                _tabPages[i] = panel.gameObject;
            }
            BuildOpeningView(_tabPages[0].transform);
            BuildReplayView(_tabPages[1].transform);
            var skills = _tabPages[2].transform;
            BuildSkillTable(skills);
            _doseToggle = PreferenceSwitch(skills, new Rect(36, 466, 376, 60), "DoseToggle",
                "Ajustar tempo por habilidade", () => !_profile.settings.fixedPracticeTime, on =>
            {
                _profile.settings.fixedPracticeTime = !on;
                UpdateDosePreview();
                if (_homePanel != null) UpdateHomeSummaryCards();
                OnSettingsChanged?.Invoke();
            });
            _doseFocus = Menu.Action(skills, new Rect(432, 466, 852, 60), "");
            _doseFocus.name = "DoseFocus";
            _doseClear = Menu.Action(skills, new Rect(1304, 466, 260, 60), "Rodízio normal");
            _doseClear.name = "DoseClear";
            _doseClear.onClick.AddListener(() =>
            {
                _profile.settings.doseFocusSkill=0;
                UpdateDosePreview();
                if (_homePanel != null) UpdateHomeSummaryCards();
                OnSettingsChanged?.Invoke();
            });
            _doseFocus.onClick.AddListener(() =>
            {
                var opt = _profile.settings;
                var choices = AdaptiveCoach.DoseFocusChoices(opt.trainingFocus);
                int pos = choices.IndexOf((SkillId)(opt.doseFocusSkill-1))+1;
                opt.doseFocusSkill = pos >= choices.Count ? 0 : (int)choices[pos]+1;
                UpdateDosePreview();
                if (_homePanel != null) UpdateHomeSummaryCards();
                OnSettingsChanged?.Invoke();
            });
            _dosePreview = ReadingArea(skills, new Rect(40, 590, 1520, 154), "DosePreview");
            Menu.Label(skills, new Rect(40, 538, 820, 44), "Próxima sessão", M.Type.Section, M.Ink);
            Menu.Label(skills, new Rect(872, 538, 688, 44), "Prática adaptativa   /   role para ver detalhes", M.Type.Body, M.Quiet, TextAnchor.MiddleRight);
            BuildRhythm(_tabPages[3].transform);
            BuildGuide(_tabPages[4].transform);

            BuildSpacingTab(_tabPages[5].transform);
            BuildTransferTab(_tabPages[6].transform);
            BuildIndividualTab(_tabPages[7].transform);

            var shade = Menu.Box(page, "MatchLogDrawer", new Rect(0, 0, 1600, 960));
            _matchLogDrawer = shade.gameObject;
            Menu.Paint(shade, M.Ground, null, true);
            var form = Menu.Box(shade, "Registration", new Rect(320, 56, 960, 848));
            Menu.Paint(form, M.Surface, M.Face, true);
            Menu.Label(form, new Rect(48, 32, 640, 60), "Registrar partida", M.Type.Title, M.Ink);
            var close = Menu.Action(form, new Rect(732, 36, 180, 60), "Fechar");
            close.name = "MLClose";
            var groups = new List<CanvasGroup>();
            foreach (Transform child in page)
                if (child != shade && (child.GetComponent<Button>() || child.name.StartsWith("TabPage_")))
                    groups.Add(child.gameObject.AddComponent<CanvasGroup>());
            _showMatchForm = open =>
            {
                foreach (var group in groups) group.interactable = !open;
                _matchLogDrawer.SetActive(open);
                if (!open) logMatchBtn.Select();
            };
            close.onClick.AddListener(() => _showMatchForm(false));
            const string help = "Informe pelo menos uma porcentagem de 0 a 100. Deixe em branco o que não mediu.";
            var note = Menu.Label(form, new Rect(48, 636, 864, 80), help, M.Type.Body, M.Quiet);
            note.name = "Note";
            void Label(string caption,int y) => Menu.Label(form,new Rect(48,y,388,68),caption,M.Type.Body,M.Ink);
            InputField Field(string name, int y, int limit)
            {
                var field = Menu.Field(form, new Rect(448,y,464,68), "", limit, _ => "", note);
                field.name = name;
                field.onValueChanged.AddListener(_ => { note.text = help; note.color = M.Quiet; });
                return field;
            }
            Menu.Label(form, new Rect(48, 108, 864, 48), "Registro manual   /   Compare partidas do mesmo jogo, modo e personagem.", M.Type.Body, M.Quiet);
            Label("Jogo", 180);
            var game = Menu.Action(form, new Rect(448,180,464,68), "Valorant");
            game.name = "MLGameBtn";
            _matchGameBtnLabel = game.GetComponent<MineralControl>().caption;
            Label("Modo e personagem  (opcional)", 272);
            var context = Field("MLContext", 272, 28);
            Label("Precisão  (%)", 364);
            _matchAccInput = Field("MLAccInp", 364, 0);
            Label("Acertos críticos  (%)", 456);
            _matchHsInput = Field("MLHsInp", 456, 0);
            Label("Sensação de mira", 548);
            _matchFeelLabel = Menu.Label(form, new Rect(300,548,128,68), "", M.Type.Body, M.Action);
            _matchFeelLabel.name = "MLFeelLbl";
            _matchFeelSlider = Menu.Range(form, new Rect(448,548,464,68), 1, 5, 3, "/ 5", _matchFeelLabel);
            _matchFeelSlider.name = "MLFeelSld";
            var save = Menu.Action(form, new Rect(48,732,864,76), "Salvar partida", M.ActionKind.Primary);
            save.name = "MLSave";
            void ClearForm()
            {
                _matchGameBtnLabel.text=_matchGameAxis.ToString();
                context.text=_profile.matchLogs.FindLast(m=>m.gameAxis==_matchGameAxis)?.context ?? "";
                _matchAccInput.text=_matchHsInput.text="";
                _matchFeelSlider.value=3;
                _matchFeelLabel.text="3 / 5";
                note.text=help;
                note.color=M.Quiet;
            }
            game.onClick.AddListener(()=>{
                _matchGameAxis=_matchGameAxis==GameAxis.Valorant ? GameAxis.Overwatch : GameAxis.Valorant;
                ClearForm();
            });
            logMatchBtn.onClick.AddListener(()=>{ClearForm(); _showMatchForm(true); game.Select();});
            bool ReadPercent(string field,out float v)
            {
                v=0;
                return string.IsNullOrWhiteSpace(field) || (float.TryParse(field.Trim().Replace(',','.'),NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,out v) && v>=0 && v<=100);
            }
            save.onClick.AddListener(()=>
            {
                if (!_matchLogDrawer.activeSelf) return;
                string a=_matchAccInput.text, h=_matchHsInput.text;
                if ((string.IsNullOrWhiteSpace(a) && string.IsNullOrWhiteSpace(h)) || !ReadPercent(a,out float acc) || !ReadPercent(h,out float hs))
                {
                    note.text="Use valores de 0 a 100. Deixe em branco o que não foi medido.";
                    note.color=M.Error;
                    return;
                }
                _showMatchForm(false);
                OnMatchLogged?.Invoke(new ExternalMatchRecord
                {
                    timestampTicks=DateTime.UtcNow.Ticks,gameAxis=_matchGameAxis,
                    context=context.text.Trim().Replace("<","").Replace(">",""),
                    accuracyPct=acc,headshotPct=hs,noAccuracy=string.IsNullOrWhiteSpace(a),noCritical=string.IsNullOrWhiteSpace(h),
                    feelRating1To5=Mathf.RoundToInt(_matchFeelSlider.value)
                });
                PopulateProgressData();
                SelectProgressTab(3);
            });
            _matchLogDrawer.SetActive(false);
            BuildRankBadgeAndDrawer(page, open =>
            {
                foreach (var group in groups) group.interactable = !open;
            });
        }

        private void SelectProgressTab(int idx)
        {
            if (idx==5) ShowSpacing();
            if (idx==6) ShowTransfer();
            _studyConfirm=false;
            if (idx==7) ShowIndividual();
            for (int i = 0; i < _tabButtons.Length; i++)
            {
                _tabPages[i].SetActive(i == idx);
                _tabButtons[i].GetComponent<MineralControl>().SelectChoice(i == idx);
            }
        }

        private static Text ReadingArea(Transform parent, Rect bounds, string name)
        {
            var view = Menu.Box(parent, name + "View", bounds);
            Menu.Paint(view, M.Ground, M.Face, true);
            view.gameObject.AddComponent<RectMask2D>();
            var scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 52;
            var text = Menu.Label(view, new Rect(20, 0, bounds.width - 40, bounds.height), "",
                M.Type.Body, M.Ink, TextAnchor.UpperLeft);
            text.name = name;
            scroll.content = text.rectTransform;
            return text;
        }

        private static void FillReading(Text text, IEnumerable<string> lines)
        {
            text.text = "\n" + string.Join("\n\n", lines);
            var r = text.rectTransform;
            r.sizeDelta = new Vector2(r.sizeDelta.x, Mathf.Max(((RectTransform)r.parent).rect.height, text.preferredHeight + 24));
            r.parent.GetComponent<ScrollRect>().StopMovement();
            r.anchoredPosition = new Vector2(20, 0);
        }

        private void BuildSkillTable(Transform root)
        {
            Menu.Label(root, new Rect(40, 12, 600, 54), "Prática por habilidade", M.Type.Section, M.Ink);
            Menu.Label(root, new Rect(580, 12, 560, 54), "Compare a mesma tarefa em condições iguais.", M.Type.Body, M.Quiet);
            var previous = Menu.Action(root, new Rect(1160, 12, 136, 54), "Anterior");
            var count = Menu.Label(root, new Rect(1300, 12, 120, 54), "", M.Type.Body, M.Action, TextAnchor.MiddleCenter);
            var next = Menu.Action(root, new Rect(1424, 12, 136, 54), "Próxima");
            int[] x = { 40, 384, 506, 626, 954, 1234, 1576 };
            string[] heads = { "Habilidade", "Blocos", "Tempo", "Tamanho / velocidade / variação", "Mudança por minuto", "Falha na última abertura" };
            Menu.Paint(Menu.Box(root, "Columns", new Rect(24, 80, 1552, 48)), M.Selection, M.Face);
            for (int i = 0; i < heads.Length; i++)
                Menu.Label(root, new Rect(x[i], 80, x[i+1]-x[i]-12, 48), heads[i], M.Type.Note, M.Action, strong:true);
            foreach (var id in SkillCatalog.AllSkills)
            {
                var row = Menu.Box(root, "Skill_" + id, new Rect(0, 130 + 62 * (_skillCells.Count % 5), 1600, 62));
                Menu.Paint(Menu.Box(row, "Rule", new Rect(40, 61, 1520, 1)), M.Divider);
                var cells = new Text[heads.Length];
                for (int i = 0; i < cells.Length; i++)
                    cells[i] = Menu.Label(row, new Rect(x[i], 0, x[i+1]-x[i]-14, 60), "",
                        M.Type.Body, i == 0 ? M.Ink : M.Quiet, strong:i == 0);
                cells[0].text = SkillCatalog.GetMeta(id).NamePt;
                _skillCells.Add(cells);
            }
            int page = 0, pages = (_skillCells.Count + 4) / 5;
            void Select(int index)
            {
                page = Mathf.Clamp(index, 0, pages - 1);
                for (int i = 0; i < _skillCells.Count; i++)
                    _skillCells[i][0].transform.parent.gameObject.SetActive(i / 5 == page);
                count.text = $"{page + 1} / {pages}";
                ProgressEnabled(previous, page > 0);
                ProgressEnabled(next, page + 1 < pages);
            }
            previous.onClick.AddListener(() => Select(page - 1));
            next.onClick.AddListener(() => Select(page + 1));
            Select(0);
        }

        private void RefreshSkillTable()
        {
            string Detail(string value) => string.IsNullOrWhiteSpace(value) ? "—" : value.TrimStart(' ', '•');
            int i = 0;
            foreach (var id in SkillCatalog.AllSkills)
            {
                var cells = _skillCells[i++];
                if (id == SkillId.VAL_REVEAL || id == SkillId.OW_REACQUIRE)
                {
                    int n = AdaptiveCoach.History(_profile, id, BlockRole.TransferCheck).Count;
                    cells[1].text = n == 1 ? "1 teste" : n + " testes";
                    cells[2].text = cells[4].text = cells[5].text = "—";
                    cells[3].text = "Teste de contexto";
                    cells[3].color = M.Action;
                    continue;
                }
                var st = _profile.GetSkill(id);
                var d = st.diffVec;
                cells[1].text = st.validBlocks.ToString();
                cells[2].text = st.validBlocks == 0 ? "—" : $"{st.practiceSeconds/60:0.0} min";
                cells[3].text = st.validBlocks == 0 ? "sem prática válida" :
                    $"{d.sizeDiff:P0}   /   {d.speedDiff:P0}   /   {d.entropyDiff:P0}";
                cells[4].text = Detail(AdaptiveCoach.FeedbackSummary(_profile, st));
                cells[5].text = Detail(SkillExecution.Latest(_profile, id));
            }
        }

        private void BuildRhythm(Transform root)
        {
            Menu.Label(root, new Rect(40, 20, 800, 52), "Primeiro clique", M.Type.Section, M.Ink);
            Menu.Label(root, new Rect(40, 76, 800, 44), "Últimas dez aberturas de Flick   /   mínimo de dez tentativas por faixa", M.Type.Body, M.Quiet);
            string[] labels = { "Até 299 ms", "300 a 399 ms", "400 a 499 ms", "500 a 649 ms", "650 ms ou mais, incluindo expirados" };
            for (int i = 0; i < labels.Length; i++)
            {
                int y = 138 + i * 55;
                Menu.Paint(Menu.Box(root, "Rule", new Rect(40, y, 804, 1)), M.Divider);
                Menu.Label(root, new Rect(40, y, 466, 54), labels[i], M.Type.Body, M.Ink);
                _timedRows[i] = Menu.Label(root, new Rect(508, y, 336, 54), "", M.Type.Body, M.Action, TextAnchor.MiddleRight, true);
            }
            Menu.Label(root, new Rect(40, 432, 520, 48), "Movimento na prática", M.Type.Section, M.Ink);
            Menu.Label(root, new Rect(558, 432, 286, 48), "Role para ver mais", M.Type.Note, M.Quiet, TextAnchor.MiddleRight);
            _kinematicsListText = ReadingArea(root, new Rect(40, 496, 804, 236), "KinemTxt");
            Menu.Paint(Menu.Box(root, "Rule", new Rect(884, 40, 1, 692)), M.Divider);
            Menu.Label(root, new Rect(924, 20, 636, 52), "Partidas registradas", M.Type.Section, M.Ink);
            Menu.Label(root, new Rect(924, 76, 636, 88), "Registro manual por jogo e último contexto. Com dez valores, comparamos os cinco anteriores aos cinco recentes.", M.Type.Body, M.Quiet);
            _matchesText = ReadingArea(root, new Rect(924, 182, 636, 406), "Matches");
            Menu.Label(root, new Rect(924, 606, 636, 126), "Compare o mesmo modo e personagem. Uma mudança na partida pode ter várias causas. Estes registros não demonstram que o treino causou a mudança.", M.Type.Body, M.Quiet);
        }

        private static void BuildGuide(Transform root)
        {
            Menu.Label(root, new Rect(40, 20, 1000, 52), "Como ler os resultados", M.Type.Section, M.Ink);
            void Entry(int i, string title, string body)
            {
                var box = Menu.Box(root, "Guide" + i, new Rect(36 + i % 2 * 776, 92 + i / 2 * 218, 752, 202));
                Menu.Paint(box, M.Ground, M.Face);
                Menu.Label(box, new Rect(24, 12, 704, 42), title, M.Type.Body, M.Action, strong:true);
                Menu.Label(box, new Rect(24, 60, 704, 132), body, M.Type.Body, M.Ink, TextAnchor.UpperLeft);
            }
            Entry(0, "Abertura e encerramento", "As mesmas condições voltam em cada treino longo. Compare Flick com Flick no mesmo foco e duração. Aquecimento e cansaço podem alterar o resultado final.");
            Entry(1, "Retenção e perda", "Volte no mesmo horário no dia seguinte ou até 72 h após o teste final. Uma queda na nova abertura indica perda frente à referência. O histórico separa focos. A prática externa também influencia.");
            Entry(2, "Unidades e ausência", "Acertos/s mede ritmo. Contato é a parcela do tempo em contato com o alvo. De 60% para 65% são 5 pontos percentuais (p.p.). Um travessão indica medida ausente, insuficiente ou não aplicável.");
            Entry(3, "Tendência e incerteza", "A estimativa descritiva compara as primeiras e as últimas 3 a 7 aberturas equivalentes. Diferenças pequenas ou instáveis ficam inconclusivas. Em Habilidades, %/min indica mudança por minuto.");
            Entry(4, "Testes e contextos", "Testes rotativos medem habilidades antes da prática. Contextos compara a abertura com testes de cobertura e retomada em sequências inéditas. Confira partidas reais separadamente.");
            Entry(5, "Variação experimental", "Nos treinos longos elegíveis, a opção alterna dias com dois blocos de variação e dias de controle. Os resultados são exploratórios.");
        }

        private void UpdateDosePreview()
        {
            var opt = _profile.settings;
            _doseToggle.SelectChoice(!opt.fixedPracticeTime);
            var selected = (SkillId)(opt.doseFocusSkill-1);
            bool concentrated = AdaptiveCoach.DoseFocusChoices(opt.trainingFocus).Contains(selected);
            ProgressEnabled(_doseFocus, !opt.fixedPracticeTime && !opt.allowSensVariability);
            ProgressEnabled(_doseClear, concentrated);
            _doseFocus.GetComponent<MineralControl>().caption.text = !concentrated ? "Escolher habilidade para medir mais vezes    →" :
                $"Medir mais vezes    /    {SkillCatalog.GetMeta(selected).NamePt}    →";
            var plan = AdaptiveCoach.BuildSessionPlan(_profile, DateTime.UtcNow);
            var lines = new List<string>();
            var totals = new Dictionary<SkillId,float>();
            foreach (var b in plan.blocks)
            {
                if (b.role != BlockRole.AdaptiveCore) continue;
                totals.TryGetValue(b.skillId, out float seconds);
                totals[b.skillId] = seconds + b.durationSec;
            }
            var row = new List<string>();
            foreach (var item in totals)
            {
                row.Add($"{TimeLabel(item.Value)}   {SkillCatalog.GetMeta(item.Key).NamePt}");
                if (row.Count == 3) { lines.Add(string.Join("       /       ",row)); row.Clear(); }
            }
            if (row.Count > 0) lines.Add(string.Join("       /       ",row));
            if (_doseFocus.interactable)
                lines.Add(concentrated ? "A habilidade escolhida recebe 2 de cada 3 pares de testes da modalidade. Use Rodízio normal para desfazer." :
                    "O ajuste automático acompanha as referências diárias. Escolha uma habilidade acima para medir também sua duração.");
            int changes = 0;
            foreach (var item in totals)
            {
                var test = plan.blocks.Find(x => x.skillId == item.Key && x.doseArmSec != 0);
                int delta = 0;
                foreach (var b in plan.blocks)
                    if (b.skillId == item.Key && b.doseReason == DoseReason.Confirmed) delta += b.doseChangeSec;
                if (test == null && delta == 0) continue;
                int goal = test!=null && test.doseTrialNumber<=AdaptiveCoach.FirstDoseLook ?
                    AdaptiveCoach.FirstDoseLook : AdaptiveCoach.BatchTrials;
                string status = test == null ? $"ajuste temporário de {delta:+0;-0}s por retenção" :
                    $"comparação {test.doseTrialNumber}/{goal}   •   {test.doseArmSec:+0;-0}s   •   em avaliação";
                lines.Add($"{SkillCatalog.GetMeta(item.Key).NamePt}    /    {status}");
                changes++;
            }
            if (changes == 0)
                lines.Add(_profile.settings.fixedPracticeTime ? "Ajuste desligado. A prática mantém a duração padrão." :
                    _profile.settings.allowSensVariability ? "Ajuste pausado durante o experimento de sensibilidade." :
                    "Duração padrão neste plano. A comparação exige prática válida, testes pareados e tempo disponível.");
            FillReading(_dosePreview, lines);
        }

        private void PopulateProgressData()
        {
            if (_profile == null) return;
            var val = AdaptiveCoach.History(_profile,SkillId.VAL_FLICK_CONFIRM,BlockRole.DailyCalibration);
            var ow = AdaptiveCoach.History(_profile,SkillId.OW_REACTIVE_STRAFE,BlockRole.DailyCalibration);
            PopulateOpenings(val, ow);
            PopulateReplay();

            RefreshSkillTable();
            UpdateDosePreview();
            if (_kinematicsListText != null)
            {
                var rows = new List<string>();
                for (int j = 0; j < 5; j++)
                {
                    int n = 0, hits = 0;
                    for (int i = Math.Max(0,val.Count-10); i < val.Count; i++)
                    {
                        n += val[i].timedCount[j];
                        hits += val[i].timedHit[j];
                    }
                    string result = n < 10 ? $"{n}/10 para estimar" : $"{(float)hits/n:P1}    •    {hits}/{n}";
                    _timedRows[j].text = result;
                }
                var flick = _profile.GetSkill(SkillId.VAL_FLICK_CONFIRM);
                var tracking = _profile.GetSkill(SkillId.OW_REACTIVE_STRAFE);
                var dodge = _profile.GetSkill(SkillId.OW_DODGE_DUEL);

                rows.Add(flick.measuredFlicks < 20 ? "Aguardando 20 movimentos de flick" :
                    $"Além do alvo {flick.emaOvershootRate:P0}    •    Antes do alvo {flick.emaUndershootRate:P0}    •    {flick.measuredFlicks} movimentos");
                rows.Add(tracking.measuredReversals < 10 ? "Aguardando 10 inversões avaliáveis" :
                    $"Resposta lateral {tracking.emaReversalLagMs:0} ms    •    {tracking.measuredReversals} inversões");
                if (tracking.postReversalSecTotal >= 2f || tracking.sustainedStrafeSecTotal >= 4f || tracking.measuredBeamBreaks >= 3)
                {
                    string postStr = tracking.postReversalSecTotal >= 2f ? $"Pós-reversão (≤250 ms) {tracking.emaPostReversalAcc:P0}" : "Pós-reversão sem dados";
                    string sustStr = tracking.sustainedStrafeSecTotal >= 4f ? $"Strafe longo (≥450 ms) {tracking.emaSustainedStrafeAcc:P0}" : "Strafe longo sem dados";
                    string brkStr = tracking.measuredBeamBreaks >= 3 ? $"Reconexão {tracking.emaBeamReconnectMs:0} ms ({tracking.measuredBeamBreaks} quebras)" : "Reconexão sem dados";
                    rows.Add($"Tracking por situação    /    {postStr}    •    {sustStr}    •    {brkStr}");
                }
                if (dodge.mirrorSecTotal >= 2f || dodge.antiMirrorSecTotal >= 2f || dodge.measuredStrafeSegments >= 6)
                {
                    string mirStr = dodge.mirrorSecTotal >= 2f ? $"Espelhando {dodge.emaMirrorAcc:P0}" : "Espelhando sem dados";
                    string antiStr = dodge.antiMirrorSecTotal >= 2f ? $"Anti-espelhando {dodge.emaAntiMirrorAcc:P0}" : "Anti-espelhando sem dados";
                    string stStr = dodge.measuredStrafeSegments >= 6 ? $"A/D curto {dodge.emaAdSpamRate:P0}   •   Ritmo previsível {dodge.emaStrafePredictability:P0}" : "Aguardando mais segmentos de strafe";
                    rows.Add($"Duelo com esquiva    /    {mirStr}    •    {antiStr}    •    {stStr}");
                }
                if (flick.measuredDspFlicks >= 10)
                {
                    string isoStr = flick.measuredIsoBlocks > 0 ? $"   •   ISO {flick.emaIsoThroughputBps:0.00} bits/s" : "";
                    string asymStr = Math.Abs(flick.emaLeftRightAsymmetryDeg) >= 0.05f ? $"   •   L/R {flick.emaLeftRightAsymmetryDeg:+0.00;-0.00;0.00}°" : "";
                    rows.Add($"DSP Flick (240 Hz)    /    Ganho {flick.emaPrimaryGain:0.00}x   •   Correções {flick.emaDspCorrectionsNc:0.0}   •   Dwell {flick.emaDwellMs:0} ms{isoStr}{asymStr}");
                }
                if (tracking.trackingDspSecTotal >= 5f)
                {
                    rows.Add($"DSP Tracking (240 Hz)    /    Vel. casada {tracking.emaSpeedMatchShare:P0}   •   Borda {tracking.emaTrackingEdgeShare:P0}   •   Jitter {tracking.emaTrackingJitter:0.00}   •   Lag τ {tracking.emaTrackingLagTauMs:0} ms");
                }
                int weakestCell = SpatialAdaptiveDirector.GetWeakestCell(flick);
                float profileBias = SpatialAdaptiveDirector.ComputeProfileDirectionalBias(_profile, out int biasBlocks);
                if (weakestCell >= 0 || biasBlocks >= SpatialAdaptiveDirector.MinBlocksForDirectionalBias)
                {
                    string cellStr = weakestCell >= 0 ? $"Foco espacial 3×3: {SpatialAdaptiveDirector.GetCellLabelPt(weakestCell)}" : "Foco espacial em calibração";
                    string biasStr = biasBlocks >= SpatialAdaptiveDirector.MinBlocksForDirectionalBias
                        ? (Math.Abs(profileBias) < 0.08f ? "Viés lateral equilibrado" : (profileBias > 0f ? $"Esquerda mais fraca ({profileBias:P0})" : $"Direita mais fraca ({-profileBias:P0})"))
                        : "Viés lateral em calibração";
                    rows.Add($"Adaptação espacial    /    {cellStr}   •   {biasStr}");
                }
                CheckInReport checkInRep = CheckInAnalyzer.Analyze(_profile, DateTime.Now);
                if (checkInRep.standout != null)
                {
                    rows.Add($"Check-in (±14d)    /    {checkInRep.standout.summaryPt}");
                }
                else if (checkInRep.checkedInDays > 0)
                {
                    rows.Add($"Check-in (±14d)    /    {checkInRep.checkedInDays} {(checkInRep.checkedInDays == 1 ? "dia registrado" : "dias registrados")} (mínimo de 4 dias distintos para comparar com sua média)");
                }
                FillReading(_matchesText, new[] {
                    AdaptiveCoach.MatchSummary(_profile.matchLogs,GameAxis.Valorant),
                    AdaptiveCoach.MatchSummary(_profile.matchLogs,GameAxis.Overwatch) });
                int minutes = _profile.settings.useCustomDuration ? _profile.settings.customDurationMinutes : _profile.settings.sessionDurationMinutes;
                if (_profile.settings.allowSensVariability || val.Exists(x => x.previousVaried) || ow.Exists(x=>x.previousVaried))
                {
                    rows.Add($"\nSENSIBILIDADE     /     mudança entre aberturas após treinos de {minutes} min");
                    rows.Add($"Flick    {AdaptiveCoach.VariationComparison(val,minutes)}");
                    rows.Add($"Tracking    {AdaptiveCoach.VariationComparison(ow,minutes)}");
                }
                FillReading(_kinematicsListText, rows);
            }
        }

        private static void ProgressEnabled(Button button, bool enabled)
        {
            button.interactable = enabled;
            button.GetComponent<MineralControl>().Render();
        }

        private static ChartRenderer NewPlot(Transform parent, string name, Rect bounds)
        {
            var box = Menu.Box(parent, name, bounds);
            var center = box.localPosition + (Vector3)box.rect.center;
            box.pivot = new Vector2(.5f, .5f);
            box.localPosition = center;
            var chart = box.gameObject.AddComponent<ChartRenderer>();
            chart.raycastTarget = false;
            return chart;
        }

        private void BuildOpeningView(Transform page)
        {
            Menu.Label(page, new Rect(40, 20, 760, 44), "Calibração diária", M.Type.Section, M.Ink);
            _windowText = Menu.Label(page, new Rect(40, 64, 908, 32), "", M.Type.Body, M.Quiet);
            string[] names = { "Gráfico", "Valores", "Retenção" };
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                _views[i] = Menu.Action(page, new Rect(972 + i * 200, 28, 188, 64), names[i], M.ActionKind.Choice);
                _views[i].onClick.AddListener(() => ShowOpeningView(index));
                _sheets[i] = Menu.Box(page, names[i], new Rect(0, 120, 1600, 648));
            }
            Menu.Paint(Menu.Box(page, "Divider", new Rect(40, 116, 1520, 2)), M.Divider);
            var graph = _graphContent = Menu.Box(_sheets[0], "Measures", new Rect(0, 0, 1600, 648));
            _historyPlot = NewPlot(graph, "RetentionChart", new Rect(424, 44, 1104, 480));
            string[] titles = { "Primeiro clique", "Tempo em contato", "Acertos por segundo" };
            for (int b = 0; b < 3; b++)
            {
                int y = 44 + b * 184;
                var tint = ChartRenderer.BandColor(b);
                Menu.Label(graph, new Rect(40, y - 12, 264, 36), titles[b], M.Type.Body, M.Ink, strong: true);
                _latest[b] = Menu.Label(graph, new Rect(40, y + 24, 276, 56), "", M.Type.Number, tint);
                _counts[b] = Menu.Label(graph, new Rect(40, y + 84, 272, 36), "", M.Type.Body, M.Quiet);
                var scale = Menu.Label(graph, new Rect(304, y - 16, 92, 32), "100%", M.Type.Body, M.Quiet, TextAnchor.MiddleRight);
                if (b == 2) _rateScale = scale;
                Menu.Label(graph, new Rect(320, y + 96, 76, 32), b == 2 ? "0" : "0%", M.Type.Body, M.Quiet, TextAnchor.MiddleRight);
                if (b < 2) Menu.Paint(Menu.Box(graph, "Divider", new Rect(40, y + 148, 1520, 1)), M.Divider);
            }
            _emptyChart = Menu.Label(_sheets[0], new Rect(40, 44, 1520, 476),
                "Sem observações de calibração diária.\nO gráfico aparecerá após o primeiro registro.",
                M.Type.Section, M.Quiet, TextAnchor.MiddleCenter);
            _openingNote = Menu.Label(graph, new Rect(40, 588, 1520, 40), "", M.Type.Body, M.Quiet);
            var table = _sheets[1];
            string[] headings = { "Abertura", "Tarefa", "1º clique", "Contato", "Acertos/s", "Observações", "Duração", "Foco" };
            int[] x = { 40, 232, 424, 616, 800, 984, 1192, 1376, 1584 };
            for (int i = 0; i < headings.Length; i++)
            {
                int width = x[i + 1] - x[i] - 12;
                Menu.Label(table, new Rect(x[i], 12, width, 48), headings[i], M.Type.Body, M.Quiet, strong: true);
                for (int row = 0; row < 6; row++)
                    _cells[row, i] = Menu.Label(table, new Rect(x[i], 64 + row * 72, width, 72), "",
                        M.Type.Body, i == 0 ? M.Action : M.Ink);
            }
            for (int row = 0; row <= 6; row++)
                Menu.Paint(Menu.Box(table, "Divider", new Rect(40, 64 + row * 72, 1520, 1)), M.Divider);
            _tableNote = Menu.Label(table, new Rect(40, 504, 1000, 132), "", M.Type.Body, M.Quiet);
            _valuesPrev = Menu.Action(table, new Rect(1056, 536, 168, 64), "Anterior");
            _valuesNext = Menu.Action(table, new Rect(1392, 536, 168, 64), "Próxima");
            _valuesPrev.onClick.AddListener(() => PageValues(-1));
            _valuesNext.onClick.AddListener(() => PageValues(1));
            _tablePage = Menu.Label(table, new Rect(1224, 536, 168, 64), "", M.Type.Body, M.Ink, TextAnchor.MiddleCenter);

            var viewport = Menu.Box(_sheets[2], "Report", new Rect(40, 24, 1520, 588));
            Menu.Paint(viewport, M.Surface, M.Face, true);
            viewport.gameObject.AddComponent<RectMask2D>();
            _reportScroll = viewport.gameObject.AddComponent<ScrollRect>();
            _reportScroll.horizontal = false;
            _reportScroll.movementType = ScrollRect.MovementType.Clamped;
            _reportScroll.scrollSensitivity = 52;
            _report = Menu.Label(viewport, new Rect(0, 0, 1504, 588), "", M.Type.Body, M.Ink, TextAnchor.UpperLeft);
            _report.horizontalOverflow = HorizontalWrapMode.Wrap;
            _reportScroll.content = _report.rectTransform;
        }

        private void ShowOpeningView(int index)
        {
            for (int i = 0; i < 3; i++)
            {
                _sheets[i].gameObject.SetActive(i == index);
                _views[i].GetComponent<MineralControl>().SelectChoice(i == index);
            }
            if (index == 2)
            {
                _report.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(588, _report.preferredHeight + 24));
                _reportScroll.verticalNormalizedPosition = 1;
            }
        }

        private void PageValues(int delta)
        {
            int pages = Mathf.Max(1, (_valueRows.Count + 5) / 6);
            _valuesPage = Mathf.Clamp(_valuesPage + delta, 0, pages - 1);
            ProgressEnabled(_valuesPrev, _valuesPage > 0);
            ProgressEnabled(_valuesNext, _valuesPage + 1 < pages);
            _tablePage.text = (_valuesPage + 1) + " / " + pages;
            for (int row = 0; row < 6; row++)
            {
                int index = 6 * _valuesPage + row;
                for (int i = 0; i < 8; i++)
                    _cells[row, i].text = index < _valueRows.Count ? _valueRows[index][i] : "";
            }
        }

        private static string DisplayValue(float v, int band)
        {
            if (!OpeningWindow.Valid(v)) return "Inválido";
            return (band == 2 ? v.ToString(v >= 10000 ? "0.##E+0" : "0.00") : (100 * v).ToString("0.0") + "%").Replace('.', ',');
        }

        private void PopulateOpenings(List<RetentionProbeRecord> flick, List<RetentionProbeRecord> tracking)
        {
            var data = new OpeningWindow(flick, tracking);
            _historyPlot.History(data);
            bool empty = data.observed == 0;
            var cols = data.columns;
            _windowText.text = empty ? "Histórico de aberturas" :
                $"Aberturas {cols[0].first} a {cols[cols.Count - 1].last}    /    Janela de até 30 aberturas com dados";
            _emptyChart.gameObject.SetActive(empty);
            _graphContent.gameObject.SetActive(!empty);
            ProgressEnabled(_views[1], !empty);
            for (int b = 0; b < 3; b++)
            {
                string task = b == 1 ? "Tracking" : "Flick";
                _latest[b].text = data.n[b] > 0 ? DisplayValue(data.last[b], b) + (b == 2 ? " ac/s" : "") : "—";
                _counts[b].text = $"{task}    /    n = {data.n[b]}";
            }
            _rateScale.text = data.ceiling.ToString(data.ceiling > 9999 ? "0.#E+0" : "0") + " ac/s";
            _openingNote.text = "Último valor de cada medida    /    n = registros válidos    /    × sem observação válida    /    Cada lacuna ocupa uma coluna.";
            _valueRows.Clear();
            float previousRight = -200;
            for (int i = 0; i < _axisNames.Length; i++)
            {
                if (i >= cols.Count)
                {
                    if (_axisNames[i] != null) _axisNames[i].gameObject.SetActive(false);
                    continue;
                }
                var col = cols[i];
                float px = 424 + 1104 * data.X(i);
                string label = col.first != col.last ? "…" : col.Name;
                float half = Mathf.Max(16, 6 * label.Length);
                bool visible = i == cols.Count - 1 || (px - half > previousRight && (i == 0 || px + half < 1520 - 6 * cols[cols.Count - 1].Name.Length));
                if (_axisNames[i] == null)
                    _axisNames[i] = Menu.Label(_graphContent, new Rect(0, 544, 136, 36), "", M.Type.Body, M.Quiet, TextAnchor.MiddleCenter);
                var axis = _axisNames[i];
                axis.gameObject.SetActive(visible);
                axis.text = label;
                axis.rectTransform.anchoredPosition = new Vector2(px - 68, -544);
                if (visible) previousRight = px + half + 4;
                for (int b = 0; b < 2; b++)
                {
                    var rows = col.Records(b);
                    string task = b == 0 ? "Flick" : "Tracking";
                    if (rows.Count == 0)
                    {
                        _valueRows.Add(new[] { col.Name, task, "Sem observação", "", "", "", "", "" });
                        continue;
                    }
                    foreach (var row in rows)
                    {
                        string focus = row.focus == TrainingFocus.Mixed ? "Misto" : row.focus.ToString();
                        string duration = OpeningWindow.Valid(row.activeSeconds) && row.activeSeconds > 0 ? row.activeSeconds.ToString("0.#").Replace('.', ',') + " s" : "—";
                        string V(int k) => DisplayValue(OpeningWindow.Value(row, k), k);
                        _valueRows.Add(new[] { col.Name, task, b == 0 ? V(0) : "—", b == 1 ? V(1) : "—", b == 0 ? V(2) : "—",
                            row.observations > 0 ? row.observations.ToString() : "—", duration, focus });
                    }
                }
            }
            _tableNote.text = $"Calibração diária    /    {data.outside} registros fora da janela    /    {data.invalid} com dados inválidos\n"
                + "Observações e tempo ativo vêm do registro. Os percentuais são os da tarefa.\n"
                + "O traço indica medida não aplicável ou ausente. Uma abertura pode ocorrer no mesmo dia que outra.";
            _valuesPage = 0;
            PageValues(0);
            bool continuous = !data.sparse && data.invalid == 0;
            if (continuous && data.outside > 0)
            {
                bool Complete(List<RetentionProbeRecord> rows)
                {
                    for (int i = 1; i < rows.Count; i++)
                        if ((long)rows[i].sessionIndex - rows[i - 1].sessionIndex != 1) return false;
                    return true;
                }
                continuous = Complete(flick) && Complete(tracking);
            }
            string details = empty ? "Aguardando a primeira calibração diária." : !continuous
                ? "Há lacunas, repetições ou dados inválidos. Consulte os registros por abertura em Valores."
                : $"Flick    /    {AdaptiveCoach.Trend(flick)}\nTracking    /    {AdaptiveCoach.Trend(tracking)}\n\n"
                  + $"Flick (acertos/s)    {AdaptiveCoach.DelayedComparison(flick, false)}\nTracking    {AdaptiveCoach.DelayedComparison(tracking, true)}\n\n"
                  + $"Estabilidade de Flick    {ProbeRetentionAnalyzer.FormatSummaryPt(flick, false)}\n"
                  + $"Estabilidade de Tracking    {ProbeRetentionAnalyzer.FormatSummaryPt(tracking, true)}";
            _report.text = "RETENÇÃO    /    Histórico completo    /    Início anterior, fim anterior e nova abertura\n\n" + details
                + "\n\nCONTEXTO    /    Último teste completo por tarefa\n\n"
                + $"Cobertura    {AdaptiveCoach.ContextSummary(_profile, SkillId.VAL_REVEAL)}\n"
                + $"Retomada    {AdaptiveCoach.ContextSummary(_profile, SkillId.OW_REACQUIRE)}";
            ShowOpeningView(0);
        }

        private void BuildReplayView(Transform page)
        {
            _replayTitle = Menu.Label(page, new Rect(40, 20, 1088, 52), "", M.Type.Section, M.Ink);
            _traceNote = Menu.Label(page, new Rect(40, 72, 1088, 36), "", M.Type.Body, M.Quiet);
            _mode = Menu.Action(page, new Rect(1184, 28, 376, 68), "Ver todos os traços", M.ActionKind.Choice);
            _mode.onClick.AddListener(() =>
            {
                _replayFocusMode = !_replayFocusMode;
                RenderCurrentMistakeView();
            });
            var field = Menu.Box(page, "Plot", new Rect(40, 128, 1120, 448));
            Menu.Paint(field, M.Ground, M.Face);
            _trajectory = NewPlot(field, "FlickReplayChart", new Rect(0, 0, 1120, 448));
            _replayIdealDot = ReplayDot("ReplayIdealDot", M.Warning, 22, false);
            _replayActualDot = ReplayDot("ReplayActualDot", M.Action, 16, true);
            Menu.Label(page, new Rect(1192, 128, 372, 40), "Como ler o traço", M.Type.Section, M.Ink);
            Menu.Label(page, new Rect(1192, 192, 368, 36), "Linha contínua · seu flick", M.Type.Body, M.Action, strong: true);
            Menu.Label(page, new Rect(1192, 236, 368, 36), "Tracejado · modelo matemático", M.Type.Body, M.Warning, strong: true);
            Menu.Label(page, new Rect(1192, 272, 368, 56), "Referência de mínimo jerk.\nA fase não mede o tempo real.", M.Type.Body, M.Quiet);
            _stopLabel = Menu.Label(page, new Rect(1192, 344, 368, 36), "", M.Type.Body, M.Ink);
            Menu.Label(page, new Rect(1192, 392, 368, 36), "Quadrado · origem", M.Type.Body, M.Quiet);
            Menu.Label(page, new Rect(1192, 436, 368, 36), "Anel · alvo esquemático", M.Type.Body, M.Warning);
            Menu.Label(page, new Rect(1192, 484, 368, 92),
                "O raio é ilustrativo. A escala é igual\nem X e Y e se ajusta para mostrar\no percurso inteiro.", M.Type.Body, M.Quiet);
            var line = Menu.Box(page, "Phase", new Rect(40, 596, 1120, 4));
            Menu.Paint(line, M.Divider);
            _phaseFill = Menu.Box(line, "Played", new Rect(0, 0, 1120, 4));
            Menu.Paint(_phaseFill, M.Action);
            _previous = Menu.Action(page, new Rect(40, 620, 176, 64), "Anterior");
            _next = Menu.Action(page, new Rect(228, 620, 176, 64), "Próximo");
            _play = Menu.Action(page, new Rect(428, 620, 216, 64), "Pausar", M.ActionKind.Primary);
            _phaseLabel = Menu.Label(page, new Rect(664, 620, 496, 64), "", M.Type.Body, M.Ink, TextAnchor.MiddleRight);
            _previous.onClick.AddListener(() => StepMistakeTrace(-1));
            _next.onClick.AddListener(() => StepMistakeTrace(1));
            _play.onClick.AddListener(() =>
            {
                _replayPlaying = !_replayPlaying;
                _play.GetComponent<MineralControl>().caption.text = _replayPlaying ? "Pausar" : "Reproduzir";
            });
            _diagnosis = Menu.Label(page, new Rect(40, 692, 1520, 68), "", M.Type.Body, M.Ink);
            _diagnosis.horizontalOverflow = HorizontalWrapMode.Wrap;
        }

        private RectTransform ReplayDot(string name, Color color, int size, bool round)
        {
            var dot = Menu.Box(_trajectory.transform, name, new Rect(0, 0, size, size));
            dot.anchorMin = dot.anchorMax = dot.pivot = new Vector2(.5f, .5f);
            Menu.Paint(dot, color, round ? UIStyleKit.PillSprite : null);
            if (!round) dot.localEulerAngles = new Vector3(0, 0, 45);
            return dot;
        }

        private void PopulateReplay()
        {
            _validTraces.Clear();
            _excludedTraces = 0;
            if (_profile.recentFlickTraces != null)
            {
                foreach (var trace in _profile.recentFlickTraces)
                    if (ChartRenderer.Usable(trace)) _validTraces.Add(trace);
                    else _excludedTraces++;
            }
            _rankedTraceIndices.Clear();
            if (_validTraces.Count > 0)
                _rankedTraceIndices.AddRange(MistakeReplayEngine.RankWorstTraces(_validTraces));
            _rankedCursor = 0;
            _replayPhase = .65f;
            RenderCurrentMistakeView();
        }

        private void StepMistakeTrace(int delta)
        {
            int count = _rankedTraceIndices.Count;
            if (count < 2 || !_replayFocusMode) return;
            _rankedCursor = (_rankedCursor + delta + count) % count;
            _replayPhase = 0;
            RenderCurrentMistakeView();
        }

        private void RenderCurrentMistakeView()
        {
            int count = _rankedTraceIndices.Count;
            bool focused = _replayFocusMode && count > 0;
            int index = focused ? _rankedTraceIndices[_rankedCursor] : -1;
            bool empty = _validTraces.Count == 0;
            _trajectory.Replay(_validTraces, index);
            _replayTitle.text = empty ? "Sem trajetórias" : focused ? $"Erro {_rankedCursor + 1} de {count}" : $"Visão geral    /    {_validTraces.Count} traços";
            _traceNote.text = (empty ? "Faça um bloco de flicks para registrar trajetórias." :
                focused ? "Reprodução normalizada" : "Trajetórias sobrepostas por origem e alvo")
                + (_excludedTraces > 0 ? $"    /    {_excludedTraces} registros inválidos excluídos" : "");
            ProgressEnabled(_mode, count > 0);
            var mode = _mode.GetComponent<MineralControl>();
            mode.caption.text = focused || empty ? "Ver todos os traços" : "Ver um erro";
            mode.SelectChoice(!focused && !empty);
            ProgressEnabled(_previous, focused && count > 1);
            ProgressEnabled(_next, focused && count > 1);
            ProgressEnabled(_play, focused);
            _replayIdealDot.gameObject.SetActive(focused);
            _replayActualDot.gameObject.SetActive(focused);
            _phaseFill.gameObject.SetActive(focused);
            _stopLabel.text = "Losango claro · parada primária";
            _shownPhase = -1;
            if (!focused)
            {
                _phaseLabel.text = empty ? "" : "Visão estática";
                _diagnosis.text = empty ? "" : "Selecione um erro para acompanhar a fase do movimento.";
                return;
            }
            var tr = _validTraces[index];
            if (tr.stopPointIndex < 0 || tr.stopPointIndex >= tr.xs.Count)
                _stopLabel.text = "Parada não registrada";
            float peakY = 0;
            foreach (float y in tr.ys)
                if (Mathf.Abs(y) > Mathf.Abs(peakY)) peakY = y;
            _replayFocusBowY = Mathf.Sign(peakY) * Mathf.Min(.035f, Mathf.Abs(peakY) * .18f);
            // The engine's trailing coaching text refers to the old green “human” curve.
            string diagnosis = MistakeReplayEngine.DiagnoseMistakePt(tr);
            int end = diagnosis.IndexOf('—');
            _diagnosis.text = (end < 0 ? diagnosis : diagnosis.Substring(0, end).TrimEnd())
                .Replace("Overshoot", "Além do alvo").Replace("Undershoot", "Antes do alvo").Replace('.', ',');
            PositionReplayDots(tr, Mathf.Clamp01(_replayPhase));
        }

        private void PositionReplayDots(FlickTraceRecord tr, float u01)
        {
            MistakeReplayEngine.SampleTraceAt(tr, u01, out float ax, out float ay);
            MistakeReplayEngine.SampleHumanCorrectedAt(u01, _replayFocusBowY, out float ix, out float iy);
            _replayActualDot.anchoredPosition = _trajectory.map.Point(ax, ay);
            _replayIdealDot.anchoredPosition = _trajectory.map.Point(ix, iy);
            _phaseFill.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 1120 * u01);
            int phase = Mathf.FloorToInt(100 * u01);
            if (phase == _shownPhase) return;
            _shownPhase = phase;
            _phaseLabel.text = $"Fase do movimento    {phase}%";
        }

        private void Update()
        {
            RefreshVisibleDisplay();
            if (_progressPanel != null && _progressPanel.activeSelf &&
                _tabPages[1] != null && _tabPages[1].activeSelf &&
                _replayPlaying && _replayFocusMode && _rankedTraceIndices.Count > 0)
            {
                _replayPhase += Time.unscaledDeltaTime * .42f;
                if (_replayPhase > 1.30f) _replayPhase = 0;
                PositionReplayDots(_validTraces[_rankedTraceIndices[_rankedCursor]], Mathf.Clamp01(_replayPhase));
            }
        }

        private void BuildTelemetryOverlay(Transform root)
        {
            _telemetryPill = CreateCard("TelemetryPill", root, new Color(0.035f, 0.055f, 0.090f, 0.86f),
                new Vector2(0.768f, 0.946f), new Vector2(0.990f, 0.990f), pill: true, borderAlpha: 0.28f);
            var img = _telemetryPill.GetComponent<Image>();
            if (img != null) img.raycastTarget = false;
            _telemetryText = CreateText("TelemetryTxt", _telemetryPill.transform, "", 12, FontStyle.Bold, AccentCyan,
                new Vector2(0.03f, 0f), new Vector2(0.97f, 1f), TextAnchor.MiddleCenter);
            _telemetryPill.SetActive(false);
        }

        public void UpdateTelemetryOverlay(bool visible, TelemetrySnapshot snap, bool hwRawActive)
        {
            if (_telemetryPill == null) return;
            if (_telemetryPill.activeSelf != visible)
                _telemetryPill.SetActive(visible);
            if (!visible || _telemetryText == null) return;

            string pollStr = snap.mousePollingHz >= 40f
                ? $"{snap.mousePollingHz:0} Hz" + (hwRawActive ? " Raw" : "")
                : (hwRawActive ? "Raw (mova)" : "Fallback");
            _telemetryText.color = snap.relativeStutters >= 3 ? AccentAmber : AccentCyan;
            _telemetryText.text = $"F3  |  {snap.avgFps:0} FPS  •  1% Low {snap.onePercentLowFps:0}  •  Stut {snap.relativeStutters}  •  {pollStr}";
        }


        // ==================== PRIMITIVE UI HELPERS ====================

        private GameObject CreatePanel(string name, Transform parent, Color col)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            if (col.a > 0.001f)
            {
                var img = go.AddComponent<Image>();
                img.color = col;
            }
            return go;
        }

        private GameObject CreateCard(string name, Transform parent, Color col, Vector2 anchorMin, Vector2 anchorMax,
            bool rounded = true, bool pill = false, float borderAlpha = 0.18f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            var img = go.AddComponent<Image>();
            img.color = col;
            if (rounded || pill)
                UIStyleKit.ApplyRoundedStyle(img, pill);
            if ((rounded || pill) && borderAlpha > 0.01f)
            {
                Color b = BorderSubtle;
                b.a = borderAlpha;
                UIStyleKit.AddBorderOverlay(go.transform, b, pill);
            }
            return go;
        }

        private void ApplyDisplayFont(Text txt)
        {
            if (txt == null) return;
            txt.font = _displayFont;
            txt.fontStyle = UIStyleKit.HasCustomDisplayFont ? FontStyle.Normal : FontStyle.Bold;
        }

        private Text CreateText(string name, Transform parent, string text, int fontSize, FontStyle style, Color col, Vector2 anchorMin, Vector2 anchorMax, TextAnchor align)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            var txt = go.AddComponent<Text>();
            bool wantBold = style == FontStyle.Bold && _semiBoldFont != null;
            txt.font = wantBold ? _semiBoldFont : _font;
            txt.text = text;
            txt.fontSize = fontSize;
            bool hasCustom = wantBold ? UIStyleKit.HasCustomSemiBoldFont : UIStyleKit.HasCustomBodyFont;
            txt.fontStyle = hasCustom ? FontStyle.Normal : style;
            txt.color = col;
            txt.alignment = align;
            txt.raycastTarget = false;
            return txt;
        }

        private Button CreateButton(string name, Transform parent, string label, Color bgCol, Color txtCol, int fontSize, Vector2 anchorMin, Vector2 anchorMax, bool pill = false)
        {
            var go = CreateCard(name, parent, bgCol, anchorMin, anchorMax, rounded: true, pill: pill, borderAlpha: 0.24f);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = go.GetComponent<Image>();
            btn.targetGraphic.color = Color.white;
            var colors = btn.colors;
            colors.normalColor = bgCol;
            colors.selectedColor = bgCol;
            colors.highlightedColor = Color.Lerp(bgCol, Color.white, 0.14f);
            colors.pressedColor = Color.Lerp(bgCol, Color.black, 0.22f);
            btn.colors = colors;
            CreateText("Label", go.transform, label, fontSize, FontStyle.Bold, txtCol, Vector2.zero, Vector2.one, TextAnchor.MiddleCenter);
            return btn;
        }

        private InputField CreateInputField(string name, Transform parent, string defaultText, Vector2 anchorMin, Vector2 anchorMax)
        {
            var go = CreateCard(name, parent, PanelSoft, anchorMin, anchorMax, rounded: true, pill: false, borderAlpha: 0.30f);
            var txt = CreateText("Text", go.transform, defaultText, 18, FontStyle.Bold, TextPrimary, new Vector2(0.08f, 0.1f), new Vector2(0.92f, 0.9f), TextAnchor.MiddleCenter);
            txt.raycastTarget = true;
            var inp = go.AddComponent<InputField>();
            inp.textComponent = txt;
            inp.text = defaultText;
            return inp;
        }

        private Toggle CreateToggle(string name, Transform parent, string label, Vector2 anchorMin, Vector2 anchorMax)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            go.AddComponent<Image>().color = Color.clear;
            var bg = CreateCard("Box", go.transform, new Color(0.18f, 0.24f, 0.32f), new Vector2(0f, 0.22f), new Vector2(0.06f, 0.78f), rounded: true, borderAlpha: 0.32f);
            var check = CreateCard("Check", bg.transform, AccentCyan, new Vector2(0.22f, 0.22f), new Vector2(0.78f, 0.78f), rounded: true, borderAlpha: 0f);
            CreateText("Label", go.transform, label, 16, FontStyle.Normal, TextPrimary, new Vector2(0.08f, 0f), new Vector2(1f, 1f), TextAnchor.MiddleLeft);

            var tgl = go.AddComponent<Toggle>();
            tgl.targetGraphic = bg.GetComponent<Image>();
            tgl.graphic = check.GetComponent<Image>();
            tgl.isOn = true;
            return tgl;
        }

        private Slider CreateSlider(string name, Transform parent, float min, float max, Vector2 anchorMin, Vector2 anchorMax)
        {
            var go = CreateCard(name, parent, new Color(0.055f, 0.078f, 0.115f, 1f), anchorMin, anchorMax, rounded: false, pill: true, borderAlpha: 0.22f);
            var fillArea = CreatePanel("FillArea", go.transform, Color.clear);
            var fill = CreateCard("Fill", fillArea.transform, AccentCyan, Vector2.zero, Vector2.one, rounded: false, pill: true, borderAlpha: 0f);

            var handleArea = CreatePanel("HandleArea", go.transform, Color.clear);
            var handle = CreateCard("Handle", handleArea.transform, TextPrimary, new Vector2(0f, 0f), new Vector2(0f, 1f), rounded: false, pill: true, borderAlpha: 0.35f);

            var sld = go.AddComponent<Slider>();
            sld.minValue = min;
            sld.maxValue = max;
            sld.fillRect = fill.GetComponent<RectTransform>();
            sld.handleRect = handle.GetComponent<RectTransform>();
            sld.handleRect.sizeDelta = new Vector2(18f, 10f);
            sld.targetGraphic = handle.GetComponent<Image>();
            return sld;
        }
    }
}

// B01: opt-in menu factories. The existing factories are also used during play.
namespace Kinesis.UI
{
    using M = UIStyleKit.Mineral;
    using UnityEngine.EventSystems;

    public partial class AppUI
    {
        public static class Menu
        {
            public static RectTransform Box(Transform parent, string name, Rect bounds)
            {
                var r = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
                r.SetParent(parent, false);
                r.anchorMin = r.anchorMax = r.pivot = Vector2.up;
                r.anchoredPosition = new Vector2(bounds.x, -bounds.y);
                r.sizeDelta = bounds.size;
                return r;
            }

            public static Image Paint(RectTransform r, Color tint, Sprite sprite = null, bool hit = false)
            {
                var image = r.gameObject.AddComponent<Image>();
                image.color = tint;
                image.raycastTarget = hit;
                if (sprite)
                {
                    image.sprite = sprite;
                    image.type = Image.Type.Sliced;
                }
                return image;
            }

            public static Text Label(Transform parent, Rect bounds, string value, M.Type type, Color tint,
                TextAnchor anchor = TextAnchor.MiddleLeft, bool strong = false)
            {
                var text = Box(parent, "Label", bounds).gameObject.AddComponent<Text>();
                text.font = strong || (int)type >= (int)M.Type.Section ? UIStyleKit.SemiBoldFont : UIStyleKit.BodyFont;
                text.fontSize = (int)type;
                text.supportRichText = false;
                text.alignment = anchor;
                text.color = tint;
                text.raycastTarget = false;
                text.text = value;
                return text;
            }

            public static void Digits(Transform parent, Rect bounds, string value, M.Type type, Color tint)
            {
                float cell = bounds.width / value.Length;
                for (int i = 0; i < value.Length; i++)
                    Label(parent, new Rect(bounds.x + i * cell, bounds.y, cell, bounds.height),
                        value[i].ToString(), type, tint, TextAnchor.MiddleCenter, true);
            }

            public static void Row(Transform parent, Rect bounds, string name, string number, string unit)
            {
                var row = Box(parent, "Row", bounds);
                float w = bounds.width, h = bounds.height;
                Paint(Box(row, "Line", new Rect(0, 0, w, 1)), M.Divider);
                Label(row, new Rect(0, 0, w - 184, h), name, M.Type.Body, M.Ink);
                Digits(row, new Rect(w - 72 - 14 * number.Length, 0, number.Length * 14, h), number, M.Type.Body, M.Ink);
                Label(row, new Rect(w - 56, 0, 56, h), unit, M.Type.Body, M.Quiet);
            }

            public static Button Action(Transform parent, Rect bounds, string label,
                M.ActionKind kind = M.ActionKind.Secondary, string icon = null, string disabledReason = null)
            {
                var r = Box(parent, label, bounds);
                var face = Paint(r, M.Surface, M.Face, true);
                var button = r.gameObject.AddComponent<Button>();
                button.interactable = string.IsNullOrEmpty(disabledReason);
                var skin = Skin(button, face, kind);
                bool left = kind == M.ActionKind.Choice;
                float inset = left ? 48 : (icon == null ? 12 : 36);
                skin.caption = Label(r, new Rect(inset, 0, bounds.width - inset - 12, bounds.height),
                    label, M.Type.Body, M.Ink, left ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter, true);
                if (icon != null || left)
                    skin.icon = UIStyleKit.AddButtonIcon(r, left ? "check" : icon, M.Ink, 24, 24 / bounds.width);
                if (!button.interactable)
                    Label(parent, new Rect(bounds.x, bounds.yMax + 4, bounds.width, 28), disabledReason, M.Type.Note, M.Quiet);
                skin.Render();
                return button;
            }

            public static Button[] Choices(Transform parent, Rect bounds, string[] names, int current, Action<int> changed)
            {
                var options = new Button[names.Length];
                float width = (bounds.width + 8) / names.Length - 8;
                for (int i = 0; i < names.Length; i++)
                {
                    int index = i;
                    var b = options[i] = Action(parent, new Rect(bounds.x + i * (width + 8), bounds.y, width, bounds.height),
                        names[i], M.ActionKind.Choice);
                    b.GetComponent<MineralControl>().SelectChoice(i == current);
                    b.onClick.AddListener(() =>
                    {
                        if (index == current) return;
                        options[current].GetComponent<MineralControl>().SelectChoice(false);
                        current = index;
                        b.GetComponent<MineralControl>().SelectChoice(true);
                        changed?.Invoke(index);
                    });
                }
                return options;
            }

            private static MineralControl Skin(Selectable control, Image face, M.ActionKind kind)
            {
                control.transition = Selectable.Transition.None;
                control.targetGraphic = face;
                var skin = control.gameObject.AddComponent<MineralControl>();
                skin.kind = kind;
                skin.control = control;
                var size = face.rectTransform.rect.size;
                skin.edge = Paint(Box(face.transform, "Edge", new Rect(Vector2.zero, size)), M.Edge, M.Outline);
                skin.ring = Paint(Box(face.transform, "Focus", new Rect(-4, -4, size.x + 8, size.y + 8)), M.Focus, M.Outline);
                skin.Render();
                return skin;
            }

            public static InputField Field(Transform parent, Rect bounds, string value, int limit,
                Func<string, string> validate, Text message)
            {
                var r = Box(parent, "Field", bounds);
                var face = Paint(r, M.Surface, M.Face, true);
                var field = r.gameObject.AddComponent<InputField>();
                field.textComponent = Label(r, new Rect(16, 0, bounds.width - 32, bounds.height), "", M.Type.Body, M.Ink);
                field.customCaretColor = true;
                field.caretColor = M.Focus;
                field.caretWidth = 2;
                field.selectionColor = new Color32(115, 224, 204, 72);
                field.characterLimit = limit;
                var skin = Skin(field, face, M.ActionKind.Secondary);
                void Validate(string s)
                {
                    message.text = validate(s);
                    message.color = M.Error;
                    skin.invalid = !string.IsNullOrEmpty(message.text);
                    skin.Render();
                }
                field.SetTextWithoutNotify(value);
                field.onValueChanged.AddListener(Validate);
                Validate(value);
                return field;
            }

            public static Slider Range(Transform parent, Rect bounds, int min, int max, int value, string unit, Text readout)
            {
                var r = Box(parent, "Range", bounds);
                var face = Paint(r, M.Surface, M.Face, true);
                var slider = r.gameObject.AddComponent<Slider>();
                Skin(slider, face, M.ActionKind.Secondary);
                var rail = Box(r, "Rail", new Rect(16, bounds.height / 2 - 2, bounds.width - 32, 4));
                Paint(rail, M.Edge);
                var fill = Box(rail, "Fill", Rect.zero);
                Paint(fill, M.Action);
                var handle = Box(rail, "Handle", new Rect(0, 0, 12, 20));
                handle.pivot = new Vector2(.5f, .5f);
                Paint(handle, M.Ink);
                slider.minValue = min;
                slider.maxValue = max;
                slider.wholeNumbers = true;
                slider.fillRect = fill;
                slider.handleRect = handle;
                slider.SetValueWithoutNotify(value);
                void Show(float v) => readout.text = v.ToString("0", CultureInfo.InvariantCulture) + " " + unit;
                slider.onValueChanged.AddListener(Show);
                Show(slider.value);
                return slider;
            }

            // Mount beside the page, so its CanvasGroup cannot disable the dialog too.
            public static MineralDialog Confirm(RectTransform host, CanvasGroup page, Button origin,
                string title, string detail, string verb, Action accepted)
            {
                var mask = Box(host, "Modal", host.rect);
                mask.anchorMin = Vector2.zero;
                mask.anchorMax = Vector2.one;
                mask.offsetMin = mask.offsetMax = Vector2.zero;
                Paint(mask, new Color32(3, 10, 12, 208), null, true);
                var panel = Box(mask, "Dialog", new Rect(0, 0, 552, 244));
                panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(.5f, .5f);
                Paint(panel, M.Surface, M.Face, true);
                Label(panel, new Rect(32, 24, 488, 44), title, M.Type.Section, M.Ink);
                Label(panel, new Rect(32, 72, 488, 72), detail, M.Type.Body, M.Quiet, TextAnchor.UpperLeft);
                var cancel = Action(panel, new Rect(32, 160, 232, 52), "Cancelar");
                var apply = Action(panel, new Rect(288, 160, 232, 52), verb, M.ActionKind.Destructive);
                var dialog = mask.gameObject.AddComponent<MineralDialog>();
                dialog.Open(page, origin, cancel, apply, accepted);
                return dialog;
            }
        }
    }

    // Keep the underlying page out of mouse and keyboard navigation until this layer closes.
    [DefaultExecutionOrder(-150)]
    public sealed class PreferenceLayer : MonoBehaviour
    {
        private RectTransform page;
        private CanvasGroup below, group;
        private Selectable first, origin, beforeShortcut;
        private Action close;
        private readonly List<Selectable> controls = new List<Selectable>();

        internal void Bind(RectTransform content, Transform previous, Selectable initial, Action dismiss)
        {
            page = content;
            group = page.GetComponent<CanvasGroup>();
            below = previous.GetComponent<CanvasGroup>() ?? previous.gameObject.AddComponent<CanvasGroup>();
            first = initial;
            close = dismiss;
        }

        private void OnEnable()
        {
            if (!page) return;
            Fit();
            var current = EventSystem.current?.currentSelectedGameObject;
            origin = current ? current.GetComponent<Selectable>() : null;
            below.interactable = below.blocksRaycasts = false;
            if (EventSystem.current) first.Select();
        }

        private void OnDisable()
        {
            if (!below) return;
            below.interactable = below.blocksRaycasts = true;
            if (EventSystem.current && origin && origin.isActiveAndEnabled) origin.Select();
        }

        private void OnRectTransformDimensionsChange() { if (page) Fit(); }

        private void Fit()
        {
            var area = ((RectTransform)transform).rect;
            page.localScale = Vector3.one * Mathf.Clamp(Mathf.Min((area.width - 48) / page.rect.width,
                (area.height - 48) / page.rect.height), .01f, 1);
        }

        private void Update()
        {
            if (!group.interactable || !EventSystem.current) return;
            var current = EventSystem.current.currentSelectedGameObject;
            // Alt+Enter belongs to the player. Don't also submit the focused button.
            if ((UnityEngine.Input.GetKey(KeyCode.LeftAlt) || UnityEngine.Input.GetKey(KeyCode.RightAlt)) &&
                (UnityEngine.Input.GetKey(KeyCode.Return) || UnityEngine.Input.GetKey(KeyCode.KeypadEnter)))
            {
                if (current && current.GetComponent<Button>())
                {
                    beforeShortcut = current.GetComponent<Selectable>();
                    EventSystem.current.SetSelectedGameObject(null);
                }
                return;
            }
            if (beforeShortcut)
            {
                if (!current && beforeShortcut.isActiveAndEnabled) beforeShortcut.Select();
                beforeShortcut = null;
            }
            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape))
            {
                if (!current || !(current.GetComponent<InputField>() is InputField field && field.isFocused))
                    close();
                return;
            }
            if (!UnityEngine.Input.GetKeyDown(KeyCode.Tab)) return;
            page.GetComponentsInChildren(false, controls);
            int dir = UnityEngine.Input.GetKey(KeyCode.LeftShift) || UnityEngine.Input.GetKey(KeyCode.RightShift) ? -1 : 1;
            int i = current ? controls.IndexOf(current.GetComponent<Selectable>()) : -1;
            if (i < 0 && dir < 0) i = 0;
            for (int j = 0; j < controls.Count; j++)
            {
                i = (i + dir + controls.Count) % controls.Count;
                if (!controls[i].IsInteractable() || controls[i].navigation.mode == Navigation.Mode.None) continue;
                controls[i].Select();
                break;
            }
        }
    }

    public sealed class DebriefLayout : MonoBehaviour
    {
        private RectTransform page;

        internal void Bind(RectTransform summary)
        {
            page = summary;
            OnRectTransformDimensionsChange();
        }

        private void OnRectTransformDimensionsChange()
        {
            if (!page) return;
            var area = ((RectTransform)transform).rect;
            page.localScale = Vector3.one * Mathf.Min(area.width / 1376, area.height / 1080);
        }
    }

    public sealed class MineralControl : MonoBehaviour, ISelectHandler, IDeselectHandler,
        IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        internal Selectable control;
        internal M.ActionKind kind;
        internal Image edge, ring;
        internal Text caption;
        internal RawImage icon;
        internal bool invalid;
        private bool hover, down, focused, chosen;

        public void SelectChoice(bool active) { chosen = active; Render(); }
        public void OnSelect(BaseEventData e) { focused = true; Render(); }
        public void OnDeselect(BaseEventData e) { focused = false; Render(); }
        public void OnPointerEnter(PointerEventData e) { hover = true; Render(); }
        public void OnPointerExit(PointerEventData e) { hover = false; Render(); }
        public void OnPointerDown(PointerEventData e) { if (e.button == PointerEventData.InputButton.Left) down = true; Render(); }
        public void OnPointerUp(PointerEventData e) { down = false; Render(); }

        public void Render()
        {
            bool enabledHere = control.interactable;
            bool primary = kind == M.ActionKind.Primary;
            bool danger = kind == M.ActionKind.Destructive;
            Color ink = !enabledHere ? M.Quiet : primary ? M.Ground : danger ? M.Danger : chosen ? M.Action : M.Ink;
            control.targetGraphic.color = !enabledHere ? M.Surface :
                primary ? (down ? new Color32(93, 199, 181, 255) : hover ? M.Focus : M.Action) :
                down ? M.Pressed : hover ? M.Hover : chosen ? M.Selection : M.Surface;
            edge.color = !enabledHere ? M.Divider : invalid ? M.Error : danger ? M.Danger :
                primary || chosen ? M.Action : hover ? M.Focus : M.Edge;
            ring.enabled = focused && enabledHere;
            if (caption) caption.color = ink;
            if (icon)
            {
                icon.enabled = kind != M.ActionKind.Choice || chosen;
                icon.color = ink;
            }
        }
    }

    public sealed class MineralDialog : MonoBehaviour
    {
        private CanvasGroup page;
        private Button origin, cancel, apply;
        private bool wasInteractive, wasBlocking, closed;
        private Action accepted;

        internal void Open(CanvasGroup group, Button source, Button back, Button confirm, Action callback)
        {
            page = group;
            origin = source;
            cancel = back;
            apply = confirm;
            accepted = callback;
            wasInteractive = page.interactable;
            wasBlocking = page.blocksRaycasts;
            page.interactable = page.blocksRaycasts = false;
            cancel.onClick.AddListener(() => Close(false));
            apply.onClick.AddListener(() => Close(true));
            cancel.Select();
        }

        private void LateUpdate()
        {
            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape)) { Close(false); return; }
            var active = EventSystem.current.currentSelectedGameObject;
            if (UnityEngine.Input.GetKeyDown(KeyCode.Tab)) (active == cancel.gameObject ? apply : cancel).Select();
            else if (active != cancel.gameObject && active != apply.gameObject) cancel.Select();
        }

        public void Close(bool commit)
        {
            if (closed) return;
            closed = true;
            gameObject.SetActive(false);
            Destroy(gameObject);
            if (commit) accepted?.Invoke();
        }

        private void OnDisable()
        {
            if (!page) return;
            page.interactable = wasInteractive;
            page.blocksRaycasts = wasBlocking;
            if (origin && origin.isActiveAndEnabled && EventSystem.current) origin.Select();
        }
    }
}

