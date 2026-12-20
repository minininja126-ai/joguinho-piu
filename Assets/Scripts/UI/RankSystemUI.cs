using System;
using System.Collections.Generic;
using Kinesis.Core;
using UnityEngine;
using UnityEngine.UI;
using M = Kinesis.UI.UIStyleKit.Mineral;

namespace Kinesis.UI
{
    public struct RankTierInfo
    {
        public int Index;
        public string Name;
        public string ResourceKey;
        public float MinAccuracyPct; // inclusivo (0..100)
        public string RangeLabel;

        public RankTierInfo(int index, string name, string resourceKey, float minAccuracyPct, string rangeLabel)
        {
            Index = index;
            Name = name;
            ResourceKey = resourceKey;
            MinAccuracyPct = minAccuracyPct;
            RangeLabel = rangeLabel;
        }
    }

    public struct RankEvaluation
    {
        public int TierIndex;
        public string TierName;
        public string ResourceKey;
        public bool IsCalibrating;
        public int ValidDays;
        public int RequiredDays;
        public int ValidRecords;
        public float MedianAccuracyPct;
        public string StatusText;
        public string ConfigSummary;
    }

    /// <summary>
    /// Sistema visual de Patentes Pessoais em "Meu progresso".
    /// Calculado apenas em memória ao abrir a tela (custo zero no loop de 330 FPS),
    /// exclusivamente a partir de profile.retentionProbes.
    /// </summary>
    public static class RankSystemUI
    {
        public const int RequiredDistinctDays = 3;

        // Tabela única de faixas/limiares para ajuste rápido.
        public static readonly RankTierInfo[] Tiers =
        {
            new RankTierInfo(0, "Não Ranqueado", "Textures/Ranks/00-Nao-Ranqueado", -1f, "Calibração (< 3 dias)"),
            new RankTierInfo(1, "Bronze",        "Textures/Ranks/01-Bronze",         0f,  "< 45%"),
            new RankTierInfo(2, "Prata",         "Textures/Ranks/02-Prata",          45f, "45% – 54,9%"),
            new RankTierInfo(3, "Ouro",          "Textures/Ranks/03-Ouro",           55f, "55% – 62,9%"),
            new RankTierInfo(4, "Platina",       "Textures/Ranks/04-Platina",        63f, "63% – 69,9%"),
            new RankTierInfo(5, "Diamante",      "Textures/Ranks/05-Diamante",       70f, "70% – 75,9%"),
            new RankTierInfo(6, "Esmeralda",     "Textures/Ranks/06-Esmeralda",      76f, "76% – 81,9%"),
            new RankTierInfo(7, "Rubi",          "Textures/Ranks/07-Rubi",           82f, "82% – 86,9%"),
            new RankTierInfo(8, "Astral",        "Textures/Ranks/08-Astral",         87f, "87% – 91,9%"),
            new RankTierInfo(9, "Magistral",     "Textures/Ranks/09-Magistral",      92f, "≥ 92%")
        };

        private static readonly Texture2D[] _cachedTextures = new Texture2D[10];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            for (int i = 0; i < _cachedTextures.Length; i++)
                _cachedTextures[i] = null;
        }

        public static Texture2D GetBadgeTexture(int tierIndex)
        {
            int idx = Mathf.Clamp(tierIndex, 0, Tiers.Length - 1);
            if (_cachedTextures[idx] == null)
                _cachedTextures[idx] = Resources.Load<Texture2D>(Tiers[idx].ResourceKey);
            return _cachedTextures[idx];
        }

        public static bool IsEligible(RetentionProbeRecord r, UserSettings settings)
        {
            if (r == null || settings == null) return false;

            // Apenas aberturas / provas padronizadas (dificuldade fixa)
            if (r.role != BlockRole.DailyCalibration && r.role != BlockRole.SkillCheck) return false;
            if (r.protocol != AdaptiveCoach.Protocol) return false;

            // Exclusões explícitas (sem vazar Live/Stable nem ABBA/BAAB)
            if (r.individualStudy) return false;
            if (r.varied) return false;
            if (r.hasSkillError) return false;
            if (r.speedAccuracyTrade) return false;

            // Mesma configuração atual
            if (r.focus != settings.trainingFocus) return false;
            if (Math.Abs(r.sensitivity - settings.owSensitivity) >= 0.001f) return false;
            if (Math.Abs(r.fov - settings.fovHorizontal) >= 0.01f) return false;
            if (Math.Abs(r.adsScale - settings.adsSensScale) >= 0.001f) return false;

            // Sanidade numérica
            if (r.timestampTicks <= 0 || r.timestampTicks > DateTime.MaxValue.Ticks) return false;
            if (float.IsNaN(r.accuracy) || float.IsInfinity(r.accuracy)) return false;
            if (r.accuracy < 0f || r.accuracy > 1.0001f) return false;
            if (float.IsNaN(r.value) || float.IsInfinity(r.value) || r.value <= 0f) return false;

            return true;
        }

        public static RankEvaluation Evaluate(UserProfile profile)
        {
            var settings = profile != null ? profile.settings : null;
            string focusLabel = settings == null
                ? "—"
                : (settings.trainingFocus == TrainingFocus.Mixed ? "Misto" : settings.trainingFocus.ToString());
            string configSummary = settings == null
                ? "Configuração indisponível"
                : $"Sens {settings.owSensitivity:0.##}   ·   FOV {settings.fovHorizontal:0.#}°   ·   ADS {settings.adsSensScale:0.##}×   ·   Foco {focusLabel}";

            var byDay = new Dictionary<DateTime, List<float>>();
            int validRecords = 0;

            if (profile != null && profile.retentionProbes != null && settings != null)
            {
                var probes = profile.retentionProbes;
                for (int i = 0; i < probes.Count; i++)
                {
                    var r = probes[i];
                    if (!IsEligible(r, settings)) continue;

                    DateTime day = new DateTime(r.timestampTicks, DateTimeKind.Utc).ToLocalTime().Date;
                    if (!byDay.TryGetValue(day, out var list))
                    {
                        list = new List<float>();
                        byDay[day] = list;
                    }
                    list.Add(Mathf.Clamp01(r.accuracy) * 100f);
                    validRecords++;
                }
            }

            int validDays = byDay.Count;
            if (validDays < RequiredDistinctDays)
            {
                return new RankEvaluation
                {
                    TierIndex = 0,
                    TierName = Tiers[0].Name,
                    ResourceKey = Tiers[0].ResourceKey,
                    IsCalibrating = true,
                    ValidDays = validDays,
                    RequiredDays = RequiredDistinctDays,
                    ValidRecords = validRecords,
                    MedianAccuracyPct = 0f,
                    StatusText = $"Em calibração ({validDays}/{RequiredDistinctDays})",
                    ConfigSummary = configSummary
                };
            }

            // Mediana por dia primeiro, depois mediana entre os dias válidos.
            var dailyMedians = new List<float>(validDays);
            foreach (var kv in byDay)
                dailyMedians.Add(Median(kv.Value));

            float medianPct = Median(dailyMedians);
            int tierIdx = 1;
            for (int i = Tiers.Length - 1; i >= 1; i--)
            {
                if (medianPct >= Tiers[i].MinAccuracyPct)
                {
                    tierIdx = i;
                    break;
                }
            }

            return new RankEvaluation
            {
                TierIndex = tierIdx,
                TierName = Tiers[tierIdx].Name,
                ResourceKey = Tiers[tierIdx].ResourceKey,
                IsCalibrating = false,
                ValidDays = validDays,
                RequiredDays = RequiredDistinctDays,
                ValidRecords = validRecords,
                MedianAccuracyPct = medianPct,
                StatusText = $"Mediana de {validDays} dias   ·   {medianPct:0.0}%",
                ConfigSummary = configSummary
            };
        }

        public static float Median(List<float> values)
        {
            if (values == null || values.Count == 0) return 0f;
            values.Sort();
            int n = values.Count;
            int mid = n / 2;
            return (n % 2 == 1) ? values[mid] : 0.5f * (values[mid - 1] + values[mid]);
        }
    }

    public partial class AppUI
    {
        private Button _rankHeaderBtn;
        private RawImage _rankHeaderIcon;
        private Text _rankHeaderTitle;
        private Text _rankHeaderSub;
        private GameObject _rankDrawer;
        private RawImage _rankHeroIcon;
        private Text _rankHeroTitle;
        private Text _rankHeroStatus;
        private Text _rankHeroConfig;
        private Text _rankHeroMeta;
        private readonly Image[] _rankStripBg = new Image[10];
        private readonly Text[] _rankStripLabel = new Text[10];

        private void BuildRankBadgeAndDrawer(Transform page, Action<bool> onDrawerToggled)
        {
            // Botão compacto no cabeçalho de "Meu progresso" (x=548..992, y=8..76)
            // Não altera nenhuma das 8 abas existentes nem o HUD de treino.
            var rect = new Rect(548, 8, 444, 68);
            var box = Menu.Box(page, "RankBadgeBtn", rect);
            Menu.Paint(box, M.Surface, M.Face, true);
            var outline = Menu.Box(box, "Outline", new Rect(0, 0, rect.width, rect.height));
            Menu.Paint(outline, M.Divider, M.Outline);

            _rankHeaderBtn = box.gameObject.AddComponent<Button>();
            _rankHeaderBtn.targetGraphic = box.GetComponent<Image>();
            var colors = _rankHeaderBtn.colors;
            colors.normalColor = M.Surface;
            colors.highlightedColor = M.Hover;
            colors.pressedColor = M.Pressed;
            colors.selectedColor = M.Selection;
            _rankHeaderBtn.colors = colors;

            var iconBox = Menu.Box(box, "RankIcon", new Rect(12, 8, 52, 52));
            _rankHeaderIcon = iconBox.gameObject.AddComponent<RawImage>();
            _rankHeaderIcon.raycastTarget = false;

            _rankHeaderTitle = Menu.Label(box, new Rect(76, 8, 356, 28), "Não Ranqueado", M.Type.Body, M.Ink, TextAnchor.MiddleLeft, strong: true);
            _rankHeaderSub = Menu.Label(box, new Rect(76, 36, 356, 24), "Em calibração (0/3)", M.Type.Note, M.Quiet, TextAnchor.MiddleLeft);

            // Painel/modal limpo dentro de "Meu progresso" (padrão MatchLogDrawer)
            var shade = Menu.Box(page, "RankDrawer", new Rect(0, 0, 1600, 960));
            _rankDrawer = shade.gameObject;
            Menu.Paint(shade, new Color32(18, 26, 29, 242), null, true);

            var card = Menu.Box(shade, "RankCard", new Rect(120, 72, 1360, 816));
            Menu.Paint(card, M.Surface, M.Face, true);
            var cardOutline = Menu.Box(card, "Outline", new Rect(0, 0, 1360, 816));
            Menu.Paint(cardOutline, M.Divider, M.Outline);

            Menu.Label(card, new Rect(48, 32, 920, 56), "Patentes pessoais", M.Type.Title, M.Ink);
            var closeBtn = Menu.Action(card, new Rect(1132, 36, 180, 60), "Fechar");
            closeBtn.name = "RankCloseBtn";

            // Área de destaque da patente atual
            var hero = Menu.Box(card, "Hero", new Rect(48, 120, 1264, 248));
            Menu.Paint(hero, M.Ground, M.Face);

            var heroIconBox = Menu.Box(hero, "HeroIcon", new Rect(44, 34, 180, 180));
            _rankHeroIcon = heroIconBox.gameObject.AddComponent<RawImage>();
            _rankHeroIcon.raycastTarget = false;

            _rankHeroTitle = Menu.Label(hero, new Rect(268, 36, 940, 64), "Não Ranqueado", M.Type.Title, M.Ink);
            _rankHeroStatus = Menu.Label(hero, new Rect(268, 108, 940, 44), "", M.Type.Section, M.Action);
            _rankHeroConfig = Menu.Label(hero, new Rect(268, 160, 940, 32), "", M.Type.Body, M.Quiet);
            _rankHeroMeta = Menu.Label(hero, new Rect(268, 194, 940, 30), "", M.Type.Note, M.Quiet);

            Menu.Label(card, new Rect(48, 404, 1264, 36),
                "Progressão das 10 patentes   /   Mediana de no mínimo 3 dias diferentes (provas padronizadas da mesma configuração)",
                M.Type.Body, M.Quiet);

            // Régua visual com os 10 emblemas
            float itemW = 116f;
            float gap = 11.5f;
            for (int i = 0; i < 10; i++)
            {
                var tier = RankSystemUI.Tiers[i];
                float x = 48f + i * (itemW + gap);
                var slot = Menu.Box(card, "RankSlot_" + i, new Rect(x, 456, itemW, 212));
                var bg = Menu.Paint(slot, M.Ground, M.Face);
                _rankStripBg[i] = bg;

                var imgBox = Menu.Box(slot, "Icon", new Rect(14, 14, 88, 88));
                var raw = imgBox.gameObject.AddComponent<RawImage>();
                raw.texture = RankSystemUI.GetBadgeTexture(i);
                raw.raycastTarget = false;

                var nameLbl = Menu.Label(slot, new Rect(4, 110, itemW - 8, 44), tier.Name, M.Type.Note, M.Ink, TextAnchor.MiddleCenter, strong: true);
                nameLbl.horizontalOverflow = HorizontalWrapMode.Wrap;
                _rankStripLabel[i] = nameLbl;

                Menu.Label(slot, new Rect(4, 158, itemW - 8, 40), tier.RangeLabel, M.Type.Note, M.Quiet, TextAnchor.MiddleCenter);
            }

            Menu.Paint(Menu.Box(card, "Divider", new Rect(48, 696, 1264, 1)), M.Divider);
            Menu.Label(card, new Rect(48, 716, 1264, 68),
                "Critério de constância: usa exclusivamente registros válidos de retentionProbes com dificuldade fixa, mesma sensibilidade, FOV, ADS e foco.\n"
                + "Exclui estudo individual, erros de habilidade, trocas velocidade×precisão e medições após variação de sensibilidade na sessão.",
                M.Type.Note, M.Quiet, TextAnchor.MiddleLeft);

            _rankDrawer.SetActive(false);
            _rankHeaderBtn.onClick.AddListener(() =>
            {
                RefreshRankDisplay();
                _rankDrawer.SetActive(true);
                onDrawerToggled?.Invoke(true);
            });
            closeBtn.onClick.AddListener(() =>
            {
                _rankDrawer.SetActive(false);
                onDrawerToggled?.Invoke(false);
                _rankHeaderBtn.Select();
            });
        }

        private void RefreshRankDisplay()
        {
            if (_rankHeaderBtn == null) return;
            var eval = RankSystemUI.Evaluate(_profile);
            var tex = RankSystemUI.GetBadgeTexture(eval.TierIndex);

            _rankHeaderIcon.texture = tex;
            _rankHeaderTitle.text = eval.TierName;
            _rankHeaderSub.text = eval.StatusText;
            _rankHeaderSub.color = eval.IsCalibrating ? M.Warning : M.Action;

            _rankHeroIcon.texture = tex;
            _rankHeroTitle.text = eval.TierName;
            _rankHeroStatus.text = eval.StatusText;
            _rankHeroStatus.color = eval.IsCalibrating ? M.Warning : M.Action;
            _rankHeroConfig.text = eval.ConfigSummary;
            _rankHeroMeta.text = eval.IsCalibrating
                ? $"Aberturas/provas válidas na configuração atual: {eval.ValidRecords} em {eval.ValidDays} dia(s). Complete {eval.RequiredDays - eval.ValidDays} dia(s) distinto(s) para calibrar."
                : $"Baseado em {eval.ValidRecords} prova(s) válida(s) distribuída(s) em {eval.ValidDays} dia(s) distinto(s). Faixa atual: {RankSystemUI.Tiers[eval.TierIndex].RangeLabel}.";

            for (int i = 0; i < 10; i++)
            {
                bool isCurrent = i == eval.TierIndex;
                _rankStripBg[i].color = isCurrent ? M.Selection : M.Ground;
                _rankStripLabel[i].color = isCurrent ? M.Action : M.Ink;
            }
        }
    }
}
