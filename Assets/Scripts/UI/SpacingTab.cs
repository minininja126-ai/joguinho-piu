using System;
using System.Collections.Generic;
using Kinesis.Core;
using UnityEngine;
using UnityEngine.UI;
using M = Kinesis.UI.UIStyleKit.Mineral;

namespace Kinesis.UI
{
    public partial class AppUI
    {
        private readonly List<SkillId> _spacingIds = new List<SkillId>();
        private readonly List<Button> _spacingRows = new List<Button>();
        private readonly Text[] _spacingNumbers = new Text[4], _spacingDetails = new Text[4];
        private Text _spacingTitle, _spacingContext, _spacingLast, _spacingAdvice;
        private MineralControl _spacingToggle;
        private SkillId _spacingSelection = SkillId.VAL_FLICK_CONFIRM;

        private void BuildSpacingTab(Transform root)
        {
            Menu.Paint(Menu.Box(root, "SpacingSurface", new Rect(0, 0, 1600, 768)), M.Surface, M.Face);
            Menu.Label(root, new Rect(32, 16, 432, 42), "Retorno por habilidade", M.Type.Section, M.Ink);
            for (int row = 0; row < 13; row++)
            {
                int index = row;
                var button = Menu.Action(root, new Rect(32, 72 + row * 51, 440, 44), "", M.ActionKind.Choice);
                button.name = "SpacingSkill" + row;
                button.onClick.AddListener(() => { _spacingSelection = _spacingIds[index]; ShowSpacing(); });
                _spacingRows.Add(button);
            }

            _spacingTitle = Menu.Label(root, new Rect(512, 16, 1056, 56), "", M.Type.Section, M.Ink);
            _spacingContext = Menu.Label(root, new Rect(512, 76, 1056, 68), "", M.Type.Body, M.Quiet);
            for (int i = 0; i < 4; i++)
            {
                var card = Menu.Box(root, "Gap" + i, new Rect(512 + i * 268, 164, 252, 170));
                Menu.Paint(card, M.Ground, M.Face);
                Menu.Label(card, new Rect(12, 12, 228, 30), SpacingCoach.Labels[i], M.Type.Body, M.Quiet, TextAnchor.MiddleCenter);
                _spacingNumbers[i] = Menu.Label(card, new Rect(12, 46, 228, 58), "", M.Type.Number, M.Ink, TextAnchor.MiddleCenter);
                _spacingDetails[i] = Menu.Label(card, new Rect(12, 106, 228, 54), "", M.Type.Note, M.Quiet, TextAnchor.MiddleCenter);
            }

            _spacingLast = Menu.Label(root, new Rect(512, 356, 1056, 86), "", M.Type.Body, M.Ink);
            Menu.Paint(Menu.Box(root, "SpacingDivider", new Rect(512, 448, 1056, 1)), M.Divider);
            _spacingAdvice = Menu.Label(root, new Rect(512, 464, 1056, 130), "", M.Type.Body, M.Quiet);
            _spacingToggle = PreferenceSwitch(root, new Rect(512, 612, 480, 58), "SpacingToggle",
                "Priorizar revisões por intervalo", () => !_profile.settings.disableSpacingPriority, on =>
                {
                    _profile.settings.disableSpacingPriority = !on;
                    OnSettingsChanged?.Invoke();
                    if (_homePanel != null) UpdateHomeSummaryCards();
                    UpdateDosePreview();
                    ShowSpacing();
                });
            Menu.Label(root, new Rect(512, 682, 1056, 48),
                "O retorno também depende de sono, prática externa e aquecimento.", M.Type.Note, M.Quiet);
        }

        private void ShowSpacing()
        {
            var opt=_profile.settings;
            int minutes=opt.useCustomDuration ? opt.customDurationMinutes : opt.sessionDurationMinutes;
            _spacingToggle.SelectChoice(!opt.disableSpacingPriority);
            _spacingIds.Clear();
            if (opt.trainingFocus!=TrainingFocus.Overwatch) _spacingIds.Add(SkillId.VAL_FLICK_CONFIRM);
            if (opt.trainingFocus!=TrainingFocus.Valorant) _spacingIds.Add(SkillId.OW_REACTIVE_STRAFE);
            _spacingIds.AddRange(AdaptiveCoach.DoseFocusChoices(opt.trainingFocus));
            if (!_spacingIds.Contains(_spacingSelection)) _spacingSelection=_spacingIds[0];
            for (int i=0;i<_spacingRows.Count;i++)
            {
                var btn=_spacingRows[i];
                btn.gameObject.SetActive(i<_spacingIds.Count);
                if (i>=_spacingIds.Count) continue;
                var id=_spacingIds[i];
                var skin = btn.GetComponent<MineralControl>();
                skin.caption.text = SkillCatalog.GetMeta(id).NamePt;
                skin.SelectChoice(id == _spacingSelection);
            }
            var skill=_spacingSelection;
            var info=SpacingCoach.Describe(_profile,skill,DateTime.UtcNow);
            bool track=SkillCatalog.IsTrack(skill);
            string unit=track ? "contato, em pontos percentuais" :
                skill==SkillId.SHARED_SWITCH_BURST ? "abates por segundo, em %" : "acertos por segundo, em %";
            string Delta(float x) => $"{100*x:+0.0;-0.0;0.0}"+(track?" p.p.":"%");
            _spacingTitle.text = $"{SkillCatalog.GetMeta(skill).NamePt}  ·  {minutes} min";
            _spacingContext.text="Mudança mediana entre aberturas por intervalo sem praticar esta habilidade.\n"+unit+"  ·  últimos 180 dias";
            bool hasOther=false, conflict=false;
            bool rotation=skill!=SkillId.VAL_FLICK_CONFIRM && skill!=SkillId.OW_REACTIVE_STRAFE;
            int strongest=-1, preliminary=-1, progress=0, support=0, needed=SpacingCoach.EarlyRequired;
            for (int i=0;i<4;i++)
            {
                var band=info.bands[i];
                if (i>0 && band.count>0) hasOther=true;
                if (band.repeatedLoss) strongest=i;
                if (band.provisionalTicks>0) preliminary=i;
                if (band.earlySupport>support)
                {
                    support=band.earlySupport;
                    needed=SpacingCoach.EarlyRequired+(band.frequent ? 1 : 0);
                }
                if (band.calendarConflict) conflict=true;
                progress=Math.Max(progress,band.matches);
                _spacingNumbers[i].text=band.count>=3 ? Delta(band.median) : "—";
                _spacingNumbers[i].color = band.count < 3 ? M.Quiet : band.repeatedLoss ? M.Warning : M.Action;
                _spacingDetails[i].text = band.count < 3 ? $"{band.count}/3 retornos\nAmostra insuficiente" : $"{band.count} retornos";
            }
            string recent=info.hasClosing ? $"Fim do treino anterior   {Delta(info.lastWithin)}    •    " : "";
            string precision=track ? "" : $"    •    Precisão   {info.lastAccuracy*100:+0.0;-0.0;0.0} p.p.";
            _spacingLast.text=info.lastHours>0 ?
                $"Último retorno comparável após {info.lastHours:0.#} h"+(info.trade?"    •    ritmo e precisão em conflito":"")+
                "\n"+recent+"Nova abertura   "+Delta(info.lastChange)+precision :
                info.visits>0 ? "Já há uma referência. Aguardando uma nova abertura comparável." :
                "Sem pares comparáveis. Mantenha o foco, o tempo e a sensibilidade entre sessões.";
            string status=minutes<10 ? "Planos de 5 a 9 minutos não têm testes padronizados." :
                opt.allowSensVariability ? "Coleta e prioridade suspensas durante o experimento de sensibilidade." :
                rotation && minutes<15 ? "Os testes rotativos começam em 15 minutos." :
                info.due && info.signalTicks>0 ? "Sinal inicial. Uma revisão leve pode entrar no treino de hoje." :
                info.due ? "Queda repetida em intervalo semelhante. A revisão pode ganhar prioridade no plano de hoje." :
                strongest>0 ? $"Queda repetida na faixa de {SpacingCoach.Labels[strongest]}. "+
                    (opt.disableSpacingPriority ? "A prioridade automática está desligada." : "Sem ajuste para o intervalo atual.") :
                preliminary>0 ? $"Sinal inicial em {SpacingCoach.Labels[preliminary]}. "+
                    (opt.disableSpacingPriority ? "A prioridade automática está desligada." :
                     "Sem nova revisão para este momento.") :
                conflict ? "Falta variar os dias da semana para separar o efeito do calendário." :
                !hasOther || info.bands[0].count==0 ? "É preciso observar retornos curtos e longos para comparar os intervalos." :
                rotation && support<needed ? $"Retornos por faixa na comparação inicial    {support}/{needed} no grupo menor." :
                rotation ? "As medições ainda não sustentam uma revisão por intervalo." :
                progress<SpacingCoach.Required ? $"Comparações sem repetir aberturas    {progress}/{SpacingCoach.Required} na faixa mais completa." :
                "A queda após intervalos maiores ainda não é consistente. Prioridade mantida.";
            _spacingAdvice.text=status+"\n"+
                (skill==SkillId.VAL_FLICK_CONFIRM || skill==SkillId.OW_REACTIVE_STRAFE ?
                 "O fim do treino e a nova abertura usam a mesma referência inicial. Uma melhora no dia pode ser transitória." :
                 info.due && info.signalTicks>0 ? "O sinal expira em 21 dias a partir do retorno longo. O tempo total e os testes são preservados." :
                 "Em Habilidades, você pode concentrar os testes desta tarefa. O sinal inicial exige 3 ou 4 retornos por faixa e uma piora consistente.");
        }
    }
}
