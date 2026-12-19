using System;
using Kinesis.Core;
using UnityEngine;

namespace Kinesis.Gameplay
{
    public class TargetBot : MonoBehaviour
    {
        public Vector3 TrackingCenter => _torsoTransform != null ? _torsoTransform.position : AimCenterWorld;

        public int BotId { get; private set; }
        public float CurrentHp { get; private set; }
        public float MaxHp { get; private set; }
        public Vector3 AimCenterWorld => _headTransform != null ? _headTransform.position : transform.position;
        public float EffectiveTargetRadius { get; private set; }
        public Vector3 CurrentVelocityWorld => _velocity;

        public BotArchetypeId ArchetypeId => _archetype != null ? _archetype.Id : BotArchetypeId.BenchmarkNeutral;
        public StrafeIntent CurrentIntent => _brain.CurrentIntent;
        public PeekStyle CurrentPeekStyle => _peekPlan.style;
        public MixedPeekVariant CurrentPeekVariant => _peekPlan.variant;
        public int UnbrokenRegenResets { get; private set; }

        public event Action<Vector3, float> OnSpatialStepCue;
        public event Action<Vector3> OnSpatialJumpCue;

        private static readonly int AnimStrafeXHash = Animator.StringToHash("StrafeX");
        private static readonly int AnimCrouchHash = Animator.StringToHash("Crouch");
        private static readonly int AnimSpeedHash = Animator.StringToHash("AnimSpeed");

        private static GameObject _cachedRelayPrefab;
        private static RuntimeAnimatorController _cachedRelayController;
        private static Mesh _cachedHeadRingMesh;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticCache()
        {
            _cachedRelayPrefab = null;
            _cachedRelayController = null;
            _cachedHeadRingMesh = null;
        }

        private BotPatternParams _params;
        private ExerciseMode _mode;
        private GameAxis _axis = GameAxis.Valorant;
        private bool _isStandardizedProbe;
        private System.Random _rng;
        private Material _headMat;
        private Material _bodyMat;
        private Material _hitMat;
        private Material _weaponMat;
        private Material _weaponAccentMat;
        private Material _jetpackMat;

        private readonly BotTacticalBrain _brain = new BotTacticalBrain();
        private readonly ValorantStrafePlanner _valStrafePlanner = new ValorantStrafePlanner();
        private readonly TacticalPeekPlanner _peekPlanner = new TacticalPeekPlanner();
        private bool _useValStrafePlanner;
        private BotArchetypeProfile _archetype;
        private BotArchetypeId? _lastArchetypeId;
        private PeekPlan _peekPlan;
        private SilhouetteProfile _silhouette;

        private Transform _visualRig;
        private Transform _headTransform;
        private Transform _torsoTransform;
        private Transform _headMarkerTransform;
        private Transform _riflePropTransform;
        private GameObject _jetpackProp;
        private Renderer _headRenderer;
        private Renderer _bodyRenderer;
        private GameObject _relayRoot;
        private OpenVaimAgentRig _agentRig;
        private string _activeModelId = "";
        private string _requestedModelKey = "";
        private bool _usingValorantAgent;
        private float _relayBaseScale = 1f;
        private Animator _animator;
        private SphereCollider _headCollider;
        private CapsuleCollider _bodyCollider;
        private Renderer[] _relayRenderers;
        private Material[][] _relayOrigMaterials;
        private Material[][] _flashMaterials;
        private float _animStrafeX;
        private GameObject _hpBarRoot;
        private Transform _hpBarFill;

        private Vector3 _anchorPos;
        private Vector3 _velocity;
        private Vector3 _desiredDir = Vector3.right;
        private float _targetSpeed;
        private float _reversalTimer;
        private float _jumpTimer;
        private float _verticalVel;
        private bool _isGrounded = true;
        private int _lastHorizSign = 1;
        private float _hitFlashTimer;
        private float _prevVelX;
        private float _smoothedAccelX;
        private float _facingYawDeg;

        // Sustained 3D flight state (OW_VERTICAL_AERIAL)
        private bool _flightHovering;
        private float _flightPhaseTimer;
        private float _desiredFlyY = 2.6f;
        private float _aerialBlend;

        // Playable architectural deck grounding & bounds
        private float _groundBaseY;
        private bool _hasCustomStrafeBounds;
        private float _strafeMinX;
        private float _strafeMaxX;
        private float _strafeMinZ;
        private float _strafeMaxZ;
        private bool _disableCrouch;
        private float _leftHoldMult = 1f;
        private float _rightHoldMult = 1f;

        // Crouch-spam state
        private bool _isCrouching;
        private float _crouchTimer;
        private float _crouchBlend;

        // Peek state
        private bool _isPeekingOut = true;
        private bool _peekFollowUpPending;
        private bool _peekInFollowUp;
        private float _peekTimer;
        private float _keySwitchPauseTimer;
        private float _timeSinceDamaged = 99f;
        private bool _peekSteppedAudioPlayed;
        public bool IsTargetVisible { get; private set; } = true;
        public bool HoldPeekBehindCover { get; set; }
        public bool IsPeekHoldingBehindCover => _mode == ExerciseMode.PeekClick && !_isPeekingOut && !_peekFollowUpPending && HoldPeekBehindCover &&
                                                Mathf.Abs(transform.position.x - _peekPlan.coverX) < 0.22f;

        public void Initialize(int id, Material headMat, Material bodyMat, Material hitMat, Material weaponMat = null, Material weaponAccentMat = null, Material jetpackMat = null)
        {
            BotId = id;
            _headMat = headMat;
            _bodyMat = bodyMat;
            _hitMat = hitMat;
            _weaponMat = weaponMat;
            _weaponAccentMat = weaponAccentMat;
            _jetpackMat = jetpackMat;
        }

        public void ApplyArenaSpawnPlan(ArenaSpawnPlan plan)
        {
            _groundBaseY = plan.SpawnY;
            _hasCustomStrafeBounds = plan.HasStrafeBounds;
            _strafeMinX = plan.MinX;
            _strafeMaxX = plan.MaxX;
            _strafeMinZ = plan.MinZ;
            _strafeMaxZ = plan.MaxZ;
            _disableCrouch = plan.DisableCrouch;
            if (_disableCrouch)
            {
                _isCrouching = false;
                _crouchBlend = 0f;
            }

            if (plan.HasStrafeBounds)
            {
                float centerX = (plan.MinX + plan.MaxX) * 0.5f;
                float halfSpanX = Mathf.Max(0.25f, (plan.MaxX - plan.MinX) * 0.5f);
                float centerZ = (plan.MinZ + plan.MaxZ) * 0.5f;
                float halfSpanZ = Mathf.Max(0.05f, (plan.MaxZ - plan.MinZ) * 0.5f);
                _anchorPos = new Vector3(centerX, plan.SpawnY, centerZ);

                bool allowPause = _axis == GameAxis.Valorant &&
                                  (_mode == ExerciseMode.PrecisionClick || _mode == ExerciseMode.CounterStrafeClick ||
                                   _mode == ExerciseMode.BurstRecoilClick || _mode == ExerciseMode.AdsScopeClick);
                _brain.Configure(
                    _archetype,
                    _isStandardizedProbe,
                    allowPause,
                    halfSpanZ > 0.2f && _params.depthStrafeSpan > 0.1f,
                    halfSpanX,
                    Mathf.Min(_params.depthStrafeSpan, halfSpanZ),
                    centerX,
                    centerZ,
                    _rng);
                _brain.SetDirectionalHoldMultipliers(_leftHoldMult, _rightHoldMult);
                if (_useValStrafePlanner)
                    _valStrafePlanner.Configure(centerX, halfSpanX, _isStandardizedProbe, _rng, _leftHoldMult, _rightHoldMult);
            }
        }

        public void Configure(
            ExerciseMode mode,
            BotPatternParams p,
            Vector3 spawnCenter,
            System.Random rng,
            GameAxis axis = GameAxis.Valorant,
            SkillId skillId = SkillId.VAL_FLICK_CONFIRM,
            bool isStandardizedProbe = false,
            BotArchetypeId? archetypeOverride = null,
            string botModelKey = "",
            float leftHoldMult = 1.0f,
            float rightHoldMult = 1.0f)
        {
            _mode = mode;
            _axis = axis;
            _isStandardizedProbe = isStandardizedProbe;
            _params = p;
            _rng = rng ?? new System.Random();

            BotArchetypeId pickedId = archetypeOverride ?? BotArchetypeProfile.PickForSkill(skillId, axis, isStandardizedProbe, _rng, _lastArchetypeId);
            _archetype = BotArchetypeProfile.Get(pickedId);
            _silhouette = ArenaGeometryPlanner.GetSilhouette(pickedId, axis, isStandardizedProbe);
            if (!isStandardizedProbe) _lastArchetypeId = pickedId;

            MaxHp = Mathf.Max(1f, p.targetHp);
            CurrentHp = MaxHp;
            _anchorPos = spawnCenter;
            _groundBaseY = p.useHumanoid && !p.useSustainedFlight ? spawnCenter.y : 0f;
            _hasCustomStrafeBounds = false;
            _disableCrouch = false;
            _aerialBlend = p.useSustainedFlight ? 1f : 0f;
            transform.position = spawnCenter;
            _velocity = Vector3.zero;
            _prevVelX = 0f;
            _smoothedAccelX = 0f;
            _facingYawDeg = 0f;
            _verticalVel = 0f;
            _isGrounded = true;
            _hitFlashTimer = 0f;
            _isCrouching = false;
            _animStrafeX = 0f;
            _crouchBlend = 0f;
            _keySwitchPauseTimer = 0f;
            _timeSinceDamaged = 99f;
            UnbrokenRegenResets = 0;
            _peekFollowUpPending = false;
            _peekInFollowUp = false;
            _crouchTimer = p.crouchSpamRate > 0.01f ? RandomRange(0.25f, 0.9f / Mathf.Max(0.2f, p.crouchSpamRate)) : 999f;

            bool allowPause = axis == GameAxis.Valorant &&
                              (mode == ExerciseMode.PrecisionClick || mode == ExerciseMode.CounterStrafeClick ||
                               mode == ExerciseMode.BurstRecoilClick || mode == ExerciseMode.AdsScopeClick);
            float maxOffsetX = GetModeMaxOffsetX(mode);
            _useValStrafePlanner = !isStandardizedProbe && allowPause && p.moveSpeedMax > 0.05f;
            _brain.Configure(
                _archetype,
                isStandardizedProbe,
                allowPause,
                p.depthStrafeSpan > 0.1f,
                maxOffsetX,
                p.depthStrafeSpan,
                spawnCenter.x,
                spawnCenter.z,
                _rng);
            _leftHoldMult = leftHoldMult;
            _rightHoldMult = rightHoldMult;
            _brain.SetDirectionalHoldMultipliers(leftHoldMult, rightHoldMult);
            if (_useValStrafePlanner)
                _valStrafePlanner.Configure(spawnCenter.x, maxOffsetX, isStandardizedProbe, _rng, leftHoldMult, rightHoldMult);

            _requestedModelKey = botModelKey ?? "";
            string desiredAgentId = ResolveDesiredAgentId(_requestedModelKey, p.useHumanoid, _rng);
            bool needVisualRebuild = _visualRig == null || !string.Equals(desiredAgentId, _activeModelId, StringComparison.OrdinalIgnoreCase);

            if (needVisualRebuild) RebuildVisuals(desiredAgentId);
            else
            {
                // Reuse the mesh, rig, colliders and animator across trials.
                ApplyLiveParams(p);
                if (_headRenderer != null) _headRenderer.sharedMaterial = _headMat;
                if (_bodyRenderer != null) _bodyRenderer.sharedMaterial = _bodyMat;
                if (_agentRig != null) _agentRig.SetHitFlash(false);
                RestoreMaterials();
                _visualRig.localRotation = Quaternion.identity;
            }

            _lastHorizSign = _brain.DesiredHorizSign;
            _desiredDir = new Vector3(_lastHorizSign, 0f, 0f);
            float speedMult = isStandardizedProbe ? 1f : _archetype.SpeedMult;
            _targetSpeed = RandomRange(_params.moveSpeedMin, _params.moveSpeedMax) * speedMult;
            _reversalTimer = RandomRange(_params.reversalIntervalMin, _params.reversalIntervalMax);
            _jumpTimer = _params.jumpRate > 0.01f ? RandomRange(0.4f, 1.4f / Mathf.Max(0.2f, _params.jumpRate)) : 999f;

            _flightHovering = p.useSustainedFlight;
            _flightPhaseTimer = RandomRange(1.2f, 2.6f);
            _desiredFlyY = spawnCenter.y > 0.5f ? spawnCenter.y : RandomRange(1.8f, 4.4f);

            if (_mode == ExerciseMode.PeekClick)
            {
                _peekPlan = _peekPlanner.NextPeek(_archetype, _params, _rng, 0, _isStandardizedProbe);
                transform.position = new Vector3(_peekPlan.coverX, 0f, spawnCenter.z);
                _anchorPos = new Vector3(_peekPlan.exposeX, 0f, spawnCenter.z);
                _isPeekingOut = !HoldPeekBehindCover;
                _peekFollowUpPending = false;
                _peekInFollowUp = false;
                _peekSteppedAudioPlayed = false;
                _peekTimer = _isPeekingOut ? _peekPlan.holdDuration : 0.2f;
                _targetSpeed = RandomRange(_params.moveSpeedMin, _params.moveSpeedMax) * _peekPlan.speedMult;
            }
            IsTargetVisible = true;
            if (_visualRig != null) _visualRig.gameObject.SetActive(true);
        }

        public void ReleaseNextPeek(int playerAimBiasSide = 0)
        {
            if (_mode != ExerciseMode.PeekClick) return;
            _peekPlan = _peekPlanner.NextPeek(_archetype, _params, _rng, playerAimBiasSide, _isStandardizedProbe);
            transform.position = new Vector3(_peekPlan.coverX, 0f, _anchorPos.z);
            _anchorPos = new Vector3(_peekPlan.exposeX, 0f, _anchorPos.z);
            _velocity = Vector3.zero;
            _isCrouching = false;
            _isPeekingOut = true;
            _peekFollowUpPending = false;
            _peekInFollowUp = false;
            _peekSteppedAudioPlayed = false;
            _peekTimer = _peekPlan.holdDuration;
            _targetSpeed = RandomRange(_params.moveSpeedMin, _params.moveSpeedMax) * _peekPlan.speedMult;
        }

        private static float GetModeMaxOffsetX(ExerciseMode mode)
        {
            switch (mode)
            {
                case ExerciseMode.PrecisionClick: return 2.2f;
                case ExerciseMode.CounterStrafeClick:
                case ExerciseMode.BurstRecoilClick:
                case ExerciseMode.AdsScopeClick: return 3.2f;
                case ExerciseMode.ReactiveTrack:
                case ExerciseMode.DodgeTrack: return 5.2f;
                default: return 5.5f;
            }
        }

        public void ApplyLiveParams(BotPatternParams p)
        {
            if (p == null) return;
            _params = p;
            float archScale = (_params.archetypeScale > 0.2f ? _params.archetypeScale : 1.0f) *
                              (_archetype != null && !_isStandardizedProbe ? _archetype.ScaleMult : 1.0f);

            if (_params.useHumanoid)
            {
                float headR = Mathf.Max(0.08f, _params.headRadius * archScale);
                float bodyR = Mathf.Max(0.14f, _params.targetRadius * archScale);
                EffectiveTargetRadius = headR;

                if (_agentRig != null)
                {
                    float diffScale = Mathf.Clamp((_params.headRadius / 0.125f) * archScale, 0.76f, 1.22f);
                    _agentRig.SetDifficultyScale(diffScale);
                    if (_headCollider != null && _headCollider.transform.parent != null)
                    {
                        Vector3 ls = _headCollider.transform.parent.lossyScale;
                        float s = Mathf.Max(0.0001f, Mathf.Max(Mathf.Abs(ls.x), Mathf.Max(Mathf.Abs(ls.y), Mathf.Abs(ls.z))));
                        _headCollider.radius = headR / s;
                    }
                    if (_bodyCollider != null)
                    {
                        _bodyCollider.radius = bodyR;
                        _bodyCollider.height = 1.02f * diffScale;
                    }
                }
                else if (_relayRoot != null)
                {
                    float diffScale = Mathf.Clamp((_params.headRadius / 0.125f) * archScale, 0.76f, 1.22f);
                    float baseS = _relayBaseScale * diffScale;
                    _relayRoot.transform.localScale = new Vector3(
                        baseS * _silhouette.WidthMult,
                        baseS * _silhouette.HeightMult,
                        baseS * _silhouette.DepthMult);
                    if (_headCollider != null && _headCollider.transform.parent != null)
                    {
                        // Unity PhysX SphereCollider uses max(|sx|, |sy|, |sz|) under non-uniform parent scale
                        Vector3 ls = _headCollider.transform.parent.lossyScale;
                        float s = Mathf.Max(0.001f, Mathf.Max(Mathf.Abs(ls.x), Mathf.Max(Mathf.Abs(ls.y), Mathf.Abs(ls.z))));
                        _headCollider.radius = headR / s;
                    }
                    if (_bodyCollider != null && _bodyCollider.transform.parent != null)
                    {
                        Vector3 ls = _bodyCollider.transform.parent.lossyScale;
                        float sxz = Mathf.Max(0.001f, Mathf.Max(Mathf.Abs(ls.x), Mathf.Abs(ls.z)));
                        float sy = Mathf.Max(0.001f, Mathf.Abs(ls.y));
                        _bodyCollider.radius = bodyR / sxz;
                        _bodyCollider.height = 1.0f / sy;
                    }
                }
                else
                {
                    if (_headTransform != null)
                        _headTransform.localScale = Vector3.one * (headR * 2f);
                    if (_torsoTransform != null)
                    {
                        Vector3 cur = _torsoTransform.localScale;
                        _torsoTransform.localScale = new Vector3(bodyR * 2.05f * _silhouette.WidthMult, cur.y, bodyR * 1.45f * _silhouette.DepthMult);
                    }
                }
                if (_headMarkerTransform != null)
                    _headMarkerTransform.localScale = Vector3.one * (EffectiveTargetRadius * 2f);
                if (_jetpackProp != null)
                    _jetpackProp.SetActive(!_isStandardizedProbe && (_silhouette.HasJetpackCue || _params.useSustainedFlight));
            }
            else
            {
                float r = Mathf.Max(0.11f, _params.targetRadius);
                EffectiveTargetRadius = r;
                if (_headTransform != null)
                    _headTransform.localScale = Vector3.one * (r * 2f);
            }

            if (_params.moveSpeedMax > 0.01f)
            {
                float mult = (_archetype != null && !_isStandardizedProbe) ? _archetype.SpeedMult : 1f;
                _targetSpeed = Mathf.Clamp(_targetSpeed, _params.moveSpeedMin * mult, _params.moveSpeedMax * mult);
            }
            if (_reversalTimer > _params.reversalIntervalMax)
                _reversalTimer = _params.reversalIntervalMax;
        }

        private static string ResolveDesiredAgentId(string modelKey, bool useHumanoid, System.Random rng)
        {
            if (!useHumanoid || string.IsNullOrEmpty(modelKey)) return "";
            var pack = OpenVaimAgentPack.GetOrLoadShared(allowExternal: true);
            if (pack == null || !pack.IsAvailable || pack.Agents.Count == 0) return "";
            if (string.Equals(modelKey, OpenVaimAgentPack.RandomValorantKey, StringComparison.OrdinalIgnoreCase))
            {
                int idx = rng != null ? rng.Next(pack.Agents.Count) : 0;
                return pack.Agents[idx].Id;
            }
            return pack.AgentsById.ContainsKey(modelKey) ? modelKey : "";
        }

        private void RebuildVisuals(string desiredAgentId = "")
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
                Destroy(transform.GetChild(i).gameObject);

            _relayRoot = null;
            _agentRig = null;
            _usingValorantAgent = false;
            _activeModelId = "";
            _animator = null;
            _headCollider = null;
            _bodyCollider = null;
            _headMarkerTransform = null;
            _riflePropTransform = null;
            _jetpackProp = null;
            _relayRenderers = null;
            _relayOrigMaterials = null;
            _flashMaterials = null;
            _animStrafeX = 0f;

            var rigGo = new GameObject("VisualRig");
            rigGo.transform.SetParent(transform, false);
            _visualRig = rigGo.transform;

            float archScale = (_params.archetypeScale > 0.2f ? _params.archetypeScale : 1.0f) *
                              (_archetype != null && !_isStandardizedProbe ? _archetype.ScaleMult : 1.0f);

            if (_params.useHumanoid)
            {
                float headR = Mathf.Max(0.08f, _params.headRadius * archScale);
                float bodyR = Mathf.Max(0.14f, _params.targetRadius * archScale);
                EffectiveTargetRadius = headR;

                if (!string.IsNullOrEmpty(desiredAgentId))
                {
                    var pack = OpenVaimAgentPack.GetOrLoadShared(allowExternal: true);
                    _agentRig = OpenVaimAgentRig.TryCreate(_visualRig, pack, desiredAgentId, _bodyMat);
                    if (_agentRig != null && _agentRig.HeadBone != null)
                    {
                        _usingValorantAgent = true;
                        _activeModelId = _agentRig.AgentId;
                        float diffScale = Mathf.Clamp((_params.headRadius / 0.125f) * archScale, 0.76f, 1.22f);
                        _agentRig.SetDifficultyScale(diffScale);

                        Transform headBone = _agentRig.HeadBone;
                        var headGo = new GameObject("HeadHitbox");
                        headGo.transform.SetParent(headBone, false);
                        headGo.transform.localPosition = Vector3.zero;
                        headGo.transform.localRotation = Quaternion.identity;
                        headGo.transform.localScale = Vector3.one;
                        _headCollider = headGo.AddComponent<SphereCollider>();
                        _headCollider.radius = headR / Mathf.Max(0.0001f, headBone.lossyScale.x);
                        _headTransform = headGo.transform;

                        // Keep torso capsule strictly vertical on _visualRig so Unreal bone orientation never tilts the hitbox
                        var bodyGo = new GameObject("BodyHitbox");
                        bodyGo.transform.SetParent(_visualRig, false);
                        bodyGo.transform.localPosition = new Vector3(0f, 0.86f * diffScale, 0f);
                        bodyGo.transform.localRotation = Quaternion.identity;
                        bodyGo.transform.localScale = Vector3.one;
                        _bodyCollider = bodyGo.AddComponent<CapsuleCollider>();
                        _bodyCollider.radius = bodyR;
                        _bodyCollider.height = 1.02f * diffScale;
                        _torsoTransform = bodyGo.transform;

                        _headRenderer = null;
                        _bodyRenderer = null;
                    }
                }

                if (!_usingValorantAgent)
                {
                    if (_cachedRelayPrefab == null)
                        _cachedRelayPrefab = Resources.Load<GameObject>("Models/Relay");
                    if (_cachedRelayController == null)
                        _cachedRelayController = Resources.Load<RuntimeAnimatorController>("Models/RelayAnimator");

                    GameObject relayPrefab = _cachedRelayPrefab;
                    RuntimeAnimatorController relayCtrl = _cachedRelayController;

                    if (relayPrefab != null)
                    {
                        _relayRoot = Instantiate(relayPrefab, _visualRig);
                        _relayRoot.name = "RelayModel";
                        _relayRoot.transform.localPosition = Vector3.zero;
                        _relayRoot.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                        _relayRoot.transform.localScale = Vector3.one;

                        _relayBaseScale = 1f;
                        var smr = _relayRoot.GetComponentInChildren<SkinnedMeshRenderer>();
                        if (smr != null && smr.bounds.size.y > 0.05f)
                        {
                            _relayBaseScale = 1.75f / smr.bounds.size.y;
                            float relMinY = smr.bounds.min.y - transform.position.y;
                            _relayRoot.transform.localPosition = new Vector3(0f, -relMinY * _relayBaseScale, 0f);
                        }

                        float diffScale = Mathf.Clamp((_params.headRadius / 0.125f) * archScale, 0.76f, 1.22f);
                        float baseS = _relayBaseScale * diffScale;
                        _relayRoot.transform.localScale = new Vector3(
                            baseS * _silhouette.WidthMult,
                            baseS * _silhouette.HeightMult,
                            baseS * _silhouette.DepthMult);

                        _animator = _relayRoot.GetComponentInChildren<Animator>();
                        if (_animator == null) _animator = _relayRoot.AddComponent<Animator>();
                        if (relayCtrl != null) _animator.runtimeAnimatorController = relayCtrl;
                        _animator.applyRootMotion = false;
                        _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        _animator.keepAnimatorStateOnDisable = true;

                        Transform headBone = FindDeepChild(_relayRoot.transform, "Head") ?? _relayRoot.transform;
                        Transform spineBone = FindDeepChild(_relayRoot.transform, "Spine") ?? FindDeepChild(_relayRoot.transform, "Chest") ?? _relayRoot.transform;

                        var headGo = new GameObject("HeadHitbox");
                        headGo.transform.SetParent(headBone, false);
                        headGo.transform.localPosition = Vector3.zero;
                        headGo.transform.localRotation = Quaternion.identity;
                        headGo.transform.localScale = Vector3.one;
                        _headCollider = headGo.AddComponent<SphereCollider>();
                        Vector3 hls = headBone.lossyScale;
                        float hMax = Mathf.Max(0.001f, Mathf.Max(Mathf.Abs(hls.x), Mathf.Max(Mathf.Abs(hls.y), Mathf.Abs(hls.z))));
                        _headCollider.radius = headR / hMax;
                        _headTransform = headGo.transform;

                        var bodyGo = new GameObject("BodyHitbox");
                        bodyGo.transform.SetParent(spineBone, false);
                        bodyGo.transform.localPosition = Vector3.zero;
                        bodyGo.transform.localRotation = Quaternion.identity;
                        bodyGo.transform.localScale = Vector3.one;
                        _bodyCollider = bodyGo.AddComponent<CapsuleCollider>();
                        Vector3 bls = spineBone.lossyScale;
                        float bMaxXZ = Mathf.Max(0.001f, Mathf.Max(Mathf.Abs(bls.x), Mathf.Abs(bls.z)));
                        _bodyCollider.radius = bodyR / bMaxXZ;
                        _bodyCollider.height = 1.0f / Mathf.Max(0.001f, Mathf.Abs(bls.y));
                        _torsoTransform = bodyGo.transform;

                        _relayRenderers = _relayRoot.GetComponentsInChildren<Renderer>();
                        _relayOrigMaterials = new Material[_relayRenderers.Length][];
                        for (int i = 0; i < _relayRenderers.Length; i++)
                            _relayOrigMaterials[i] = _relayRenderers[i].sharedMaterials;
                        _headRenderer = null;
                        _bodyRenderer = null;
                    }
                    else
                    {
                        var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                        body.name = "BodyHitbox";
                        body.transform.SetParent(_visualRig, false);
                        body.transform.localPosition = new Vector3(0f, 0.78f, 0f);
                        body.transform.localScale = new Vector3(bodyR * 2.05f, 0.72f, bodyR * 1.45f);
                        _torsoTransform = body.transform;
                        _bodyRenderer = body.GetComponent<Renderer>();
                        _bodyRenderer.sharedMaterial = _bodyMat;

                        var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                        head.name = "HeadHitbox";
                        head.transform.SetParent(_visualRig, false);
                        head.transform.localPosition = new Vector3(0f, 1.65f, 0f);
                        head.transform.localScale = Vector3.one * (headR * 2f);
                        _headTransform = head.transform;
                        _headRenderer = head.GetComponent<Renderer>();
                        _headRenderer.sharedMaterial = _headMat;
                    }
                }
            }
            else
            {
                float r = Mathf.Max(0.11f, _params.targetRadius);
                EffectiveTargetRadius = r;

                var orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                orb.name = "HeadHitbox";
                orb.transform.SetParent(_visualRig, false);
                orb.transform.localPosition = Vector3.zero;
                orb.transform.localScale = Vector3.one * (r * 2f);
                _headTransform = orb.transform;
                _headRenderer = orb.GetComponent<Renderer>();
                _headRenderer.sharedMaterial = _headMat;
                _bodyRenderer = null;
                _torsoTransform = null;
            }

            if (_params.useHumanoid)
            {
                BuildTacticalRifleProp();
                BuildAerialJetpackProp();
            }

            if (MaxHp > 2f && MaxHp < 500f)
                BuildHpBar();
        }

        private void BuildTacticalRifleProp()
        {
            if (_visualRig == null) return;
            var root = new GameObject("BotRifleProp");
            root.transform.SetParent(_visualRig, false);
            _riflePropTransform = root.transform;

            Material bodyM = _weaponMat != null ? _weaponMat : _bodyMat;
            Material accentM = _weaponAccentMat != null ? _weaponAccentMat : _hitMat;

            CreatePropBox("Receiver", _riflePropTransform, new Vector3(0f, 0f, -0.02f), new Vector3(0.055f, 0.085f, 0.42f), bodyM);
            CreatePropBox("Barrel", _riflePropTransform, new Vector3(0f, 0.015f, -0.34f), new Vector3(0.028f, 0.028f, 0.28f), bodyM);
            CreatePropBox("Stock", _riflePropTransform, new Vector3(0f, -0.015f, 0.24f), new Vector3(0.045f, 0.095f, 0.16f), bodyM);
            CreatePropBox("Magazine", _riflePropTransform, new Vector3(0f, -0.09f, -0.08f), new Vector3(0.036f, 0.13f, 0.065f), bodyM);
            CreatePropBox("OpticTrim", _riflePropTransform, new Vector3(0f, 0.055f, -0.02f), new Vector3(0.035f, 0.026f, 0.11f), accentM);

            UpdateRiflePropTransform();
        }

        private void BuildAerialJetpackProp()
        {
            if (_visualRig == null) return;
            _jetpackProp = new GameObject("OwJetpackProp");
            _jetpackProp.transform.SetParent(_visualRig, false);

            Material bodyM = _weaponMat != null ? _weaponMat : _bodyMat;
            Material glowM = _jetpackMat != null ? _jetpackMat : _hitMat;

            CreatePropBox("JetpackCore", _jetpackProp.transform, new Vector3(0f, 1.18f, 0.21f), new Vector3(0.32f, 0.34f, 0.12f), bodyM);
            CreatePropBox("WingL", _jetpackProp.transform, new Vector3(-0.32f, 1.24f, 0.23f), new Vector3(0.34f, 0.08f, 0.05f), bodyM)
                .transform.localRotation = Quaternion.Euler(0f, 0f, 18f);
            CreatePropBox("WingR", _jetpackProp.transform, new Vector3(0.32f, 1.24f, 0.23f), new Vector3(0.34f, 0.08f, 0.05f), bodyM)
                .transform.localRotation = Quaternion.Euler(0f, 0f, -18f);
            CreatePropBox("ThrusterGlowL", _jetpackProp.transform, new Vector3(-0.11f, 0.96f, 0.22f), new Vector3(0.07f, 0.16f, 0.07f), glowM);
            CreatePropBox("ThrusterGlowR", _jetpackProp.transform, new Vector3(0.11f, 0.96f, 0.22f), new Vector3(0.07f, 0.16f, 0.07f), glowM);

            _jetpackProp.SetActive(!_isStandardizedProbe && (_silhouette.HasJetpackCue || _params.useSustainedFlight));
        }

        private static GameObject CreatePropBox(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            if (r != null)
            {
                if (mat != null) r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            return go;
        }

        private void UpdateRiflePropTransform()
        {
            if (_riflePropTransform == null) return;
            float archScale = (_params.archetypeScale > 0.2f ? _params.archetypeScale : 1.0f) *
                              (_archetype != null && !_isStandardizedProbe ? _archetype.ScaleMult : 1.0f);
            float diffScale = Mathf.Clamp((_params.headRadius / 0.125f) * archScale, 0.76f, 1.22f);
            float hScale = diffScale * _silhouette.HeightMult;
            float wScale = diffScale * _silhouette.WidthMult;
            // Bot faces -Z; right shoulder is -X, barrel extends forward along -Z for authentic Valorant peek silhouettes
            _riflePropTransform.localPosition = new Vector3(-0.22f * wScale, Mathf.Lerp(1.18f, 0.80f, _crouchBlend) * hScale, -0.26f * diffScale);
            _riflePropTransform.localScale = Vector3.one * diffScale;
        }

        private void BuildHpBar()
        {
            _hpBarRoot = new GameObject("HpBar");
            _hpBarRoot.transform.SetParent(_visualRig, false);
            _hpBarRoot.transform.position = AimCenterWorld + Vector3.up * (EffectiveTargetRadius + 0.25f);
            _hpBarRoot.transform.localScale = new Vector3(0.45f, 0.055f, 0.05f);

            var bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bg.transform.SetParent(_hpBarRoot.transform, false);
            Destroy(bg.GetComponent<Collider>());
            bg.GetComponent<Renderer>().sharedMaterial = _bodyMat;

            var fill = GameObject.CreatePrimitive(PrimitiveType.Quad);
            fill.transform.SetParent(_hpBarRoot.transform, false);
            fill.transform.localPosition = new Vector3(0f, 0f, -0.02f);
            Destroy(fill.GetComponent<Collider>());
            fill.GetComponent<Renderer>().sharedMaterial = _hitMat;
            _hpBarFill = fill.transform;
        }

        private static Transform FindDeepChild(Transform parent, string name)
        {
            if (string.Equals(parent.name, name, StringComparison.OrdinalIgnoreCase))
                return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform res = FindDeepChild(parent.GetChild(i), name);
                if (res != null) return res;
            }
            return null;
        }

        // The reserved trajectory is driven by elapsed time, also while invisible.
        public void TickTransfer(float dt,Transform cameraTransform,float x,float z)
        {
            var position=new Vector3(x,_groundBaseY,z);
            _velocity=(position-transform.position)/Mathf.Max(.0001f,dt);
            transform.position=position;
            TickCrouchAndLean(dt,cameraTransform);
            UpdateHeadMarkerPose(cameraTransform);
        }

        public void Tick(float dt, Transform playerCamera, float playerLatSpeed = 0f)
        {
            if (_hitFlashTimer > 0f)
            {
                _hitFlashTimer -= dt;
                if (_hitFlashTimer <= 0f)
                {
                    if (_headRenderer != null) _headRenderer.sharedMaterial = _headMat;
                    if (_bodyRenderer != null) _bodyRenderer.sharedMaterial = _bodyMat;
                    if (_agentRig != null) _agentRig.SetHitFlash(false);
                    RestoreMaterials();
                }
            }

            // Unbroken Tracking (Pacote 2): on non-probe TargetSwitch, breaking contact regenerates HP after a 280ms grace window
            if (!_isStandardizedProbe && _mode == ExerciseMode.TargetSwitch && MaxHp > 2f && MaxHp < 500f)
            {
                _timeSinceDamaged += dt;
                if (CurrentHp < MaxHp && _timeSinceDamaged >= 0.28f)
                {
                    float before = CurrentHp;
                    CurrentHp = Mathf.Min(MaxHp, CurrentHp + MaxHp * 0.85f * dt);
                    if (before < MaxHp && CurrentHp >= MaxHp)
                        UnbrokenRegenResets++;
                }
            }

            if (_hpBarRoot != null && playerCamera != null)
            {
                _hpBarRoot.transform.position = AimCenterWorld + Vector3.up * (EffectiveTargetRadius + 0.25f);
                _hpBarRoot.transform.LookAt(playerCamera.position);
                if (_hpBarFill != null)
                {
                    float frac = Mathf.Clamp01(CurrentHp / MaxHp);
                    _hpBarFill.localScale = new Vector3(frac, 1f, 1f);
                }
            }

            float crosshairErrDeg = 30f;
            if (playerCamera != null)
                crosshairErrDeg = Vector3.Angle(playerCamera.forward, AimCenterWorld - playerCamera.position);

            _brain.SyncKinematics(transform.position.x, transform.position.y, transform.position.z, _velocity.x, _velocity.y, _velocity.z, _isGrounded);
            _brain.UpdatePerception(dt, crosshairErrDeg, playerLatSpeed, _rng);

            _prevVelX = _velocity.x;

            switch (_mode)
            {
                case ExerciseMode.PrecisionClick:
                    if (_params.moveSpeedMax > 0.05f)
                        TickLateralStrafe(dt, 2.2f);
                    break;

                case ExerciseMode.PeekClick:
                    TickPeek(dt);
                    break;

                case ExerciseMode.CounterStrafeClick:
                case ExerciseMode.BurstRecoilClick:
                case ExerciseMode.AdsScopeClick:
                    TickLateralStrafe(dt, 3.2f);
                    break;

                case ExerciseMode.ReactiveTrack:
                case ExerciseMode.DodgeTrack:
                    TickReactiveStrafe(dt, 5.2f);
                    break;

                case ExerciseMode.SmoothTrack:
                    TickSmoothOrbit(dt);
                    break;

                case ExerciseMode.AerialTrack:
                case ExerciseMode.DynamicClick:
                case ExerciseMode.TargetSwitch:
                case ExerciseMode.ProjectileLead:
                    Tick3DAerial(dt);
                    break;
            }

            float rawAccelX = (_velocity.x - _prevVelX) / Mathf.Max(0.005f, dt);
            _smoothedAccelX = Mathf.Lerp(_smoothedAccelX, rawAccelX, Mathf.Clamp01(dt * 12f));

            TickCrouchAndLean(dt, playerCamera);
            UpdateHeadMarkerPose(playerCamera);
        }

        private void UpdateHeadMarkerPose(Transform playerCamera)
        {
            if (_headMarkerTransform == null || _headTransform == null) return;
            _headMarkerTransform.position = AimCenterWorld;
            _headMarkerTransform.localScale = Vector3.one * (EffectiveTargetRadius * 2f);
            if (playerCamera != null)
            {
                Vector3 toCam = playerCamera.position - _headMarkerTransform.position;
                if (toCam.sqrMagnitude > 0.01f)
                    _headMarkerTransform.rotation = Quaternion.LookRotation(toCam.normalized, Vector3.up);
            }
        }

        private void TickCrouchAndLean(float dt, Transform playerCamera)
        {
            if (!_params.useHumanoid || _headTransform == null) return;

            bool forcedCrouchPeek = _mode == ExerciseMode.PeekClick && _isPeekingOut && _peekPlan.crouchOnExpose && Mathf.Abs(transform.position.x) < 1.15f;

            if (_disableCrouch)
            {
                _isCrouching = false;
            }
            else if (forcedCrouchPeek)
            {
                _isCrouching = true;
            }
            else if (_useValStrafePlanner)
            {
                _isCrouching = _valStrafePlanner.WantCrouch;
            }
            else if (_params.crouchSpamRate > 0.02f)
            {
                _crouchTimer -= dt;
                if (_brain.WantCrouchPulse && !_isCrouching && _crouchTimer < 0.55f)
                {
                    _isCrouching = true;
                    _crouchTimer = RandomRange(0.18f, 0.34f);
                }
                else if (_crouchTimer <= 0f)
                {
                    _isCrouching = !_isCrouching;
                    _crouchTimer = _isCrouching
                        ? RandomRange(0.16f, 0.36f)
                        : RandomRange(0.35f, 1.15f / Mathf.Max(0.2f, _params.crouchSpamRate));
                }
            }
            else
            {
                _isCrouching = false;
            }

            _crouchBlend = Mathf.MoveTowards(_crouchBlend, _isCrouching ? 1f : 0f, dt * 8.5f);
            float targetAerial = (!_isGrounded && _params.useSustainedFlight) ? 1f : 0f;
            _aerialBlend = Mathf.MoveTowards(_aerialBlend, targetAerial, dt * 6.5f);
            UpdateRiflePropTransform();

            if (_agentRig != null)
            {
                _agentRig.UpdateLocomotion(dt, _velocity, _isCrouching, _isGrounded);

                if (_torsoTransform != null)
                {
                    float archScale = (_params.archetypeScale > 0.2f ? _params.archetypeScale : 1.0f) *
                                      (_archetype != null && !_isStandardizedProbe ? _archetype.ScaleMult : 1.0f);
                    float diffScale = Mathf.Clamp((_params.headRadius / 0.125f) * archScale, 0.76f, 1.22f);
                    _torsoTransform.localPosition = new Vector3(0f, Mathf.Lerp(0.86f, 0.58f, _crouchBlend) * diffScale, 0f);
                }

                if (_visualRig != null)
                {
                    float targetYaw = 0f;
                    if (playerCamera != null)
                    {
                        Vector3 toPlayer = playerCamera.position - transform.position;
                        toPlayer.y = 0f;
                        if (toPlayer.sqrMagnitude > 0.25f)
                        {
                            float lookAtYaw = Mathf.Atan2(-toPlayer.x, -toPlayer.z) * Mathf.Rad2Deg;
                            targetYaw = Mathf.Clamp(Mathf.DeltaAngle(0f, lookAtYaw), -38f, 38f);
                        }
                    }
                    _facingYawDeg = Mathf.MoveTowardsAngle(_facingYawDeg, targetYaw, dt * 220f);
                    _visualRig.localRotation = Quaternion.Euler(0f, _facingYawDeg, 0f);
                }
                return;
            }

            if (_animator != null && _relayRoot != null)
            {
                _animator.SetFloat(AnimCrouchHash, _crouchBlend);

                float horizSpeed = new Vector2(_velocity.x, _velocity.z).magnitude;
                float normSpeed = Mathf.Max(2.2f, _targetSpeed);
                float signedLat = _visualRig != null ? Vector3.Dot(_velocity, _visualRig.right) : _velocity.x;
                float targetStrafe = Mathf.Clamp(signedLat / normSpeed, -1f, 1f);
                _animStrafeX = Mathf.MoveTowards(_animStrafeX, targetStrafe, dt * 11f);
                _animator.SetFloat(AnimStrafeXHash, _animStrafeX);

                float animSpeed = Mathf.Clamp(0.75f + (horizSpeed / 4.8f) * 0.55f, 0.70f, 1.55f);
                _animator.SetFloat(AnimSpeedHash, animSpeed);

                if (_visualRig != null)
                {
                    float targetYaw = 0f;
                    if (playerCamera != null)
                    {
                        Vector3 toPlayer = playerCamera.position - transform.position;
                        toPlayer.y = 0f;
                        if (toPlayer.sqrMagnitude > 0.25f)
                        {
                            float lookAtYaw = Mathf.Atan2(-toPlayer.x, -toPlayer.z) * Mathf.Rad2Deg;
                            targetYaw = Mathf.Clamp(Mathf.DeltaAngle(0f, lookAtYaw), -38f, 38f);
                        }
                    }
                    _facingYawDeg = Mathf.MoveTowardsAngle(_facingYawDeg, targetYaw, dt * 220f);

                    float baseLean = Mathf.Clamp(-_velocity.x * 0.52f - _smoothedAccelX * 0.045f, -3.8f, 3.8f);
                    float pitchTilt = 0f;
                    if (_aerialBlend > 0.01f)
                    {
                        float maxRoll = Mathf.Max(6f, _silhouette.AerialRollMaxDeg);
                        float aerialRoll = Mathf.Clamp(-_velocity.x * 1.45f - _smoothedAccelX * 0.10f, -maxRoll, maxRoll);
                        baseLean = Mathf.Lerp(baseLean, aerialRoll, _aerialBlend);
                        float basePitch = _silhouette.AerialPitchDeg > 1f ? _silhouette.AerialPitchDeg : 11f;
                        pitchTilt = Mathf.Lerp(0f, basePitch + Mathf.Clamp(-_velocity.y * 1.6f, -6f, 6f), _aerialBlend);
                    }
                    _visualRig.localRotation = Quaternion.Euler(pitchTilt, _facingYawDeg, baseLean);
                }
                return;
            }

            float headY = Mathf.Lerp(1.65f, 1.18f, _crouchBlend);
            _headTransform.localPosition = new Vector3(0f, headY, 0f);
            if (_torsoTransform != null)
            {
                float torsoY = Mathf.Lerp(0.78f, 0.56f, _crouchBlend);
                _torsoTransform.localPosition = new Vector3(0f, torsoY, 0f);
                Vector3 s = _torsoTransform.localScale;
                s.y = Mathf.Lerp(0.72f, 0.52f, _crouchBlend);
                _torsoTransform.localScale = s;
            }

            if (_visualRig != null)
            {
                float leanDeg = Mathf.Clamp(-_velocity.x * 1.4f, -9f, 9f);
                _visualRig.localRotation = Quaternion.Euler(0f, 0f, leanDeg);
            }
        }

        private void TickPeek(float dt)
        {
            Vector3 targetPos = _isPeekingOut
                ? new Vector3(_peekPlan.exposeX, 0f, _anchorPos.z)
                : new Vector3(_peekPlan.coverX, 0f, _anchorPos.z);

            float deltaX = targetPos.x - transform.position.x;
            float dist = Mathf.Abs(deltaX);
            float accel = 44f * (_isStandardizedProbe ? 1f : _archetype.AccelMult);
            float brakeAccel = 86f;

            if (dist < 0.02f)
            {
                transform.position = targetPos;
                _velocity = Vector3.MoveTowards(_velocity, Vector3.zero, brakeAccel * dt);
            }
            else
            {
                float dirX = Mathf.Sign(deltaX);
                bool needBrake = _velocity.x * dirX > 0f && (_velocity.x * _velocity.x) / (2f * brakeAccel) >= dist;
                float desiredVx = needBrake ? 0f : dirX * _targetSpeed;
                _velocity.x = Mathf.MoveTowards(_velocity.x, desiredVx, (needBrake ? brakeAccel : accel) * dt);
                _velocity.y = 0f;
                _velocity.z = 0f;
                float nextX = transform.position.x + _velocity.x * dt;
                if ((deltaX > 0f && nextX > targetPos.x) || (deltaX < 0f && nextX < targetPos.x))
                    nextX = targetPos.x;
                transform.position = new Vector3(nextX, 0f, _anchorPos.z);
            }

            // When HoldDot is enabled, remain safely tucked behind cover until DrillController releases the next peek
            // (except when executing a ShoulderBait / DoubleRePeek follow-up sequence!).
            if (!_isPeekingOut && !_peekFollowUpPending && HoldPeekBehindCover)
                return;

            _peekTimer -= dt;

            // Running-only directional footstep cue: silent walk peeks never emit footsteps
            if (_isPeekingOut && !_peekSteppedAudioPlayed && Mathf.Abs(transform.position.x) < 1.35f)
            {
                _peekSteppedAudioPlayed = true;
                if (!_isStandardizedProbe && !_peekPlan.isSilentWalk)
                    OnSpatialStepCue?.Invoke(transform.position, 0.24f);
            }

            if (_peekTimer <= 0f)
            {
                if (_isPeekingOut)
                {
                    _isPeekingOut = false;
                    _isCrouching = false;
                    if (!_isStandardizedProbe && _peekPlan.hasFollowUpRePeek && !_peekInFollowUp)
                    {
                        _peekFollowUpPending = true;
                        _peekTimer = RandomRange(0.20f, 0.30f);
                    }
                    else
                    {
                        _peekFollowUpPending = false;
                        _peekInFollowUp = false;
                        _peekTimer = 0.24f;
                    }
                }
                else if (_peekFollowUpPending)
                {
                    // Phase 2 of ShoulderBait / DoubleRePeek: swing back out from the same cover side
                    _peekFollowUpPending = false;
                    _peekInFollowUp = true;
                    _isPeekingOut = true;
                    _isCrouching = false;
                    _peekPlan.exposeX = _peekPlan.followUpExposeX;
                    _peekPlan.crouchOnExpose = _peekPlan.followUpCrouch;
                    _peekPlan.isSilentWalk = false;
                    _anchorPos = new Vector3(_peekPlan.exposeX, 0f, _anchorPos.z);
                    _peekSteppedAudioPlayed = false;
                    _peekTimer = _peekPlan.followUpHoldDuration;
                    _targetSpeed = RandomRange(_params.moveSpeedMin, _params.moveSpeedMax) * _peekPlan.followUpSpeedMult;
                }
                else
                {
                    _isPeekingOut = true;
                    _peekPlan = _peekPlanner.NextPeek(_archetype, _params, _rng, 0, _isStandardizedProbe);
                    transform.position = new Vector3(_peekPlan.coverX, 0f, _anchorPos.z);
                    _anchorPos = new Vector3(_peekPlan.exposeX, 0f, _anchorPos.z);
                    _velocity = Vector3.zero;
                    _isCrouching = false;
                    _peekFollowUpPending = false;
                    _peekInFollowUp = false;
                    _peekSteppedAudioPlayed = false;
                    _peekTimer = _peekPlan.holdDuration;
                    _targetSpeed = RandomRange(_params.moveSpeedMin, _params.moveSpeedMax) * _peekPlan.speedMult;
                }
            }
        }

        private void TickLateralStrafe(float dt, float maxOffset)
        {
            float speedFactor;
            bool wantPause;

            if (_useValStrafePlanner)
            {
                _valStrafePlanner.Tick(dt, transform.position.x, _params.reversalIntervalMin, _params.reversalIntervalMax, _rng, out bool reversed, out bool emitFootstep);
                if (reversed)
                {
                    SetHorizDirection(_valStrafePlanner.DesiredHorizSign);
                    float mult = _archetype != null ? _archetype.SpeedMult : 1f;
                    _targetSpeed = RandomRange(_params.moveSpeedMin, _params.moveSpeedMax) * mult;
                }
                if (emitFootstep)
                    OnSpatialStepCue?.Invoke(transform.position, 0.20f);
                wantPause = _valStrafePlanner.WantPause;
                speedFactor = wantPause ? 0f : _valStrafePlanner.SpeedFactor;
            }
            else
            {
                _brain.TickDecision(dt, _params.reversalIntervalMin, _params.reversalIntervalMax, _rng, out bool reversed);
                if (reversed)
                {
                    SetHorizDirection(_brain.DesiredHorizSign);
                    float mult = _isStandardizedProbe ? 1f : _archetype.SpeedMult;
                    _targetSpeed = RandomRange(_params.moveSpeedMin, _params.moveSpeedMax) * mult;
                    if (!_isStandardizedProbe) OnSpatialStepCue?.Invoke(transform.position, 0.20f);
                }
                wantPause = _brain.WantPause;
                speedFactor = wantPause ? 0f : _brain.TargetSpeedFactor;
            }

            Vector3 desiredVel = _desiredDir * (_targetSpeed * speedFactor);
            float baseAccel = _params.accel > 1f ? _params.accel : 38f;
            float accel = (wantPause ? 64f : baseAccel * (_isStandardizedProbe ? 1f : _archetype.AccelMult));
            _velocity = Vector3.MoveTowards(_velocity, desiredVel, accel * dt);

            Vector3 nextPos = transform.position + _velocity * dt;
            if (_hasCustomStrafeBounds)
            {
                nextPos.x = Mathf.Clamp(nextPos.x, _strafeMinX, _strafeMaxX);
                nextPos.z = Mathf.Clamp(nextPos.z, _strafeMinZ, _strafeMaxZ);
            }
            else
            {
                nextPos.x = Mathf.Clamp(nextPos.x, _anchorPos.x - maxOffset - 0.35f, _anchorPos.x + maxOffset + 0.35f);
            }
            nextPos.y = _groundBaseY;
            transform.position = nextPos;
        }

        private void TickReactiveStrafe(float dt, float maxOffset)
        {
            _brain.TickDecision(dt, _params.reversalIntervalMin, _params.reversalIntervalMax, _rng, out bool reversed);
            if (reversed)
            {
                SetHorizDirection(_brain.DesiredHorizSign);
                float mult = _isStandardizedProbe ? 1f : _archetype.SpeedMult;
                _targetSpeed = RandomRange(_params.moveSpeedMin, _params.moveSpeedMax) * mult;
                if (!_isStandardizedProbe)
                {
                    _keySwitchPauseTimer = RandomRange(0.015f, 0.035f);
                    OnSpatialStepCue?.Invoke(transform.position, 0.25f);
                }
            }

            if (_keySwitchPauseTimer > 0f)
                _keySwitchPauseTimer = Mathf.Max(0f, _keySwitchPauseTimer - dt);

            float vz = 0f;
            if (_params.depthStrafeSpan > 0.1f)
                vz = _brain.DesiredDepthSign * (_targetSpeed * _brain.DepthSpeedScale);

            float desiredVx = _keySwitchPauseTimer > 0f ? 0f : (_desiredDir.x * (_targetSpeed * _brain.TargetSpeedFactor));
            Vector3 desiredVel = new Vector3(desiredVx, 0f, vz);
            float accel = Mathf.Max(14f, _params.accel * (_isStandardizedProbe ? 1f : _archetype.AccelMult));
            _velocity = Vector3.MoveTowards(_velocity, desiredVel, accel * dt);

            Vector3 p = transform.position + _velocity * dt;
            if (_hasCustomStrafeBounds)
            {
                p.x = Mathf.Clamp(p.x, _strafeMinX, _strafeMaxX);
                p.z = Mathf.Clamp(p.z, _strafeMinZ, _strafeMaxZ);
            }
            else
            {
                p.x = Mathf.Clamp(p.x, _anchorPos.x - maxOffset - 0.5f, _anchorPos.x + maxOffset + 0.5f);
                p.z = Mathf.Clamp(p.z, 7.5f, 19.5f);
            }
            p.y = _groundBaseY;
            transform.position = p;
        }

        private void TickSmoothOrbit(float dt)
        {
            _reversalTimer -= dt;
            Vector3 rel = transform.position - _anchorPos;
            if (Mathf.Abs(rel.x) > 5.8f)
                SetHorizDirection(rel.x > 0f ? -1 : 1);
            if (Mathf.Abs(rel.y) > 2.2f)
                _desiredDir.y = rel.y > 0f ? -0.45f : 0.45f;

            if (_reversalTimer <= 0f)
            {
                if (_rng.NextDouble() < 0.65)
                    SetHorizDirection(-_lastHorizSign);
                _desiredDir.y = RandomRange(-0.55f, 0.55f);
                _desiredDir.Normalize();
                _targetSpeed = RandomRange(_params.moveSpeedMin, _params.moveSpeedMax);
                _reversalTimer = RandomRange(_params.reversalIntervalMin, _params.reversalIntervalMax);
            }

            Vector3 desiredVel = _desiredDir * _targetSpeed;
            _velocity = Vector3.MoveTowards(_velocity, desiredVel, _params.accel * dt);
            Vector3 p = transform.position + _velocity * dt;
            p.y = Mathf.Clamp(p.y, 1.0f, 4.4f);
            p.z = _anchorPos.z;
            transform.position = p;
        }

        private void Tick3DAerial(float dt)
        {
            _brain.TickDecision(dt, _params.reversalIntervalMin, _params.reversalIntervalMax, _rng, out bool reversed);
            if (reversed)
            {
                SetHorizDirection(_brain.DesiredHorizSign);
                float mult = _isStandardizedProbe ? 1f : _archetype.SpeedMult;
                _targetSpeed = RandomRange(_params.moveSpeedMin, _params.moveSpeedMax) * mult;
                if (!_isStandardizedProbe && _isGrounded) OnSpatialStepCue?.Invoke(transform.position, 0.22f);
            }

            if (_params.useHumanoid && _params.useSustainedFlight)
            {
                _flightPhaseTimer -= dt;
                if (_flightPhaseTimer <= 0f)
                {
                    _flightHovering = !_flightHovering;
                    _flightPhaseTimer = _flightHovering ? RandomRange(1.7f, 3.2f) : RandomRange(0.95f, 1.7f);
                    if (_flightHovering)
                    {
                        _desiredFlyY = RandomRange(1.5f, 4.9f);
                        if (!_isStandardizedProbe) OnSpatialJumpCue?.Invoke(transform.position);
                    }
                }

                if (_flightHovering)
                {
                    float yErr = _desiredFlyY - transform.position.y;
                    float vy = Mathf.Clamp(yErr * 3.4f, -4.8f, 4.8f);
                    if (Mathf.Abs(yErr) < 0.25f && _rng.NextDouble() < 1.0 - Math.Pow(0.955, 60.0 * dt))
                        _desiredFlyY = RandomRange(1.35f, 5.0f);

                    float vz = 0f;
                    if (_params.depthStrafeSpan > 0.1f)
                        vz = _brain.DesiredDepthSign * (_targetSpeed * _brain.DepthSpeedScale);

                    Vector3 desiredVel = new Vector3(_desiredDir.x * (_targetSpeed * _brain.TargetSpeedFactor), vy, vz);
                    float accel = Mathf.Max(14f, _params.accel * (_isStandardizedProbe ? 1f : _archetype.AccelMult));
                    _velocity = Vector3.MoveTowards(_velocity, desiredVel, accel * dt);
                    Vector3 p = transform.position + _velocity * dt;
                    p.y = Mathf.Clamp(p.y, 0.8f, 5.4f);
                    p.z = Mathf.Clamp(p.z, 9.0f, 21.0f);
                    transform.position = p;
                    _isGrounded = false;
                    _verticalVel = _velocity.y;
                    return;
                }
            }

            if (_params.useHumanoid)
            {
                if (_isGrounded && _params.jumpRate > 0.02f)
                {
                    _jumpTimer -= dt;
                    if (_jumpTimer <= 0f)
                    {
                        _verticalVel = RandomRange(5.8f, 8.6f);
                        _isGrounded = false;
                        _jumpTimer = RandomRange(0.55f, 1.5f / Mathf.Max(0.25f, _params.jumpRate));
                        if (!_isStandardizedProbe) OnSpatialJumpCue?.Invoke(transform.position);
                    }
                }
                else if (!_isGrounded)
                {
                    _verticalVel -= 16.5f * dt;
                }

                float vz = _params.depthStrafeSpan > 0.1f ? _brain.DesiredDepthSign * (_targetSpeed * 0.28f) : 0f;
                Vector3 desiredVel = new Vector3(_desiredDir.x * (_targetSpeed * _brain.TargetSpeedFactor), 0f, vz);
                _velocity = Vector3.MoveTowards(_velocity, desiredVel, _params.accel * dt);
                Vector3 p = transform.position + new Vector3(_velocity.x * dt, _verticalVel * dt, _velocity.z * dt);
                if (_hasCustomStrafeBounds)
                {
                    p.x = Mathf.Clamp(p.x, _strafeMinX, _strafeMaxX);
                    p.z = Mathf.Clamp(p.z, _strafeMinZ, _strafeMaxZ);
                }
                else
                {
                    p.z = Mathf.Clamp(p.z, 9.0f, 21.5f);
                }
                if (p.y <= _groundBaseY)
                {
                    p.y = _groundBaseY;
                    _verticalVel = 0f;
                    _isGrounded = true;
                }
                transform.position = p;
            }
            else
            {
                Vector3 rel = transform.position - _anchorPos;
                if (Mathf.Abs(rel.y) > 2.4f)
                    _desiredDir.y = rel.y > 0f ? -0.6f : 0.6f;
                else if (reversed)
                    _desiredDir.y = RandomRange(-0.7f, 0.7f);

                Vector3 desiredVel = _desiredDir.normalized * _targetSpeed;
                _velocity = Vector3.MoveTowards(_velocity, desiredVel, _params.accel * dt);
                Vector3 p = transform.position + _velocity * dt;
                p.y = Mathf.Clamp(p.y, 0.9f, 4.8f);
                p.z = _anchorPos.z;
                transform.position = p;
            }
        }

        private void SetHorizDirection(int newSign)
        {
            if (newSign != _lastHorizSign)
                _lastHorizSign = newSign;
            _desiredDir = new Vector3(newSign, _desiredDir.y, 0f).normalized;
        }

        public void ShowTarget(bool show)
        {
            IsTargetVisible = show;
            if (_visualRig != null && _visualRig.gameObject.activeSelf != show)
                _visualRig.gameObject.SetActive(show);
        }

        public void MarkHead()
        {
            if (_headCollider == null || _headRenderer != null || _visualRig == null) return;
            // Clean non-obstructive thin halo ring matching exact mathematical HeadHitbox diameter
            // (leaves the agent/Relay face completely unobstructed while clearly framing head circumference)
            var marker = new GameObject("AimMarker");
            marker.transform.SetParent(_visualRig, false);
            var mf = marker.AddComponent<MeshFilter>();
            mf.sharedMesh = GetOrCreateHeadRingMesh();
            var mr = marker.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _headMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            _headRenderer = mr;
            _headMarkerTransform = marker.transform;
            _headMarkerTransform.position = AimCenterWorld;
            _headMarkerTransform.rotation = Quaternion.identity;
            _headMarkerTransform.localScale = Vector3.one * (EffectiveTargetRadius * 2f);
        }

        private static Mesh GetOrCreateHeadRingMesh()
        {
            if (_cachedHeadRingMesh != null) return _cachedHeadRingMesh;

            // Thin circular annulus in XY plane (unit diameter = 1.0, inner radius = 0.46, outer radius = 0.56)
            // Built double-sided so it renders cleanly regardless of camera angle
            const int segs = 36;
            const float rIn = 0.46f;
            const float rOut = 0.56f;
            var verts = new Vector3[segs * 4];
            var norms = new Vector3[segs * 4];
            var tris = new int[segs * 12];

            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                float cx = Mathf.Cos(a);
                float sy = Mathf.Sin(a);
                // Front face (+Z normal)
                verts[i * 2] = new Vector3(cx * rIn, sy * rIn, 0.01f);
                verts[i * 2 + 1] = new Vector3(cx * rOut, sy * rOut, 0.01f);
                norms[i * 2] = Vector3.forward;
                norms[i * 2 + 1] = Vector3.forward;
                // Back face (-Z normal)
                int bi = segs * 2 + i * 2;
                verts[bi] = new Vector3(cx * rIn, sy * rIn, -0.01f);
                verts[bi + 1] = new Vector3(cx * rOut, sy * rOut, -0.01f);
                norms[bi] = Vector3.back;
                norms[bi + 1] = Vector3.back;
            }

            int ti = 0;
            for (int i = 0; i < segs; i++)
            {
                int n = (i + 1) % segs;
                int i0 = i * 2, i1 = i * 2 + 1, n0 = n * 2, n1 = n * 2 + 1;
                tris[ti++] = i0; tris[ti++] = n1; tris[ti++] = i1;
                tris[ti++] = i0; tris[ti++] = n0; tris[ti++] = n1;

                int off = segs * 2;
                int bi0 = off + i0, bi1 = off + i1, bn0 = off + n0, bn1 = off + n1;
                tris[ti++] = bi0; tris[ti++] = bi1; tris[ti++] = bn1;
                tris[ti++] = bi0; tris[ti++] = bn1; tris[ti++] = bn0;
            }

            var mesh = new Mesh { name = "KinesisHeadHaloRing" };
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            _cachedHeadRingMesh = mesh;
            return _cachedHeadRingMesh;
        }

        private void RestoreMaterials()
        {
            if (_relayRenderers == null || _relayOrigMaterials == null) return;
            for (int i = 0; i < _relayRenderers.Length; i++)
                if (_relayRenderers[i] != null) _relayRenderers[i].sharedMaterials = _relayOrigMaterials[i];
        }

        public bool ApplyDamage(float dmg, bool isHeadshot, bool isContinuousBeam = false, int aimBiasSide = 0)
        {
            CurrentHp -= dmg;
            _timeSinceDamaged = 0f;
            _hitFlashTimer = 0.055f;
            _brain.NotifyDamage(_rng, isContinuousBeam, dmg, aimBiasSide);

            if (_headRenderer != null) _headRenderer.sharedMaterial = _hitMat;
            if (_bodyRenderer != null && !isHeadshot) _bodyRenderer.sharedMaterial = _hitMat;
            if (_agentRig != null) _agentRig.SetHitFlash(true);
            if (_relayRenderers != null && _hitMat != null && MaxHp < 500)
            {
                if (_flashMaterials == null)
                {
                    _flashMaterials = new Material[_relayRenderers.Length][];
                    for (int i = 0; i < _relayRenderers.Length; i++)
                    {
                        var flash = new Material[_relayOrigMaterials[i].Length];
                        for (int m = 0; m < flash.Length; m++) flash[m] = _hitMat;
                        _flashMaterials[i] = flash;
                    }
                }
                for (int i = 0; i < _relayRenderers.Length; i++)
                    _relayRenderers[i].sharedMaterials = _flashMaterials[i];
            }
            return CurrentHp <= 0f;
        }

        public int CurrentHorizSign => _lastHorizSign;

        private float RandomRange(float min, float max)
        {
            if (max <= min) return min;
            return min + (float)_rng.NextDouble() * (max - min);
        }
    }
}
