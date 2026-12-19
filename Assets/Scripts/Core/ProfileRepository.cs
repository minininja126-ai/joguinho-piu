using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Kinesis.Core
{
    public class ProfileRepository
    {
        public string DataDir { get; }
        public string ProfilePath => Path.Combine(DataDir, "profile.json");
        public string SessionsDir => Path.Combine(DataDir, "sessions");

        public ProfileRepository(string dataDir = null)
        {
            DataDir = string.IsNullOrEmpty(dataDir) ? GetDefaultUserDataDir() : dataDir;
            Directory.CreateDirectory(DataDir);
            Directory.CreateDirectory(SessionsDir);
        }

        public static string GetDefaultUserDataDir()
        {
#if UNITY_EDITOR
            // UnityProject sits inside d:\Mygameaim\UnityProject
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
            string parentRoot = Directory.GetParent(projectRoot)?.FullName ?? projectRoot;
            return Path.Combine(parentRoot, "UserData");
#else
            // Build sits at d:\Mygameaim\Build\KinesisAim.exe -> dataPath is ...\Build\KinesisAim_Data
            // Keep UserData cleanly beside Build (d:\Mygameaim\UserData) if parent is Build, else beside exe
            string exeDir = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
            string dirName = Path.GetFileName(exeDir);
            if (string.Equals(dirName, "Build", StringComparison.OrdinalIgnoreCase))
            {
                string root = Directory.GetParent(exeDir)?.FullName ?? exeDir;
                return Path.Combine(root, "UserData");
            }
            return Path.Combine(exeDir, "UserData");
#endif
        }

        public string RecoveryNotice { get; private set; }

        private static UserProfile ReadProfile(string path)
        {
            if (!File.Exists(path)) return null;
            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json) || !json.Contains("\"settings\"") || !json.Contains("\"skills\"")) return null;
            try { return JsonUtility.FromJson<UserProfile>(json); }
            catch (ArgumentException) { return null; }
        }

        public UserProfile LoadOrCreate()
        {
            RecoveryNotice = null;
            bool exists = File.Exists(ProfilePath);
            var loaded = ReadProfile(ProfilePath);
            if (loaded == null && (exists || File.Exists(ProfilePath + ".bak")))
            {
                loaded = ReadProfile(ProfilePath + ".bak") ?? ReadProfile(ProfilePath + ".pre-v4");
                if (loaded == null)
                    throw new IOException("Perfil ilegível e sem cópia válida. O arquivo original foi preservado.");
                EnsureAllSkillsInitialized(loaded);
                string recovered = ProfilePath + ".recovered";
                File.WriteAllText(recovered,JsonUtility.ToJson(loaded,true));
                if (exists) File.Replace(recovered,ProfilePath,ProfilePath+".invalid-"+DateTime.UtcNow.Ticks);
                else File.Move(recovered,ProfilePath);
                RecoveryNotice = "Perfil recuperado da cópia de segurança.";
                Debug.LogWarning(RecoveryNotice);
                return loaded;
            }
            if (loaded != null)
            {
                bool migrate = loaded.version < 4;
                bool save = migrate || loaded.skills == null || loaded.skills.Count < SkillCatalog.AllSkills.Length;
                EnsureAllSkillsInitialized(loaded);
                if (migrate && !File.Exists(ProfilePath+".pre-v4")) File.Copy(ProfilePath,ProfilePath+".pre-v4");
                if (save) SaveProfile(loaded);
                return loaded;
            }

            var profile = new UserProfile
            {
                createdTicks = DateTime.UtcNow.Ticks
            };
            EnsureAllSkillsInitialized(profile);
            SaveProfile(profile);
            return profile;
        }

        public void SaveProfile(UserProfile profile)
        {
            if (profile == null) return;
            EnsureAllSkillsInitialized(profile);
            string json = JsonUtility.ToJson(profile, true);
            AtomicWrite(ProfilePath, json);
        }

        public sealed class StudyExportResult
        {
            public bool studyWritten;
            public bool sensitivityAttempted;
            public bool sensitivityWritten;
            public bool partialFailure;
            public string studyPath = "";
            public string sensitivityPath = "";
            public string message = "";
        }

        public string ExportStudy(UserProfile p) => ExportStudyDetailed(p).message;

        public StudyExportResult ExportStudyDetailed(UserProfile p)
        {
            var result = new StudyExportResult();
            var run = p == null ? null : IndividualStudy.Latest(p);
            if (run == null || run.status == StudyStatus.Active)
            {
                result.message = "Finalize o estudo antes de exportar.";
                return result;
            }
            string name = "estudo_" + run.start + ".json";
            string studyPath = Path.Combine(DataDir, name);
            try
            {
                AtomicWrite(studyPath, JsonUtility.ToJson(run, true), export:true);
                result.studyWritten = true;
                result.studyPath = studyPath;
            }
            catch (IOException)
            {
                result.message = "Falha de escrita. Verifique a pasta UserData.";
                return result;
            }
            catch (UnauthorizedAccessException)
            {
                result.message = "Sem permissão para gravar em UserData.";
                return result;
            }

            var sensitivity = IndividualSensitivity.Analyze(run);
            if (!sensitivity.countsAvailable)
            {
                result.message = "Salvo em UserData/" + name;
                return result;
            }

            string sensName = "sensibilidade_" + run.start + ".json";
            string sensPath = Path.Combine(DataDir, sensName);
            result.sensitivityAttempted = true;
            try
            {
                AtomicWrite(sensPath, JsonUtility.ToJson(sensitivity, true), export:true);
                result.sensitivityWritten = true;
                result.sensitivityPath = sensPath;
                result.message = "Salvo em UserData/" + name + " e UserData/" + sensName;
            }
            catch (IOException)
            {
                result.partialFailure = true;
                result.message = "Salvo em UserData/" + name + ", mas falhou ao gravar " + sensName + ".";
            }
            catch (UnauthorizedAccessException)
            {
                result.partialFailure = true;
                result.message = "Salvo em UserData/" + name + ", mas sem permissão para gravar " + sensName + ".";
            }
            return result;
        }

        public void SaveSession(SessionRecord record)
        {
            if (record == null) return;
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
            string file = Path.Combine(SessionsDir, $"session_{record.sessionIndex:0000}_{stamp}.json");
            string json = JsonUtility.ToJson(record, true);
            AtomicWrite(file, json);
        }

        public List<SessionRecord> LoadRecentSessions(int maxCount = 20)
        {
            var list = new List<SessionRecord>();
            if (!Directory.Exists(SessionsDir)) return list;

            string[] files = Directory.GetFiles(SessionsDir, "session_*.json");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            int start = Math.Max(0, files.Length - maxCount);
            for (int i = files.Length - 1; i >= start; i--)
            {
                try
                {
                    string json = File.ReadAllText(files[i]);
                    var rec = JsonUtility.FromJson<SessionRecord>(json);
                    if (rec != null) list.Add(rec);
                }
                catch { }
            }
            return list;
        }

        private static void EnsureAllSkillsInitialized(UserProfile profile)
        {
            if (profile.individualRuns==null) profile.individualRuns=new List<IndividualRun>();
            if (profile.skills == null) profile.skills = new List<SkillState>();
            if (profile.retentionProbes == null) profile.retentionProbes = new List<RetentionProbeRecord>();
            if (profile.recentFlickTraces == null) profile.recentFlickTraces = new List<FlickTraceRecord>();
            if (profile.matchLogs == null) profile.matchLogs = new List<ExternalMatchRecord>();
            if (profile.settings == null) profile.settings = new UserSettings();
            if (profile.kovaaksImport == null) profile.kovaaksImport = new KovaaksImportSummary();
            if (profile.settings.adsSensScale <= 0.05f) profile.settings.adsSensScale = 1.0f;
            if (profile.settings.sessionDurationMinutes <= 0) profile.settings.sessionDurationMinutes = 30;
            if (profile.settings.customDurationMinutes < 5 || profile.settings.customDurationMinutes > 90)
                profile.settings.customDurationMinutes = 30;
            if (profile.settings.targetFps < 0)
                profile.settings.targetFps = 0;
            if (!DisplaySettingsPolicy.IsValidMode(profile.settings.displayMode))
            {
                profile.settings.displayMode = DisplayModeSetting.FullScreenWindow;
                profile.settings.displayConfigured = false;
            }

            int priorVersion = profile.version;

            // Compute average rating of already-present skills to seed any newly added skills fairly
            float avgMu = 50f;
            if (profile.skills.Count > 0)
            {
                float sum = 0f;
                for (int i = 0; i < profile.skills.Count; i++) sum += profile.skills[i].ratingMu;
                avgMu = sum / profile.skills.Count;
            }

            foreach (SkillId id in SkillCatalog.AllSkills)
            {
                bool existed = false;
                for (int i = 0; i < profile.skills.Count; i++)
                {
                    if (profile.skills[i].skillId == id)
                    {
                        existed = true;
                        break;
                    }
                }
                SkillState st = profile.GetSkill(id);
                if (!existed && profile.skills.Count > 1)
                {
                    st.ratingMu = avgMu;
                    st.difficultyLevel = Mathf.Clamp((avgMu - 25f) / 65f, 0.35f, 0.72f);
                    st.uncertaintySigma = 13f;
                    if (st.diffVec == null) st.diffVec = new DifficultyVector();
                    st.diffVec.SetUniform(st.difficultyLevel);
                }
                if (st.diffVec == null || !st.diffVec.IsInitialized())
                {
                    st.diffVec = new DifficultyVector();
                    st.diffVec.SetUniform(st.difficultyLevel);
                }
                else if (priorVersion < 3 && st.practiceCount == 0 && Math.Abs(st.diffVec.Composite - st.difficultyLevel) > 0.04f)
                {
                    // Fix v2 migration where difficultyLevel was seeded from avgMu (~0.62) while diffVec stayed at default 0.45
                    st.diffVec.SetUniform(st.difficultyLevel);
                }
            }
            if (priorVersion < 4)
            {
                profile.sessionsStarted = profile.totalSessionsCompleted;
                // Retain the old counters, matches and history. Never use v3 trajectories to coach.
                profile.settings.allowSensVariability = false;
                profile.recentFlickTraces.Clear();
                profile.kovaaksImport.detectedTierLabel = "Histórico importado";
                profile.kovaaksImport.summaryPt = $"{profile.kovaaksImport.filesParsed} arquivos. Nível a calibrar no Kinesis.";
                for (int i = 0; i < profile.skills.Count; i++)
                {
                    var old = profile.skills[i];
                    profile.skills[i] = new SkillState(old.skillId) {
                        practiceCount = old.practiceCount, lastPracticedTicks = old.lastPracticedTicks,
                        diffVec = old.diffVec, difficultyLevel = old.diffVec.Composite,
                        ratingMu = 50f + (old.diffVec.Composite - 0.5f) * 10f
                    };
                }
            }
            profile.version = 4;
        }

        private static void AtomicWrite(string targetPath, string content, bool export=false)
        {
            string dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            // Export cleanup must never remove a file belonging to another write.
            string tmpPath = targetPath + (export ? "." + Guid.NewGuid().ToString("N") : "") + ".tmp";
            try
            {
                File.WriteAllText(tmpPath, content);
                if (File.Exists(targetPath)) File.Replace(tmpPath, targetPath, targetPath + ".bak");
                else File.Move(tmpPath, targetPath);
            }
            catch
            {
                if (export)
                {
                    try { File.Delete(tmpPath); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                throw;
            }
        }
    }
}
