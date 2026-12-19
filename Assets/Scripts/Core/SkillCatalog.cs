using System;
using System.Collections.Generic;

namespace Kinesis.Core
{
    public sealed class SkillMetadata
    {
        public SkillId Id;
        public GameAxis Axis;
        public ExerciseMode Mode;
        public string NamePt;
        public string ShortDescPt;
        public bool PlayerMovementEnabled;
        public bool UsesContinuousBeam;
        public float TargetSuccessRate; // Initial working point, not an optimum
    }

    public static class SkillCatalog
    {
        private static readonly Dictionary<SkillId, SkillMetadata> _meta = new Dictionary<SkillId, SkillMetadata>
        {
            {
                SkillId.VAL_REVEAL,
                new SkillMetadata { Id = SkillId.VAL_REVEAL, Axis = GameAxis.Valorant,
                    Mode = ExerciseMode.CounterStrafeClick, NamePt = "Saída da cobertura",
                    ShortDescPt = "Alterne os lados do painel. Pare e confirme na cabeça. No sinal de pausa, espere.",
                    PlayerMovementEnabled = true, TargetSuccessRate = 0.75f }
            },
            {
                SkillId.OW_REACQUIRE,
                new SkillMetadata { Id = SkillId.OW_REACQUIRE, Axis = GameAxis.Overwatch,
                    Mode = ExerciseMode.ReactiveTrack, NamePt = "Retomada visual",
                    ShortDescPt = "Recupere o contato após breves ocultações.", UsesContinuousBeam = true, TargetSuccessRate = 0.55f }
            },
            {
                SkillId.VAL_MICRO_HEAD,
                new SkillMetadata
                {
                    Id = SkillId.VAL_MICRO_HEAD,
                    Axis = GameAxis.Valorant,
                    Mode = ExerciseMode.PrecisionClick,
                    NamePt = "Micro-Ajuste de Cabeça",
                    ShortDescPt = "Correções curtas na linha da cabeça para duelos de precisão (Valorant).",
                    PlayerMovementEnabled = false,
                    UsesContinuousBeam = false,
                    TargetSuccessRate = 0.90f
                }
            },
            {
                SkillId.VAL_ANGLE_PEEK,
                new SkillMetadata
                {
                    Id = SkillId.VAL_ANGLE_PEEK,
                    Axis = GameAxis.Valorant,
                    Mode = ExerciseMode.PeekClick,
                    NamePt = "Leitura de Peek e Ângulo",
                    ShortDescPt = "Reação e confirmação rápida quando o alvo abre ângulo (com agachamento ocasional).",
                    PlayerMovementEnabled = false,
                    UsesContinuousBeam = false,
                    TargetSuccessRate = 0.83f
                }
            },
            {
                SkillId.VAL_COUNTER_STRAFE,
                new SkillMetadata
                {
                    Id = SkillId.VAL_COUNTER_STRAFE,
                    Axis = GameAxis.Valorant,
                    Mode = ExerciseMode.CounterStrafeClick,
                    NamePt = "Counter-Strafe + Tiro",
                    ShortDescPt = "Acoplamento entre parar o movimento lateral (A/D) e confirmar o clique.",
                    PlayerMovementEnabled = true,
                    UsesContinuousBeam = false,
                    TargetSuccessRate = 0.82f
                }
            },
            {
                SkillId.VAL_FLICK_CONFIRM,
                new SkillMetadata
                {
                    Id = SkillId.VAL_FLICK_CONFIRM,
                    Axis = GameAxis.Valorant,
                    Mode = ExerciseMode.PrecisionClick,
                    NamePt = "Flick & Confirmação",
                    ShortDescPt = "Impulso balístico rápido seguido de microcorreção limpa sem overshoot.",
                    PlayerMovementEnabled = false,
                    UsesContinuousBeam = false,
                    TargetSuccessRate = 0.90f
                }
            },
            {
                SkillId.VAL_BURST_RECOIL,
                new SkillMetadata
                {
                    Id = SkillId.VAL_BURST_RECOIL,
                    Axis = GameAxis.Valorant,
                    Mode = ExerciseMode.BurstRecoilClick,
                    NamePt = "Burst & Reset de Recoil",
                    ShortDescPt = "Rajadas curtas (2-3 tiros) respeitando a janela de reset de recuo com counter-strafe.",
                    PlayerMovementEnabled = true,
                    UsesContinuousBeam = false,
                    TargetSuccessRate = 0.80f
                }
            },
            {
                SkillId.OW_REACTIVE_STRAFE,
                new SkillMetadata
                {
                    Id = SkillId.OW_REACTIVE_STRAFE,
                    Axis = GameAxis.Overwatch,
                    Mode = ExerciseMode.ReactiveTrack,
                    NamePt = "Tracking Reativo (Strafe)",
                    ShortDescPt = "Acompanhe mudanças de direção e altura.",
                    PlayerMovementEnabled = false,
                    UsesContinuousBeam = true,
                    TargetSuccessRate = 0.60f
                }
            },
            {
                SkillId.OW_SMOOTH_CONTROL,
                new SkillMetadata
                {
                    Id = SkillId.OW_SMOOTH_CONTROL,
                    Axis = GameAxis.Overwatch,
                    Mode = ExerciseMode.SmoothTrack,
                    NamePt = "Controle Fino & Suavidade",
                    ShortDescPt = "Estabilidade da velocidade angular em curvas contínuas com redução de tremor.",
                    PlayerMovementEnabled = false,
                    UsesContinuousBeam = true,
                    TargetSuccessRate = 0.66f
                }
            },
            {
                SkillId.OW_VERTICAL_AERIAL,
                new SkillMetadata
                {
                    Id = SkillId.OW_VERTICAL_AERIAL,
                    Axis = GameAxis.Overwatch,
                    Mode = ExerciseMode.AerialTrack,
                    NamePt = "Leitura Aérea e Vertical",
                    ShortDescPt = "Acompanhamento de arcos balísticos, saltos e mudanças rápidas de elevação.",
                    PlayerMovementEnabled = false,
                    UsesContinuousBeam = true,
                    TargetSuccessRate = 0.60f
                }
            },
            {
                SkillId.OW_DODGE_DUEL,
                new SkillMetadata
                {
                    Id = SkillId.OW_DODGE_DUEL,
                    Axis = GameAxis.Overwatch,
                    Mode = ExerciseMode.DodgeTrack,
                    NamePt = "Duelo com Esquiva (Dodge)",
                    ShortDescPt = "Compensar seu próprio strafe (A/D) enquanto rastreia alvo com crouch-spam.",
                    PlayerMovementEnabled = true,
                    UsesContinuousBeam = true,
                    TargetSuccessRate = 0.58f
                }
            },
            {
                SkillId.OW_PROJECTILE_LEAD,
                new SkillMetadata
                {
                    Id = SkillId.OW_PROJECTILE_LEAD,
                    Axis = GameAxis.Overwatch,
                    Mode = ExerciseMode.ProjectileLead,
                    NamePt = "Leitura de Projétil (Lead)",
                    ShortDescPt = "Antecipação balística real para armas de projétil em alvos com movimento lateral.",
                    PlayerMovementEnabled = false,
                    UsesContinuousBeam = false,
                    TargetSuccessRate = 0.56f
                }
            },
            {
                SkillId.SHARED_SWITCH_BURST,
                new SkillMetadata
                {
                    Id = SkillId.SHARED_SWITCH_BURST,
                    Axis = GameAxis.Shared,
                    Mode = ExerciseMode.TargetSwitch,
                    NamePt = "Target Switching Rápido",
                    ShortDescPt = "Transição rápida entre múltiplos alvos móveis até confirmação de abate.",
                    PlayerMovementEnabled = false,
                    UsesContinuousBeam = true,
                    TargetSuccessRate = 0.76f
                }
            },
            {
                SkillId.SHARED_DYNAMIC_CLICK,
                new SkillMetadata
                {
                    Id = SkillId.SHARED_DYNAMIC_CLICK,
                    Axis = GameAxis.Shared,
                    Mode = ExerciseMode.DynamicClick,
                    NamePt = "Clique Dinâmico 3D",
                    ShortDescPt = "Timing de clique em alvos pequenos com trajetória contínua e saltos.",
                    PlayerMovementEnabled = false,
                    UsesContinuousBeam = false,
                    TargetSuccessRate = 0.74f
                }
            },
            {
                SkillId.SHARED_ADS_PRECISION,
                new SkillMetadata
                {
                    Id = SkillId.SHARED_ADS_PRECISION,
                    Axis = GameAxis.Shared,
                    Mode = ExerciseMode.AdsScopeClick,
                    NamePt = "Precisão com Zoom (ADS)",
                    ShortDescPt = "Precisão com zoom genérico. Segure o botão direito.",
                    PlayerMovementEnabled = false,
                    UsesContinuousBeam = false,
                    TargetSuccessRate = 0.82f
                }
            }
        };

        public static readonly SkillId[] AllSkills = (SkillId[])Enum.GetValues(typeof(SkillId));

        public static SkillMetadata GetMeta(SkillId id) => _meta[id];

        public static string AxisLabelPt(GameAxis axis)
        {
            switch (axis)
            {
                case GameAxis.Valorant: return "Valorant";
                case GameAxis.Overwatch: return "Overwatch";
                default: return "Base Comum";
            }
        }

        public static bool IsTrack(SkillId id) => GetMeta(id).UsesContinuousBeam && GetMeta(id).Mode != ExerciseMode.TargetSwitch;
        public static bool HeadOnly(SkillId id) => id == SkillId.VAL_MICRO_HEAD || id == SkillId.VAL_REVEAL;
        public static bool NeedsStop(SkillId id) => id == SkillId.VAL_COUNTER_STRAFE || id == SkillId.VAL_REVEAL || id == SkillId.VAL_BURST_RECOIL;
        public static bool TimedClick(SkillId id) => id == SkillId.VAL_FLICK_CONFIRM || id == SkillId.VAL_MICRO_HEAD || id == SkillId.SHARED_DYNAMIC_CLICK;
        public static bool CountsHit(SkillId id, bool head, bool moved, bool stopped, bool zoomed)
            => (!HeadOnly(id) || head) && (!NeedsStop(id) || (moved && stopped)) && (id != SkillId.SHARED_ADS_PRECISION || zoomed);

        private static float Lerp(float a, float b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return a + (b - a) * t;
        }

        public static BotPatternParams BuildBotParams(
            SkillId id,
            float difficulty01,
            SkillState state,
            bool isStandardizedProbe,
            int deterministicSeed)
        {
            var vec = new DifficultyVector();
            vec.SetUniform(difficulty01);
            return BuildBotParams(id, vec, state, isStandardizedProbe, deterministicSeed);
        }

        public static BotPatternParams BuildBotParams(
            SkillId id,
            DifficultyVector diffVec,
            SkillState state,
            bool isStandardizedProbe,
            int deterministicSeed)
        {
            float dSize = isStandardizedProbe ? 0.55f : Clamp01(diffVec != null ? diffVec.sizeDiff : 0.45f);
            float dSpeed = isStandardizedProbe ? 0.55f : Clamp01(diffVec != null ? diffVec.speedDiff : 0.45f);
            float dEntropy = isStandardizedProbe ? 0.55f : Clamp01(diffVec != null ? diffVec.entropyDiff : 0.45f);

            var p = new BotPatternParams
            {
                deterministicSeed = deterministicSeed
            };

            // A given vector must produce comparable conditions, independent of a previous diagnosis.

            switch (id)
            {
                case SkillId.VAL_REVEAL:
                    p.useHumanoid = true;
                    p.targetRadius = 0.23f;
                    p.headRadius = Lerp(0.16f, 0.11f, dSize);
                    p.spawnDistMin = 13f;
                    p.spawnDistMax = 17f;
                    p.requiredStopSpeed = 0.45f;
                    p.targetHp = 1f;
                    break;

                case SkillId.VAL_MICRO_HEAD:
                    p.useHumanoid = true;
                    p.targetRadius = Lerp(0.24f, 0.13f, dSize);
                    p.headRadius = Lerp(0.145f, 0.088f, dSize);
                    p.spawnDistMin = 15f;
                    p.spawnDistMax = 21f;
                    p.horizontalAngleSpan = Lerp(16f, 11f, dSize);
                    p.verticalAngleSpan = 4.5f;
                    p.moveSpeedMin = Lerp(0.8f, 2.2f, dSpeed);
                    p.moveSpeedMax = Lerp(1.4f, 3.0f, dSpeed);
                    p.reversalIntervalMin = Lerp(0.55f, 0.35f, dEntropy);
                    p.reversalIntervalMax = Lerp(1.25f, 0.85f, dEntropy);
                    p.targetCount = 1;
                    p.targetHp = 1f;
                    break;

                case SkillId.VAL_ANGLE_PEEK:
                    p.useHumanoid = true;
                    p.targetRadius = Lerp(0.27f, 0.17f, dSize);
                    p.headRadius = Lerp(0.15f, 0.105f, dSize);
                    p.spawnDistMin = 12.5f;
                    p.spawnDistMax = 18.5f;
                    p.horizontalAngleSpan = 34f;
                    p.verticalAngleSpan = 2f;
                    p.moveSpeedMin = Lerp(3.6f, 5.6f, dSpeed);
                    p.moveSpeedMax = Lerp(4.4f, 6.4f, dSpeed);
                    p.peekDuration = Lerp(0.88f, 0.46f, dSpeed);
                    p.crouchSpamRate = Lerp(0.15f, 0.40f, dEntropy);
                    p.jigglePeekRate = Lerp(0.18f, 0.45f, dEntropy);
                    p.targetCount = 1;
                    p.targetHp = 1f;
                    break;

                case SkillId.VAL_COUNTER_STRAFE:
                    p.useHumanoid = true;
                    p.targetRadius = Lerp(0.26f, 0.16f, dSize);
                    p.headRadius = Lerp(0.15f, 0.10f, dSize);
                    p.spawnDistMin = 14f;
                    p.spawnDistMax = 20f;
                    p.horizontalAngleSpan = Lerp(28f, 40f, dEntropy);
                    p.verticalAngleSpan = 3f;
                    p.moveSpeedMin = Lerp(0.6f, 2.0f, dSpeed);
                    p.moveSpeedMax = Lerp(1.2f, 2.8f, dSpeed);
                    p.reversalIntervalMin = 0.6f;
                    p.reversalIntervalMax = 1.4f;
                    p.requiredStopSpeed = Lerp(0.55f, 0.25f, dEntropy);
                    p.targetCount = 1;
                    p.targetHp = 1f;
                    break;

                case SkillId.VAL_FLICK_CONFIRM:
                    p.useHumanoid = false;
                    p.targetRadius = Lerp(0.32f, 0.15f, dSize);
                    p.headRadius = p.targetRadius;
                    p.spawnDistMin = 15f;
                    p.spawnDistMax = 22f;
                    p.horizontalAngleSpan = Lerp(42f, 66f, dSpeed);
                    p.verticalAngleSpan = Lerp(12f, 22f, dEntropy);
                    p.moveSpeedMin = 0f;
                    p.moveSpeedMax = 0f;
                    p.targetCount = 1;
                    p.targetHp = 1f;
                    break;

                case SkillId.VAL_BURST_RECOIL:
                    p.useHumanoid = true;
                    p.targetRadius = Lerp(0.27f, 0.17f, dSize);
                    p.headRadius = Lerp(0.15f, 0.105f, dSize);
                    p.spawnDistMin = 15f;
                    p.spawnDistMax = 21f;
                    p.horizontalAngleSpan = 38f;
                    p.verticalAngleSpan = 3f;
                    p.moveSpeedMin = Lerp(1.6f, 3.6f, dSpeed);
                    p.moveSpeedMax = Lerp(2.4f, 4.4f, dSpeed);
                    p.reversalIntervalMin = Lerp(0.75f, 0.42f, dEntropy);
                    p.reversalIntervalMax = Lerp(1.5f, 0.95f, dEntropy);
                    p.crouchSpamRate = Lerp(0.10f, 0.30f, dEntropy);
                    p.requiredStopSpeed = 0.45f;
                    p.recoilResetSec = Lerp(0.34f, 0.44f, dEntropy);
                    p.maxBurstBeforeSpread = 2;
                    p.targetCount = 1;
                    p.targetHp = 80f; // 2 body shots or 1 headshot
                    break;

                case SkillId.OW_REACQUIRE:
                case SkillId.OW_REACTIVE_STRAFE:
                    p.useHumanoid = true;
                    p.archetypeScale = Lerp(1.05f, 0.88f, dSize);
                    p.targetRadius = Lerp(0.36f, 0.21f, dSize);
                    p.headRadius = Lerp(0.18f, 0.115f, dSize);
                    p.spawnDistMin = 9f;
                    p.spawnDistMax = 14f;
                    p.horizontalAngleSpan = 55f;
                    p.verticalAngleSpan = 8f;
                    p.moveSpeedMin = Lerp(4.4f, 7.8f, dSpeed);
                    p.moveSpeedMax = Lerp(5.8f, 9.4f, dSpeed);
                    p.accel = Lerp(28f, 52f, dSpeed);
                    p.reversalIntervalMin = Lerp(0.30f, 0.16f, dEntropy);
                    p.reversalIntervalMax = Lerp(0.95f, 0.58f, dEntropy);
                    p.crouchSpamRate = id==SkillId.OW_REACQUIRE ? 0 : Lerp(0.18f, 0.55f, dEntropy);
                    p.depthStrafeSpan = Lerp(1.2f, 2.4f, dEntropy);
                    p.targetCount = 1;
                    p.targetHp = 100000f;
                    break;

                case SkillId.OW_SMOOTH_CONTROL:
                    p.useHumanoid = false;
                    p.targetRadius = Lerp(0.34f, 0.18f, dSize);
                    p.headRadius = p.targetRadius;
                    p.spawnDistMin = 13f;
                    p.spawnDistMax = 18f;
                    p.horizontalAngleSpan = 62f;
                    p.verticalAngleSpan = 20f;
                    p.moveSpeedMin = Lerp(3.2f, 6.2f, dSpeed);
                    p.moveSpeedMax = Lerp(4.6f, 8.2f, dSpeed);
                    p.accel = Lerp(10f, 18f, dSpeed);
                    p.reversalIntervalMin = Lerp(1.15f, 0.70f, dEntropy);
                    p.reversalIntervalMax = Lerp(2.4f, 1.55f, dEntropy);
                    p.targetCount = 1;
                    p.targetHp = 100000f;
                    break;

                case SkillId.OW_VERTICAL_AERIAL:
                    p.useHumanoid = true;
                    p.useSustainedFlight = true;
                    p.depthStrafeSpan = 1.6f;
                    p.targetRadius = Lerp(0.36f, 0.22f, dSize);
                    p.headRadius = Lerp(0.18f, 0.12f, dSize);
                    p.spawnDistMin = 12f;
                    p.spawnDistMax = 18f;
                    p.horizontalAngleSpan = 56f;
                    p.verticalAngleSpan = 34f;
                    p.moveSpeedMin = Lerp(3.8f, 6.8f, dSpeed);
                    p.moveSpeedMax = Lerp(5.2f, 8.6f, dSpeed);
                    p.accel = Lerp(16f, 30f, dSpeed);
                    p.reversalIntervalMin = Lerp(0.75f, 0.45f, dEntropy);
                    p.reversalIntervalMax = Lerp(1.65f, 1.15f, dEntropy);
                    p.jumpRate = Lerp(0.45f, 0.90f, dEntropy);
                    p.targetCount = 1;
                    p.targetHp = 100000f;
                    break;

                case SkillId.OW_DODGE_DUEL:
                    p.useHumanoid = true;
                    p.archetypeScale = Lerp(1.05f, 0.90f, dSize);
                    p.targetRadius = Lerp(0.36f, 0.22f, dSize);
                    p.headRadius = Lerp(0.18f, 0.12f, dSize);
                    p.spawnDistMin = 9f;
                    p.spawnDistMax = 14f;
                    p.horizontalAngleSpan = 55f;
                    p.verticalAngleSpan = 10f;
                    p.moveSpeedMin = Lerp(4.0f, 7.0f, dSpeed);
                    p.moveSpeedMax = Lerp(5.2f, 8.5f, dSpeed);
                    p.accel = Lerp(24f, 44f, dSpeed);
                    p.reversalIntervalMin = Lerp(0.35f, 0.20f, dEntropy);
                    p.reversalIntervalMax = Lerp(1.05f, 0.65f, dEntropy);
                    p.crouchSpamRate = Lerp(0.15f, 0.45f, dEntropy);
                    p.depthStrafeSpan = Lerp(1.2f, 2.4f, dEntropy);
                    p.targetCount = 1;
                    p.targetHp = 100000f;
                    break;

                case SkillId.OW_PROJECTILE_LEAD:
                    p.useHumanoid = true;
                    p.targetRadius = Lerp(0.40f, 0.25f, dSize);
                    p.headRadius = Lerp(0.20f, 0.13f, dSize);
                    p.spawnDistMin = 15f;
                    p.spawnDistMax = 22f;
                    p.horizontalAngleSpan = 56f;
                    p.verticalAngleSpan = 12f;
                    p.moveSpeedMin = Lerp(4.5f, 7.2f, dSpeed);
                    p.moveSpeedMax = Lerp(5.6f, 8.4f, dSpeed);
                    p.accel = 20f;
                    p.reversalIntervalMin = Lerp(0.85f, 0.48f, dEntropy);
                    p.reversalIntervalMax = Lerp(1.75f, 1.05f, dEntropy);
                    p.jumpRate = Lerp(0.15f, 0.45f, dEntropy);
                    p.projectileSpeed = Lerp(62f, 46f, dEntropy);
                    p.projectileGravity = dEntropy > 0.55f ? 9.8f : 0f;
                    p.targetCount = 1;
                    p.targetHp = 100f; // 100 headshot / 50 bodyshot
                    break;

                case SkillId.SHARED_SWITCH_BURST:
                    p.useHumanoid = true;
                    p.targetRadius = Lerp(0.38f, 0.23f, dSize);
                    p.headRadius = Lerp(0.19f, 0.125f, dSize);
                    p.spawnDistMin = 13f;
                    p.spawnDistMax = 21f;
                    p.horizontalAngleSpan = Lerp(65f, 92f, dSpeed);
                    p.verticalAngleSpan = Lerp(18f, 28f, dEntropy);
                    p.moveSpeedMin = Lerp(2.8f, 5.6f, dSpeed);
                    p.moveSpeedMax = Lerp(3.8f, 6.8f, dSpeed);
                    p.accel = 22f;
                    p.reversalIntervalMin = 0.65f;
                    p.reversalIntervalMax = 1.5f;
                    p.jumpRate = Lerp(0.1f, 0.35f, dEntropy);
                    p.targetCount = 3;
                    p.targetHp = Lerp(55f, 75f, dSize);
                    break;

                case SkillId.SHARED_DYNAMIC_CLICK:
                    p.useHumanoid = false;
                    p.targetRadius = Lerp(0.34f, 0.19f, dSize);
                    p.headRadius = p.targetRadius;
                    p.spawnDistMin = 13f;
                    p.spawnDistMax = 20f;
                    p.horizontalAngleSpan = 58f;
                    p.verticalAngleSpan = 26f;
                    p.moveSpeedMin = Lerp(3.2f, 5.8f, dSpeed);
                    p.moveSpeedMax = Lerp(4.4f, 7.2f, dSpeed);
                    p.accel = 16f;
                    p.reversalIntervalMin = Lerp(0.95f, 0.55f, dEntropy);
                    p.reversalIntervalMax = Lerp(1.9f, 1.25f, dEntropy);
                    p.jumpRate = Lerp(0.35f, 0.75f, dEntropy);
                    p.targetCount = 1;
                    p.targetHp = 1f;
                    break;

                case SkillId.SHARED_ADS_PRECISION:
                    p.useHumanoid = true;
                    p.targetRadius = Lerp(0.30f, 0.18f, dSize);
                    p.headRadius = Lerp(0.16f, 0.10f, dSize);
                    p.spawnDistMin = 20f;
                    p.spawnDistMax = 24.5f; // Safely inside 26m back wall
                    p.horizontalAngleSpan = 42f;
                    p.verticalAngleSpan = 8f;
                    p.moveSpeedMin = Lerp(2.0f, 4.5f, dSpeed);
                    p.moveSpeedMax = Lerp(3.0f, 5.6f, dSpeed);
                    p.accel = 26f;
                    p.reversalIntervalMin = Lerp(0.70f, 0.38f, dEntropy);
                    p.reversalIntervalMax = Lerp(1.50f, 0.90f, dEntropy);
                    p.adsZoomFovHoriz = 51f; // Matches Widow/Ashe/Operator single-zoom feel
                    p.targetCount = 1;
                    p.targetHp = 1f;
                    break;
            }

            return p;
        }

        private static float Clamp01(float v) => v < 0.05f ? 0.05f : (v > 0.98f ? 0.98f : v);
    }
}
