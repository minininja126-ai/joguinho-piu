using System;

namespace Kinesis.Core
{
    // One prespecified secondary rate for each trainable task. Higher is worse.
    // It describes execution and can veto a time preference, never create one.
    public static class SkillExecution
    {
        public static string Label(SkillId id)
        {
            switch (id)
            {
                case SkillId.VAL_MICRO_HEAD: return "tiros no corpo";
                case SkillId.VAL_ANGLE_PEEK: return "tiros antecipados";
                case SkillId.VAL_COUNTER_STRAFE: return "sem parada válida";
                case SkillId.VAL_FLICK_CONFIRM: return "impulso fora do alvo";
                case SkillId.VAL_BURST_RECOIL: return "limite de rajada excedido";
                case SkillId.OW_REACTIVE_STRAFE: return "fora após inversão";
                case SkillId.OW_SMOOTH_CONTROL: return "velocidade fora da faixa";
                case SkillId.OW_VERTICAL_AERIAL: return "fora da faixa vertical";
                case SkillId.OW_DODGE_DUEL: return "perda em movimento";
                case SkillId.OW_PROJECTILE_LEAD: return "fora da previsão estimada";
                case SkillId.SHARED_SWITCH_BURST: return "tempo entre abate e contato";
                case SkillId.SHARED_DYNAMIC_CLICK: return "alvos expirados";
                case SkillId.SHARED_ADS_PRECISION: return "tiros sem zoom";
                default: return "";
            }
        }

        public static bool TryMeasure(SkillId id, KinematicSummary k, out float rate)
        {
            rate=0;
            if (k==null || !k.qualified) return false;
            float shots=Math.Max(1,k.shots);
            switch (id)
            {
                case SkillId.VAL_MICRO_HEAD:
                    if (k.shots<12) return false;
                    rate=k.bodyErrors/shots; break;
                case SkillId.VAL_ANGLE_PEEK:
                    if (k.shots<12) return false;
                    rate=k.falseStarts/shots; break;
                case SkillId.VAL_COUNTER_STRAFE:
                    if (k.shots<12) return false;
                    rate=k.missingStopShots/shots; break;
                case SkillId.VAL_FLICK_CONFIRM:
                    if (k.dspStationaryFlicks<6 || k.flickMicrostructureMasked) return false;
                    rate=k.dspPrimaryErrorRate; break;
                case SkillId.VAL_BURST_RECOIL:
                    if (k.shots<12) return false;
                    rate=k.recoilViolationRate; break;
                case SkillId.OW_REACTIVE_STRAFE:
                    if (k.postReversalSeconds<2) return false;
                    rate=1-k.postReversalAccuracy; break;
                case SkillId.OW_SMOOTH_CONTROL:
                    if (k.speedEvaluatedSeconds<5) return false;
                    rate=1-k.trackingSpeedMatchShare; break;
                case SkillId.OW_VERTICAL_AERIAL:
                    if (k.verticalSeconds<15) return false;
                    rate=k.verticalOutsideSeconds/k.verticalSeconds; break;
                case SkillId.OW_DODGE_DUEL:
                    if (k.dodgeSeconds<5 || k.movementChanges<2) return false;
                    rate=k.dodgeMissSeconds/k.dodgeSeconds; break;
                case SkillId.OW_PROJECTILE_LEAD:
                    if (k.leadEvaluated<12) return false;
                    rate=(float)k.leadOutside/k.leadEvaluated; break;
                case SkillId.SHARED_SWITCH_BURST:
                    if (k.kills<6 || k.eligibleSeconds<20) return false;
                    rate=k.switchWaitSeconds/k.eligibleSeconds; break;
                case SkillId.SHARED_DYNAMIC_CLICK:
                    if (k.firstClicks<12) return false;
                    rate=(float)k.timeouts/k.firstClicks; break;
                case SkillId.SHARED_ADS_PRECISION:
                    if (k.shots<12) return false;
                    rate=k.missingZoomShots/shots; break;
                default: return false;
            }
            return rate>=0 && rate<=1;
        }

        public static string Latest(UserProfile p, SkillId id)
        {
            string label=Label(id);
            if (label.Length==0) return "";
            var role=id==SkillId.VAL_FLICK_CONFIRM || id==SkillId.OW_REACTIVE_STRAFE ?
                BlockRole.DailyCalibration : BlockRole.SkillCheck;
            var list=AdaptiveCoach.History(p,id,role);
            if (list.Count==0) return "";
            var h=list[list.Count-1];
            return h.hasSkillError ? $"   •   {label} {h.skillErrorRate:P0}" : "";
        }
    }
}
