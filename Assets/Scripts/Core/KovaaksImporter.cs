using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Kinesis.Core
{
    public static class KovaaksImporter
    {
        public const string DefaultStatsPath = @"C:\Program Files (x86)\Steam\steamapps\common\FPSAimTrainer\FPSAimTrainer\stats";

        private struct ParsedCsv
        {
            public string Scenario;
            public string SensScale;
            public float HorizSens;
            public float HitCount;
            public float MissCount;
            public float Kills;
            public float AvgTtk;
            public float Score;
            public DateTime FileTimeUtc;
        }

        public static KovaaksImportSummary ImportIntoProfile(UserProfile profile, string statsDir = DefaultStatsPath)
        {
            var summary = new KovaaksImportSummary
            {
                attempted = true,
                succeeded = false,
                detectedOwSens = profile.settings.owSensitivity > 0.05f ? profile.settings.owSensitivity : 1.6f
            };

            if (string.IsNullOrEmpty(statsDir) || !Directory.Exists(statsDir))
            {
                summary.summaryPt = "Pasta de estatísticas do KovaaK's não encontrada. Calibração inicial será feita ao vivo.";
                profile.kovaaksImport = summary;
                return summary;
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(statsDir, "*.csv", SearchOption.TopDirectoryOnly);
            }
            catch (Exception ex)
            {
                summary.summaryPt = "Não foi possível ler estatísticas do KovaaK's (" + ex.Message + ").";
                profile.kovaaksImport = summary;
                return summary;
            }

            if (files.Length == 0)
            {
                summary.summaryPt = "Nenhum CSV encontrado no KovaaK's. Calibração inicial será feita ao vivo.";
                profile.kovaaksImport = summary;
                return summary;
            }

            var perSkillRatings = new Dictionary<SkillId, List<float>>();
            foreach (SkillId id in SkillCatalog.AllSkills)
                perSkillRatings[id] = new List<float>();

            float latestOwSens = -1f;
            DateTime latestOwSensTime = DateTime.MinValue;
            int mappedCount = 0;
            int parsedCount = 0;
            foreach (string file in files)
            {
                if (!TryParseCsvReadOnly(file, out ParsedCsv parsed))
                    continue;

                parsedCount++;

                if (string.Equals(parsed.SensScale, "Overwatch", StringComparison.OrdinalIgnoreCase)
                    && parsed.HorizSens > 0.1f && parsed.HorizSens < 30f
                    && parsed.FileTimeUtc >= latestOwSensTime)
                {
                    latestOwSens = parsed.HorizSens;
                    latestOwSensTime = parsed.FileTimeUtc;
                }

                List<SkillId> targets = MapScenarioToSkills(parsed.Scenario);
                if (targets.Count == 0)
                    continue;

                mappedCount++;
                float inferredMu = EstimateRatingFromCsv(parsed);
                foreach (SkillId sid in targets)
                    perSkillRatings[sid].Add(inferredMu);
            }

            if (latestOwSens > 0.1f)
            {
                summary.detectedOwSens = latestOwSens;
                profile.settings.owSensitivity = latestOwSens;
            }

            foreach (SkillId id in SkillCatalog.AllSkills)
            {
                SkillState st = profile.GetSkill(id);
                List<float> list = perSkillRatings[id];
                if (list.Count > 0)
                {
                    list.Sort();
                    // Use upper-middle quartile (65th percentile) to reflect capability without outlier fluke
                    int idx = Math.Min(list.Count - 1, (int)(list.Count * 0.65f));
                    float mu = Clamp(list[idx], 38f, 82f);
                    st.ratingMu = mu;
                    st.difficultyLevel = Clamp((mu - 25f) / 65f, 0.30f, 0.75f);
                    st.diffVec.SetUniform(st.difficultyLevel);
                    st.uncertaintySigma = 11f;
                    st.memoryStabilityDays = 3.0f;
                }
                else
                {
                    // Reasonable baseline inferred from global tier if a specific skill wasn't played
                    float globalBase = 50f;
                    st.ratingMu = globalBase;
                    st.difficultyLevel = Clamp((globalBase - 25f) / 65f, 0.35f, 0.62f);
                    st.diffVec.SetUniform(st.difficultyLevel);
                    st.uncertaintySigma = 14f;
                }
            }

            string tierLabel = "Histórico importado";
            summary.succeeded = parsedCount > 0;
            summary.filesParsed = parsedCount;
            summary.scenariosMapped = mappedCount;
            summary.detectedTierLabel = tierLabel;
            summary.summaryPt = $"Importado em modo somente leitura: {parsedCount} arquivos analisados ({mappedCount} mapeados) • Nível a calibrar no Kinesis • Sens OW detectada: {summary.detectedOwSens:0.00}.";
            profile.kovaaksImport = summary;
            return summary;
        }

        private static bool TryParseCsvReadOnly(string path, out ParsedCsv result)
        {
            result = new ParsedCsv
            {
                Scenario = "",
                SensScale = "",
                HorizSens = 0f,
                HitCount = 0f,
                MissCount = 0f,
                Kills = 0f,
                AvgTtk = 0f,
                Score = 0f,
                FileTimeUtc = File.GetLastWriteTimeUtc(path)
            };

            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var sr = new StreamReader(fs))
                {
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        int colon = line.IndexOf(":,", StringComparison.Ordinal);
                        if (colon <= 0) continue;

                        string key = line.Substring(0, colon).Trim();
                        string val = line.Substring(colon + 2).Trim();

                        switch (key)
                        {
                            case "Scenario": result.Scenario = val; break;
                            case "Sens Scale": result.SensScale = val; break;
                            case "Horiz Sens": float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out result.HorizSens); break;
                            case "Hit Count": float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out result.HitCount); break;
                            case "Miss Count": float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out result.MissCount); break;
                            case "Kills": float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out result.Kills); break;
                            case "Avg TTK": float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out result.AvgTtk); break;
                            case "Score": float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out result.Score); break;
                        }
                    }
                }
            }
            catch
            {
                return false;
            }

            if (string.IsNullOrEmpty(result.Scenario))
            {
                string fileName = Path.GetFileNameWithoutExtension(path);
                int sep = fileName.IndexOf(" - ", StringComparison.Ordinal);
                result.Scenario = sep > 0 ? fileName.Substring(0, sep) : fileName;
            }

            return !string.IsNullOrEmpty(result.Scenario);
        }

        public static List<SkillId> MapScenarioToSkills(string scenarioName)
        {
            var list = new List<SkillId>();
            if (string.IsNullOrEmpty(scenarioName)) return list;
            string s = scenarioName.ToLowerInvariant();

            if (s.Contains("smoothsphere") || s.Contains("controlsphere") || s.Contains("rawmousecontrol") || s.Contains("midrange long strafes"))
                list.Add(SkillId.OW_SMOOTH_CONTROL);

            if (s.Contains("fast strafes") || s.Contains("ground") || s.Contains("prediction cancelling") || s.Contains("fuglaa") || s.Contains("plaza") || s.Contains("close fs") || s.Contains("fse"))
                list.Add(SkillId.OW_REACTIVE_STRAFE);

            if (s.Contains("dodge") || s.Contains("movement tracking") || s.Contains("anglestrafe") || s.Contains("duel"))
                list.Add(SkillId.OW_DODGE_DUEL);

            if (s.Contains("pgt") || s.Contains("popcorn") || s.Contains("aether") || s.Contains("air") || s.Contains("vertical"))
            {
                list.Add(SkillId.OW_VERTICAL_AERIAL);
                list.Add(SkillId.OW_PROJECTILE_LEAD);
            }

            if (s.Contains("1w3ts") || s.Contains("1w2ts") || s.Contains("ww5t") || s.Contains("reflex flick") || s.Contains("remclick") || s.Contains("clicking static") || s.Contains("catclick"))
            {
                list.Add(SkillId.VAL_FLICK_CONFIRM);
                list.Add(SkillId.VAL_MICRO_HEAD);
                list.Add(SkillId.VAL_BURST_RECOIL);
            }

            if (s.Contains("pokeball") || s.Contains("micro") || s.Contains("head") || s.Contains("valorant") || s.Contains("peek") || s.Contains("widow") || s.Contains("windowmaker"))
                list.Add(SkillId.VAL_ANGLE_PEEK);

            if (s.Contains("widow") || s.Contains("windowmaker") || s.Contains("scoped") || s.Contains("ads"))
                list.Add(SkillId.SHARED_ADS_PRECISION);

            if (s.Contains("pasu") || s.Contains("popcorn") || s.Contains("whisphere") || s.Contains("float"))
                list.Add(SkillId.SHARED_DYNAMIC_CLICK);

            if (s.Contains("switch") || s.Contains("ts ") || s.Contains("trackstop") || s.Contains("popswitch") || s.Contains("speedswitch") || s.Contains("quadpulse"))
                list.Add(SkillId.SHARED_SWITCH_BURST);

            return list;
        }

        private static float EstimateRatingFromCsv(ParsedCsv csv)
        {
            float n = csv.HitCount + csv.MissCount;
            // Only a weak starting prior. Scenario names are not evidence of rank.
            return n < 20f ? 50f : 50f + (csv.HitCount / n - 0.5f) * 8f;
        }

        private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
    }
}
