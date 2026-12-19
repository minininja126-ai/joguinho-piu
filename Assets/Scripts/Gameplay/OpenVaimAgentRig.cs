using System;
using System.Collections.Generic;
using System.IO;
using Kinesis.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Kinesis.Gameplay
{
    /// <summary>
    /// Runtime SkinnedMeshRenderer + 3P locomotion driver for locally installed openVaim Valorant agents.
    /// Strictly visual: head and body physics colliders remain sized by Kinesis Aim's mathematical formulas.
    /// </summary>
    public sealed class OpenVaimAgentRig : MonoBehaviour
    {
        private static readonly Dictionary<string, Mesh> _unityMeshCache = new Dictionary<string, Mesh>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Texture2D> _albedoCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private static readonly Quaternion UnrealToUnityFacingPlayer = new Quaternion(-0.5f, 0.5f, 0.5f, 0.5f);

        private OpenVaimAgentPack _pack;
        private Transform _stage;
        private Transform[] _bones;
        private SkinnedMeshRenderer _smr;
        private Material _material;
        private float _baseScale = 0.01f;
        private float _animTime;
        private string _activeClip = "stand";

        private float[] _poseT;
        private float[] _poseQ;
        private float[] _blendT;
        private float[] _blendQ;
        private float[] _prevT;
        private float[] _prevQ;
        private float _fadeRemaining;
        private const float FadeDuration = 0.11f;

        public string AgentId { get; private set; }
        public Transform HeadBone { get; private set; }
        public Transform PelvisBone { get; private set; }
        public float BaseScale => _baseScale;
        public SkinnedMeshRenderer MeshRenderer => _smr;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCaches()
        {
            _unityMeshCache.Clear();
            _albedoCache.Clear();
        }

        public static OpenVaimAgentRig TryCreate(Transform parent, OpenVaimAgentPack pack, string agentId, Material fallbackBodyMat)
        {
            if (pack == null || !pack.IsAvailable || string.IsNullOrEmpty(agentId)) return null;
            OpenVaimMeshData meshData = pack.LoadAgentMesh(agentId);
            if (meshData == null) return null;

            var rootGo = new GameObject("ValorantAgent_" + agentId);
            rootGo.transform.SetParent(parent, false);
            var rig = rootGo.AddComponent<OpenVaimAgentRig>();
            if (!rig.Build(pack, meshData, fallbackBodyMat))
            {
                Destroy(rootGo);
                return null;
            }
            return rig;
        }

        private bool Build(OpenVaimAgentPack pack, OpenVaimMeshData meshData, Material fallbackBodyMat)
        {
            _pack = pack;
            AgentId = meshData.AgentId;

            int boneCount = pack.BoneNames.Length;
            int poseLen = pack.PoseBoneMap.Length;
            _poseT = new float[poseLen * 3];
            _poseQ = new float[poseLen * 4];
            _blendT = new float[poseLen * 3];
            _blendQ = new float[poseLen * 4];
            _prevT = new float[poseLen * 3];
            _prevQ = new float[poseLen * 4];

            var stageGo = new GameObject("AgentStage");
            stageGo.transform.SetParent(transform, false);
            _stage = stageGo.transform;
            _stage.localRotation = UnrealToUnityFacingPlayer;
            _stage.localScale = Vector3.one * 0.01f;
            _stage.localPosition = new Vector3(0f, 0.02f, 0f);

            _bones = new Transform[boneCount];
            for (int i = 0; i < boneCount; i++)
            {
                var bGo = new GameObject(pack.BoneNames[i]);
                _bones[i] = bGo.transform;
            }
            for (int i = 0; i < boneCount; i++)
            {
                int p = pack.BoneParents[i];
                _bones[i].SetParent(p >= 0 && p < boneCount ? _bones[p] : _stage, false);
                _bones[i].localPosition = new Vector3(pack.BindT[i * 3], pack.BindT[i * 3 + 1], pack.BindT[i * 3 + 2]);
                _bones[i].localRotation = new Quaternion(pack.BindQ[i * 4], pack.BindQ[i * 4 + 1], pack.BindQ[i * 4 + 2], pack.BindQ[i * 4 + 3]);
                _bones[i].localScale = Vector3.one;
            }

            HeadBone = _bones[Mathf.Clamp(pack.HeadBoneIndex, 0, boneCount - 1)];
            PelvisBone = _bones[Mathf.Clamp(pack.PelvisBoneIndex, 0, boneCount - 1)];

            Mesh mesh = GetOrCreateUnityMesh(meshData, boneCount);
            if (mesh == null) return false;

            var meshGo = new GameObject("AgentMesh");
            meshGo.transform.SetParent(_stage, false);
            _smr = meshGo.AddComponent<SkinnedMeshRenderer>();
            _smr.sharedMesh = mesh;
            _smr.bones = _bones;
            _smr.rootBone = _bones[0];
            _smr.updateWhenOffscreen = true;
            _smr.shadowCastingMode = ShadowCastingMode.Off;
            _smr.receiveShadows = false;

            _material = CreateAgentMaterial(meshData, fallbackBodyMat);
            _smr.sharedMaterial = _material;

            // Apply standing pose once to calibrate exact 1.62m head height (identical to Relay hitbox baseline)
            _activeClip = "stand";
            _pack.SamplePose("stand", 0f, _poseT, _poseQ);
            ApplyPoseToBones(_poseT, _poseQ);

            float measuredHeadY = HeadBone.position.y - transform.position.y;
            if (measuredHeadY > 1.0f && measuredHeadY < 2.6f)
            {
                _baseScale = 0.01f * (1.62f / measuredHeadY);
                _stage.localScale = Vector3.one * _baseScale;
            }
            else
            {
                _baseScale = 0.01f;
            }

            return true;
        }

        private void OnDestroy()
        {
            if (_material != null) Destroy(_material);
        }

        public void SetDifficultyScale(float diffScale)
        {
            if (_stage == null) return;
            _stage.localScale = Vector3.one * (_baseScale * Mathf.Clamp(diffScale, 0.72f, 1.25f));
        }

        public void SetHitFlash(bool flashing)
        {
            if (_material != null && _material.HasProperty("_Flash"))
                _material.SetFloat("_Flash", flashing ? 0.72f : 0f);
        }

        public void UpdateLocomotion(float dt, Vector3 worldVelocity, bool isCrouching, bool isGrounded)
        {
            if (_pack == null || _bones == null) return;

            float vx = worldVelocity.x;
            float vz = worldVelocity.z;
            float horizSpeed = Mathf.Sqrt(vx * vx + vz * vz);

            // Agent faces -Z in world space, so agent's right is -X and agent's left is +X.
            string desiredClip;
            if (!isGrounded)
            {
                desiredClip = worldVelocity.y > 0.25f ? "jump" : "fall";
            }
            else if (isCrouching)
            {
                if (horizSpeed < 0.35f) desiredClip = "crouch";
                else desiredClip = vx < 0f ? "crouchWalkE" : "crouchWalkW";
            }
            else
            {
                if (horizSpeed < 0.45f) desiredClip = "stand";
                else if (Mathf.Abs(vx) >= Mathf.Abs(vz) * 0.75f) desiredClip = vx < 0f ? "runE" : "runW";
                else desiredClip = vz < 0f ? "run" : "runS";
            }

            if (desiredClip != _activeClip)
            {
                Array.Copy(_poseT, _prevT, _poseT.Length);
                Array.Copy(_poseQ, _prevQ, _poseQ.Length);
                _activeClip = desiredClip;
                _fadeRemaining = FadeDuration;
            }

            float speedScale = horizSpeed > 0.45f ? Mathf.Clamp(horizSpeed / 5.2f, 0.65f, 1.55f) : 1.0f;
            _animTime += dt * speedScale;
            _pack.SamplePose(_activeClip, _animTime, _poseT, _poseQ);

            if (_fadeRemaining > 0f)
            {
                _fadeRemaining = Mathf.Max(0f, _fadeRemaining - dt);
                float alpha = 1f - (_fadeRemaining / FadeDuration);
                BlendPoses(_prevT, _prevQ, _poseT, _poseQ, alpha, _blendT, _blendQ);
                ApplyPoseToBones(_blendT, _blendQ);
            }
            else
            {
                ApplyPoseToBones(_poseT, _poseQ);
            }
        }

        private void ApplyPoseToBones(float[] tArr, float[] qArr)
        {
            int[] map = _pack.PoseBoneMap;
            int count = map.Length;
            for (int i = 0; i < count; i++)
            {
                int bi = map[i];
                if (bi < 0 || bi >= _bones.Length) continue;
                Transform b = _bones[bi];
                b.localPosition = new Vector3(tArr[i * 3], tArr[i * 3 + 1], tArr[i * 3 + 2]);
                b.localRotation = new Quaternion(qArr[i * 4], qArr[i * 4 + 1], qArr[i * 4 + 2], qArr[i * 4 + 3]);
            }
        }

        private static void BlendPoses(float[] tA, float[] qA, float[] tB, float[] qB, float alpha, float[] outT, float[] outQ)
        {
            int count = outT.Length / 3;
            for (int i = 0; i < count; i++)
            {
                int ti = i * 3;
                outT[ti] = tA[ti] + (tB[ti] - tA[ti]) * alpha;
                outT[ti + 1] = tA[ti + 1] + (tB[ti + 1] - tA[ti + 1]) * alpha;
                outT[ti + 2] = tA[ti + 2] + (tB[ti + 2] - tA[ti + 2]) * alpha;

                int qi = i * 4;
                float dot = qA[qi] * qB[qi] + qA[qi + 1] * qB[qi + 1] + qA[qi + 2] * qB[qi + 2] + qA[qi + 3] * qB[qi + 3];
                float sign = dot < 0f ? -1f : 1f;
                float x = qA[qi] + (sign * qB[qi] - qA[qi]) * alpha;
                float y = qA[qi + 1] + (sign * qB[qi + 1] - qA[qi + 1]) * alpha;
                float z = qA[qi + 2] + (sign * qB[qi + 2] - qA[qi + 2]) * alpha;
                float w = qA[qi + 3] + (sign * qB[qi + 3] - qA[qi + 3]) * alpha;
                float inv = 1f / Mathf.Max(1e-6f, Mathf.Sqrt(x * x + y * y + z * z + w * w));
                outQ[qi] = x * inv;
                outQ[qi + 1] = y * inv;
                outQ[qi + 2] = z * inv;
                outQ[qi + 3] = w * inv;
            }
        }

        private static Mesh GetOrCreateUnityMesh(OpenVaimMeshData d, int boneCount)
        {
            if (_unityMeshCache.TryGetValue(d.AgentId, out Mesh cached) && cached != null)
                return cached;

            var mesh = new Mesh { name = "OpenVaim_" + d.AgentId };
            if (d.VertCount > 65000) mesh.indexFormat = IndexFormat.UInt32;

            var verts = new Vector3[d.VertCount];
            var norms = new Vector3[d.VertCount];
            var uvs = new Vector2[d.VertCount];
            var weights = new BoneWeight[d.VertCount];

            for (int i = 0; i < d.VertCount; i++)
            {
                verts[i] = new Vector3(d.Positions[i * 3], d.Positions[i * 3 + 1], d.Positions[i * 3 + 2]);
                norms[i] = new Vector3(d.Normals[i * 3], d.Normals[i * 3 + 1], d.Normals[i * 3 + 2]).normalized;
                uvs[i] = new Vector2(d.Uvs[i * 2], d.Uvs[i * 2 + 1]);

                float w0 = d.SkinWeights[i * 4];
                float w1 = d.SkinWeights[i * 4 + 1];
                float w2 = d.SkinWeights[i * 4 + 2];
                float w3 = d.SkinWeights[i * 4 + 3];
                float sum = w0 + w1 + w2 + w3;
                if (sum > 1e-5f) { w0 /= sum; w1 /= sum; w2 /= sum; w3 /= sum; }
                else { w0 = 1f; w1 = w2 = w3 = 0f; }

                weights[i] = new BoneWeight
                {
                    boneIndex0 = Mathf.Clamp(d.SkinIndices[i * 4], 0, boneCount - 1),
                    boneIndex1 = Mathf.Clamp(d.SkinIndices[i * 4 + 1], 0, boneCount - 1),
                    boneIndex2 = Mathf.Clamp(d.SkinIndices[i * 4 + 2], 0, boneCount - 1),
                    boneIndex3 = Mathf.Clamp(d.SkinIndices[i * 4 + 3], 0, boneCount - 1),
                    weight0 = w0,
                    weight1 = w1,
                    weight2 = w2,
                    weight3 = w3
                };
            }

            var bindPoses = new Matrix4x4[boneCount];
            for (int b = 0; b < boneCount; b++)
            {
                int o = b * 16;
                var m = new Matrix4x4();
                // Both Three.js fromArray and Unity Matrix4x4 use column-major layout (m[col*4 + row])
                m.m00 = d.BoneInverses[o + 0];  m.m10 = d.BoneInverses[o + 1];  m.m20 = d.BoneInverses[o + 2];  m.m30 = d.BoneInverses[o + 3];
                m.m01 = d.BoneInverses[o + 4];  m.m11 = d.BoneInverses[o + 5];  m.m21 = d.BoneInverses[o + 6];  m.m31 = d.BoneInverses[o + 7];
                m.m02 = d.BoneInverses[o + 8];  m.m12 = d.BoneInverses[o + 9];  m.m22 = d.BoneInverses[o + 10]; m.m32 = d.BoneInverses[o + 11];
                m.m03 = d.BoneInverses[o + 12]; m.m13 = d.BoneInverses[o + 13]; m.m23 = d.BoneInverses[o + 14]; m.m33 = d.BoneInverses[o + 15];
                bindPoses[b] = m;
            }

            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = d.Indices;
            mesh.boneWeights = weights;
            mesh.bindposes = bindPoses;
            mesh.RecalculateBounds();

            _unityMeshCache[d.AgentId] = mesh;
            return mesh;
        }

        private static Material CreateAgentMaterial(OpenVaimMeshData d, Material fallbackBodyMat)
        {
            Material template = Resources.Load<Material>("Materials/AgentMeshMat");
            Material mat;
            if (template != null)
            {
                mat = new Material(template);
            }
            else
            {
                Shader sh = Shader.Find("Kinesis/AgentMesh") ?? Shader.Find("Standard") ?? Shader.Find("Diffuse");
                mat = sh != null ? new Material(sh) : new Material(fallbackBodyMat);
            }

            if (!string.IsNullOrEmpty(d.AlbedoPath) && File.Exists(d.AlbedoPath))
            {
                Texture2D tex = GetOrLoadAlbedo(d.AlbedoPath);
                if (tex != null) mat.mainTexture = tex;
            }
            return mat;
        }

        private static Texture2D GetOrLoadAlbedo(string path)
        {
            if (_albedoCache.TryGetValue(path, out Texture2D cached) && cached != null)
                return cached;

            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true, linear: false);
                if (tex.LoadImage(bytes, markNonReadable: true))
                {
                    tex.wrapMode = TextureWrapMode.Repeat;
                    tex.filterMode = FilterMode.Trilinear;
                    tex.anisoLevel = 4;
                    _albedoCache[path] = tex;
                    return tex;
                }
                Destroy(tex);
            }
            catch
            {
                // Ignore corrupted texture cleanly
            }
            return null;
        }
    }
}
