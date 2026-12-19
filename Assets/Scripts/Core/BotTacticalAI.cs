using System;

namespace Kinesis.Core
{
    /// <summary>
    /// Normalized response curves (0..1) and Dave Mark compensation for Utility AI scoring.
    /// </summary>
    public static class UtilityCurves
    {
        public static float Clamp01(float x) => x < 0f ? 0f : (x > 1f ? 1f : x);

        public static float InverseLerp01(float x, float a, float b)
        {
            if (Math.Abs(a - b) < 1e-6f) return x >= b ? 1f : 0f;
            return Clamp01((x - a) / (b - a));
        }

        public static float Linear(float t) => Clamp01(t);

        public static float Quadratic(float t)
        {
            float c = Clamp01(t);
            return c * c;
        }

        public static float InverseQuadratic(float t)
        {
            float inv = 1f - Clamp01(t);
            return Clamp01(1f - inv * inv);
        }

        public static float Smoothstep(float t)
        {
            float c = Clamp01(t);
            return c * c * (3f - 2f * c);
        }

        public static float Sigmoid(float t, float k = 8f, float mid = 0.5f)
        {
            float c = Clamp01(t);
            double exp = Math.Exp(-k * (c - mid));
            return Clamp01((float)(1.0 / (1.0 + exp)));
        }

        /// <summary>
        /// Dave Mark's compensation factor: avoids dragging multi-factor products toward zero
        /// while preserving an exact 0.0 as a hard veto.
        /// </summary>
        public static float Compensate(float product, int count)
        {
            if (count <= 1) return Clamp01(product);
            float p = Clamp01(product);
            float modFactor = 1f - 1f / count;
            float makeUp = (1f - p) * modFactor;
            return Clamp01(p + makeUp * p);
        }
    }

    public enum BotArchetypeId
    {
        BenchmarkNeutral = 0,
        ValAngleHolder = 1,
        ValWideDuelist = 2,
        ValSkirmisher = 3,
        OwFlanker = 4,
        OwDuelist = 5,
        OwBruiser = 6,
        OwAerialSpecialist = 7
    }

    public enum StrafeIntent
    {
        LongStrafe = 0,
        MicroStrafe = 1,
        ReactiveBreak = 2,
        CounterStrafePause = 3,
        AntiMirrorBreak = 4,
        BoundaryRecover = 5
    }

    public enum PeekStyle
    {
        Jiggle = 0,
        Tight = 1,
        WideSwing = 2,
        CrouchPeek = 3
    }

    /// <summary>
    /// 8 authentic tactical Valorant peek variants (Pacote 2) mapped cleanly onto the 4 base PeekStyle categories.
    /// Includes silent walk peeks (no footstep audio), shoulder baits, double re-peeks, and crouch swings.
    /// </summary>
    public enum MixedPeekVariant
    {
        TightWalk = 0,
        TightRun = 1,
        WideSwing = 2,
        JiggleInfo = 3,
        CrouchSwing = 4,
        SilentCrouchHold = 5,
        ShoulderBait = 6,
        DoubleRePeek = 7
    }

    public enum ValorantStrafePattern
    {
        CounterStrafeBurst = 0,
        CrouchStrafe = 1,
        ACrouchD = 2,
        WideSwingGlide = 3,
        SilentWalkStrafe = 4
    }

    public struct PeekPlan
    {
        public PeekStyle style;
        public MixedPeekVariant variant;
        public int side;
        public float coverX;
        public float exposeX;
        public float holdDuration;
        public float speedMult;
        public bool crouchOnExpose;
        public bool isSilentWalk;
        public bool hasFollowUpRePeek;
        public float followUpExposeX;
        public float followUpHoldDuration;
        public float followUpSpeedMult;
        public bool followUpCrouch;
    }

    /// <summary>
    /// Individualized combatant movement archetype profiles (cached statically for zero GC).
    /// </summary>
    public sealed class BotArchetypeProfile
    {
        public BotArchetypeId Id;
        public string NamePt;
        public float ScaleMult;
        public float SpeedMult;
        public float AccelMult;
        public float ShortStrafeBias;
        public float LongStrafeBias;
        public float ReactivityWeight;
        public float AntiMirrorWeight;
        public float PauseWeight;
        public float CrouchBias;
        public float DepthStrafeWeight;
        public float ReactionDelayMinSec;
        public float ReactionDelayMaxSec;
        public float MinCommitSec;
        public float[] PeekStyleWeights; // [Jiggle, Tight, WideSwing, CrouchPeek]

        private static readonly BotArchetypeProfile BenchmarkNeutralProfile = new BotArchetypeProfile
        {
            Id = BotArchetypeId.BenchmarkNeutral,
            NamePt = "Referência Padronizada",
            ScaleMult = 1.00f,
            SpeedMult = 1.00f,
            AccelMult = 1.00f,
            ShortStrafeBias = 0.50f,
            LongStrafeBias = 0.50f,
            ReactivityWeight = 0.00f,
            AntiMirrorWeight = 0.00f,
            PauseWeight = 0.00f,
            CrouchBias = 0.30f,
            DepthStrafeWeight = 0.25f,
            ReactionDelayMinSec = 0.25f,
            ReactionDelayMaxSec = 0.25f,
            MinCommitSec = 0.28f,
            PeekStyleWeights = new[] { 0.25f, 0.55f, 0.20f, 0.00f }
        };

        private static readonly BotArchetypeProfile ValAngleHolderProfile = new BotArchetypeProfile
        {
            Id = BotArchetypeId.ValAngleHolder,
            NamePt = "Âncora Tática",
            ScaleMult = 1.00f,
            SpeedMult = 0.94f,
            AccelMult = 0.95f,
            ShortStrafeBias = 0.42f,
            LongStrafeBias = 0.72f,
            ReactivityWeight = 0.32f,
            AntiMirrorWeight = 0.15f,
            PauseWeight = 0.85f,
            CrouchBias = 0.35f,
            DepthStrafeWeight = 0.15f,
            ReactionDelayMinSec = 0.21f,
            ReactionDelayMaxSec = 0.30f,
            MinCommitSec = 0.32f,
            PeekStyleWeights = new[] { 0.20f, 0.52f, 0.13f, 0.15f }
        };

        private static readonly BotArchetypeProfile ValWideDuelistProfile = new BotArchetypeProfile
        {
            Id = BotArchetypeId.ValWideDuelist,
            NamePt = "Duelista Wide-Swing",
            ScaleMult = 0.98f,
            SpeedMult = 1.12f,
            AccelMult = 1.12f,
            ShortStrafeBias = 0.35f,
            LongStrafeBias = 0.86f,
            ReactivityWeight = 0.46f,
            AntiMirrorWeight = 0.22f,
            PauseWeight = 0.45f,
            CrouchBias = 0.30f,
            DepthStrafeWeight = 0.22f,
            ReactionDelayMinSec = 0.19f,
            ReactionDelayMaxSec = 0.28f,
            MinCommitSec = 0.30f,
            PeekStyleWeights = new[] { 0.22f, 0.18f, 0.46f, 0.14f }
        };

        private static readonly BotArchetypeProfile ValSkirmisherProfile = new BotArchetypeProfile
        {
            Id = BotArchetypeId.ValSkirmisher,
            NamePt = "Escaramuçador AD",
            ScaleMult = 0.96f,
            SpeedMult = 1.03f,
            AccelMult = 1.16f,
            ShortStrafeBias = 0.84f,
            LongStrafeBias = 0.44f,
            ReactivityWeight = 0.62f,
            AntiMirrorWeight = 0.35f,
            PauseWeight = 0.68f,
            CrouchBias = 0.58f,
            DepthStrafeWeight = 0.20f,
            ReactionDelayMinSec = 0.19f,
            ReactionDelayMaxSec = 0.27f,
            MinCommitSec = 0.24f,
            PeekStyleWeights = new[] { 0.38f, 0.24f, 0.14f, 0.24f }
        };

        private static readonly BotArchetypeProfile OwFlankerProfile = new BotArchetypeProfile
        {
            Id = BotArchetypeId.OwFlanker,
            NamePt = "Flanqueador Ágil",
            ScaleMult = 0.90f,
            SpeedMult = 1.10f,
            AccelMult = 1.24f,
            ShortStrafeBias = 0.86f,
            LongStrafeBias = 0.48f,
            ReactivityWeight = 0.82f,
            AntiMirrorWeight = 0.78f,
            PauseWeight = 0.00f,
            CrouchBias = 0.72f,
            DepthStrafeWeight = 0.52f,
            ReactionDelayMinSec = 0.19f,
            ReactionDelayMaxSec = 0.26f,
            MinCommitSec = 0.20f,
            PeekStyleWeights = new[] { 0.45f, 0.25f, 0.20f, 0.10f }
        };

        private static readonly BotArchetypeProfile OwDuelistProfile = new BotArchetypeProfile
        {
            Id = BotArchetypeId.OwDuelist,
            NamePt = "Duelista Hitscan",
            ScaleMult = 0.97f,
            SpeedMult = 1.02f,
            AccelMult = 1.10f,
            ShortStrafeBias = 0.62f,
            LongStrafeBias = 0.74f,
            ReactivityWeight = 0.70f,
            AntiMirrorWeight = 0.72f,
            PauseWeight = 0.00f,
            CrouchBias = 0.62f,
            DepthStrafeWeight = 0.42f,
            ReactionDelayMinSec = 0.20f,
            ReactionDelayMaxSec = 0.29f,
            MinCommitSec = 0.24f,
            PeekStyleWeights = new[] { 0.30f, 0.35f, 0.25f, 0.10f }
        };

        private static readonly BotArchetypeProfile OwBruiserProfile = new BotArchetypeProfile
        {
            Id = BotArchetypeId.OwBruiser,
            NamePt = "Tanque / Bruiser",
            ScaleMult = 1.12f,
            SpeedMult = 0.88f,
            AccelMult = 0.86f,
            ShortStrafeBias = 0.32f,
            LongStrafeBias = 0.88f,
            ReactivityWeight = 0.42f,
            AntiMirrorWeight = 0.50f,
            PauseWeight = 0.00f,
            CrouchBias = 0.22f,
            DepthStrafeWeight = 0.48f,
            ReactionDelayMinSec = 0.22f,
            ReactionDelayMaxSec = 0.30f,
            MinCommitSec = 0.34f,
            PeekStyleWeights = new[] { 0.15f, 0.35f, 0.40f, 0.10f }
        };

        private static readonly BotArchetypeProfile OwAerialSpecialistProfile = new BotArchetypeProfile
        {
            Id = BotArchetypeId.OwAerialSpecialist,
            NamePt = "Especialista Aéreo",
            ScaleMult = 0.98f,
            SpeedMult = 1.06f,
            AccelMult = 1.05f,
            ShortStrafeBias = 0.44f,
            LongStrafeBias = 0.82f,
            ReactivityWeight = 0.68f,
            AntiMirrorWeight = 0.45f,
            PauseWeight = 0.00f,
            CrouchBias = 0.20f,
            DepthStrafeWeight = 0.46f,
            ReactionDelayMinSec = 0.20f,
            ReactionDelayMaxSec = 0.28f,
            MinCommitSec = 0.28f,
            PeekStyleWeights = new[] { 0.25f, 0.25f, 0.40f, 0.10f }
        };

        private static readonly BotArchetypeId[] ValPool =
        {
            BotArchetypeId.ValAngleHolder,
            BotArchetypeId.ValWideDuelist,
            BotArchetypeId.ValSkirmisher
        };

        private static readonly BotArchetypeId[] OwPool =
        {
            BotArchetypeId.OwFlanker,
            BotArchetypeId.OwDuelist,
            BotArchetypeId.OwBruiser
        };

        public static BotArchetypeProfile Get(BotArchetypeId id)
        {
            switch (id)
            {
                case BotArchetypeId.ValAngleHolder: return ValAngleHolderProfile;
                case BotArchetypeId.ValWideDuelist: return ValWideDuelistProfile;
                case BotArchetypeId.ValSkirmisher: return ValSkirmisherProfile;
                case BotArchetypeId.OwFlanker: return OwFlankerProfile;
                case BotArchetypeId.OwDuelist: return OwDuelistProfile;
                case BotArchetypeId.OwBruiser: return OwBruiserProfile;
                case BotArchetypeId.OwAerialSpecialist: return OwAerialSpecialistProfile;
                default: return BenchmarkNeutralProfile;
            }
        }

        public static BotArchetypeId PickForSkill(
            SkillId skill,
            GameAxis axis,
            bool isProbe,
            Random rng,
            BotArchetypeId? avoid = null)
        {
            if (isProbe) return BotArchetypeId.BenchmarkNeutral;
            if (skill == SkillId.OW_VERTICAL_AERIAL) return BotArchetypeId.OwAerialSpecialist;

            BotArchetypeId[] pool = (axis == GameAxis.Valorant ||
                                     skill == SkillId.VAL_ANGLE_PEEK ||
                                     skill == SkillId.VAL_COUNTER_STRAFE ||
                                     skill == SkillId.VAL_BURST_RECOIL ||
                                     skill == SkillId.VAL_MICRO_HEAD ||
                                     skill == SkillId.VAL_REVEAL)
                ? ValPool
                : OwPool;

            if (skill == SkillId.SHARED_SWITCH_BURST && rng != null && rng.NextDouble() < 0.28)
                return BotArchetypeId.OwAerialSpecialist;

            int idx = rng != null ? rng.Next(pool.Length) : 0;
            BotArchetypeId chosen = pool[idx];
            if (avoid.HasValue && chosen == avoid.Value && pool.Length > 1)
                chosen = pool[(idx + 1) % pool.Length];
            return chosen;
        }
    }

    /// <summary>
    /// Plain fields blackboard (zero Dictionary / boxing allocations on hot per-frame ticks).
    /// </summary>
    public sealed class BotBlackboard
    {
        public float posX, posY, posZ;
        public float anchorX, anchorZ;
        public float maxOffsetX, depthSpanZ;
        public float velX, velY, velZ;
        public bool isGrounded;
        public int horizSign = 1;
        public int depthSign = 1;

        public float elapsedTime;
        public float timeInIntent;
        public float timeInDirection;
        public float timeSinceReversal;
        public float timeSinceDamage;
        public float timeSinceCrouchToggle;

        public float playerLatSpeed;
        public float crosshairErrorDeg;
        public float underCrosshairSec;
        public float perceivedThreat01;
        public float mirrorDurationSec;

        public bool isStandardizedProbe;
        public bool allowCounterStrafePause;
        public bool allowDepthStrafe;
    }

    /// <summary>
    /// Utility AI + hysteresis state brain replacing artificial fixed-timer direction flips.
    /// Guarantees invariant open-loop behavior when isStandardizedProbe == true.
    /// </summary>
    public sealed class BotTacticalBrain
    {
        public BotArchetypeProfile Profile { get; private set; } = BotArchetypeProfile.Get(BotArchetypeId.BenchmarkNeutral);
        public BotBlackboard BB { get; } = new BotBlackboard();
        public StrafeIntent CurrentIntent { get; private set; } = StrafeIntent.LongStrafe;

        public float IntentCommitRemaining { get; private set; }
        public float TargetSpeedFactor { get; private set; } = 1.0f;
        public float DepthSpeedScale { get; private set; } = 0.36f;
        public int DesiredHorizSign { get; private set; } = 1;
        public int DesiredDepthSign { get; private set; } = 1;
        public bool WantPause { get; private set; }
        public bool WantCrouchPulse { get; private set; }
        public int TransitionCount { get; private set; }

        private float _decisionAccum;
        private float _perceptionAccum;
        private float _reactionPendingTimer;
        private bool _reactionQueued;
        private float _depthTimer;
        private float _beamDamageAccum;
        private float _hitEvadeCooldown;
        private bool _pendingBreakPause;
        private int _lastAimBiasSide;
        private float _leftHoldMult = 1.0f;
        private float _rightHoldMult = 1.0f;
        private readonly float[] _scoreScratch = new float[6];

        public void SetDirectionalHoldMultipliers(float leftHoldMult, float rightHoldMult)
        {
            if (BB.isStandardizedProbe)
            {
                _leftHoldMult = 1.0f;
                _rightHoldMult = 1.0f;
                return;
            }
            _leftHoldMult = Math.Max(0.65f, Math.Min(1.55f, leftHoldMult));
            _rightHoldMult = Math.Max(0.65f, Math.Min(1.55f, rightHoldMult));
        }

        public void Configure(
            BotArchetypeProfile profile,
            bool isProbe,
            bool allowPause,
            bool allowDepth,
            float maxOffsetX,
            float depthSpanZ,
            float anchorX,
            float anchorZ,
            Random rng)
        {
            Profile = profile ?? BotArchetypeProfile.Get(BotArchetypeId.BenchmarkNeutral);
            rng = rng ?? new Random(1901);

            BB.posX = anchorX;
            BB.posY = 0f;
            BB.posZ = anchorZ;
            BB.anchorX = anchorX;
            BB.anchorZ = anchorZ;
            BB.maxOffsetX = Math.Max(1.0f, maxOffsetX);
            BB.depthSpanZ = Math.Max(0f, depthSpanZ);
            BB.velX = 0f;
            BB.velY = 0f;
            BB.velZ = 0f;
            BB.isGrounded = true;
            BB.horizSign = rng.NextDouble() < 0.5 ? -1 : 1;
            BB.depthSign = rng.NextDouble() < 0.5 ? -1 : 1;
            BB.elapsedTime = 0f;
            BB.timeInIntent = 0f;
            BB.timeInDirection = 0f;
            BB.timeSinceReversal = 0.5f;
            BB.timeSinceDamage = 99f;
            BB.timeSinceCrouchToggle = 0f;
            BB.playerLatSpeed = 0f;
            BB.crosshairErrorDeg = 25f;
            BB.underCrosshairSec = 0f;
            BB.perceivedThreat01 = 0f;
            BB.mirrorDurationSec = 0f;
            BB.isStandardizedProbe = isProbe;
            BB.allowCounterStrafePause = allowPause && !isProbe;
            BB.allowDepthStrafe = allowDepth;

            DesiredHorizSign = BB.horizSign;
            DesiredDepthSign = BB.depthSign;
            WantPause = false;
            WantCrouchPulse = false;
            TargetSpeedFactor = 1.0f;
            DepthSpeedScale = Profile.DepthStrafeWeight > 0.05f ? 0.30f + Profile.DepthStrafeWeight * 0.38f : 0.32f;
            _decisionAccum = 0f;
            _perceptionAccum = 0f;
            _reactionPendingTimer = 0f;
            _reactionQueued = false;
            _beamDamageAccum = 0f;
            _hitEvadeCooldown = 0f;
            _pendingBreakPause = false;
            _lastAimBiasSide = 0;
            _leftHoldMult = 1.0f;
            _rightHoldMult = 1.0f;
            _depthTimer = LerpRng(rng, 0.55f, 1.35f);
            TransitionCount = 0;

            // Always route initial intent through EnterIntent so state invariants initialize identically.
            CurrentIntent = StrafeIntent.LongStrafe;
            EnterIntent(StrafeIntent.LongStrafe, 0.5f, 1.1f, rng, false);
            TransitionCount = 0;
        }

        public void SyncKinematics(float posX, float posY, float posZ, float velX, float velY, float velZ, bool isGrounded)
        {
            BB.posX = posX;
            BB.posY = posY;
            BB.posZ = posZ;
            BB.velX = velX;
            BB.velY = velY;
            BB.velZ = velZ;
            BB.isGrounded = isGrounded;
        }

        public void NotifyDamage(Random rng = null, bool isContinuousBeam = false, float damage = 25f, int aimBiasSide = 0)
        {
            BB.timeSinceDamage = 0f;
            if (aimBiasSide != 0) _lastAimBiasSide = aimBiasSide > 0 ? 1 : -1;
            if (BB.isStandardizedProbe || Profile.ReactivityWeight <= 0.01f) return;

            if (isContinuousBeam)
            {
                // Continuous beam: require sustained damage accumulation + cooldown + human latency so bots never vibrate.
                _beamDamageAccum += Math.Max(0f, damage);
                if (_beamDamageAccum < 24f || _hitEvadeCooldown > 0f) return;
                _beamDamageAccum = 0f;
                _hitEvadeCooldown = 0.72f;
            }
            else
            {
                if (_hitEvadeCooldown > 0f) return;
                _hitEvadeCooldown = 0.42f;
                if (CurrentIntent == StrafeIntent.CounterStrafePause)
                    _pendingBreakPause = true;
            }

            if (!_reactionQueued && BB.timeSinceReversal > 0.25f)
            {
                _reactionQueued = true;
                _reactionPendingTimer = rng != null
                    ? LerpRng(rng, Profile.ReactionDelayMinSec, Profile.ReactionDelayMaxSec)
                    : Profile.ReactionDelayMinSec;
            }
        }

        public void UpdatePerception(float dt, float crosshairErrorDeg, float playerLatSpeed, Random rng)
        {
            if (dt <= 0f) return;

            if (BB.isStandardizedProbe)
            {
                BB.crosshairErrorDeg = 45f;
                BB.playerLatSpeed = 0f;
                BB.underCrosshairSec = 0f;
                BB.perceivedThreat01 = 0f;
                BB.mirrorDurationSec = 0f;
                _reactionQueued = false;
                return;
            }

            BB.crosshairErrorDeg = crosshairErrorDeg;
            BB.playerLatSpeed = playerLatSpeed;

            if (crosshairErrorDeg <= 2.35f)
                BB.underCrosshairSec += dt;
            else
                BB.underCrosshairSec = Math.Max(0f, BB.underCrosshairSec - dt * 2.6f);

            // Track mirror strafing (player moving laterally in the same world direction as bot)
            if (Math.Abs(playerLatSpeed) > 1.2f && playerLatSpeed * BB.velX > 0.8f)
                BB.mirrorDurationSec += dt;
            else
                BB.mirrorDurationSec = Math.Max(0f, BB.mirrorDurationSec - dt * 2.0f);

            // Decay existing perceived threat
            BB.perceivedThreat01 = Math.Max(0f, BB.perceivedThreat01 - dt * 1.15f);

            _perceptionAccum += dt;
            if (_perceptionAccum >= 0.08f)
            {
                _perceptionAccum -= 0.08f;
                if (!_reactionQueued && BB.underCrosshairSec >= 0.22f && BB.timeSinceReversal >= 0.30f)
                {
                    _reactionQueued = true;
                    _reactionPendingTimer = rng != null
                        ? LerpRng(rng, Profile.ReactionDelayMinSec, Profile.ReactionDelayMaxSec)
                        : Profile.ReactionDelayMinSec;
                }
            }

            if (_reactionQueued)
            {
                _reactionPendingTimer -= dt;
                if (_reactionPendingTimer <= 0f)
                {
                    _reactionQueued = false;
                    BB.perceivedThreat01 = UtilityCurves.Clamp01(BB.perceivedThreat01 + 0.85f);
                    if (_pendingBreakPause)
                    {
                        _pendingBreakPause = false;
                        IntentCommitRemaining = 0f;
                    }
                }
            }
        }

        public void TickDecision(float dt, float revMin, float revMax, Random rng, out bool reversedDirection)
        {
            reversedDirection = false;
            if (dt <= 0f) return;
            rng = rng ?? new Random(1901);

            float safeRevMin = Math.Max(0.14f, revMin);
            float safeRevMax = Math.Max(safeRevMin + 0.06f, revMax);

            BB.elapsedTime += dt;
            BB.timeInIntent += dt;
            BB.timeInDirection += dt;
            BB.timeSinceReversal += dt;
            BB.timeSinceDamage += dt;
            BB.timeSinceCrouchToggle += dt;
            if (_hitEvadeCooldown > 0f)
                _hitEvadeCooldown = Math.Max(0f, _hitEvadeCooldown - dt);
            if (BB.timeSinceDamage > 0.35f)
                _beamDamageAccum = Math.Max(0f, _beamDamageAccum - dt * 45f);

            if (IntentCommitRemaining > 0f)
                IntentCommitRemaining = Math.Max(0f, IntentCommitRemaining - dt);

            float offsetX = BB.posX - BB.anchorX;

            // Depth (Z) strafe decision (simultaneous 3D depth + lateral mobility)
            if (BB.allowDepthStrafe && BB.depthSpanZ > 0.1f)
            {
                _depthTimer -= dt;
                float dz = BB.posZ - BB.anchorZ;
                if (Math.Abs(dz) > BB.depthSpanZ && dz * DesiredDepthSign > 0f)
                {
                    DesiredDepthSign = dz > 0f ? -1 : 1;
                    BB.depthSign = DesiredDepthSign;
                    _depthTimer = LerpRng(rng, 0.45f, 1.15f);
                }
                else if (_depthTimer <= 0f)
                {
                    double zFlipProb = BB.isStandardizedProbe ? 0.65 : (0.58 + 0.18 * Profile.DepthStrafeWeight);
                    if (rng.NextDouble() < zFlipProb)
                    {
                        DesiredDepthSign = -DesiredDepthSign;
                        BB.depthSign = DesiredDepthSign;
                    }
                    _depthTimer = LerpRng(rng, 0.48f, 1.30f);
                }
            }

            // Hard boundary guard: prevent getting pinned on arena perimeter walls
            if (Math.Abs(offsetX) > BB.maxOffsetX * 0.92f && offsetX * DesiredHorizSign > 0f)
            {
                int prevSign = DesiredHorizSign;
                DesiredHorizSign = offsetX > 0f ? -1 : 1;
                BB.horizSign = DesiredHorizSign;
                EnterIntent(StrafeIntent.BoundaryRecover, safeRevMin, safeRevMax, rng, CurrentIntent != StrafeIntent.BoundaryRecover);
                if (DesiredHorizSign != prevSign)
                {
                    BB.timeInDirection = 0f;
                    BB.timeSinceReversal = 0f;
                    reversedDirection = true;
                }
                return;
            }

            _decisionAccum += dt;
            bool needDecision = IntentCommitRemaining <= 0f || _decisionAccum >= 0.10f;
            if (!needDecision) return;
            _decisionAccum = 0f;

            // Evaluate utility scores for all 6 tactical intents
            ScoreAllIntents(offsetX, safeRevMin, safeRevMax);

            // Hysteresis inertia bonus only for currently active intent when positive
            const float inertiaBonus = 0.08f;
            int curIdx = (int)CurrentIntent;
            if (_scoreScratch[curIdx] > 0f && IntentCommitRemaining > 0f)
                _scoreScratch[curIdx] += inertiaBonus;

            // Overflow-safe softmax selection among eligible positive-scoring intents
            int chosenIdx = SelectSoftmaxIndex(rng, temperature: BB.isStandardizedProbe ? 0.12f : 0.17f);
            if (chosenIdx < 0)
                chosenIdx = (int)StrafeIntent.LongStrafe;

            StrafeIntent winner = (StrafeIntent)chosenIdx;

            // Respect minimum commitment hysteresis unless boundary recovery or high-urgency threat preemption
            bool urgentPreempt = winner == StrafeIntent.BoundaryRecover ||
                                 (winner == StrafeIntent.ReactiveBreak && _scoreScratch[chosenIdx] > 0.78f && BB.timeSinceReversal >= 0.30f);

            if (IntentCommitRemaining > 0f && winner != CurrentIntent && !urgentPreempt)
                return;

            // Decide direction reversal cleanly upon committing to a new cycle or expiry
            if (winner != CurrentIntent || IntentCommitRemaining <= 0f)
            {
                int prevSign = DesiredHorizSign;

                if (winner == StrafeIntent.BoundaryRecover)
                {
                    DesiredHorizSign = offsetX > 0f ? -1 : 1;
                }
                else if (winner == StrafeIntent.CounterStrafePause)
                {
                    // Hold current sign metadata; velocity goes to zero via WantPause
                }
                else if (winner == StrafeIntent.ReactiveBreak || winner == StrafeIntent.AntiMirrorBreak || winner == StrafeIntent.MicroStrafe)
                {
                    if (offsetX * (-DesiredHorizSign) <= BB.maxOffsetX * 0.85f)
                        DesiredHorizSign = -DesiredHorizSign;
                    else
                        DesiredHorizSign = offsetX > 0f ? -1 : 1;
                }
                else // LongStrafe
                {
                    if (CurrentIntent == StrafeIntent.CounterStrafePause)
                    {
                        // Resume either opposite direction (fake peek) or continue same side
                        DesiredHorizSign = rng.NextDouble() < 0.62 ? -DesiredHorizSign : DesiredHorizSign;
                    }
                    else if (BB.timeInDirection > safeRevMin * 0.85f)
                    {
                        double flipProb = BB.isStandardizedProbe ? 0.78 : (0.72 + 0.12 * Profile.ShortStrafeBias);
                        if (rng.NextDouble() < flipProb)
                            DesiredHorizSign = -DesiredHorizSign;
                    }

                    if (Math.Abs(offsetX) > BB.maxOffsetX * 0.78f && offsetX * DesiredHorizSign > 0f)
                        DesiredHorizSign = offsetX > 0f ? -1 : 1;
                }

                BB.horizSign = DesiredHorizSign;
                bool changedState = winner != CurrentIntent;
                EnterIntent(winner, safeRevMin, safeRevMax, rng, changedState);

                if (DesiredHorizSign != prevSign)
                {
                    BB.timeInDirection = 0f;
                    BB.timeSinceReversal = 0f;
                    reversedDirection = true;
                }
            }
        }

        private void ScoreAllIntents(float offsetX, float revMin, float revMax)
        {
            // 0: LongStrafe (sustained committed glide across sightline)
            {
                float notTooLong = 1f - UtilityCurves.Smoothstep(UtilityCurves.InverseLerp01(BB.timeInDirection, revMax * 0.65f, revMax * 1.35f));
                float lowThreat = 1f - UtilityCurves.Quadratic(BB.perceivedThreat01 * Profile.ReactivityWeight);
                float bias = 0.45f + 0.55f * Profile.LongStrafeBias;
                float prod = Math.Max(0.08f, notTooLong) * Math.Max(0.15f, lowThreat) * bias;
                _scoreScratch[(int)StrafeIntent.LongStrafe] = UtilityCurves.Compensate(prod, 3);
            }

            // 1: MicroStrafe (short rapid AD counter-cut after longer commitment)
            {
                float builtUp = UtilityCurves.Smoothstep(UtilityCurves.InverseLerp01(BB.timeInDirection, revMin * 0.45f, revMin * 1.45f));
                float revReady = UtilityCurves.InverseLerp01(BB.timeSinceReversal, 0.14f, Math.Max(0.22f, revMin));
                float bias = 0.35f + 0.65f * Profile.ShortStrafeBias;
                float prod = builtUp * revReady * bias;
                _scoreScratch[(int)StrafeIntent.MicroStrafe] = UtilityCurves.Compensate(prod, 3);
            }

            // 2: ReactiveBreak (evasive cut triggered by crosshair pressure/damage after human delay)
            if (BB.isStandardizedProbe || Profile.ReactivityWeight <= 0.01f || BB.timeSinceReversal < 0.30f || BB.perceivedThreat01 < 0.25f)
            {
                _scoreScratch[(int)StrafeIntent.ReactiveBreak] = 0f;
            }
            else
            {
                float threatCurve = UtilityCurves.Sigmoid(BB.perceivedThreat01, 7.5f, 0.42f);
                float prod = threatCurve * Profile.ReactivityWeight * 1.15f;
                _scoreScratch[(int)StrafeIntent.ReactiveBreak] = UtilityCurves.Clamp01(prod);
            }

            // 3: CounterStrafePause (brief Valorant stop-to-shoot cadence after moving laterally)
            if (!BB.allowCounterStrafePause || Profile.PauseWeight <= 0.01f || CurrentIntent == StrafeIntent.CounterStrafePause || BB.timeInDirection < 0.36f)
            {
                _scoreScratch[(int)StrafeIntent.CounterStrafePause] = 0f;
            }
            else
            {
                float moveBuilt = UtilityCurves.Smoothstep(UtilityCurves.InverseLerp01(BB.timeInDirection, 0.32f, 0.95f));
                float prod = moveBuilt * Profile.PauseWeight * 0.85f;
                _scoreScratch[(int)StrafeIntent.CounterStrafePause] = UtilityCurves.Clamp01(prod);
            }

            // 4: AntiMirrorBreak (breaks player's comfortable mirror-strafe synchronization)
            if (BB.isStandardizedProbe || Profile.AntiMirrorWeight <= 0.01f || BB.mirrorDurationSec < 0.35f || BB.timeSinceReversal < 0.32f)
            {
                _scoreScratch[(int)StrafeIntent.AntiMirrorBreak] = 0f;
            }
            else
            {
                float mirrorCurve = UtilityCurves.Smoothstep(UtilityCurves.InverseLerp01(BB.mirrorDurationSec, 0.30f, 1.05f));
                _scoreScratch[(int)StrafeIntent.AntiMirrorBreak] = UtilityCurves.Clamp01(mirrorCurve * Profile.AntiMirrorWeight * 1.10f);
            }

            // 5: BoundaryRecover (only activates when heading outward toward edge)
            if (offsetX * DesiredHorizSign <= 0f || Math.Abs(offsetX) < BB.maxOffsetX * 0.58f)
            {
                _scoreScratch[(int)StrafeIntent.BoundaryRecover] = 0f;
            }
            else
            {
                float edgeRatio = UtilityCurves.InverseLerp01(Math.Abs(offsetX), BB.maxOffsetX * 0.58f, BB.maxOffsetX * 0.95f);
                _scoreScratch[(int)StrafeIntent.BoundaryRecover] = UtilityCurves.Quadratic(edgeRatio) * 1.35f;
            }
        }

        private int SelectSoftmaxIndex(Random rng, float temperature)
        {
            float maxScore = float.NegativeInfinity;
            int eligibleCount = 0;
            for (int i = 0; i < _scoreScratch.Length; i++)
            {
                if (_scoreScratch[i] > 0f)
                {
                    eligibleCount++;
                    if (_scoreScratch[i] > maxScore) maxScore = _scoreScratch[i];
                }
            }
            if (eligibleCount == 0) return -1;

            float t = Math.Max(temperature, 1e-4f);
            double sum = 0.0;
            int lastWeighted = -1;
            for (int i = 0; i < _scoreScratch.Length; i++)
            {
                if (_scoreScratch[i] <= 0f) continue;
                float w = (float)Math.Exp((_scoreScratch[i] - maxScore) / t);
                _scoreScratch[i] = w;
                sum += w;
                if (w > 0f) lastWeighted = i;
            }

            double roll = rng.NextDouble() * sum;
            for (int i = 0; i < _scoreScratch.Length; i++)
            {
                if (_scoreScratch[i] <= 0f) continue;
                roll -= _scoreScratch[i];
                if (roll < 0.0) return i;
            }
            return lastWeighted;
        }

        private void EnterIntent(StrafeIntent next, float revMin, float revMax, Random rng, bool countTransition)
        {
            CurrentIntent = next;
            BB.timeInIntent = 0f;
            if (countTransition) TransitionCount++;

            WantPause = next == StrafeIntent.CounterStrafePause;
            WantCrouchPulse = false;

            switch (next)
            {
                case StrafeIntent.LongStrafe:
                    IntentCommitRemaining = BB.isStandardizedProbe
                        ? LerpRng(rng, revMin, revMax)
                        : LerpRng(rng, Math.Max(Profile.MinCommitSec, revMax * 0.85f), revMax * 1.32f) *
                          (DesiredHorizSign < 0 ? _leftHoldMult : _rightHoldMult);
                    TargetSpeedFactor = BB.isStandardizedProbe ? 1.0f : LerpRng(rng, 0.92f, 1.05f);
                    break;

                case StrafeIntent.MicroStrafe:
                    IntentCommitRemaining = BB.isStandardizedProbe
                        ? LerpRng(rng, revMin, revMax)
                        : LerpRng(rng, Math.Max(0.16f, revMin * 0.70f), Math.Max(0.28f, revMin * 1.25f)) *
                          (DesiredHorizSign < 0 ? _leftHoldMult : _rightHoldMult);
                    TargetSpeedFactor = BB.isStandardizedProbe ? 1.0f : LerpRng(rng, 0.96f, 1.10f);
                    break;

                case StrafeIntent.ReactiveBreak:
                    IntentCommitRemaining = Math.Max(Profile.MinCommitSec, LerpRng(rng, revMin * 0.85f, revMax * 0.95f));
                    TargetSpeedFactor = 1.08f;
                    BB.perceivedThreat01 *= 0.25f;
                    if (!BB.isStandardizedProbe && _lastAimBiasSide != 0 && rng.NextDouble() < 0.70)
                    {
                        DesiredHorizSign = -_lastAimBiasSide;
                        BB.horizSign = DesiredHorizSign;
                    }
                    if (BB.allowDepthStrafe && rng.NextDouble() < 0.45)
                    {
                        DesiredDepthSign = -DesiredDepthSign;
                        BB.depthSign = DesiredDepthSign;
                    }
                    if (!BB.isStandardizedProbe && Profile.CrouchBias > 0.35f && BB.timeSinceCrouchToggle > 0.55f)
                        WantCrouchPulse = rng.NextDouble() < Profile.CrouchBias;
                    break;

                case StrafeIntent.CounterStrafePause:
                    IntentCommitRemaining = LerpRng(rng, 0.16f, 0.28f);
                    TargetSpeedFactor = 0f;
                    break;

                case StrafeIntent.AntiMirrorBreak:
                    IntentCommitRemaining = Math.Max(Profile.MinCommitSec, LerpRng(rng, revMin * 0.90f, revMax * 1.05f));
                    TargetSpeedFactor = 1.05f;
                    BB.mirrorDurationSec = 0f;
                    break;

                case StrafeIntent.BoundaryRecover:
                    IntentCommitRemaining = Math.Max(Profile.MinCommitSec, LerpRng(rng, revMin * 0.80f, revMax * 1.10f));
                    TargetSpeedFactor = 1.02f;
                    break;
            }
        }

        private static float LerpRng(Random rng, float min, float max)
        {
            if (max <= min) return min;
            return min + (float)rng.NextDouble() * (max - min);
        }
    }

    /// <summary>
    /// 5-pattern tactical Valorant lateral strafe planner (Pacote 2):
    /// CounterStrafeBurst, CrouchStrafe, A-Crouch-D, WideSwingGlide, and SilentWalkStrafe.
    /// Enforces realistic acceleration/braking, crouch height drops, and running-only footstep cues.
    /// Strictly disabled on standardized probes.
    /// </summary>
    public sealed class ValorantStrafePlanner
    {
        public ValorantStrafePattern ActivePattern { get; private set; } = ValorantStrafePattern.CounterStrafeBurst;
        public int DesiredHorizSign { get; private set; } = 1;
        public float SpeedFactor { get; private set; } = 1.0f;
        public bool WantPause { get; private set; }
        public bool WantCrouch { get; private set; }
        public bool IsRunningAudible => !WantPause && !WantCrouch && SpeedFactor >= 0.78f;

        private float _phaseTimer;
        private int _subStep;
        private float _anchorX;
        private float _maxOffsetX = 3.0f;
        private bool _isProbe;
        private float _leftHoldMult = 1.0f;
        private float _rightHoldMult = 1.0f;

        public void Configure(float anchorX, float maxOffsetX, bool isProbe, Random rng, float leftHoldMult = 1f, float rightHoldMult = 1f)
        {
            rng = rng ?? new Random(1901);
            _anchorX = anchorX;
            _maxOffsetX = Math.Max(1.0f, maxOffsetX);
            _isProbe = isProbe;
            _leftHoldMult = isProbe ? 1f : Math.Max(0.65f, Math.Min(1.55f, leftHoldMult));
            _rightHoldMult = isProbe ? 1f : Math.Max(0.65f, Math.Min(1.55f, rightHoldMult));
            DesiredHorizSign = rng.NextDouble() < 0.5 ? -1 : 1;
            PickNextPattern(rng, currentX: anchorX, revMin: 0.25f, revMax: 0.75f);
        }

        public void Tick(float dt, float currentX, float revMin, float revMax, Random rng, out bool reversed, out bool emitFootstep)
        {
            reversed = false;
            emitFootstep = false;
            if (dt <= 0f || _isProbe) return;
            rng = rng ?? new Random(1901);

            float safeMin = Math.Max(0.16f, revMin);
            float safeMax = Math.Max(safeMin + 0.08f, revMax);

            float offset = currentX - _anchorX;
            if (Math.Abs(offset) > _maxOffsetX * 0.90f && offset * DesiredHorizSign > 0f)
            {
                DesiredHorizSign = offset > 0f ? -1 : 1;
                reversed = true;
                WantPause = false;
                if (IsRunningAudible) emitFootstep = true;
                _phaseTimer = Math.Max(_phaseTimer, safeMin * 0.75f);
                return;
            }

            _phaseTimer -= dt;
            if (_phaseTimer > 0f) return;

            int prevSign = DesiredHorizSign;
            switch (ActivePattern)
            {
                case ValorantStrafePattern.CounterStrafeBurst:
                    if (_subStep == 0)
                    {
                        // Crisp counter-strafe stop-to-shoot window
                        _subStep = 1;
                        WantPause = true;
                        WantCrouch = false;
                        SpeedFactor = 0f;
                        _phaseTimer = LerpRng(rng, 0.17f, 0.30f);
                    }
                    else
                    {
                        PickNextPattern(rng, currentX, safeMin, safeMax);
                    }
                    break;

                case ValorantStrafePattern.ACrouchD:
                    if (_subStep == 0)
                    {
                        // Mid-duel crouch dip + direction flip ("A-crouch-D")
                        _subStep = 1;
                        DesiredHorizSign = ChooseNonWallSign(offset, -DesiredHorizSign);
                        WantPause = false;
                        WantCrouch = true;
                        SpeedFactor = 0.48f;
                        _phaseTimer = LerpRng(rng, 0.18f, 0.30f);
                    }
                    else if (_subStep == 1)
                    {
                        // Stand back up continuing in the new direction
                        _subStep = 2;
                        WantPause = false;
                        WantCrouch = false;
                        SpeedFactor = 1.02f;
                        _phaseTimer = LerpRng(rng, safeMin * 0.75f, safeMax * 0.85f) * HoldMult(DesiredHorizSign);
                    }
                    else
                    {
                        PickNextPattern(rng, currentX, safeMin, safeMax);
                    }
                    break;

                default:
                    PickNextPattern(rng, currentX, safeMin, safeMax);
                    break;
            }

            if (DesiredHorizSign != prevSign)
            {
                reversed = true;
                if (IsRunningAudible) emitFootstep = true;
            }
        }

        private void PickNextPattern(Random rng, float currentX, float revMin, float revMax)
        {
            float offset = currentX - _anchorX;
            int idx = rng.Next(5);
            if ((ValorantStrafePattern)idx == ActivePattern && rng.NextDouble() < 0.70)
                idx = (idx + 1 + rng.Next(4)) % 5;

            ActivePattern = (ValorantStrafePattern)idx;
            _subStep = 0;

            int candidateSign = rng.NextDouble() < 0.68 ? -DesiredHorizSign : DesiredHorizSign;
            DesiredHorizSign = ChooseNonWallSign(offset, candidateSign);
            float hm = HoldMult(DesiredHorizSign);

            switch (ActivePattern)
            {
                case ValorantStrafePattern.CounterStrafeBurst:
                    WantPause = false;
                    WantCrouch = false;
                    SpeedFactor = 1.00f;
                    _phaseTimer = LerpRng(rng, revMin * 0.90f, revMax * 1.05f) * hm;
                    break;

                case ValorantStrafePattern.CrouchStrafe:
                    WantPause = false;
                    WantCrouch = true;
                    SpeedFactor = 0.48f; // Valorant crouch-walk speed
                    _phaseTimer = LerpRng(rng, 0.32f, 0.62f) * hm;
                    break;

                case ValorantStrafePattern.ACrouchD:
                    WantPause = false;
                    WantCrouch = false;
                    SpeedFactor = 1.02f;
                    _phaseTimer = LerpRng(rng, Math.Max(0.20f, revMin * 0.75f), Math.Max(0.36f, revMin * 1.25f)) * hm;
                    break;

                case ValorantStrafePattern.WideSwingGlide:
                    WantPause = false;
                    WantCrouch = false;
                    SpeedFactor = 1.08f;
                    _phaseTimer = LerpRng(rng, revMax * 0.85f, revMax * 1.28f) * hm;
                    break;

                default: // SilentWalkStrafe
                    WantPause = false;
                    WantCrouch = false;
                    SpeedFactor = 0.56f; // Shift-walk speed (silent!)
                    _phaseTimer = LerpRng(rng, 0.42f, 0.85f) * hm;
                    break;
            }
        }

        private float HoldMult(int sign) => sign < 0 ? _leftHoldMult : _rightHoldMult;

        private int ChooseNonWallSign(float offset, int desired)
        {
            if (Math.Abs(offset) > _maxOffsetX * 0.72f && offset * desired > 0f)
                return offset > 0f ? -1 : 1;
            return desired == 0 ? 1 : desired;
        }

        private static float LerpRng(Random rng, float min, float max) =>
            max <= min ? min : min + (float)rng.NextDouble() * (max - min);
    }

    /// <summary>
    /// Chooses authentic Valorant cover peek exposures inside the open lane (-1.2m .. +1.2m).
    /// Supports 8 Mixed Peek variants (silent walk, tight run, wide swing, jiggle info, crouch swing,
    /// silent crouch hold, shoulder bait + re-peek, and double re-peek) mapped onto the 4 core PeekStyles.
    /// </summary>
    public sealed class TacticalPeekPlanner
    {
        private PeekStyle? _lastStyle;
        private MixedPeekVariant? _lastVariant;

        public PeekPlan NextPeek(BotArchetypeProfile profile, BotPatternParams p, Random rng, int playerAimBiasSide = 0, bool isStandardizedProbe = false)
        {
            profile = profile ?? BotArchetypeProfile.Get(BotArchetypeId.BenchmarkNeutral);
            rng = rng ?? new Random(1901);

            float[] w = profile.PeekStyleWeights;
            float wJiggle = (w != null && w.Length > 0 ? w[0] : 0.25f) * (0.6f + p.jigglePeekRate);
            float wTight = (w != null && w.Length > 1 ? w[1] : 0.45f);
            float wWide = (w != null && w.Length > 2 ? w[2] : 0.20f);
            float wCrouch = (w != null && w.Length > 3 ? w[3] : 0.10f) * (p.crouchSpamRate > 0.05f ? (0.7f + p.crouchSpamRate) : 0f);

            if (_lastStyle.HasValue)
            {
                if (_lastStyle.Value == PeekStyle.Jiggle) wJiggle *= 0.35f;
                else if (_lastStyle.Value == PeekStyle.Tight) wTight *= 0.35f;
                else if (_lastStyle.Value == PeekStyle.WideSwing) wWide *= 0.35f;
                else if (_lastStyle.Value == PeekStyle.CrouchPeek) wCrouch *= 0.35f;
            }

            float total = wJiggle + wTight + wWide + wCrouch;
            double roll = rng.NextDouble() * Math.Max(0.001f, total);
            PeekStyle chosen;
            if ((roll -= wJiggle) < 0.0) chosen = PeekStyle.Jiggle;
            else if ((roll -= wTight) < 0.0) chosen = PeekStyle.Tight;
            else if ((roll -= wWide) < 0.0) chosen = PeekStyle.WideSwing;
            else chosen = PeekStyle.CrouchPeek;

            _lastStyle = chosen;
            int side;
            if (playerAimBiasSide != 0)
            {
                int awaySide = playerAimBiasSide > 0 ? -1 : 1;
                side = rng.NextDouble() < 0.72 ? awaySide : -awaySide;
            }
            else
            {
                side = rng.NextDouble() < 0.5 ? -1 : 1;
            }
            float coverX = side * 2.65f;
            float dur = Math.Max(0.32f, p.peekDuration);

            // Pick one of 2 tactical MixedPeekVariants within each core PeekStyle (8 total!)
            bool altVariant = !isStandardizedProbe && rng.NextDouble() < 0.46;
            MixedPeekVariant variant;
            switch (chosen)
            {
                case PeekStyle.Jiggle:
                    variant = altVariant ? MixedPeekVariant.ShoulderBait : MixedPeekVariant.JiggleInfo;
                    break;
                case PeekStyle.WideSwing:
                    variant = altVariant ? MixedPeekVariant.DoubleRePeek : MixedPeekVariant.WideSwing;
                    break;
                case PeekStyle.CrouchPeek:
                    variant = altVariant ? MixedPeekVariant.SilentCrouchHold : MixedPeekVariant.CrouchSwing;
                    break;
                default: // Tight
                    variant = altVariant ? MixedPeekVariant.TightWalk : MixedPeekVariant.TightRun;
                    break;
            }
            if (!isStandardizedProbe && _lastVariant.HasValue && _lastVariant.Value == variant)
            {
                // Flip sub-variant to maximize tactical diversity across consecutive peeks
                if (chosen == PeekStyle.Jiggle) variant = variant == MixedPeekVariant.ShoulderBait ? MixedPeekVariant.JiggleInfo : MixedPeekVariant.ShoulderBait;
                else if (chosen == PeekStyle.WideSwing) variant = variant == MixedPeekVariant.DoubleRePeek ? MixedPeekVariant.WideSwing : MixedPeekVariant.DoubleRePeek;
                else if (chosen == PeekStyle.CrouchPeek) variant = variant == MixedPeekVariant.SilentCrouchHold ? MixedPeekVariant.CrouchSwing : MixedPeekVariant.SilentCrouchHold;
                else variant = variant == MixedPeekVariant.TightWalk ? MixedPeekVariant.TightRun : MixedPeekVariant.TightWalk;
            }
            _lastVariant = variant;

            switch (variant)
            {
                case MixedPeekVariant.TightWalk:
                    return new PeekPlan
                    {
                        style = PeekStyle.Tight,
                        variant = variant,
                        side = side,
                        coverX = coverX,
                        exposeX = side * 0.78f,
                        holdDuration = dur * 1.05f,
                        speedMult = 0.56f,
                        crouchOnExpose = false,
                        isSilentWalk = true
                    };
                case MixedPeekVariant.TightRun:
                    return new PeekPlan
                    {
                        style = PeekStyle.Tight,
                        variant = variant,
                        side = side,
                        coverX = coverX,
                        exposeX = side * 0.72f,
                        holdDuration = dur * 0.96f,
                        speedMult = 1.00f,
                        crouchOnExpose = false,
                        isSilentWalk = false
                    };
                case MixedPeekVariant.WideSwing:
                    return new PeekPlan
                    {
                        style = PeekStyle.WideSwing,
                        variant = variant,
                        side = side,
                        coverX = coverX,
                        exposeX = side * 0.18f,
                        holdDuration = dur * 1.12f,
                        speedMult = 1.16f,
                        crouchOnExpose = false,
                        isSilentWalk = false
                    };
                case MixedPeekVariant.JiggleInfo:
                    return new PeekPlan
                    {
                        style = PeekStyle.Jiggle,
                        variant = variant,
                        side = side,
                        coverX = coverX,
                        exposeX = side * 0.98f,
                        holdDuration = dur * 0.52f,
                        speedMult = 1.14f,
                        crouchOnExpose = false,
                        isSilentWalk = false
                    };
                case MixedPeekVariant.CrouchSwing:
                    return new PeekPlan
                    {
                        style = PeekStyle.CrouchPeek,
                        variant = variant,
                        side = side,
                        coverX = coverX,
                        exposeX = side * 0.52f,
                        holdDuration = dur * 1.02f,
                        speedMult = 1.05f,
                        crouchOnExpose = true,
                        isSilentWalk = false
                    };
                case MixedPeekVariant.SilentCrouchHold:
                    return new PeekPlan
                    {
                        style = PeekStyle.CrouchPeek,
                        variant = variant,
                        side = side,
                        coverX = coverX,
                        exposeX = side * 0.68f,
                        holdDuration = dur * 1.06f,
                        speedMult = 0.54f,
                        crouchOnExpose = true,
                        isSilentWalk = true
                    };
                case MixedPeekVariant.ShoulderBait:
                    return new PeekPlan
                    {
                        style = PeekStyle.Jiggle,
                        variant = variant,
                        side = side,
                        coverX = coverX,
                        exposeX = side * 1.04f,
                        holdDuration = Math.Max(0.16f, dur * 0.30f),
                        speedMult = 1.12f,
                        crouchOnExpose = false,
                        isSilentWalk = false,
                        hasFollowUpRePeek = true,
                        followUpExposeX = side * 0.34f,
                        followUpHoldDuration = dur * 1.00f,
                        followUpSpeedMult = 1.16f,
                        followUpCrouch = false
                    };
                default: // DoubleRePeek
                    return new PeekPlan
                    {
                        style = PeekStyle.WideSwing,
                        variant = MixedPeekVariant.DoubleRePeek,
                        side = side,
                        coverX = coverX,
                        exposeX = side * 0.66f,
                        holdDuration = Math.Max(0.24f, dur * 0.55f),
                        speedMult = 1.04f,
                        crouchOnExpose = false,
                        isSilentWalk = false,
                        hasFollowUpRePeek = true,
                        followUpExposeX = side * 0.22f,
                        followUpHoldDuration = dur * 1.06f,
                        followUpSpeedMult = 1.14f,
                        followUpCrouch = true
                    };
            }
        }
    }
}
