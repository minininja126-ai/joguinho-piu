using System;
using System.Collections.Generic;
using System.IO;

namespace Kinesis.Core
{
    public enum SoundSlot
    {
        Hit = 0,
        Kill = 1,
        Spawn = 2
    }

    public enum SoundFilter
    {
        Recommended = 0,
        HitsAndPops = 1,
        KillsAndVoice = 2,
        SpawnAndMisc = 3,
        All = 4
    }

    public sealed class SoundOption
    {
        public string Key;
        public string DisplayName;
        public string SourceLabel;
        public string FilePath;
        public bool IsOgg;
        public bool IsCustom;
        public bool IsKovaaks;
    }

    /// <summary>
    /// Strictly read-only discovery and categorization of optional user/KovaaK's audio clips.
    /// Keeps built-in Kinesis defaults and mute options at top so shared builds work with zero external files.
    /// </summary>
    public static class SoundCatalog
    {
        public const string DefaultKey = "";
        public const string MuteKey = "__NONE__";
        public const string DefaultKovaaksSoundsPath = @"C:\Program Files (x86)\Steam\steamapps\common\FPSAimTrainer\FPSAimTrainer\sounds";

        private static readonly string[] AlternateKovaaksPaths =
        {
            @"D:\SteamLibrary\steamapps\common\FPSAimTrainer\FPSAimTrainer\sounds",
            @"E:\SteamLibrary\steamapps\common\FPSAimTrainer\FPSAimTrainer\sounds"
        };

        public static string GetCustomSoundsDir(string userDataDir = null)
        {
            string root = string.IsNullOrEmpty(userDataDir) ? ProfileRepository.GetDefaultUserDataDir() : userDataDir;
            return Path.Combine(root, "CustomSounds");
        }

        public static List<SoundOption> Scan(
            string customSoundsDir,
            string kovaaksSoundsDir,
            out int kovaaksCount,
            out int customCount)
        {
            kovaaksCount = 0;
            customCount = 0;

            var list = new List<SoundOption>(160)
            {
                new SoundOption
                {
                    Key = DefaultKey,
                    DisplayName = "Padrão Kinesis",
                    SourceLabel = "Kinesis",
                    FilePath = null
                },
                new SoundOption
                {
                    Key = MuteKey,
                    DisplayName = "Sem som (Mudo)",
                    SourceLabel = "Mudo",
                    FilePath = null
                }
            };

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                DefaultKey,
                MuteKey
            };

            var external = new List<SoundOption>(150);

            if (!string.IsNullOrEmpty(customSoundsDir) && Directory.Exists(customSoundsDir))
            {
                customCount = ScanDirReadOnly(customSoundsDir, isCustom: true, isKovaaks: false, sourceLabel: "Custom", seen, external);
            }

            string resolvedKovaaks = ResolveKovaaksDir(kovaaksSoundsDir);
            if (!string.IsNullOrEmpty(resolvedKovaaks))
            {
                kovaaksCount = ScanDirReadOnly(resolvedKovaaks, isCustom: false, isKovaaks: true, sourceLabel: "KovaaK's", seen, external);
            }

            external.Sort((a, b) =>
            {
                if (a.IsCustom != b.IsCustom) return a.IsCustom ? -1 : 1;
                return StringComparer.OrdinalIgnoreCase.Compare(a.DisplayName, b.DisplayName);
            });

            list.AddRange(external);
            return list;
        }

        private static string ResolveKovaaksDir(string requestedDir)
        {
            if (string.IsNullOrEmpty(requestedDir)) return null;
            if (Directory.Exists(requestedDir)) return requestedDir;
            if (!string.Equals(requestedDir, DefaultKovaaksSoundsPath, StringComparison.OrdinalIgnoreCase))
                return null;

            for (int i = 0; i < AlternateKovaaksPaths.Length; i++)
            {
                if (Directory.Exists(AlternateKovaaksPaths[i]))
                    return AlternateKovaaksPaths[i];
            }
            return null;
        }

        private static int ScanDirReadOnly(
            string dir,
            bool isCustom,
            bool isKovaaks,
            string sourceLabel,
            HashSet<string> seen,
            List<SoundOption> dest)
        {
            int added = 0;
            try
            {
                string[] files = Directory.GetFiles(dir, "*.*", SearchOption.TopDirectoryOnly);
                for (int i = 0; i < files.Length; i++)
                {
                    string path = files[i];
                    string ext = Path.GetExtension(path);
                    if (string.IsNullOrEmpty(ext)) continue;

                    bool isOgg = ext.Equals(".ogg", StringComparison.OrdinalIgnoreCase);
                    bool isWav = ext.Equals(".wav", StringComparison.OrdinalIgnoreCase);
                    if (!isOgg && !isWav) continue;

                    string stem = Path.GetFileNameWithoutExtension(path);
                    if (string.IsNullOrWhiteSpace(stem)) continue;

                    // Skip KovaaK's blank placeholder clips since we expose explicit "Sem som (Mudo)"
                    if (isKovaaks && (stem.Equals("none", StringComparison.OrdinalIgnoreCase) || stem.Equals("null", StringComparison.OrdinalIgnoreCase)))
                        continue;

                    if (!seen.Add(stem)) continue;

                    dest.Add(new SoundOption
                    {
                        Key = stem,
                        DisplayName = stem,
                        SourceLabel = sourceLabel,
                        FilePath = path,
                        IsOgg = isOgg,
                        IsCustom = isCustom,
                        IsKovaaks = isKovaaks
                    });
                    added++;
                }
            }
            catch
            {
                // Ignore inaccessible external directories cleanly
            }
            return added;
        }

        public static string GetDisplayLabel(IReadOnlyList<SoundOption> all, string key)
        {
            if (string.IsNullOrEmpty(key)) return "Padrão Kinesis";
            if (string.Equals(key, MuteKey, StringComparison.OrdinalIgnoreCase)) return "Sem som (Mudo)";
            if (all != null)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    if (string.Equals(all[i].Key, key, StringComparison.OrdinalIgnoreCase))
                        return all[i].DisplayName;
                }
            }
            return key + " (indisponível)";
        }

        public static List<SoundOption> GetFilteredOptions(IReadOnlyList<SoundOption> all, SoundSlot slot, SoundFilter filter)
        {
            var result = new List<SoundOption>(64);
            if (all == null || all.Count == 0) return result;

            // Always show built-in Kinesis default and Mute first
            for (int i = 0; i < all.Count; i++)
            {
                if (string.IsNullOrEmpty(all[i].FilePath))
                    result.Add(all[i]);
            }

            if (filter == SoundFilter.All)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    if (!string.IsNullOrEmpty(all[i].FilePath))
                        result.Add(all[i]);
                }
                return result;
            }

            if (filter == SoundFilter.Recommended)
            {
                var scored = new List<(int rank, SoundOption opt)>();
                for (int i = 0; i < all.Count; i++)
                {
                    var opt = all[i];
                    if (string.IsNullOrEmpty(opt.FilePath)) continue;
                    int r = GetRecommendationRank(opt, slot);
                    if (r < int.MaxValue) scored.Add((r, opt));
                }
                scored.Sort((a, b) =>
                {
                    int c = a.rank.CompareTo(b.rank);
                    return c != 0 ? c : StringComparer.OrdinalIgnoreCase.Compare(a.opt.DisplayName, b.opt.DisplayName);
                });
                for (int i = 0; i < scored.Count; i++)
                    result.Add(scored[i].opt);
                return result;
            }

            for (int i = 0; i < all.Count; i++)
            {
                var opt = all[i];
                if (string.IsNullOrEmpty(opt.FilePath)) continue;
                if (MatchesCategory(opt.Key, filter))
                    result.Add(opt);
            }
            return result;
        }

        /// <summary>
        /// Full cycle order for prev/next buttons: built-in defaults, recommended sounds for this slot, then all remaining sounds.
        /// </summary>
        public static List<SoundOption> GetSlotCycleOrder(IReadOnlyList<SoundOption> all, SoundSlot slot)
        {
            var ordered = GetFilteredOptions(all, slot, SoundFilter.Recommended);
            if (all == null) return ordered;

            var included = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < ordered.Count; i++)
                included.Add(ordered[i].Key);

            for (int i = 0; i < all.Count; i++)
            {
                if (included.Add(all[i].Key))
                    ordered.Add(all[i]);
            }
            return ordered;
        }

        public static string StepSelection(IReadOnlyList<SoundOption> ordered, string currentKey, int delta)
        {
            if (ordered == null || ordered.Count == 0) return DefaultKey;
            string cur = currentKey ?? DefaultKey;
            int idx = -1;
            for (int i = 0; i < ordered.Count; i++)
            {
                if (string.Equals(ordered[i].Key, cur, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
            if (idx < 0) idx = 0;
            int next = (idx + delta) % ordered.Count;
            if (next < 0) next += ordered.Count;
            return ordered[next].Key;
        }

        private static int GetRecommendationRank(SoundOption opt, SoundSlot slot)
        {
            if (opt.IsCustom) return 0;
            string k = opt.Key.ToLowerInvariant();

            switch (slot)
            {
                case SoundSlot.Hit:
                    if (k.StartsWith("headshot")) return 10;
                    if (k.StartsWith("bubble pop")) return 15;
                    if (k.StartsWith("tap ")) return 20;
                    if (k.StartsWith("bodyshot")) return 25;
                    if (k.StartsWith("blip")) return 30;
                    if (k.StartsWith("blop")) return 35;
                    if (k.StartsWith("boop")) return 40;
                    if (k == "snap" || k == "808 perc" || k == "water drop" || k == "clippy_headshot") return 45;
                    if (k.StartsWith("tom ")) return 50;
                    return int.MaxValue;

                case SoundSlot.Kill:
                    if (k.StartsWith("killconfirmed")) return 10;
                    if (k.StartsWith("killgibbing")) return 20;
                    if (k.StartsWith("bubble pop")) return 30;
                    if (k == "snap" || k == "water drop" || k == "808 perc") return 35;
                    if (k.StartsWith("headshot")) return 40;
                    if (k.StartsWith("anime") || k.StartsWith("yaya") || k.StartsWith("uwu")) return 50;
                    return int.MaxValue;

                case SoundSlot.Spawn:
                    if (k.StartsWith("spawn")) return 10;
                    if (k == "despawn") return 20;
                    if (k.StartsWith("blip") || k.StartsWith("blop") || k.StartsWith("boop")) return 30;
                    if (k == "water drop" || k == "snap" || k == "808 perc") return 40;
                    if (k.StartsWith("tap ")) return 45;
                    return int.MaxValue;

                default:
                    return int.MaxValue;
            }
        }

        private static bool MatchesCategory(string key, SoundFilter filter)
        {
            string k = key.ToLowerInvariant();
            bool isHitOrPop = k.StartsWith("headshot") || k.StartsWith("bodyshot") || k.StartsWith("bubble") ||
                              k.StartsWith("tap") || k.StartsWith("blip") || k.StartsWith("blop") ||
                              k.StartsWith("boop") || k.StartsWith("tom") || k.Contains("shoot") ||
                              k == "snap" || k == "808 perc" || k == "water drop" || k == "clippy_headshot";

            bool isKillOrVoice = k.StartsWith("kill") || k.StartsWith("anime") || k.StartsWith("yaya") ||
                                 k.StartsWith("uwu") || k.StartsWith("miss");

            switch (filter)
            {
                case SoundFilter.HitsAndPops: return isHitOrPop;
                case SoundFilter.KillsAndVoice: return isKillOrVoice;
                case SoundFilter.SpawnAndMisc: return !isHitOrPop && !isKillOrVoice;
                default: return true;
            }
        }
    }
}
