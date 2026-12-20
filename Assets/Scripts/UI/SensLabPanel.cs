using System;
using System.Globalization;
using System.Text;
using Kinesis.Core;
using UnityEngine;
using UnityEngine.UI;
using M = Kinesis.UI.UIStyleKit.Mineral;

namespace Kinesis.UI
{
    public partial class AppUI
    {
        public event Action<float, float> OnStartBlindCompareClicked;
        public event Action OnStartBlindFinderClicked;
        public event Action OnContinueBlindRoundClicked;
        public event Action<float> OnApplyLabSensitivityClicked;
        public event Action<float> OnDpiSweepToggled;
        public event Action OnSensLabClosed, OnDpiTabOpened;
        public event Action OnDpiResetClicked;
        public event Action<float> OnApplyCalibratedDpiClicked;

        private GameObject _sensLabOverlay;
        private Text _sensLabHeaderMeta;
        private readonly Button[] _labTabBtns = new Button[3];
        private readonly GameObject[] _labTabPages = new GameObject[3];

        // Tab 0: SensAdvisor (H1-H5) + Quantized Converter
        private Text _advisorHeadlineText;
        private Text _advisorDetailText;
        private Text _advisorHypothesesText;
        private Button _advisorApplyBtn;
        private Text _advisorApplyBtnLabel;
        private float _advisorRecommendedOwSens;

        // Tab 1: Blind ABBA/BAAB Compare & Finder
        private InputField _blindSensAInput;
        private InputField _blindSensBInput;
        private Text _blindPreviewText;
        private Text _blindResultText;
        private Button _blindNextRoundBtn;
        private Button _blindApplyWinnerBtn;
        private Text _blindApplyWinnerLabel;
        private float _blindRecommendedOwSens;

        // Tab 2: True Mousepad DPI Calibrator
        private InputField _dpiDistanceInput;
        private InputField _dpiManualInput;
        private Text _dpiRawStatusText;
        private Text _dpiLiveReadoutText;
        private Text _dpiSweepFeedbackText;
        private Button _dpiToggleBtn;
        private Text _dpiToggleBtnLabel;
        private Button _dpiSaveBtn;
        private float _lastCalibratedDpi;

        private static RectTransform LabCard(Transform parent, string id, Rect bounds)
        {
            var card = Menu.Box(parent, id, bounds);
            Menu.Paint(card, M.Surface, M.Face, true);
            return card;
        }

        private static Button LabButton(Transform parent, string id, Rect bounds, string text,
            M.ActionKind kind = M.ActionKind.Secondary)
        {
            var button = Menu.Action(parent, bounds, text, kind);
            button.name = id;
            return button;
        }

        private static InputField LabField(Transform parent, string id, Rect bounds, string value,
            Func<string, bool> valid, string error)
        {
            var hint = Menu.Label(parent, new Rect(bounds.x, bounds.yMax, bounds.width, 28), "", M.Type.Note, M.Error);
            var field = Menu.Field(parent, bounds, value, 0, s => valid(s) ? "" : error, hint);
            field.name = id;
            return field;
        }

        private void BuildSensLabDrawer(Transform homeRoot)
        {
            _sensLabOverlay = CreatePanel("SensLabShade", homeRoot, M.Ground);
            var page = Menu.Box(_sensLabOverlay.transform, "SensLabDrawer", new Rect(0, 0, 1600, 960));
            page.anchorMin = page.anchorMax = page.pivot = new Vector2(.5f, .5f);
            page.anchoredPosition = Vector2.zero;
            _sensLabOverlay.AddComponent<ProgressLayout>().Bind(page);
            Menu.Label(page, new Rect(0, 0, 1300, 72), "Laboratório de sensibilidade", M.Type.Title, M.Ink);
            _sensLabHeaderMeta = Menu.Label(page, new Rect(0, 80, 1552, 40), "", M.Type.Body, M.Action);
            var close = LabButton(page, "CloseSensLab", new Rect(1360, 4, 240, 64), "Fechar");
            close.onClick.AddListener(() =>
            {
                OnSensLabClosed?.Invoke();
                _sensLabOverlay.SetActive(false);
            });

            string[] names = { "Recomendação", "Teste cego", "Calibrar DPI" };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                _labTabBtns[i] = LabButton(page, "LabTab_" + i, new Rect(i*540, 144, 520, 64), names[i], M.ActionKind.Choice);
                _labTabBtns[i].onClick.AddListener(() => SelectSensLabTab(idx));
                _labTabPages[i] = Menu.Box(page, "LabPage_" + i, new Rect(0, 232, 1600, 728)).gameObject;
            }
            BuildAdvisorTab(_labTabPages[0].transform);
            BuildBlindTestTab(_labTabPages[1].transform);
            BuildDpiCalibratorTab(_labTabPages[2].transform);
            SelectSensLabTab(0);
            _sensLabOverlay.SetActive(false);
        }

        private void BuildAdvisorTab(Transform root)
        {
            var banner = LabCard(root, "AdvBanner", new Rect(0, 0, 1600, 192));
            _advisorHeadlineText = Menu.Label(banner, new Rect(32, 16, 1536, 60), "", M.Type.Section, M.Ink);
            _advisorDetailText = Menu.Label(banner, new Rect(32, 80, 1536, 96), "", M.Type.Body, M.Quiet, TextAnchor.UpperLeft);
            var signals = LabCard(root, "AdvSignals", new Rect(0, 216, 1600, 420));
            Menu.Label(signals, new Rect(32, 8, 600, 64), "Sinais considerados", M.Type.Section, M.Ink);
            Menu.Label(signals, new Rect(640, 8, 928, 64), "Mínimo de 5 sessões e 40 flicks    /    Faixa de 20 a 80 cm/360",
                M.Type.Body, M.Quiet, TextAnchor.MiddleRight);
            _advisorHypothesesText = ReadingArea(signals, new Rect(32, 80, 1536, 312), "AdvHyp");
            _advisorApplyBtn = LabButton(root, "ApplyAdvisorSens", new Rect(0, 660, 912, 68), "Aplicar sugestão", M.ActionKind.Primary);
            _advisorApplyBtnLabel = _advisorApplyBtn.GetComponent<MineralControl>().caption;
            _advisorApplyBtn.onClick.AddListener(() =>
            {
                if (_advisorRecommendedOwSens >= 0.15f)
                    OnApplyLabSensitivityClicked?.Invoke(_advisorRecommendedOwSens);
            });
            LabButton(root, "AdvGoBlind", new Rect(936, 660, 664, 68), "Comparar em teste cego")
                .onClick.AddListener(() => SelectSensLabTab(1));
        }

        private void ClearBlindResult()
        {
            _blindRecommendedOwSens = 0;
            _blindNextRoundBtn.gameObject.SetActive(false);
            _blindApplyWinnerBtn.gameObject.SetActive(false);
            FillReading(_blindResultText, new[] { "O resultado aparece após os quatro blocos da rodada. Interromper o teste descarta a rodada em andamento." });
        }

        private void BuildBlindTestTab(Transform root)
        {
            var left = LabCard(root, "CmpCard", new Rect(0, 0, 788, 424));
            Menu.Label(left, new Rect(32, 16, 724, 52), "Comparar dois valores", M.Type.Section, M.Ink);
            Menu.Label(left, new Rect(32, 76, 724, 80),
                "Quatro blocos de 18 s em ordem oculta e equilibrada. Os quatro primeiros flicks de cada bloco ficam fora da análise.",
                M.Type.Body, M.Quiet, TextAnchor.UpperLeft);
            Menu.Label(left, new Rect(32, 164, 92, 60), "A   /   OW", M.Type.Body, M.Ink);
            Menu.Label(left, new Rect(412, 164, 92, 60), "B   /   OW", M.Type.Body, M.Ink);
            bool Positive(string s) => ParseFloatOr(s, 0) > 0;
            _blindSensAInput = LabField(left, "BlindSensA", new Rect(136, 164, 220, 60), "1.45", Positive, "Use um valor positivo");
            _blindSensBInput = LabField(left, "BlindSensB", new Rect(532, 164, 224, 60), "1.80", Positive, "Use um valor positivo");
            _blindPreviewText = Menu.Label(left, new Rect(32, 252, 724, 60), "", M.Type.Body, M.Action);
            var start = LabButton(left, "StartBlindCmp", new Rect(32, 328, 724, 64), "Iniciar comparação    /    72 s", M.ActionKind.Primary);
            void ValidatePair(string _)
            {
                bool ok = Positive(_blindSensAInput.text) && Positive(_blindSensBInput.text);
                ProgressEnabled(start, ok);
                if (ok) UpdateBlindPreviewText();
                else _blindPreviewText.text = "";
            }
            _blindSensAInput.onValueChanged.AddListener(ValidatePair);
            _blindSensBInput.onValueChanged.AddListener(ValidatePair);
            start.onClick.AddListener(() =>
            {
                float a = ParseFloatOr(_blindSensAInput.text, _profile.settings.owSensitivity * 0.90f);
                float b = ParseFloatOr(_blindSensBInput.text, _profile.settings.owSensitivity * 1.12f);
                ClearBlindResult();
                _sensLabOverlay.SetActive(false);
                OnStartBlindCompareClicked?.Invoke(a, b);
            });

            var right = LabCard(root, "FindCard", new Rect(812, 0, 788, 424));
            Menu.Label(right, new Rect(32, 16, 724, 52), "Buscar em três rodadas", M.Type.Section, M.Ink);
            Menu.Label(right, new Rect(32, 76, 724, 80),
                "A busca parte da sensibilidade atual. Cada rodada compara dois valores sem identificar qual está em uso.",
                M.Type.Body, M.Quiet, TextAnchor.UpperLeft);
            string[] rounds = { "Explorar a faixa inicial", "Refinar a faixa com o resultado anterior", "Comparar os valores finais com o teste de Welch" };
            for (int i = 0; i < rounds.Length; i++)
            {
                Menu.Label(right, new Rect(32, 164 + i*44, 56, 40), "0" + (i+1), M.Type.Body, M.Action, strong:true);
                Menu.Label(right, new Rect(96, 164 + i*44, 660, 40), rounds[i], M.Type.Body, M.Ink);
            }
            LabButton(right, "StartBlindFinder", new Rect(32, 328, 724, 64), "Iniciar busca cega").onClick.AddListener(() =>
            {
                ClearBlindResult();
                _sensLabOverlay.SetActive(false);
                OnStartBlindFinderClicked?.Invoke();
            });
            var result = LabCard(root, "BlindResCard", new Rect(0, 448, 1600, 280));
            _blindResultText = ReadingArea(result, new Rect(28, 24, 1544, 148), "BlindResTxt");
            _blindNextRoundBtn = LabButton(result, "BlindNextRound", new Rect(28, 192, 752, 64), "Próxima rodada");
            _blindNextRoundBtn.onClick.AddListener(() =>
            {
                ClearBlindResult();
                _sensLabOverlay.SetActive(false);
                OnContinueBlindRoundClicked?.Invoke();
            });
            _blindApplyWinnerBtn = LabButton(result, "BlindApplyWin", new Rect(804, 192, 768, 64), "Aplicar escolha", M.ActionKind.Primary);
            _blindApplyWinnerLabel = _blindApplyWinnerBtn.GetComponent<MineralControl>().caption;
            _blindApplyWinnerBtn.onClick.AddListener(() =>
            {
                if (_blindRecommendedOwSens >= 0.15f)
                    OnApplyLabSensitivityClicked?.Invoke(_blindRecommendedOwSens);
            });
            ClearBlindResult();
        }

        private void BuildDpiCalibratorTab(Transform root)
        {
            var guide = LabCard(root, "DpiGuide", new Rect(0, 0, 1600, 308));
            Menu.Label(guide, new Rect(32, 16, 1200, 56), "Medir com uma régua", M.Type.Section, M.Ink);
            Menu.Label(guide, new Rect(32, 80, 1536, 84),
                "Marque a distância no mousepad e alinhe a lateral do mouse. Inicie a medição, deslize em linha reta e pressione Espaço ao alcançar a marca final. Repita duas ou três vezes para conferir a variação entre leituras.",
                M.Type.Body, M.Quiet, TextAnchor.UpperLeft);
            Menu.Label(guide, new Rect(32, 184, 336, 60), "Distância marcada (cm)", M.Type.Body, M.Ink);
            _dpiDistanceInput = LabField(guide, "DpiDistInp", new Rect(380, 184, 340, 60), "10.0",
                s => ParseFloatOr(s, 0) >= 3 && ParseFloatOr(s, 0) <= 60, "Use de 3 a 60 cm");
            Menu.Label(guide, new Rect(832, 184, 356, 60), "Ou informe o DPI manual", M.Type.Body, M.Ink);
            _dpiManualInput = LabField(guide, "DpiManualInp", new Rect(1200, 184, 368, 60), "800",
                s => int.TryParse(s, out int dpi) && dpi >= 100 && dpi <= 25600, "Use de 100 a 25600 DPI");
            _dpiManualInput.characterValidation = InputField.CharacterValidation.Integer;
            _dpiManualInput.onEndEdit.AddListener(val =>
            {
                if (float.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out float parsed) && parsed >= 100f && parsed <= 25600f)
                {
                    _profile.settings.effectiveDpi = parsed;
                    _profile.settings.dpiCalibrated = false;
                    OnSettingsChanged?.Invoke();
                    UpdateSensReadout();
                    RefreshSensLabPanel(null, null, true);
                }
            });

            var status = LabCard(root, "DpiLiveCard", new Rect(0, 332, 1600, 304));
            _dpiRawStatusText = Menu.Label(status, new Rect(32, 16, 1536, 56), "", M.Type.Body, M.Action);
            _dpiLiveReadoutText = Menu.Label(status, new Rect(32, 80, 1536, 124), "", M.Type.Section, M.Ink);
            _dpiSweepFeedbackText = Menu.Label(status, new Rect(32, 212, 1536, 72), "Pronto para iniciar a medição.", M.Type.Body, M.Warning);
            _dpiToggleBtn = LabButton(root, "DpiToggleBtn", new Rect(0, 660, 744, 68), "Iniciar medição    /    Espaço", M.ActionKind.Primary);
            _dpiToggleBtnLabel = _dpiToggleBtn.GetComponent<MineralControl>().caption;
            _dpiDistanceInput.onValueChanged.AddListener(s => ProgressEnabled(_dpiToggleBtn, ValidDistance()));
            _dpiToggleBtn.onClick.AddListener(() => OnDpiSweepToggled?.Invoke(ParseFloatOr(_dpiDistanceInput.text, 10)));
            LabButton(root, "DpiResetBtn", new Rect(768, 660, 368, 68), "Limpar leituras")
                .onClick.AddListener(() => OnDpiResetClicked?.Invoke());
            _dpiSaveBtn = LabButton(root, "DpiSaveBtn", new Rect(1160, 660, 440, 68), "Salvar DPI medido");
            _dpiSaveBtn.onClick.AddListener(() =>
            {
                if (_lastCalibratedDpi >= 100f && _lastCalibratedDpi <= 25600f)
                    OnApplyCalibratedDpiClicked?.Invoke(_lastCalibratedDpi);
            });
            ProgressEnabled(_dpiSaveBtn, false);
        }

        private bool ValidDistance()
        {
            float value = ParseFloatOr(_dpiDistanceInput.text, 0);
            return value >= 3 && value <= 60;
        }

        private void SelectSensLabTab(int idx)
        {
            if (idx == 2) OnDpiTabOpened?.Invoke();
            for (int i = 0; i < 3; i++)
            {
                _labTabPages[i].SetActive(i == idx);
                _labTabBtns[i].GetComponent<MineralControl>().SelectChoice(i == idx);
            }
        }

        public void ShowSensLab(int tabIndex = 0)
        {
            if (_sensLabOverlay == null) return;
            SetActivePanels(home: true);
            RefreshSensLabPanel(null, null, true);
            SelectSensLabTab(tabIndex);
            _sensLabOverlay.SetActive(true);
        }

        public void ShowSensLabWithBlindResult(BlindSensProtocol proto)
        {
            if (_sensLabOverlay == null) return;
            SetActivePanels(home: true);
            RefreshSensLabPanel(proto, null, true);
            SelectSensLabTab(1);
            _sensLabOverlay.SetActive(true);
        }

        public void RefreshSensLabPanel(BlindSensProtocol proto, DpiCalibrator cal, bool rawInputActive)
        {
            if (_profile == null || _sensLabOverlay == null) return;

            SensAdvisorReport adv = SensitivityScience.EvaluateSensAdvisor(_profile);
            string dpiTag = _profile.settings.dpiCalibrated ? $"{adv.effectiveDpi:0} DPI (medido)" : $"{adv.effectiveDpi:0} DPI (nominal)";
            if (_sensLabHeaderMeta != null)
                _sensLabHeaderMeta.text = $"Atual: {adv.currentOwSens:0.00} OW   •   {SensitivityScience.QuantizeVal(adv.currentValSens):0.000} Valorant   •   {adv.currentCm360:0.0} cm/360   @   {dpiTag}";

            if (_advisorHeadlineText != null) _advisorHeadlineText.text = adv.headlinePt;
            if (_advisorDetailText != null) _advisorDetailText.text = adv.detailPt;
            if (_advisorHypothesesText != null)
            {
                var sb = new StringBuilder();
                foreach (var h in adv.hypotheses)
                {
                    string tag = h.direction < 0 ? "Reduzir" : h.direction > 0 ? "Aumentar" : "Neutro";
                    sb.AppendLine($"{tag}    /    {h.detailPt}");
                }
                FillReading(_advisorHypothesesText, new[] { sb.ToString().TrimEnd() });
            }

            bool hasRec = adv.status == SensAdviceStatus.LowerSens || adv.status == SensAdviceStatus.RaiseSens;
            _advisorRecommendedOwSens = hasRec ? adv.recommendedOwSens : 0f;
            if (_advisorApplyBtn != null)
            {
                ProgressEnabled(_advisorApplyBtn, hasRec);
                if (_advisorApplyBtnLabel != null)
                    _advisorApplyBtnLabel.text = hasRec
                        ? $"Aplicar {adv.recommendedOwSens:0.00} OW ({adv.recommendedValSens:0.000} Val)"
                        : "Sem mudança recomendada no momento";
            }

            if (_blindSensAInput != null && string.IsNullOrWhiteSpace(_blindSensAInput.text))
                _blindSensAInput.text = SensitivityScience.QuantizeOw(adv.currentOwSens * 0.90f).ToString("0.00", CultureInfo.InvariantCulture);
            if (_blindSensBInput != null && string.IsNullOrWhiteSpace(_blindSensBInput.text))
                _blindSensBInput.text = SensitivityScience.QuantizeOw(adv.currentOwSens * 1.12f).ToString("0.00", CultureInfo.InvariantCulture);
            UpdateBlindPreviewText();

            if (proto != null && proto.IsRoundComplete && !string.IsNullOrEmpty(proto.LastRoundSummaryPt))
            {
                FillReading(_blindResultText, new[] { proto.LastRoundSummaryPt });
                bool canAdvance = proto.Mode == BlindSensMode.BracketFinder && !proto.IsFinished && proto.IsRoundComplete;
                if (_blindNextRoundBtn != null) _blindNextRoundBtn.gameObject.SetActive(canAdvance);

                bool canApply = proto.IsRoundComplete && proto.RecommendedOwSens >= 0.15f &&
                                ((proto.LastRoundTest != null && proto.LastRoundTest.significant) || proto.IsFinished);
                _blindRecommendedOwSens = canApply ? proto.RecommendedOwSens : 0f;
                if (_blindApplyWinnerBtn != null)
                {
                    _blindApplyWinnerBtn.gameObject.SetActive(canApply);
                    if (_blindApplyWinnerLabel != null && canApply)
                    {
                        float valW = SensitivityScience.QuantizeVal(SensitivityScience.OwToVal(proto.RecommendedOwSens));
                        _blindApplyWinnerLabel.text = $"Aplicar {proto.RecommendedOwSens:0.00} OW ({valW:0.000} Val)";
                    }
                }
            }

            if (_dpiManualInput != null)
                _dpiManualInput.text = Mathf.RoundToInt(adv.effectiveDpi).ToString(CultureInfo.InvariantCulture);

            if (cal != null)
                UpdateDpiCalibratorStatus(cal, null, rawInputActive);
            else if (_dpiLiveReadoutText != null)
            {
                if (_dpiRawStatusText != null) _dpiRawStatusText.text = "Mouse    /    " + _rawInputStatus;
                _dpiLiveReadoutText.text = $"DPI ativo no perfil: {adv.effectiveDpi:0} DPI   •   Atual: {adv.currentCm360:0.0} cm/360";
            }
        }

        public void UpdateDpiCalibratorStatus(DpiCalibrator cal, DpiSweepResult lastSweep, bool hwRawActive)
        {
            if (cal == null) return;
            if (_dpiRawStatusText != null)
                _dpiRawStatusText.text = hwRawActive
                    ? "Win32 Raw Input 1:1 ATIVO — counts lidos direto do sensor sem aceleração do Windows"
                    : "Fallback ativo (Editor/QA) — para precisão real de mousepad, use o executável Windows";

            if (_dpiToggleBtnLabel != null)
                _dpiToggleBtnLabel.text = cal.IsRecording ? "Finalizar leitura    /    Espaço" : "Iniciar medição    /    Espaço";

            float meanDpi = cal.MeanMeasuredDpi;
            _lastCalibratedDpi = meanDpi;
            ProgressEnabled(_dpiSaveBtn, !cal.IsRecording && meanDpi >= 100f && meanDpi <= 25600f);
            _dpiDistanceInput.interactable = !cal.IsRecording;
            _dpiDistanceInput.GetComponent<MineralControl>().Render();
            ProgressEnabled(_dpiToggleBtn, cal.IsRecording || ValidDistance());

            if (_dpiLiveReadoutText != null)
            {
                if (cal.IsRecording)
                {
                    float liveDpi = (float)(cal.LiveCounts / (cal.TargetDistanceCm / 2.54));
                    _dpiLiveReadoutText.text = $"MEDINDO ({cal.TargetDistanceCm:0.#} cm)   •   Counts: {cal.LiveCounts:0} (dx={cal.LiveSumDx}, dy={cal.LiveSumDy})\nDPI instantâneo estimado: {liveDpi:0} DPI";
                }
                else if (cal.Sweeps.Count > 0)
                {
                    float cm360 = SensitivityScience.ComputeCm360(_profile.settings.owSensitivity, meanDpi);
                    string cvStr = cal.Sweeps.Count >= 2 ? $"   •   Repetibilidade CV {cal.RepeatabilityCvPct:0.0}%" : "";
                    _dpiLiveReadoutText.text = $"Média medida ({cal.Sweeps.Count} {(cal.Sweeps.Count == 1 ? "leitura" : "leituras")}): {meanDpi:0} DPI reais{cvStr}\nCom sua sens atual ({_profile.settings.owSensitivity:0.00} OW): {cm360:0.0} cm/360";
                }
                else
                {
                    float dpi = _profile != null ? _profile.settings.effectiveDpi : 800f;
                    float cm360 = SensitivityScience.ComputeCm360(_profile != null ? _profile.settings.owSensitivity : 1.6f, dpi);
                    _dpiLiveReadoutText.text = $"DPI ativo no perfil: {dpi:0} DPI   •   Atual: {cm360:0.0} cm/360";
                }
            }

            if (_dpiSweepFeedbackText != null)
            {
                if (lastSweep != null) _dpiSweepFeedbackText.text = lastSweep.messagePt;
                else if (cal.IsRecording) _dpiSweepFeedbackText.text = "Deslize o mouse horizontalmente ao longo da régua e aperte ESPAÇO ao chegar no fim.";
                else _dpiSweepFeedbackText.text = "Pronto para iniciar a medição.";
            }
        }

        private void UpdateBlindPreviewText()
        {
            if (_blindPreviewText == null || _profile == null) return;
            float dpi = _profile.settings.effectiveDpi >= 100f ? _profile.settings.effectiveDpi : 800f;
            float a = SensitivityScience.QuantizeOw(ParseFloatOr(_blindSensAInput != null ? _blindSensAInput.text : "", _profile.settings.owSensitivity * 0.90f));
            float b = SensitivityScience.QuantizeOw(ParseFloatOr(_blindSensBInput != null ? _blindSensBInput.text : "", _profile.settings.owSensitivity * 1.12f));
            _blindPreviewText.text = $"A: {SensitivityScience.QuantizeVal(SensitivityScience.OwToVal(a)):0.000} Val ({SensitivityScience.ComputeCm360(a, dpi):0.0} cm/360)   |   B: {SensitivityScience.QuantizeVal(SensitivityScience.OwToVal(b)):0.000} Val ({SensitivityScience.ComputeCm360(b, dpi):0.0} cm/360)";
        }

        private static float ParseFloatOr(string raw, float fallback)
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            return float.TryParse(raw.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out float v) && !float.IsInfinity(v) && !float.IsNaN(v) && v > 0f
                ? v
                : fallback;
        }
    }
}
