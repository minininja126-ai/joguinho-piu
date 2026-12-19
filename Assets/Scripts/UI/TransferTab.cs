using System;
using Kinesis.Core;
using UnityEngine;
using UnityEngine.UI;
using M = Kinesis.UI.UIStyleKit.Mineral;

namespace Kinesis.UI
{
    public partial class AppUI
    {
        private sealed class TransferCard
        {
            public Text last, breakdown, progress, delta, verdict, availability;
        }
        private readonly TransferCard[] _transferCards=new TransferCard[2];
        private Text _transferHint;

        private void BuildTransferTab(Transform root)
        {
            Menu.Paint(Menu.Box(root, "TransferSurface", new Rect(0, 0, 1600, 768)), M.Surface, M.Face);
            Menu.Label(root, new Rect(32, 16, 1536, 54), "Como sua mira responde a novas sequências?", M.Type.Section, M.Ink);
            Menu.Label(root, new Rect(32, 72, 1536, 44),
                "Compare a abertura e o teste de contexto dos mesmos dias. Cada teste usa uma nova sequência.",
                M.Type.Body, M.Quiet);
            for (int i = 0; i < 2; i++)
            {
                bool val = i == 0;
                var box = Menu.Box(root, "TransferCard" + i, new Rect(32 + i * 780, 132, 756, 520));
                Menu.Paint(box, M.Ground, M.Face);
                Text Line(int y, int height, string value, M.Type type, Color tint) =>
                    Menu.Label(box, new Rect(24, y, 708, height), value, type, tint);
                Line(12, 48, val ? "Saída da cobertura" : "Retomada visual", M.Type.Section, M.Ink);
                Line(64, 28, "Condições do teste", M.Type.Note, M.Action);
                Menu.Paint(Menu.Box(box, "CycleDivider", new Rect(24, 228, 708, 1)), M.Divider);
                Line(236, 28, "Ciclo e datas", M.Type.Note, M.Action);
                Menu.Paint(Menu.Box(box, "VerdictDivider", new Rect(24, 384, 708, 1)), M.Divider);
                Line(391, 26, "Veredito", M.Type.Note, M.Action);
                _transferCards[i] = new TransferCard
                {
                    last = Line(96, 42, "", M.Type.Body, M.Ink),
                    breakdown = Line(146, 70, "", M.Type.Body, M.Quiet),
                    progress = Line(268, 42, "", M.Type.Body, M.Ink),
                    delta = Line(314, 62, "", M.Type.Note, M.Quiet),
                    verdict = Line(420, 42, "", M.Type.Body, M.Ink),
                    availability = Line(466, 46, "", M.Type.Note, M.Warning)
                };
            }
            _transferHint = Menu.Label(root, new Rect(32, 672, 1536, 72), "", M.Type.Note, M.Quiet);
        }

        private void ShowTransfer()
        {
            var opt=_profile.settings;
            var now=DateTime.UtcNow;
            int minutes=opt.useCustomDuration?opt.customDurationMinutes:opt.sessionDurationMinutes;
            string Date(long ticks) => new DateTime(ticks, DateTimeKind.Utc).ToLocalTime().ToString("dd/MM/yyyy");
            for(int i=0;i<2;i++)
            {
                bool val=i==0;
                var id=val?SkillId.VAL_REVEAL:SkillId.OW_REACQUIRE;
                var c=_transferCards[i];
                var report=TransferStudy.Describe(_profile,id,now);
                var v=report.last;
                var r=v?.reading;
                c.last.text=v==null?"—":
                    val?$"{r.primary:0.00} acertos/s   •   {r.precision:P0} em {r.count} saídas":
                        $"{r.primary:P1} de contato com disparo no 1º segundo";
                c.breakdown.text=v==null?
                    val?"Saia, pare e confirme na cabeça. Nas tentativas com PAUSA, espere a liberação.":
                        "O alvo continua se movendo fora da vista. Mantenha o botão esquerdo pressionado.":
                    val?$"Sem espera   {r.regularRate:P0}     •     Com espera   {r.specialRate:P0}\nCliques antecipados   {r.early}":
                        $"Ocultação curta   {r.regularRate:P0}     •     Longa   {r.specialRate:P0}\n{r.count} retornos completos";
                c.progress.text = $"Ciclo atual  {report.progress}/16 dias  ·  Último teste  " +
                    (v == null ? "—" : Date(v.ticks));
                string Delta(float value)=>float.IsNaN(value)?"sem base":$"{100*value:+0.0;-0.0;0.0}"+(val?"%":" p.p.");
                c.delta.text=report.comparable?
                    $"Até {Date(report.comparedThrough)}     •     {(val?"Flick":"Tracking")}   {Delta(report.referenceDelta)}     •     Contexto   {Delta(report.contextDelta)}":
                    val?"Referência da abertura    •    Flick e confirmação":"Referência da abertura    •    Tracking reativo";
                if (report.batches>=5)
                {
                    string Format(float n)=>val?$"{n:0.00} acertos/s":n.ToString("P1");
                    c.delta.text+=$"\nContexto em 8 dias     •     Início {Format(report.initialContext)}     •     Recente {Format(report.latestContext)}";
                }
                bool available = TransferStudy.Available(opt.trainingFocus, id);
                c.verdict.text = available && (v != null || (minutes >= 12 && !opt.allowSensVariability))
                    ? report.Verdict
                    : "—";
                c.availability.text = !available ? $"Disponível no modo misto ou em {(val ? "Valorant" : "Overwatch")}."
                    : minutes < 12 ? "Indisponível em planos com menos de 12 minutos."
                    : opt.allowSensVariability ? "Coleta suspensa durante o experimento de sensibilidade."
                    : v == null ? "Ainda não há teste válido nesta configuração."
                    : "";
            }
            _transferHint.text = "Cada comparação usa dois grupos de 8 dias com as quatro sequências de abertura e as mesmas condições de foco, duração, sensibilidade e campo de visão.\n" +
                "Os resultados descrevem o simulador. Para acompanhar jogos reais, consulte Ritmo e partidas.";
        }
    }
}
