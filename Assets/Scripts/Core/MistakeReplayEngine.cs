using System;
using System.Collections.Generic;

namespace Kinesis.Core
{
    public sealed class CorrectedPathPoint
    {
        public float x;
        public float y;
    }

    /// <summary>
    /// Pure-C# Mistake Replay analysis and realistic human minimum-jerk reference generator (Pacote 3B).
    /// Ranks worst flick errors and synthesizes a Flash &amp; Hogan (1985) minimum-jerk trajectory with
    /// realistic visual reaction delay, smooth primary deceleration, and brief target settling dwell.
    /// </summary>
    public static class MistakeReplayEngine
    {
        public static float ComputeMistakeSeverity(FlickTraceRecord trace)
        {
            if (trace == null) return 0f;
            float eff = trace.pathEfficiency < 0f ? 0f : (trace.pathEfficiency > 1f ? 1f : trace.pathEfficiency);
            return Math.Abs(trace.overshootDeg) + 2.5f * (1.0f - eff);
        }

        public static List<int> RankWorstTraces(IReadOnlyList<FlickTraceRecord> traces)
        {
            var indices = new List<int>();
            if (traces == null) return indices;
            for (int i = 0; i < traces.Count; i++)
            {
                if (traces[i] != null && traces[i].xs != null && traces[i].xs.Count >= 2)
                    indices.Add(i);
            }
            indices.Sort((a, b) => ComputeMistakeSeverity(traces[b]).CompareTo(ComputeMistakeSeverity(traces[a])));
            return indices;
        }

        /// <summary>
        /// Evaluates the Flash &amp; Hogan (1985) 5th-order minimum-jerk polynomial s(u) = 10u^3 - 15u^4 + 6u^5.
        /// </summary>
        public static float MinJerkPoly(float u)
        {
            if (u <= 0f) return 0f;
            if (u >= 1f) return 1f;
            float u2 = u * u;
            float u3 = u2 * u;
            return u3 * (10f - 15f * u + 6f * u2);
        }

        /// <summary>
        /// Synthesizes a realistic human corrected flick trajectory from normalized origin (0,0) to target (1,0):
        /// - u in [0.00, 0.14): human visual reaction delay at origin
        /// - u in [0.14, 0.78): smooth minimum-jerk primary movement to 0.93 with subtle natural wrist arc
        /// - u in [0.78, 0.94): smooth minimum-jerk micro-settling to exact center (1.0, 0.0)
        /// - u in [0.94, 1.00]: brief dwell inside target center before click
        /// </summary>
        public static void BuildHumanCorrectedPath(FlickTraceRecord actualTrace, int pointCount, out float[] xs, out float[] ys)
        {
            int n = Math.Max(8, pointCount);
            xs = new float[n];
            ys = new float[n];

            // Subtle natural wrist bow matching the player's arc side (capped at 3.5% of amplitude)
            float peakY = 0f;
            if (actualTrace != null && actualTrace.ys != null)
            {
                for (int i = 0; i < actualTrace.ys.Count; i++)
                {
                    if (Math.Abs(actualTrace.ys[i]) > Math.Abs(peakY))
                        peakY = actualTrace.ys[i];
                }
            }
            float bowY = Math.Sign(peakY) * Math.Min(0.035f, Math.Abs(peakY) * 0.18f);

            for (int i = 0; i < n; i++)
            {
                float u = (float)i / (n - 1);
                SampleHumanCorrectedAt(u, bowY, out xs[i], out ys[i]);
            }
        }

        public static void SampleHumanCorrectedAt(float u01, float bowY, out float x, out float y)
        {
            float u = u01 < 0f ? 0f : (u01 > 1f ? 1f : u01);
            if (u < 0.14f)
            {
                x = 0f;
                y = 0f;
            }
            else if (u < 0.78f)
            {
                float p = (u - 0.14f) / 0.64f;
                float s = MinJerkPoly(p);
                x = 0.93f * s;
                y = bowY * (float)Math.Sin(Math.PI * s);
            }
            else if (u < 0.94f)
            {
                float p = (u - 0.78f) / 0.16f;
                float s = MinJerkPoly(p);
                x = 0.93f + 0.07f * s;
                y = 0f;
            }
            else
            {
                x = 1.0f;
                y = 0f;
            }
        }

        public static void SampleTraceAt(FlickTraceRecord trace, float u01, out float x, out float y)
        {
            if (trace == null || trace.xs == null || trace.xs.Count == 0)
            {
                x = 0f;
                y = 0f;
                return;
            }
            int n = trace.xs.Count;
            if (n == 1)
            {
                x = trace.xs[0];
                y = trace.ys != null && trace.ys.Count > 0 ? trace.ys[0] : 0f;
                return;
            }
            float u = u01 < 0f ? 0f : (u01 > 1f ? 1f : u01);
            float pos = u * (n - 1);
            int lo = (int)Math.Floor(pos);
            int hi = Math.Min(n - 1, lo + 1);
            float frac = pos - lo;
            x = trace.xs[lo] + (trace.xs[hi] - trace.xs[lo]) * frac;
            float yLo = trace.ys != null && lo < trace.ys.Count ? trace.ys[lo] : 0f;
            float yHi = trace.ys != null && hi < trace.ys.Count ? trace.ys[hi] : 0f;
            y = yLo + (yHi - yLo) * frac;
        }

        public static string DiagnoseMistakePt(FlickTraceRecord trace)
        {
            if (trace == null) return "Nenhum traço disponível.";
            string skillName = SkillCatalog.GetMeta(trace.skillId).NamePt;
            float effPct = Math.Max(0f, Math.Min(100f, trace.pathEfficiency * 100f));

            if (trace.overshootDeg > 0.6f)
                return $"{skillName}  •  Overshoot +{trace.overshootDeg:0.00}°  •  Eficiência {effPct:0}% — desaceleração começou tarde; compare seu ponto branco com a curva verde (minimum-jerk).";
            if (trace.overshootDeg < -0.6f)
                return $"{skillName}  •  Undershoot {trace.overshootDeg:0.00}°  •  Eficiência {effPct:0}% — parada primária curta demais; acompanhe o alcance contínuo da referência verde.";
            if (trace.pathEfficiency < 0.82f)
                return $"{skillName}  •  Arco lateral acentuado (eficiência {effPct:0}%) — desvio inicial fora da linha reta antes de corrigir no alvo.";
            return $"{skillName}  •  Execução limpa (desvio {trace.overshootDeg:+0.00;-0.00;0.00}°, eficiência {effPct:0}%) — próximo da referência humana minimum-jerk.";
        }
    }
}
