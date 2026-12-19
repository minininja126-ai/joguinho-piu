using System;
using Kinesis.Core;
using UnityEngine;
using UnityEngine.UI;
using M = Kinesis.UI.UIStyleKit.Mineral;

namespace Kinesis.UI
{
    public partial class AppUI
    {
        public event Func<string> OnExportStudy;
        private Text _studyTitle, _studyState, _studyValue, _studyData, _studyAdvice, _studyFooter;
        private readonly Text[] _studyLabels = new Text[3], _studyNumbers = new Text[3];
        private Button _studyAction, _studyOther, _studyExport;
        private RectTransform _studyProgress;
        private bool _studyConfirm;
        private SkillId _studyChoice = SkillId.VAL_FLICK_CONFIRM;

        private void BuildIndividualTab(Transform root)
        {
            _studyTitle = Menu.Label(root, new Rect(40, 20, 1080, 52), "", M.Type.Section, M.Ink);
            _studyState = Menu.Label(root, new Rect(1120, 20, 440, 52), "", M.Type.Body, M.Action, TextAnchor.MiddleRight, true);
            Menu.Label(root, new Rect(40, 76, 1520, 48),
                "O ajuste de dificuldade durante o exercício melhora o retorno na próxima abertura?",
                M.Type.Body, M.Quiet);
            for (int i = 0; i < 3; i++)
            {
                var card = Menu.Box(root, "StudyMetric" + i, new Rect(40 + 512*i, 144, 496, 140));
                Menu.Paint(card, M.Ground, M.Face);
                _studyLabels[i] = Menu.Label(card, new Rect(24, 12, 448, 40), "", M.Type.Body, M.Quiet);
                _studyNumbers[i] = Menu.Label(card, new Rect(24, 52, 448, 72), "", M.Type.Number, i == 0 ? M.Action : M.Ink);
            }
            var track = Menu.Box(root, "StudyTrack", new Rect(40, 300, 1520, 4));
            Menu.Paint(track, M.Divider);
            _studyProgress = Menu.Box(track, "StudyMeter", Rect.zero);
            Menu.Paint(_studyProgress, M.Action);
            _studyValue = Menu.Label(root, new Rect(40, 320, 1520, 60), "", M.Type.Section, M.Ink);
            _studyData = ReadingArea(root, new Rect(40, 396, 864, 216), "StudyData");
            _studyAdvice = ReadingArea(root, new Rect(928, 396, 632, 216), "StudyAdvice");
            _studyAction = Menu.Action(root, new Rect(40, 656, 332, 68), "Revisar e iniciar");
            _studyOther = Menu.Action(root, new Rect(388, 656, 316, 68), "Cancelar");
            _studyExport = Menu.Action(root, new Rect(720, 656, 220, 68), "Exportar JSON");
            _studyAction.name = "StudyAction";
            _studyOther.name = "StudyOther";
            _studyExport.name = "StudyExport";
            _studyFooter = Menu.Label(root, new Rect(964, 628, 596, 124), "", M.Type.Note, M.Quiet);
            _studyAction.onClick.AddListener(()=>
            {
                var current=IndividualStudy.Latest(_profile);
                if (!_studyConfirm) { _studyConfirm=true; ShowIndividual(); return; }
                if (current?.status==StudyStatus.Active)
                    IndividualStudy.Interrupt(_profile,DateTime.UtcNow,StudyOutcome.Stopped);
                else IndividualStudy.Enroll(_profile,_studyChoice,DateTime.UtcNow,GetEffectiveGraphicsCondition?.Invoke());
                _studyConfirm=false;
                OnSettingsChanged?.Invoke();
                UpdateHomeSummaryCards();
                UpdateDosePreview();
                ShowIndividual();
            });
            _studyOther.onClick.AddListener(()=>
            {
                if (_studyConfirm) _studyConfirm=false;
                else _studyChoice=_studyChoice==SkillId.VAL_FLICK_CONFIRM?SkillId.OW_REACTIVE_STRAFE:SkillId.VAL_FLICK_CONFIRM;
                ShowIndividual();
            });
            _studyExport.onClick.AddListener(()=>_studyFooter.text=OnExportStudy?.Invoke());
        }

        private void ShowIndividual()
        {
            var now=DateTime.UtcNow;
            var s=_profile.settings;
            var r=IndividualStudy.Latest(_profile);
            var active=r?.status==StudyStatus.Active;
            if (active && r.days!=null)
            {
                IndividualStudy.Refresh(_profile,now);
                if (r.status!=StudyStatus.Active) { active=false; _studyConfirm=false; OnSettingsChanged?.Invoke(); }
            }
            if (s.trainingFocus!=TrainingFocus.Mixed) _studyChoice=s.trainingFocus==TrainingFocus.Valorant ?
                SkillId.VAL_FLICK_CONFIRM:SkillId.OW_REACTIVE_STRAFE;
            bool preview=r==null || !active && _studyConfirm;
            bool eligible=IndividualStudy.Supports(s,_studyChoice);
            string Name(SkillId id)=>id==SkillId.VAL_FLICK_CONFIRM?"Flick":"Tracking reativo";
            string mode=Name(preview?_studyChoice:r.target);
            _studyTitle.text = "Estudo individual    /    " + mode;
            var action = _studyAction.GetComponent<MineralControl>();
            action.kind = active ? (_studyConfirm ? M.ActionKind.Destructive : M.ActionKind.Secondary) : M.ActionKind.Primary;
            action.caption.text = active ? (_studyConfirm ? "Confirmar encerramento" : "Encerrar estudo") :
                (_studyConfirm ? "Aceitar e iniciar" : r == null ? "Revisar e iniciar" : "Novo estudo");
            ProgressEnabled(_studyAction, active || eligible);
            _studyOther.gameObject.SetActive(_studyConfirm || !active && s.trainingFocus == TrainingFocus.Mixed);
            _studyOther.GetComponent<MineralControl>().caption.text = _studyConfirm ? "Cancelar" : "Trocar para " +
                Name(_studyChoice == SkillId.VAL_FLICK_CONFIRM ? SkillId.OW_REACTIVE_STRAFE : SkillId.VAL_FLICK_CONFIRM);
            _studyExport.gameObject.SetActive(r != null && !active && !_studyConfirm);
            _studyFooter.text = "Dados locais em UserData. Nenhum envio automático.";
            int draws = r?.days?.Count ?? 0;
            _studyProgress.sizeDelta = new Vector2(preview ? 0 : 1520 * Mathf.Clamp01(draws/(float)IndividualStudy.Limit), 4);
            void Metric(int i, string label, string number)
            {
                _studyLabels[i].text = label;
                _studyNumbers[i].text = number;
            }
            void Counts(int measured, int lost)
            {
                Metric(0, "Sorteios", $"{draws} / {IndividualStudy.Limit}");
                Metric(1, "Retornos válidos", measured.ToString());
                Metric(2, "Perdas", lost.ToString());
            }
            void Explain(string title, string detail, string advice)
            {
                _studyValue.text = title;
                FillReading(_studyData, new[] { detail });
                FillReading(_studyAdvice, new[] { advice });
            }
            if (preview)
            {
                _studyState.text = !eligible ? "Indisponível" : _studyConfirm ? "Revisão" : "Participação opcional";
                Metric(0, "Sorteios", IndividualStudy.Limit.ToString());
                Metric(1, "Janela de retorno", "22 a 72 h");
                Metric(2, "Prazo máximo", IndividualStudy.MaxDays + " dias");
                Explain(_studyConfirm ? $"Confirmar participação    /    {mode}    /    {IndividualStudy.Minutes(s)} min" : "Como funciona o sorteio",
                    "Cada sessão elegível sorteia entre ajuste ao vivo e nível estável dentro de cada bloco. O nível pode mudar entre blocos.\n\n" +
                    "A última sessão exige mais uma abertura. Perdas contam no total de sorteios. Você pode parar quando quiser.",
                    eligible ? "A tarefa tem prática reservada e pausas padrão. A dose adaptativa, o ajuste por intervalo e a preferência de desafio ficam suspensos. O resultado não muda o plano automaticamente." :
                    "Escolha 20 ou 30 minutos e desligue a variação de sensibilidade para participar.");
                if (_studyConfirm) _studyFooter.text = "Ao aceitar, o jogo grava sorteios, horários, configurações e resultados no seu perfil.";
                return;
            }
            _studyState.text = r.status == StudyStatus.Stopped ? "Interrompido" :
                r.status == StudyStatus.Expired ? "Prazo expirado" : active ? "Coleta em andamento" : "Concluído";
            if (r.days==null || active && (r.days.Exists(d=>d==null) ||
                r.start<0 || r.start>DateTime.MaxValue.Ticks-TimeSpan.FromDays(IndividualStudy.MaxDays).Ticks ||
                (r.Last?.outcome==StudyOutcome.Awaiting && (r.Last.closeTicks<=0 ||
                  r.Last.closeTicks>DateTime.MaxValue.Ticks-TimeSpan.FromHours(72).Ticks))))
            {
                Metric(0, "Sorteios", "—");
                Metric(1, "Retornos válidos", "—");
                Metric(2, "Perdas", "—");
                Explain("Registro de estudo inválido", "A comparação está indisponível.", "Verifique o histórico local.");
                return;
            }
            if (active)
            {
                int pending = r.days.FindAll(d => d.outcome == StudyOutcome.Started || d.outcome == StudyOutcome.Awaiting).Count;
                int measured = r.days.FindAll(d => d.outcome == StudyOutcome.Measured).Count;
                Counts(measured, draws - measured - pending);
                string Date(long ticks) => new DateTime(ticks, DateTimeKind.Utc).ToLocalTime().ToString("dd/MM HH:mm");
                bool awaiting = r.Last?.outcome == StudyOutcome.Awaiting;
                bool suspended = !IndividualStudy.Matches(r,s,GetEffectiveGraphicsCondition?.Invoke());
                string focus = r.focus == TrainingFocus.Mixed ? "Misto" : r.focus.ToString();
                if (suspended) _studyState.text = "Coleta suspensa";
                Explain(_studyConfirm ? "Encerrar este estudo?" :
                    awaiting && draws == IndividualStudy.Limit ? "Último retorno pendente" :
                    awaiting ? "Próxima abertura" : pending > 0 ? "Sessão pendente" : "Aguardando abertura válida",
                    awaiting ? $"Volte entre {Date(r.Last.closeTicks+TimeSpan.FromHours(22).Ticks)} e {Date(r.Last.closeTicks+TimeSpan.FromHours(72).Ticks)}. Um treino antes da janela invalida o retorno." :
                    pending > 0 ? "Sorteio registrado. A sessão ainda está pendente." :
                    "O sorteio ocorre após o teste de abertura. A comparação fica fechada até o último retorno.",
                    _studyConfirm ? "Encerrar agora preserva o histórico e interrompe os sorteios. Um estudo incompleto não indica vencedor." :
                    suspended ? $"Restaure {focus}, {r.minutes} min, sensibilidade {r.sensitivity:0.###}, FOV {r.fov:0.#} e as configurações gráficas originais antes de treinar." :
                    $"Até {Date(r.start+TimeSpan.FromDays(IndividualStudy.MaxDays).Ticks)}. Mantenha suas configurações e rotina. A comparação usa apenas {mode}.");
                return;
            }
            var sensitivity = IndividualSensitivity.Analyze(r);
            if (!sensitivity.countsAvailable)
            {
                Metric(0, "Sorteios", draws.ToString());
                Metric(1, "Retornos válidos", "—");
                Metric(2, "Perdas", "—");
                Explain("Estudo sem comparação válida", sensitivity.unavailableReason, "O histórico original continua disponível para exportação.");
                return;
            }
            var report = sensitivity.official;
            Counts(report.measured, report.missing);
            string detail = IndividualSensitivity.FormatUiSummaryPt(sensitivity,r.target);
            if (report.evaluated)
            {
                string unit = r.target == SkillId.VAL_FLICK_CONFIRM ? "% simétrico" : "p.p.";
                detail = $"Ganho médio    /    Ao vivo {report.liveMean:+0.0;-0.0;0.0} {unit}    /    Estável {report.stableMean:+0.0;-0.0;0.0} {unit}\nLimite de p    {report.pBound:G5}\n\n" + detail;
            }
            string caveat = IndividualSensitivity.FormatUiCaveatPt(sensitivity);
            string advice = "O resultado descreve o retorno na próxima abertura. Não mede a evolução de longo prazo ou em partidas. Repetições do estudo são exploratórias.";
            Explain((report.favored == StudyArm.None ? "Inconclusivo    /    " : "") + report.reason,
                detail, string.IsNullOrEmpty(caveat) ? advice : advice + "\n\n" + caveat);
        }
    }
}
