using System;

namespace Kinesis.Core
{
    /// <summary>
    /// Pacote 1 adaptive spatial & anti-autopilot engine:
    /// 1) 3x3 Thompson-sampling spatial bandit (conjugate Gaussian posteriors over regional flick deficits).
    /// 2) Reciprocal directional strafe-hold multipliers so bots train the player's weaker left/right side.
    /// 3) Exact-discretization Ornstein-Uhlenbeck process for smooth inter-block anti-autopilot modulation.
    ///
    /// INVARIANT: All spatial skew, directional bias, and OU modulation are STRICTLY DISABLED
    /// when isStandardizedProbe == true so baseline/retention/transfer comparisons remain 100% fixed.
    /// </summary>
    public static class SpatialAdaptiveDirector
    {
        public const int GridCols = 3;
        public const int GridRows = 3;
        public const int CellCount = 9;
        public const int MinUpdatesForBandit = 2;
        public const int MinBlocksForDirectionalBias = 2;
        public const float FocusWeight = 0.45f;

        // Cells refer to a movement from the current crosshair, not a world position.
        public static int MovementCell(float deltaYaw, float deltaPitch, float p90)
        {
            float amplitude = (float)Math.Sqrt(deltaYaw * deltaYaw + deltaPitch * deltaPitch);
            float scale = Math.Min(1f, amplitude / Math.Max(1f,p90)) /
                Math.Max(1e-6f, Math.Max(Math.Abs(deltaYaw),Math.Abs(deltaPitch)));
            int column = Math.Max(0, Math.Min(2,(int)Math.Round(1.0 + deltaYaw*scale)));
            int row = Math.Max(0, Math.Min(2,(int)Math.Round(1.0 + deltaPitch*scale)));
            return row * GridCols + column;
        }

        private static readonly string[] CellLabelsPt =
        {
            "Inferior-Esq", "Inferior-Centro", "Inferior-Dir",
            "Centro-Esq", "Centro", "Centro-Dir",
            "Superior-Esq", "Superior-Centro", "Superior-Dir"
        };

        public static string GetCellLabelPt(int cellIndex)
        {
            if (cellIndex < 0 || cellIndex >= CellLabelsPt.Length) return "Centro";
            return CellLabelsPt[cellIndex];
        }

        public static void EnsureInitialized(SkillState s)
        {
            if (s == null) return;
            if (s.spatialMean == null || s.spatialMean.Length != CellCount)
                s.spatialMean = new float[CellCount];

            bool needVarReset = s.spatialVar == null || s.spatialVar.Length != CellCount;
            if (!needVarReset)
            {
                bool anyPositive = false;
                for (int i = 0; i < CellCount; i++)
                    if (s.spatialVar[i] > 0.0001f) { anyPositive = true; break; }
                needVarReset = !anyPositive;
            }
            if (needVarReset)
            {
                s.spatialVar = new float[CellCount];
                for (int i = 0; i < CellCount; i++)
                    s.spatialVar[i] = 1.0f;
            }
        }

        /// <summary>
        /// Conjugate Gaussian posterior update over the 3x3 spatial grid using stationary flick z-deficits.
        /// Adds mild posterior variance drift each block so stale weak spots decay as skill improves.
        /// </summary>
        public static void UpdateSpatialBandit(SkillState s, KinematicSummary k)
        {
            if (s == null || k == null || k.dspStationaryFlicks < 6) return;
            if (k.spatialDeficitZ == null || k.spatialCellCounts == null ||
                k.spatialDeficitZ.Length != CellCount || k.spatialCellCounts.Length != CellCount)
                return;

            EnsureInitialized(s);

            int updatedCells = 0;
            for (int i = 0; i < CellCount; i++)
            {
                if (k.spatialCellCounts[i] >= 2) updatedCells++;
            }
            if (updatedCells < 2) return;

            for (int i = 0; i < CellCount; i++)
            {
                // Mild forgetting toward prior uncertainty between blocks
                float v = Math.Min(1.5f, Math.Max(0.08f, s.spatialVar[i]) + 0.04f);
                float m = s.spatialMean[i];

                int cnt = k.spatialCellCounts[i];
                if (cnt >= 2)
                {
                    float obsNoise = 0.45f / Math.Min(3.0f, cnt / 2.0f);
                    float invOld = 1.0f / v;
                    float invObs = 1.0f / obsNoise;
                    float newVar = 1.0f / (invOld + invObs);
                    float newMean = newVar * (invOld * m + invObs * k.spatialDeficitZ[i]);
                    m = Clamp(newMean, -2.5f, 2.5f);
                    v = Clamp(newVar, 0.08f, 1.5f);
                }

                s.spatialMean[i] = m;
                s.spatialVar[i] = v;
            }
            if (k.spatialAmplitudeP90 > 0f)
                s.spatialAmplitudeP90 = s.spatialAmplitudeP90 <= 0f ? k.spatialAmplitudeP90 :
                    0.70f*s.spatialAmplitudeP90 + 0.30f*k.spatialAmplitudeP90;
            s.spatialUpdates++;
        }

        /// <summary>
        /// Computes spawn probability weights across the 9 cells using Thompson sampling.
        /// Returns exact uniform 1/9 weights on probes or before MinUpdatesForBandit updates.
        /// </summary>
        public static float[] ComputeSpawnWeights(SkillState s, bool isStandardizedProbe, Random rng, out int focusCell)
        {
            var weights = new float[CellCount];
            focusCell = 4;

            if (isStandardizedProbe || s == null || s.spatialUpdates < MinUpdatesForBandit)
            {
                float u = 1.0f / CellCount;
                for (int i = 0; i < CellCount; i++) weights[i] = u;
                return weights;
            }

            EnsureInitialized(s);
            rng = rng ?? new Random(1901);

            int best = 0;
            float bestDraw = float.NegativeInfinity;
            for (int i = 0; i < CellCount; i++)
            {
                float std = (float)Math.Sqrt(Math.Max(0.01f, s.spatialVar[i]));
                float draw = s.spatialMean[i] + std * (float)SampleStdNormal(rng);
                if (draw > bestDraw)
                {
                    bestDraw = draw;
                    best = i;
                }
            }

            focusCell = best;
            weights[best] = FocusWeight;

            float maxOther = float.NegativeInfinity;
            for (int i = 0; i < CellCount; i++)
                if (i != best && s.spatialMean[i] > maxOther)
                    maxOther = s.spatialMean[i];

            double sumExp = 0.0;
            var expBuf = new double[CellCount];
            for (int i = 0; i < CellCount; i++)
            {
                if (i == best) continue;
                expBuf[i] = Math.Exp(s.spatialMean[i] - maxOther);
                sumExp += expBuf[i];
            }

            double rem = 1.0 - FocusWeight;
            for (int i = 0; i < CellCount; i++)
            {
                if (i == best) continue;
                weights[i] = sumExp > 1e-9 ? (float)(expBuf[i] / sumExp * rem) : (float)(rem / (CellCount - 1));
            }

            return weights;
        }

        /// <summary>
        /// Draws a single (row, col) cell for target spawning. Row 0=low, 1=mid, 2=high; Col 0=left, 1=center, 2=right.
        /// </summary>
        public static int SampleCell(SkillState s, bool isStandardizedProbe, Random rng, out int row, out int col)
        {
            rng = rng ?? new Random(1901);
            float[] weights = ComputeSpawnWeights(s, isStandardizedProbe, rng, out _);
            double roll = rng.NextDouble();
            int chosen = CellCount - 1;
            double accum = 0.0;
            for (int i = 0; i < CellCount; i++)
            {
                accum += weights[i];
                if (roll < accum)
                {
                    chosen = i;
                    break;
                }
            }
            row = chosen / GridCols;
            col = chosen % GridCols;
            return chosen;
        }

        /// <summary>
        /// Returns the cell with the highest posterior mean deficit (for UI inspection), or -1 if uninitialized.
        /// </summary>
        public static int GetWeakestCell(SkillState s)
        {
            if (s == null || s.spatialUpdates < MinUpdatesForBandit) return -1;
            EnsureInitialized(s);
            int best = 0;
            for (int i = 1; i < CellCount; i++)
                if (s.spatialMean[i] > s.spatialMean[best]) best = i;
            return best;
        }

        /// <summary>
        /// Aggregates the player's measured left/right directional bias across stationary flick skills.
        /// Positive = left side is weaker; negative = right side is weaker.
        /// </summary>
        public static float ComputeProfileDirectionalBias(UserProfile p, out int totalBiasBlocks)
        {
            totalBiasBlocks = 0;
            if (p == null || p.skills == null) return 0f;

            double weightedSum = 0.0;
            int total = 0;
            for (int i = 0; i < p.skills.Count; i++)
            {
                SkillState st = p.skills[i];
                if (st.directionalBiasBlocks <= 0) continue;
                int w = Math.Min(12, st.directionalBiasBlocks);
                weightedSum += st.emaDirectionalBias * w;
                total += w;
                totalBiasBlocks += st.directionalBiasBlocks;
            }
            return total > 0 ? Clamp((float)(weightedSum / total), -1f, 1f) : 0f;
        }

        /// <summary>
        /// Reciprocal left/right strafe hold multipliers (leftMult * rightMult == 1.0) so bots spend slightly
        /// more time strafing toward the player's weaker side without changing average strafe cadence.
        /// Strictly (1, 1) on standardized probes or when bias is small/unconfirmed.
        /// </summary>
        public static void ComputeStrafeHoldMultipliers(
            UserProfile p,
            bool isStandardizedProbe,
            out float leftHoldMult,
            out float rightHoldMult)
        {
            leftHoldMult = 1.0f;
            rightHoldMult = 1.0f;
            if (isStandardizedProbe || p == null) return;

            float bias = ComputeProfileDirectionalBias(p, out int blocks);
            if (blocks < MinBlocksForDirectionalBias || Math.Abs(bias) < 0.08f) return;

            float b = Clamp(bias, -1f, 1f);
            float rawLeft = b >= 0f ? (1.0f + 0.50f * b) : (1.0f / (1.0f - 0.50f * b));
            leftHoldMult = Clamp(rawLeft, 0.65f, 1.55f);
            rightHoldMult = 1.0f / leftHoldMult;
        }

        /// <summary>
        /// Exact discretization of the Ornstein-Uhlenbeck process:
        ///   X_{t+dt} = mu + (X_t - mu) * exp(-theta * dt) + sigma * sqrt((1 - exp(-2*theta*dt)) / (2*theta)) * N(0, 1)
        /// Smooth, mean-reverting inter-block modulation (zero Euler bias) to prevent autopilot timing lock-in.
        /// </summary>
        public static float StepOrnsteinUhlenbeck(
            float currentX,
            Random rng,
            float theta = 0.35f,
            float mu = 0.0f,
            float sigma = 0.22f,
            float dt = 1.0f)
        {
            rng = rng ?? new Random(1901);
            double th = Math.Max(0.01, theta);
            double e = Math.Exp(-th * Math.Max(0.01, dt));
            double std = Math.Max(0.0, sigma) * Math.Sqrt((1.0 - e * e) / (2.0 * th));
            double next = mu + (currentX - mu) * e + std * SampleStdNormal(rng);
            return Clamp((float)next, -2.5f, 2.5f);
        }

        /// <summary>
        /// Maps OU state to a subtle bounded [0.92, 1.08] rhythm multiplier for non-probe AdaptiveCore blocks.
        /// </summary>
        public static float OuTimingMultiplier(float ouState, bool isStandardizedProbe)
        {
            if (isStandardizedProbe) return 1.0f;
            return 1.0f + 0.08f * (float)Math.Tanh(ouState);
        }

        private static double SampleStdNormal(Random rng)
        {
            double u1 = Math.Max(1e-12, 1.0 - rng.NextDouble());
            double u2 = 1.0 - rng.NextDouble();
            return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}
