using System;
using Kinesis.Core;
using UnityEngine;
using UnityEngine.UI;
using M = Kinesis.UI.UIStyleKit.Mineral;

namespace Kinesis.UI
{
    public partial class AppUI
    {
        private Text _firstRunTip, _sessionLabel, _activeTime, _practiceTime, _targetTime;
        private Text _focusReason, _blockDetail, _variationStatus;
        private readonly Text[] _focusNames = new Text[2], _focusTimes = new Text[2];
        private Button[] _goals, _energyBtns, _feelingBtns;
        private int _selectedEnergy, _selectedFeeling, _blockIndex;
        private RectTransform _sequence, _cursor;
        private SessionPlan _shownPlan;

        private RectTransform CreateTrainingConsole()
        {
            var viewport = Menu.Box(_homePanel.transform, "HomeScroll", Rect.zero);
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            Menu.Paint(viewport, M.Ground, hit: true);
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 48;
            var page = scroll.content = Menu.Box(viewport, "Console", new Rect(0, 0, 1728, 984));
            page.anchorMin = page.anchorMax = page.pivot = new Vector2(.5f, 1);

            for (int i = 0; i < 2; i++)
            {
                var slash = Menu.Box(page, "Cut", new Rect(20 + i * 16, 18, 8, 44));
                slash.localRotation = Quaternion.Euler(0, 0, -20);
                Menu.Paint(slash, M.Action);
            }
            var brand = Menu.Label(page, new Rect(60, 0, 300, 80), "KINESIS AIM", M.Type.Number, M.Ink);
            brand.font = UIStyleKit.DisplayFont;
            _homeRawInputBadge = Menu.Label(page, new Rect(368, 0, 1200, 80), "", M.Type.Body, M.Quiet, TextAnchor.MiddleRight);
            var quit = Menu.Action(page, new Rect(1592, 16, 136, 48), "Sair");
            quit.onClick.AddListener(() => OnQuitClicked?.Invoke());

            var plan = Menu.Box(page, "Workout", new Rect(0, 104, 1008, 624));
            Menu.Paint(plan, M.Surface, M.Face);
            BuildPlanCard(plan);

            var history = Menu.Box(page, "History", new Rect(0, 752, 1008, 232));
            Menu.Paint(history, M.Surface, M.Face);
            _homeProfileSummary = Menu.Label(history, new Rect(40, 24, 640, 32), "", M.Type.Note, M.Action, strong: true);
            _nextCheck = Menu.Label(history, new Rect(40, 60, 648, 100), "", M.Type.Body, M.Ink, TextAnchor.UpperLeft);
            Menu.Action(history, new Rect(720, 48, 248, 60), "Meu progresso", icon: "trending-up")
                .onClick.AddListener(ShowProgress);
            _firstRunTip = Menu.Label(history, new Rect(40, 156, 928, 52),
                "Confira o foco e a sensibilidade. Os testes ficam fixos e a prática se adapta.", M.Type.Body, M.Warning);

            var settings = Menu.Box(page, "SessionOptions", new Rect(1032, 104, 696, 880));
            Menu.Paint(settings, M.Surface, M.Face);
            Menu.Label(settings, new Rect(40, 24, 616, 40), "Preparar sessão", M.Type.Section, M.Ink);
            Menu.Label(settings, new Rect(40, 76, 616, 28), "JOGO", M.Type.Note, M.Quiet, strong: true);
            _goals = HomeChoices(settings, new Rect(40, 112, 616, 52), new[] { "Misto", "Valorant", "Overwatch" }, i =>
            {
                _profile.settings.trainingFocus = (TrainingFocus)i;
                UpdateHomeSummaryCards();
                OnSettingsChanged?.Invoke();
            });
            Menu.Label(settings, new Rect(40, 180, 416, 28), "DURAÇÃO DA SESSÃO", M.Type.Note, M.Quiet, strong: true);
            _preset = HomeChoices(settings, new Rect(40, 216, 448, 52), new[] { "20 min", "30 min", "Outro" }, i =>
            {
                _profile.settings.useCustomDuration = i == 2;
                if (i != 2) _profile.settings.sessionDurationMinutes = i == 0 ? 20 : 30;
                UpdateHomeSummaryCards();
                OnSettingsChanged?.Invoke();
            });

            Menu.Paint(Menu.Box(settings, "Divider", new Rect(40, 292, 616, 1)), M.Divider);
            Menu.Paint(Menu.Box(settings, "Divider", new Rect(40, 504, 616, 1)), M.Divider);
            Menu.Label(settings, new Rect(40, 520, 400, 36), "Como você está?", M.Type.Section, M.Ink);
            Menu.Label(settings, new Rect(440, 520, 216, 36), "Opcional", M.Type.Body, M.Quiet, TextAnchor.MiddleRight);
            Menu.Label(settings, new Rect(40, 572, 100, 48), "Energia", M.Type.Body, M.Quiet);
            Menu.Label(settings, new Rect(40, 636, 100, 48), "Estado", M.Type.Body, M.Quiet);
            _energyBtns = HomeChoices(settings, new Rect(148, 572, 508, 48), new[] { "Baixa", "Normal", "Alta" },
                i => SelectCheckIn(ref _selectedEnergy, i + 1));
            _feelingBtns = HomeChoices(settings, new Rect(148, 636, 508, 48), new[] { "Cansado", "Ok", "Ótimo" },
                i => SelectCheckIn(ref _selectedFeeling, i + 1));

            Menu.Action(settings, new Rect(40, 712, 616, 72), "Iniciar treino", M.ActionKind.Primary, "play")
                .onClick.AddListener(() => OnStartTrainingClicked?.Invoke());
            Menu.Action(settings, new Rect(40, 808, 304, 48), "Mira, áudio e vídeo", icon: "sliders-horizontal")
                .onClick.AddListener(() => _settingsDrawer.transform.parent.gameObject.SetActive(true));
            Menu.Action(settings, new Rect(352, 808, 304, 48), "Lab de Sens & DPI", icon: "crosshair")
                .onClick.AddListener(() => ShowSensLab(0));
            viewport.gameObject.AddComponent<HomeLayout>().Bind(scroll, _homeRawInputBadge.rectTransform,
                (RectTransform)quit.transform, plan, settings, history);
            return settings;
        }

        // As seleções vêm do perfil e podem voltar vazias no check-in.
        private static Button[] HomeChoices(Transform parent, Rect area, string[] labels, Action<int> choose)
        {
            var buttons = new Button[labels.Length];
            float w = (area.width + 8) / labels.Length - 8;
            for (int i = 0; i < labels.Length; i++)
            {
                int index = i;
                var bounds = new Rect(area.x + i * (w + 8), area.y, w, area.height);
                buttons[i] = Menu.Action(parent, bounds, labels[i], M.ActionKind.Choice);
                buttons[i].onClick.AddListener(() => choose(index));
            }
            return buttons;
        }

        private static void SelectHomeChoice(Button[] buttons, int index)
        {
            for (int i = 0; i < buttons.Length; i++)
                buttons[i].GetComponent<MineralControl>().SelectChoice(i == index);
        }

        private void SelectCheckIn(ref int field, int value)
        {
            field = field == value ? 0 : value;
            UpdateCheckInVisuals();
            OnCheckInChanged?.Invoke(_selectedFeeling, _selectedEnergy);
        }

        private void UpdateCheckInVisuals()
        {
            SelectHomeChoice(_energyBtns, _selectedEnergy - 1);
            SelectHomeChoice(_feelingBtns, _selectedFeeling - 1);
        }

        private static readonly Color32[] PlanColors = { M.Focus, M.Action, M.Warning, M.Quiet };
        private static readonly string[] PlanRoles = { "Teste", "Prática", "Desafio", "Contexto" };
        private static int RoleIndex(BlockSpec b) => b.role == BlockRole.TransferCheck ? 3 :
            b.isStandardizedProbe ? 0 : b.role == BlockRole.AdaptiveCore ? 1 : 2;

        private void BuildPlanCard(RectTransform card)
        {
            _sessionLabel = Menu.Label(card, new Rect(40, 24, 928, 28), "", M.Type.Note, M.Action, strong: true);
            Menu.Label(card, new Rect(40, 52, 928, 64), "Treino de hoje", M.Type.Title, M.Ink);
            Menu.Label(card, new Rect(40, 132, 928, 28), "FOCOS DE HOJE", M.Type.Note, M.Quiet, strong: true);
            for (int i = 0; i < 2; i++)
            {
                _focusNames[i] = Menu.Label(card, new Rect(40, 164 + i * 48, 740, 48), "", M.Type.Section, M.Ink);
                _focusTimes[i] = Menu.Label(card, new Rect(780, 164 + i * 48, 188, 48), "", M.Type.Section, M.Action, TextAnchor.MiddleRight);
            }
            _focusReason = Menu.Label(card, new Rect(40, 164, 928, 96), "", M.Type.Body, M.Ink);
            Menu.Paint(Menu.Box(card, "Divider", new Rect(40, 276, 928, 1)), M.Divider);
            Text Metric(int x, string label)
            {
                Menu.Label(card, new Rect(x, 296, 296, 28), label, M.Type.Note, M.Quiet, strong: true);
                return Menu.Label(card, new Rect(x, 324, 296, 52), "", M.Type.Number, M.Ink);
            }
            _targetTime = Metric(40, "META COM PAUSAS");
            _activeTime = Metric(360, "TEMPO ATIVO");
            _practiceTime = Metric(680, "PRÁTICA ADAPTATIVA");

            _planCaption = Menu.Label(card, new Rect(40, 400, 600, 32), "", M.Type.Body, M.Ink, strong: true);
            _sequence = Menu.Box(card, "Plan", new Rect(40, 448, 928, 32));
            _cursor = Menu.Box(_sequence, "Current", Rect.zero);
            Menu.Paint(_cursor, M.Ink);
            for (int i = 0; i < PlanRoles.Length; i++)
            {
                int x = 40 + 180 * i;
                Menu.Paint(Menu.Box(card, "Key", new Rect(x, 508, 16, 12)), PlanColors[i]);
                Menu.Label(card, new Rect(x + 24, 500, 140, 28), PlanRoles[i], M.Type.Note, M.Quiet);
            }
            _blockDetail = Menu.Label(card, new Rect(40, 544, 640, 60), "", M.Type.Body, M.Ink);
            Menu.Action(card, new Rect(696, 548, 132, 48), "Anterior")
                .onClick.AddListener(() => InspectBlock(_blockIndex - 1));
            Menu.Action(card, new Rect(836, 548, 132, 48), "Próximo")
                .onClick.AddListener(() => InspectBlock(_blockIndex + 1));
        }

        private static string TimeLabel(float duration)
        {
            int seconds = Mathf.RoundToInt(duration);
            return $"{seconds/60}:{seconds%60:00}";
        }

        private static string PlanTime(double duration)
        {
            int tenths = (int)Math.Round(duration * 10);
            string clock = TimeLabel(tenths / 10);
            return tenths % 10 == 0 ? clock : $"{clock},{tenths % 10}";
        }

        private void InspectBlock(int index)
        {
            int count = _shownPlan.blocks.Count;
            if (count == 0) return;
            _blockIndex = (index + count) % count;
            var b = _shownPlan.blocks[_blockIndex];
            var bar = _blocks[_blockIndex].rectTransform;
            _cursor.anchorMin = bar.anchorMin;
            _cursor.anchorMax = bar.anchorMax;
            _cursor.offsetMin = new Vector2(0, -8);
            _cursor.offsetMax = new Vector2(0, -36);
            _blockDetail.text = $"{_blockIndex + 1}/{count}    {PlanRoles[RoleIndex(b)]}    /    {SkillCatalog.GetMeta(b.skillId).NamePt}    /    {PlanTime(b.durationSec)}";
        }

        private void DisplaySequence(SessionPlan plan, double active)
        {
            _shownPlan = plan;
            int count = active > 0 ? plan.blocks.Count : 0;
            while (_blocks.Count < count)
            {
                int index = _blocks.Count;
                var r = Menu.Box(_sequence, "Segment", Rect.zero);
                _blocks.Add(Menu.Paint(r, M.Action, hit: true));
                r.gameObject.AddComponent<HomeSegment>().inspect = () => InspectBlock(index);
                var tick = Menu.Box(r, "Tick", new Rect(0, -6, 1, 6));
                Menu.Paint(tick, M.Edge);
            }
            double elapsed = 0;
            for (int i = 0; i < _blocks.Count; i++)
            {
                var bar = _blocks[i];
                bar.gameObject.SetActive(i < count);
                if (i >= count) continue;
                var block = plan.blocks[i];
                bar.rectTransform.anchorMin = new Vector2((float)(elapsed / active), 0);
                elapsed += block.durationSec;
                bar.rectTransform.anchorMax = new Vector2((float)(elapsed / active), 1);
                bar.rectTransform.offsetMin = bar.rectTransform.offsetMax = Vector2.zero;
                bar.color = PlanColors[RoleIndex(block)];
            }
            _cursor.gameObject.SetActive(count > 0);
            _blockDetail.text = "";
            if (count > 0) InspectBlock(0);
        }

        private void DisplayPlan(SessionPlan plan, HonestProgressReport report)
        {
            var opt = _profile.settings;
            int minutes = opt.useCustomDuration ? opt.customDurationMinutes : opt.sessionDurationMinutes;
            SelectHomeChoice(_goals, (int)opt.trainingFocus);
            SelectHomeChoice(_preset, opt.useCustomDuration ? 2 : minutes == 20 ? 0 : 1);
            _customMinutesRow.SetActive(opt.useCustomDuration);
            _homeVarToggle.SelectChoice(opt.allowSensVariability);
            _variationStatus.text = !opt.allowSensVariability ? "Fixa" :
                plan.blocks.Exists(b => b.role == BlockRole.MotorVariability) ? "±8% no plano" : "Fixa neste plano";
            _sessionLabel.text = opt.trainingFocus == TrainingFocus.Mixed ? "SESSÃO GUIADA   /   VALORANT + OVERWATCH" :
                "SESSÃO GUIADA   /   " + opt.trainingFocus.ToString().ToUpperInvariant();
            if (plan.individualStudy)
                _sessionLabel.text = plan.studyTarget == SkillId.VAL_FLICK_CONFIRM ?
                    "ESTUDO INDIVIDUAL   /   FLICK" : "ESTUDO INDIVIDUAL   /   TRACKING";
            else if (IndividualStudy.Latest(_profile)?.status == StudyStatus.Active)
                _sessionLabel.text = "TREINO NORMAL   /   CONSULTE ESTUDO";

            double active = 0, practice = 0;
            var first = plan.blocks.Find(b => b.role == BlockRole.AdaptiveCore);
            var second = first == null ? null : plan.blocks.Find(b => b.role == BlockRole.AdaptiveCore && b.skillId != first.skillId);
            double one = 0, two = 0;
            foreach (var b in plan.blocks)
            {
                active += b.durationSec;
                if (b.role != BlockRole.AdaptiveCore) continue;
                practice += b.durationSec;
                if (b.skillId == first.skillId) one += b.durationSec;
                else if (second != null && b.skillId == second.skillId) two += b.durationSec;
            }
            _focusNames[0].text = second != null ? SkillCatalog.GetMeta(first.skillId).NamePt : "";
            _focusNames[1].text = second != null ? SkillCatalog.GetMeta(second.skillId).NamePt : "";
            _focusTimes[0].text = second != null ? PlanTime(one) : "";
            _focusTimes[1].text = second != null ? PlanTime(two) : "";
            _focusReason.text = second == null ? plan.sessionRationalePt?.Replace("   /   ", "\n") : "";
            _targetTime.text = $"{minutes} min";
            _activeTime.text = PlanTime(active);
            _practiceTime.text = PlanTime(practice);
            _planCaption.text = $"Sequência ativa    /    {plan.blocks.Count} blocos";
            DisplaySequence(plan, active);
            _homeProfileSummary.text = $"HISTÓRICO    /    {_profile.totalSessionsCompleted} PLANOS COMPLETOS";
            _nextCheck.text = report.confidenceLabelPt + "\n" + AdaptiveCoach.NextReview(_profile, DateTime.UtcNow);
            _firstRunTip.gameObject.SetActive(_profile.totalSessionsCompleted == 0);
            var today = CheckInAnalyzer.GetToday(_profile, DateTime.Now);
            _selectedEnergy = today?.energy ?? 0;
            _selectedFeeling = today?.feeling ?? 0;
            UpdateCheckInVisuals();
        }
    }

    public sealed class HomeSegment : MonoBehaviour, UnityEngine.EventSystems.IPointerClickHandler
    {
        internal Action inspect;
        public void OnPointerClick(UnityEngine.EventSystems.PointerEventData e)
        {
            if (e.button == UnityEngine.EventSystems.PointerEventData.InputButton.Left) inspect();
        }
    }

    public sealed class HomeLayout : MonoBehaviour
    {
        private ScrollRect scroll;
        private RectTransform status, quit, plan, options, history;

        internal void Bind(ScrollRect view, RectTransform badge, RectTransform exit, RectTransform workout,
            RectTransform settings, RectTransform summary)
        {
            scroll = view;
            status = badge;
            quit = exit;
            plan = workout;
            options = settings;
            history = summary;
            OnRectTransformDimensionsChange();
        }

        private void OnRectTransformDimensionsChange()
        {
            if (!scroll) return;
            Rect area = ((RectTransform)transform).rect;
            if (area.width <= 0 || area.height <= 0) return;
            bool compact = Screen.width < 1100 || area.width < area.height * 1.15f;
            float scale = compact ? area.width / 1072 : Mathf.Min(area.width / 1920, area.height / 1080);
            var page = scroll.content;
            page.sizeDelta = compact ? new Vector2(1008, 2392) : new Vector2(1728, 984);
            page.localScale = Vector3.one * scale;
            page.anchoredPosition = new Vector2(0, compact ? 0 : (page.rect.height * scale - area.height) / 2);
            scroll.vertical = compact;
            quit.anchoredPosition = new Vector2(compact ? 872 : 1592, -16);
            status.anchoredPosition = compact ? new Vector2(0, -76) : new Vector2(368, 0);
            status.sizeDelta = compact ? new Vector2(1008, 64) : new Vector2(1200, 80);
            plan.anchoredPosition = new Vector2(0, compact ? -156 : -104);
            options.anchoredPosition = compact ? new Vector2(0, -804) : new Vector2(1032, -104);
            options.localScale = Vector3.one * (compact ? 1008f / 696 : 1);
            history.anchoredPosition = new Vector2(0, compact ? -2104 : -752);
        }
    }
}
