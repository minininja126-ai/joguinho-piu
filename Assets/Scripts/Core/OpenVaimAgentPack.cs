using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Kinesis.Core
{
    public sealed class BotModelOption
    {
        public string Key;
        public string DisplayName;
        public string AgentId;
        public bool IsValorant;
        public bool IsRandomValorant;
    }

    public sealed class OpenVaimAgentManifestEntry
    {
        public string Id;
        public string Name;
        public int Verts;
        public int Tris;
        public string BinFile;
        public string AlbedoFile;
        public string OrmFile;
        public int[] Layout; // [pos, nrm, uv, skinIdx, skinWgt, idx, boneInv]
    }

    public sealed class OpenVaimMeshData
    {
        public string AgentId;
        public int VertCount;
        public int TriCount;
        public float[] Positions;    // length = VertCount * 3 (raw cm)
        public float[] Normals;      // length = VertCount * 3
        public float[] Uvs;          // length = VertCount * 2 (v flipped for Unity)
        public int[] Indices;        // length = TriCount * 3 (swapped i1/i2 for Unity CW front-face)
        public byte[] SkinIndices;   // length = VertCount * 4
        public float[] SkinWeights;  // length = VertCount * 4
        public float[] BoneInverses; // length = BoneCount * 16 (column-major 4x4)
        public string AlbedoPath;
        public string OrmPath;
    }

    public sealed class OpenVaimBasePose
    {
        public float[] T; // length = PD.Length * 3
        public float[] Q; // length = PD.Length * 4
    }

    public sealed class OpenVaimTrack
    {
        public string Name;
        public int[] Moving; // indices into PD (0..87)
        public int Frames;
        public float Duration;
        public bool LoopSeam;
        public string BasePoseKey;
        public float[] T; // length = Frames * Moving.Length * 3
        public float[] Q; // length = Frames * Moving.Length * 4
    }

    /// <summary>
    /// Strictly read-only loader for locally installed openVaim Valorant agent meshes and 3P movement clips.
    /// Zero proprietary assets are ever copied into Kinesis Aim or its shareable package.
    /// </summary>
    public sealed class OpenVaimAgentPack
    {
        public const string DefaultRelayKey = "";
        public const string RandomValorantKey = "__RANDOM_VAL__";
        public const string DefaultOpenVaimResourcesPath = @"D:\Gaymes\ya\vav\openVaim\resources";

        private static readonly string[] AlternateRoots =
        {
            @"C:\Program Files\openVaim\resources",
            @"D:\openVaim\resources"
        };

        public bool IsAvailable { get; private set; }
        public string ResourcesRoot { get; private set; }
        public string AgentsDir { get; private set; }
        public string[] BoneNames { get; private set; }
        public int[] BoneParents { get; private set; }
        public float[] BindT { get; private set; }
        public float[] BindQ { get; private set; }
        public int[] PoseBoneMap { get; private set; } // PD (88 entries mapping into 117 bones)
        public int HeadBoneIndex { get; private set; } = 8;
        public int PelvisBoneIndex { get; private set; } = 84;

        public readonly List<OpenVaimAgentManifestEntry> Agents = new List<OpenVaimAgentManifestEntry>();
        public readonly Dictionary<string, OpenVaimAgentManifestEntry> AgentsById =
            new Dictionary<string, OpenVaimAgentManifestEntry>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, OpenVaimBasePose> BasePoses =
            new Dictionary<string, OpenVaimBasePose>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, OpenVaimTrack> Tracks =
            new Dictionary<string, OpenVaimTrack>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, OpenVaimMeshData> _meshCache =
            new Dictionary<string, OpenVaimMeshData>(StringComparer.OrdinalIgnoreCase);

        private static OpenVaimAgentPack _shared;
        private static bool _sharedAttempted;

        public static OpenVaimAgentPack GetOrLoadShared(bool allowExternal = true)
        {
            if (!allowExternal) return null;
            if (_sharedAttempted) return _shared;
            _sharedAttempted = true;
            _shared = TryLoad(DefaultOpenVaimResourcesPath);
            return _shared;
        }

        public static void ResetSharedCache()
        {
            _shared = null;
            _sharedAttempted = false;
        }

        public static List<BotModelOption> BuildModelOptions(OpenVaimAgentPack pack)
        {
            var list = new List<BotModelOption>(32)
            {
                new BotModelOption
                {
                    Key = DefaultRelayKey,
                    DisplayName = "Relay (Padrão Kinesis)",
                    IsValorant = false
                }
            };

            if (pack == null || !pack.IsAvailable || pack.Agents.Count == 0)
                return list;

            list.Add(new BotModelOption
            {
                Key = RandomValorantKey,
                DisplayName = "Valorant: Aleatório",
                IsValorant = true,
                IsRandomValorant = true
            });

            // Put popular agents first, then alphabetical
            string[] priority = { "jett", "reyna", "iso", "chamber", "raze", "clove", "omen", "neon" };
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < priority.Length; i++)
            {
                if (pack.AgentsById.TryGetValue(priority[i], out var e) && added.Add(e.Id))
                {
                    list.Add(new BotModelOption
                    {
                        Key = e.Id,
                        DisplayName = "Valorant: " + e.Name,
                        AgentId = e.Id,
                        IsValorant = true
                    });
                }
            }

            for (int i = 0; i < pack.Agents.Count; i++)
            {
                var e = pack.Agents[i];
                if (!added.Add(e.Id)) continue;
                list.Add(new BotModelOption
                {
                    Key = e.Id,
                    DisplayName = "Valorant: " + e.Name,
                    AgentId = e.Id,
                    IsValorant = true
                });
            }

            return list;
        }

        public static string GetModelDisplayLabel(IReadOnlyList<BotModelOption> options, string key)
        {
            if (string.IsNullOrEmpty(key)) return "Relay (Padrão Kinesis)";
            if (options != null)
            {
                for (int i = 0; i < options.Count; i++)
                {
                    if (string.Equals(options[i].Key, key, StringComparison.OrdinalIgnoreCase))
                        return options[i].DisplayName;
                }
            }
            return key + " (usando Relay)";
        }

        public static string StepModelSelection(IReadOnlyList<BotModelOption> options, string currentKey, int delta)
        {
            if (options == null || options.Count == 0) return DefaultRelayKey;
            string cur = currentKey ?? DefaultRelayKey;
            int idx = 0;
            for (int i = 0; i < options.Count; i++)
            {
                if (string.Equals(options[i].Key, cur, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
            int next = (idx + delta) % options.Count;
            if (next < 0) next += options.Count;
            return options[next].Key;
        }

        public static OpenVaimAgentPack TryLoad(string requestedRoot = DefaultOpenVaimResourcesPath)
        {
            string root = ResolveRoot(requestedRoot);
            if (string.IsNullOrEmpty(root)) return null;

            string jsPath = Path.Combine(root, "site", "next", "js", "CnrSARj_.js");
            string binPath = Path.Combine(root, "site", "next", "js", "CnrSARj_.models.bin");
            string agentsDir = Path.Combine(root, "base", "aim-agents");
            if (!File.Exists(jsPath) || !File.Exists(binPath) || !Directory.Exists(agentsDir))
                return null;

            try
            {
                string js = File.ReadAllText(jsPath);
                byte[] modelPack = File.ReadAllBytes(binPath);

                var pack = new OpenVaimAgentPack
                {
                    ResourcesRoot = root,
                    AgentsDir = agentsDir
                };

                if (!pack.ParseSkeletonAndPoses(js, modelPack))
                    return null;
                if (!pack.ParseAgentsManifest(js))
                    return null;

                pack.IsAvailable = pack.Agents.Count > 0 && pack.BoneNames != null && pack.BoneNames.Length > 20;
                return pack.IsAvailable ? pack : null;
            }
            catch
            {
                return null;
            }
        }

        private static string ResolveRoot(string requestedRoot)
        {
            if (!string.IsNullOrEmpty(requestedRoot) && Directory.Exists(requestedRoot))
                return requestedRoot;

            if (!string.Equals(requestedRoot, DefaultOpenVaimResourcesPath, StringComparison.OrdinalIgnoreCase))
                return null;

            for (int i = 0; i < AlternateRoots.Length; i++)
            {
                if (Directory.Exists(AlternateRoots[i]))
                    return AlternateRoots[i];
            }
            return null;
        }

        private bool ParseSkeletonAndPoses(string js, byte[] modelPack)
        {
            // 1. Parse Zw=[...] bone names
            int zwIdx = js.IndexOf("Zw=[", StringComparison.Ordinal);
            if (zwIdx < 0) return false;
            int zwEnd = js.IndexOf("]", zwIdx, StringComparison.Ordinal);
            if (zwEnd < 0) return false;
            string zwStr = js.Substring(zwIdx + 4, zwEnd - zwIdx - 4);
            var boneMatches = Regex.Matches(zwStr, "\"([^\"]+)\"");
            if (boneMatches.Count < 20) return false;
            BoneNames = new string[boneMatches.Count];
            for (int i = 0; i < boneMatches.Count; i++)
            {
                BoneNames[i] = boneMatches[i].Groups[1].Value;
                if (BoneNames[i] == "Head") HeadBoneIndex = i;
                else if (BoneNames[i] == "Pelvis") PelvisBoneIndex = i;
            }

            // 2. Parse vw={parents:[...],t:"...",q:"..."}
            int vwIdx = js.IndexOf("vw={parents:[", zwEnd, StringComparison.Ordinal);
            if (vwIdx < 0) return false;
            int pStart = vwIdx + "vw={parents:[".Length;
            int pEnd = js.IndexOf("]", pStart, StringComparison.Ordinal);
            if (pEnd < 0) return false;
            BoneParents = ParseIntList(js.Substring(pStart, pEnd - pStart));
            if (BoneParents.Length != BoneNames.Length) return false;

            string bindTB64 = ExtractQuotedField(js, pEnd, "t:\"");
            string bindQB64 = ExtractQuotedField(js, pEnd, "q:\"");
            if (string.IsNullOrEmpty(bindTB64) || string.IsNullOrEmpty(bindQB64)) return false;
            BindT = DecodeInt16Array(Convert.FromBase64String(bindTB64), 0, -1, 1f);
            BindQ = DecodeInt16Array(Convert.FromBase64String(bindQB64), 0, -1, 32767f);
            if (BindT.Length != BoneNames.Length * 3 || BindQ.Length != BoneNames.Length * 4) return false;

            // 3. Parse PD=[...] (88 animated pose bone indices)
            int pdIdx = js.IndexOf("PD=[", StringComparison.Ordinal);
            if (pdIdx < 0) return false;
            int pdEnd = js.IndexOf("]", pdIdx, StringComparison.Ordinal);
            if (pdEnd < 0) return false;
            PoseBoneMap = ParseIntList(js.Substring(pdIdx + 4, pdEnd - pdIdx - 4));
            if (PoseBoneMap.Length < 40) return false;

            // 4. Parse essential base poses from MC={...}
            int mcIdx = js.IndexOf("MC={", pdEnd, StringComparison.Ordinal);
            if (mcIdx < 0) return false;
            int mcEnd = js.IndexOf("},TQ={", mcIdx, StringComparison.Ordinal);
            if (mcEnd < 0) mcEnd = Math.Min(js.Length, mcIdx + 8000);
            string mcSub = js.Substring(mcIdx, mcEnd - mcIdx);

            string[] wantedBases = { "stand", "crouch", "walk", "crouchWalk", "walkE", "walkW", "walkS" };
            for (int i = 0; i < wantedBases.Length; i++)
            {
                string key = wantedBases[i];
                var m = Regex.Match(mcSub, "\"" + Regex.Escape(key) + "\":\\{\"t\":__aimB\\((\\d+),(\\d+)\\),\"q\":__aimB\\((\\d+),(\\d+)\\)\\}");
                if (!m.Success) continue;
                int tOff = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                int tLen = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                int qOff = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                int qLen = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
                BasePoses[key] = new OpenVaimBasePose
                {
                    T = DecodeInt16Array(modelPack, tOff, tLen, 1f),
                    Q = DecodeInt16Array(modelPack, qOff, qLen, 32767f)
                };
            }

            if (!BasePoses.ContainsKey("stand")) return false;

            // 5. Parse essential movement tracks from go={...} and TQ={...}
            int goIdx = js.IndexOf("go={", pdEnd, StringComparison.Ordinal);
            int tqIdx = js.IndexOf("TQ={", mcIdx, StringComparison.Ordinal);
            if (goIdx < 0 || tqIdx < 0) return false;

            string goSub = js.Substring(goIdx, mcIdx - goIdx);
            int tqEnd = js.IndexOf("},Lg=", tqIdx, StringComparison.Ordinal);
            if (tqEnd < 0) tqEnd = Math.Min(js.Length, tqIdx + 12000);
            string tqSub = js.Substring(tqIdx, tqEnd - tqIdx);

            string[] wantedTracks = { "run", "runE", "runW", "runS", "walk", "walkE", "walkW", "crouchWalk", "crouchWalkE", "crouchWalkW", "jump", "fall" };
            for (int i = 0; i < wantedTracks.Length; i++)
            {
                string key = wantedTracks[i];
                var gm = Regex.Match(goSub, "\"" + Regex.Escape(key) + "\":\\{\"moving\":\\[([0-9,]+)\\],\"t\":__aimB\\((\\d+),(\\d+)\\),\"q\":__aimB\\((\\d+),(\\d+)\\)\\}");
                var tm = Regex.Match(tqSub, "\"" + Regex.Escape(key) + "\":\\{\"source\":\"[^\"]+\",\"frames\":(\\d+),\"duration\":([0-9.]+),\"ground\":[-0-9.]+,\"track\":\"[^\"]+\",\"base\":\"([^\"]+)\"\\}");
                if (!gm.Success || !tm.Success) continue;

                int[] moving = ParseIntList(gm.Groups[1].Value);
                int tOff = int.Parse(gm.Groups[2].Value, CultureInfo.InvariantCulture);
                int tLen = int.Parse(gm.Groups[3].Value, CultureInfo.InvariantCulture);
                int qOff = int.Parse(gm.Groups[4].Value, CultureInfo.InvariantCulture);
                int qLen = int.Parse(gm.Groups[5].Value, CultureInfo.InvariantCulture);
                int frames = int.Parse(tm.Groups[1].Value, CultureInfo.InvariantCulture);
                float dur = float.Parse(tm.Groups[2].Value, CultureInfo.InvariantCulture);
                string baseKey = tm.Groups[3].Value;

                if (frames <= 1 || moving.Length == 0) continue;
                Tracks[key] = new OpenVaimTrack
                {
                    Name = key,
                    Moving = moving,
                    Frames = frames,
                    Duration = dur,
                    LoopSeam = key.StartsWith("walk") || key.StartsWith("run") || key.StartsWith("crouchWalk"),
                    BasePoseKey = BasePoses.ContainsKey(baseKey) ? baseKey : "stand",
                    T = DecodeInt16Array(modelPack, tOff, tLen, 1f),
                    Q = DecodeInt16Array(modelPack, qOff, qLen, 32767f)
                };
            }

            return true;
        }

        private bool ParseAgentsManifest(string js)
        {
            int fdIdx = js.IndexOf("fD={", StringComparison.Ordinal);
            if (fdIdx < 0) return false;
            int fdEnd = FindMatchingBrace(js, fdIdx + 3);
            if (fdEnd <= fdIdx) return false;
            string fdSub = js.Substring(fdIdx, fdEnd - fdIdx + 1);

            var matches = Regex.Matches(fdSub,
                "([a-z0-9_]+):\\{name:\"([^\"]+)\"[^}]*?verts:(\\d+),tris:(\\d+),bin:\"([^\"]+)\",albedo:\"([^\"]+)\"(?:,ao:\"[^\"]+\")?(?:,orm:\"([^\"]+)\")?,layout:\\[([0-9,]+)\\]");

            for (int i = 0; i < matches.Count; i++)
            {
                var m = matches[i];
                string id = m.Groups[1].Value;
                string binFile = m.Groups[5].Value;
                if (!File.Exists(Path.Combine(AgentsDir, binFile))) continue;

                int[] layout = ParseIntList(m.Groups[8].Value);
                if (layout.Length < 7) continue;

                var entry = new OpenVaimAgentManifestEntry
                {
                    Id = id,
                    Name = m.Groups[2].Value,
                    Verts = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture),
                    Tris = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture),
                    BinFile = binFile,
                    AlbedoFile = m.Groups[6].Value,
                    OrmFile = m.Groups[7].Success ? m.Groups[7].Value : null,
                    Layout = layout
                };

                Agents.Add(entry);
                AgentsById[id] = entry;
            }

            Agents.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
            return Agents.Count > 0;
        }

        public OpenVaimMeshData LoadAgentMesh(string agentId)
        {
            if (!IsAvailable || string.IsNullOrEmpty(agentId)) return null;
            if (_meshCache.TryGetValue(agentId, out var cached)) return cached;
            if (!AgentsById.TryGetValue(agentId, out var entry)) return null;

            string binPath = Path.Combine(AgentsDir, entry.BinFile);
            if (!File.Exists(binPath)) return null;

            byte[] raw = File.ReadAllBytes(binPath);
            int boneCount = BoneNames.Length;
            int offPos = entry.Layout[0];
            int offNrm = entry.Layout[1];
            int offUv = entry.Layout[2];
            int offSkinIdx = entry.Layout[3];
            int offSkinWgt = entry.Layout[4];
            int offIdx = entry.Layout[5];
            int offInv = entry.Layout[6];

            int expectedLen = offInv + boneCount * 64;
            if (raw.Length < expectedLen) return null;

            int vCount = entry.Verts;
            int tCount = entry.Tris;

            var positions = new float[vCount * 3];
            for (int i = 0; i < vCount * 3; i++)
                positions[i] = BitConverter.ToInt16(raw, offPos + i * 2) / 10f;

            var normals = new float[vCount * 3];
            for (int i = 0; i < vCount * 3; i++)
            {
                sbyte sb = unchecked((sbyte)raw[offNrm + i]);
                normals[i] = sb / 127f;
            }

            var uvs = new float[vCount * 2];
            for (int i = 0; i < vCount; i++)
            {
                uvs[i * 2] = BitConverter.ToUInt16(raw, offUv + i * 4) / 65535f;
                // Unity LoadImage puts V=0 at bottom whereas openVaim uses flipY=false -> invert V
                uvs[i * 2 + 1] = 1f - (BitConverter.ToUInt16(raw, offUv + i * 4 + 2) / 65535f);
            }

            // Swap (i1, i2) so Unity CW front-face winding aligns outward with normals under det=+1 root rotation
            var indices = new int[tCount * 3];
            for (int t = 0; t < tCount; t++)
            {
                int b = offIdx + t * 6;
                indices[t * 3] = BitConverter.ToUInt16(raw, b);
                indices[t * 3 + 1] = BitConverter.ToUInt16(raw, b + 4);
                indices[t * 3 + 2] = BitConverter.ToUInt16(raw, b + 2);
            }

            var skinIndices = new byte[vCount * 4];
            Buffer.BlockCopy(raw, offSkinIdx, skinIndices, 0, vCount * 4);

            var skinWeights = new float[vCount * 4];
            for (int i = 0; i < vCount * 4; i++)
                skinWeights[i] = raw[offSkinWgt + i] / 255f;

            var boneInverses = new float[boneCount * 16];
            for (int i = 0; i < boneCount * 16; i++)
                boneInverses[i] = BitConverter.ToSingle(raw, offInv + i * 4);

            string albedoPath = !string.IsNullOrEmpty(entry.AlbedoFile) ? Path.Combine(AgentsDir, entry.AlbedoFile) : null;
            string ormPath = !string.IsNullOrEmpty(entry.OrmFile) ? Path.Combine(AgentsDir, entry.OrmFile) : null;

            var data = new OpenVaimMeshData
            {
                AgentId = entry.Id,
                VertCount = vCount,
                TriCount = tCount,
                Positions = positions,
                Normals = normals,
                Uvs = uvs,
                Indices = indices,
                SkinIndices = skinIndices,
                SkinWeights = skinWeights,
                BoneInverses = boneInverses,
                AlbedoPath = (albedoPath != null && File.Exists(albedoPath)) ? albedoPath : null,
                OrmPath = (ormPath != null && File.Exists(ormPath)) ? ormPath : null
            };

            _meshCache[agentId] = data;
            return data;
        }

        /// <summary>
        /// Samples a pose (88 PD bones) into outT (88*3) and outQ (88*4) for either a static base pose or looping track.
        /// </summary>
        public void SamplePose(string clipKey, float timeSec, float[] outT, float[] outQ)
        {
            int n = PoseBoneMap.Length;
            OpenVaimTrack track = null;
            string baseKey = "stand";

            if (!string.IsNullOrEmpty(clipKey))
            {
                if (Tracks.TryGetValue(clipKey, out track))
                    baseKey = track.BasePoseKey;
                else if (BasePoses.ContainsKey(clipKey))
                    baseKey = clipKey;
            }

            OpenVaimBasePose bp = BasePoses.TryGetValue(baseKey, out var found) ? found : BasePoses["stand"];
            Array.Copy(bp.T, 0, outT, 0, Math.Min(bp.T.Length, n * 3));
            Array.Copy(bp.Q, 0, outQ, 0, Math.Min(bp.Q.Length, n * 4));

            if (track == null || track.Frames <= 1 || track.Duration <= 0.0001f)
                return;

            int span = track.LoopSeam ? Math.Max(1, track.Frames - 1) : track.Frames;
            float norm = ((timeSec % track.Duration) + track.Duration) % track.Duration / track.Duration;
            float frameF = norm * span;
            int f0 = ((int)Math.Floor(frameF)) % span;
            int f1 = (f0 + 1) % span;
            float alpha = frameF - (float)Math.Floor(frameF);

            int[] moving = track.Moving;
            int mCount = moving.Length;
            for (int s = 0; s < mCount; s++)
            {
                int slot = moving[s];
                if (slot < 0 || slot >= n) continue;

                int t0 = (f0 * mCount + s) * 3;
                int t1 = (f1 * mCount + s) * 3;
                outT[slot * 3] = track.T[t0] + (track.T[t1] - track.T[t0]) * alpha;
                outT[slot * 3 + 1] = track.T[t0 + 1] + (track.T[t1 + 1] - track.T[t0 + 1]) * alpha;
                outT[slot * 3 + 2] = track.T[t0 + 2] + (track.T[t1 + 2] - track.T[t0 + 2]) * alpha;

                int q0 = (f0 * mCount + s) * 4;
                int q1 = (f1 * mCount + s) * 4;
                float dot = track.Q[q0] * track.Q[q1] + track.Q[q0 + 1] * track.Q[q1 + 1]
                          + track.Q[q0 + 2] * track.Q[q1 + 2] + track.Q[q0 + 3] * track.Q[q1 + 3];
                float sign = dot < 0f ? -1f : 1f;

                float x = track.Q[q0] + (sign * track.Q[q1] - track.Q[q0]) * alpha;
                float y = track.Q[q0 + 1] + (sign * track.Q[q1 + 1] - track.Q[q0 + 1]) * alpha;
                float z = track.Q[q0 + 2] + (sign * track.Q[q1 + 2] - track.Q[q0 + 2]) * alpha;
                float w = track.Q[q0 + 3] + (sign * track.Q[q1 + 3] - track.Q[q0 + 3]) * alpha;
                float invLen = 1f / (float)Math.Max(1e-6, Math.Sqrt(x * x + y * y + z * z + w * w));
                outQ[slot * 4] = x * invLen;
                outQ[slot * 4 + 1] = y * invLen;
                outQ[slot * 4 + 2] = z * invLen;
                outQ[slot * 4 + 3] = w * invLen;
            }
        }

        private static int FindMatchingBrace(string src, int openBraceIdx)
        {
            if (openBraceIdx < 0 || openBraceIdx >= src.Length || src[openBraceIdx] != '{') return -1;
            int depth = 0;
            bool inStr = false;
            for (int i = openBraceIdx; i < src.Length; i++)
            {
                char c = src[i];
                if (c == '"' && (i == 0 || src[i - 1] != '\\')) inStr = !inStr;
                else if (!inStr)
                {
                    if (c == '{') depth++;
                    else if (c == '}')
                    {
                        depth--;
                        if (depth == 0) return i;
                    }
                }
            }
            return -1;
        }

        private static string ExtractQuotedField(string src, int startIndex, string prefix)
        {
            int idx = src.IndexOf(prefix, startIndex, StringComparison.Ordinal);
            if (idx < 0) return null;
            int valStart = idx + prefix.Length;
            int valEnd = src.IndexOf('"', valStart);
            return valEnd > valStart ? src.Substring(valStart, valEnd - valStart) : null;
        }

        private static int[] ParseIntList(string csv)
        {
            string[] parts = csv.Split(',');
            var result = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                result[i] = int.Parse(parts[i].Trim(), CultureInfo.InvariantCulture);
            return result;
        }

        private static float[] DecodeInt16Array(byte[] buf, int offset, int byteLen, float div)
        {
            int actualBytes = byteLen < 0 ? (buf.Length - offset) : Math.Min(byteLen, buf.Length - offset);
            int count = actualBytes / 2;
            var arr = new float[count];
            for (int i = 0; i < count; i++)
                arr[i] = BitConverter.ToInt16(buf, offset + i * 2) / div;
            return arr;
        }
    }
}
