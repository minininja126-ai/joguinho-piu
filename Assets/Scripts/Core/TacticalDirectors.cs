using System;
using System.Collections.Generic;

namespace Kinesis.Core
{
    public enum HoldDotPhase
    {
        Off = 0,
        WaitingForCenter = 1,
        Holding = 2,
        Foreperiod = 3,
        Released = 4
    }

    /// <summary>
    /// Psychophysics variable-foreperiod hold anchor (inspired by hold-dot paradigms).
    /// Prevents rhythmic spawn anticipation and crosshair drift before peek events.
    /// Never used on standardized retention probes.
    /// </summary>
    public sealed class HoldDotGate
    {
        public float RadiusDeg { get; }
        public float ReadySec { get; }
        public float WaitMinSec { get; }
        public float WaitMaxSec { get; }
        public float GraceSec { get; }

        public HoldDotPhase Phase { get; private set; } = HoldDotPhase.Off;
        public bool IsOnDot { get; private set; }
        public float InsideSec { get; private set; }
        public float OutsideSec { get; private set; }
        public float ForeperiodRemainingSec { get; private set; }
        public int ReleasedCount { get; private set; }

        public bool IsHolding => Phase == HoldDotPhase.WaitingForCenter || Phase == HoldDotPhase.Holding || Phase == HoldDotPhase.Foreperiod;

        public HoldDotGate(
            float radiusDeg = 3.6f,
            float readySec = 0.24f,
            float waitMinSec = 0.22f,
            float waitMaxSec = 0.82f,
            float graceSec = 0.15f)
        {
            RadiusDeg = Math.Max(0.5f, radiusDeg);
            ReadySec = Math.Max(0.05f, readySec);
            WaitMinSec = Math.Max(0f, waitMinSec);
            WaitMaxSec = Math.Max(WaitMinSec, waitMaxSec);
            GraceSec = Math.Max(0.02f, graceSec);
        }

        public void Disable()
        {
            Phase = HoldDotPhase.Off;
            IsOnDot = false;
            InsideSec = 0f;
            OutsideSec = 0f;
            ForeperiodRemainingSec = 0f;
        }

        public void Arm(Random rng)
        {
            Phase = HoldDotPhase.WaitingForCenter;
            IsOnDot = false;
            InsideSec = 0f;
            OutsideSec = 0f;
            ForeperiodRemainingSec = RollForeperiod(rng);
        }

        /// <summary>
        /// Advances the gate by dt. Returns true while still holding (bot waits behind cover),
        /// and false once released (bot may peek).
        /// </summary>
        public bool Step(float dt, float angularErrorDeg, Random rng)
        {
            if (Phase == HoldDotPhase.Off || Phase == HoldDotPhase.Released)
                return false;
            if (dt <= 0f)
                return true;

            IsOnDot = angularErrorDeg <= RadiusDeg;
            if (IsOnDot)
            {
                InsideSec += dt;
                OutsideSec = 0f;
            }
            else
            {
                OutsideSec += dt;
            }

            if (Phase == HoldDotPhase.WaitingForCenter || Phase == HoldDotPhase.Holding)
            {
                if (!IsOnDot)
                {
                    if (OutsideSec > GraceSec)
                    {
                        InsideSec = 0f;
                        Phase = HoldDotPhase.WaitingForCenter;
                    }
                    return true;
                }

                Phase = HoldDotPhase.Holding;
                if (InsideSec >= ReadySec)
                {
                    Phase = HoldDotPhase.Foreperiod;
                    ForeperiodRemainingSec = RollForeperiod(rng);
                }
                return true;
            }

            // Phase == Foreperiod: must keep crosshair anchored (with brief micro-jitter grace)
            if (!IsOnDot && OutsideSec > GraceSec)
            {
                Phase = HoldDotPhase.WaitingForCenter;
                InsideSec = 0f;
                ForeperiodRemainingSec = RollForeperiod(rng);
                return true;
            }

            ForeperiodRemainingSec -= dt;
            if (ForeperiodRemainingSec <= 1e-5f)
            {
                Phase = HoldDotPhase.Released;
                ForeperiodRemainingSec = 0f;
                ReleasedCount++;
                return false;
            }
            return true;
        }

        private float RollForeperiod(Random rng)
        {
            if (WaitMaxSec <= WaitMinSec) return WaitMinSec;
            double u = rng != null ? rng.NextDouble() : 0.5;
            return WaitMinSec + (float)u * (WaitMaxSec - WaitMinSec);
        }
    }

    /// <summary>
    /// Post-kill trade pressure director for multi-target switching blocks (non-probe only).
    /// Scores off-crosshair respawn angles (26-75 deg off gaze, >=18 deg from live bots),
    /// adapts stagger pacing to recent TTK, and injects occasional (~12%) late swings.
    /// </summary>
    public sealed class AutoTradeDirector
    {
        private readonly Queue<float> _recentTtks = new Queue<float>(8);
        private float _recentTtkSum;

        public const float LateSwingProbability = 0.12f;

        public void Reset()
        {
            _recentTtks.Clear();
            _recentTtkSum = 0f;
        }

        public void RecordKillTtk(float ttkSec)
        {
            float clamped = Math.Max(0.12f, Math.Min(4.0f, ttkSec));
            _recentTtks.Enqueue(clamped);
            _recentTtkSum += clamped;
            while (_recentTtks.Count > 6)
                _recentTtkSum -= _recentTtks.Dequeue();
        }

        public float AverageRecentTtkSec => _recentTtks.Count > 0 ? (_recentTtkSum / _recentTtks.Count) : 0.90f;

        public float ComputeRespawnDelay(int visibleBotsRemaining, Random rng, out bool isLateSwing)
        {
            isLateSwing = false;
            rng = rng ?? new Random(1901);

            // Never leave the arena empty for long
            if (visibleBotsRemaining <= 0)
                return 0.10f + (float)rng.NextDouble() * 0.12f;

            float avgTtk = AverageRecentTtkSec;
            float speedScale = _recentTtks.Count >= 3
                ? (avgTtk < 0.70f ? 0.85f : (avgTtk > 1.35f ? 1.15f : 1.0f))
                : 1.0f;

            // ~12% late swing when at least 1 other bot is already active
            if (rng.NextDouble() < LateSwingProbability)
            {
                isLateSwing = true;
                return (1.05f + (float)rng.NextDouble() * 0.60f) * speedScale;
            }

            // Triangular-skewed natural trade stagger (0.14 .. 0.38s)
            float tri = (float)((rng.NextDouble() + rng.NextDouble()) * 0.5);
            return (0.14f + tri * 0.24f) * speedScale;
        }

        public float PickTradeYawDeg(
            float playerYawDeg,
            float halfSpanDeg,
            IReadOnlyList<float> activeBotYawsDeg,
            Random rng)
        {
            rng = rng ?? new Random(1901);
            float clampedHalf = Math.Max(18f, halfSpanDeg);
            const int candidateCount = 10;

            float[] candYaw = new float[candidateCount];
            float[] scores = new float[candidateCount];
            float maxScore = float.NegativeInfinity;

            for (int i = 0; i < candidateCount; i++)
            {
                float y = -clampedHalf + (float)rng.NextDouble() * (clampedHalf * 2f);
                candYaw[i] = y;

                float s = 0f;
                float offCrosshair = Math.Abs(DeltaAngleDeg(playerYawDeg, y));
                if (offCrosshair < 14f) s -= 2.5f;
                else if (offCrosshair >= 26f && offCrosshair <= 75f) s += 2.2f;
                else if (offCrosshair > 110f) s -= 1.2f;

                if (activeBotYawsDeg != null)
                {
                    for (int j = 0; j < activeBotYawsDeg.Count; j++)
                    {
                        float sep = Math.Abs(DeltaAngleDeg(activeBotYawsDeg[j], y));
                        if (sep < 18f) s -= 2.8f;
                        else if (sep >= 28f) s += 0.35f;
                    }
                }

                scores[i] = s;
                if (s > maxScore) maxScore = s;
            }

            double weightSum = 0.0;
            double[] weights = new double[candidateCount];
            for (int i = 0; i < candidateCount; i++)
            {
                double w = Math.Exp((scores[i] - maxScore) * 0.9);
                weights[i] = w;
                weightSum += w;
            }

            double pick = rng.NextDouble() * weightSum;
            for (int i = 0; i < candidateCount; i++)
            {
                pick -= weights[i];
                if (pick <= 0.0) return candYaw[i];
            }
            return candYaw[candidateCount - 1];
        }

        private static float DeltaAngleDeg(float a, float b)
        {
            float d = (b - a) % 360f;
            if (d > 180f) d -= 360f;
            if (d < -180f) d += 360f;
            return d;
        }
    }
}
