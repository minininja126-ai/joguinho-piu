using System;
using System.Collections.Generic;
using Kinesis.Audio;
using Kinesis.Core;
using Kinesis.Input;
using UnityEngine;

namespace Kinesis.Gameplay
{
    public class DrillController : MonoBehaviour
    {
        public event Action<BlockResult> OnBlockFinished;
        public event Action<bool, bool, bool> OnShotFeedback;

        public bool IsRunning { get; private set; }
        public bool IsPaused { get; private set; }
        public BlockSpec ActiveSpec { get; private set; }
        public float ElapsedSec { get; private set; }
        public float RemainingSec => ActiveSpec != null ? Mathf.Max(0f, ActiveSpec.durationSec - ElapsedSec) : 0f;
        public float CurrentDifficulty => CurrentDiffVec != null ? CurrentDiffVec.Composite : 0.45f;
        public DifficultyVector CurrentDiffVec { get; private set; } = new DifficultyVector();
        public int CurrentKills => _kills;
        public float CurrentAccuracyPreview { get; private set; }
        public bool NeedsHoldLmbHint { get; private set; }
        public float PlayerMoveSpeed => _rig != null ? _rig.CurrentHorizSpeed : 0f;
        public float BurstHeat01 { get; private set; }
        public bool IsRigZoomed => _rig != null && _rig.IsZoomed;
        public bool AllowExternalModels { get; set; } = true;
        public Vector3? PendingHoldAnchorWorld => _holdDot.IsHolding ? (Vector3?)_holdAnchorPos : null;

        private ArenaBuilder _arena;
        private FirstPersonRig _rig;
        private RawMouseInput _rawInput;
        private AudioManager _audio;
        private UserProfile _profile;
        private readonly KinematicAnalyzer _analyzer = new KinematicAnalyzer();
        private readonly List<TargetBot> _bots = new List<TargetBot>();
        private readonly List<ProjectileShot> _projectiles = new List<ProjectileShot>();
        private readonly Stack<ProjectileShot> _projectilePool = new Stack<ProjectileShot>(16);
        private struct TracerSlot
        {
            public GameObject beamGo;
            public Renderer beamRenderer;
            public GameObject impactGo;
            public Renderer impactRenderer;
            public float beamRemaining;
            public float impactRemaining;
        }
        private readonly TracerSlot[] _tracerPool = new TracerSlot[4];
        private int _tracerCursor;
        private int _beamTracerCounter;
        private readonly List<RawMouseSample> _rawScratch = new List<RawMouseSample>(128);
        private readonly HoldDotGate _holdDot = new HoldDotGate();
        private readonly AutoTradeDirector _autoTrade = new AutoTradeDirector();
        private readonly Dictionary<TargetBot, float> _botSpawnTimes = new Dictionary<TargetBot, float>();
        private readonly Dictionary<TargetBot, float> _pendingTradeRespawns = new Dictionary<TargetBot, float>();
        private readonly List<TargetBot> _dueTradeScratch = new List<TargetBot>(8);
        private readonly List<float> _activeYawScratch = new List<float>(8);
        private Vector3 _holdAnchorPos = new Vector3(0f, 1.55f, 14.0f);

        private System.Random _rng;
        private TransferForm _form;
        private TransferMeter _meter;
        private TransferForm.Exit _exit;
        private int _exitIndex, _maskIndex;
        private double _blockClock;
        private int _liveChanges;
        private DifficultyVector _startDiffVec;
        private float _staircaseTimer;
        private RecoveryDifficulty _recoveryDifficulty;
        private bool _pausedDuringPractice;
        private float _projectileWindowStart;
        private float _windowStart, _visibleAt, _nextOcclusion, _returnAt, _distance, _stoppedAt, _lockUntil;
        private float _onTime, _visibleTime, _lastYaw, _lastTravel, _startingSens;
        private bool _hidden, _trialOpen, _waiting, _moving, _hadYaw, _stopReady;
        private bool _trackingEngaged;
        private int _unbrokenResetsAccum;
        private int _direction, _exitSide, _lastSign, _timedOut;
        private bool _trialAttempted;
        private int _ignoreClickFrame;
        private string _task, _feedback;
        private float _feedbackUntil;
        public string TaskHint
        {
            get => _feedbackUntil > ElapsedSec && Id != SkillId.VAL_REVEAL ? _feedback : _task;
            private set => _task = value;
        }
        private void ShowFeedback(string message)
        {
            _feedback = message;
            _feedbackUntil = ElapsedSec + 0.55f;
        }
        public float StartSensitivity => _startingSens;
        public bool ChangedSettings { get; private set; }
        public bool FocusLostInterrupted { get; private set; }
        public void InvalidateSettings() => ChangedSettings = true;
        public void InvalidateFocusLoss() => FocusLostInterrupted = true;
        public bool IsOccluded => _hidden;
        private SkillId Id => ActiveSpec.skillId;
        private int _totalShots;
        private int _totalHits;
        private int _kills;
        private int _nextBotId = 1;

        // Burst recoil state
        private int _burstCount;
        private float _timeSinceLastShot = 10f;

        private float _beamTickTimer;
        private const float BeamTickInterval = 0.045f;

        public void Initialize(ArenaBuilder arena, FirstPersonRig rig, RawMouseInput rawInput, AudioManager audio)
        {
            _arena = arena;
            _rig = rig;
            _rawInput = rawInput;
            _audio = audio;
        }

        public void StartBlock(BlockSpec spec, UserProfile profile)
        {
            ClearBots();

            ActiveSpec = spec;
            _profile = profile;
            ElapsedSec = 0f;
            _blockClock = 0;
            CurrentDiffVec = (spec.initialDiffVec != null && spec.initialDiffVec.IsInitialized())
                ? spec.initialDiffVec.Clone()
                : new DifficultyVector();
            if (spec.initialDiffVec == null || !spec.initialDiffVec.IsInitialized())
                CurrentDiffVec.SetUniform(spec.initialDifficulty);
            _startDiffVec = spec.individualStudy && spec.studyArm != StudyArm.None ? CurrentDiffVec.Clone() : null;

            _staircaseTimer = 0f;
            _liveChanges=0;
            _pausedDuringPractice = false;
            _recoveryDifficulty = RecoveryCheck.Eligible(spec) && profile != null && !profile.settings.allowSensVariability
                ? new RecoveryDifficulty(spec.durationSec,CurrentDiffVec) : null;
            _totalShots = _totalHits = _timedOut = _direction = _lastSign = 0;
            _exitSide = 1;
            _exitIndex=_maskIndex=0;
            _form=spec.role==BlockRole.TransferCheck && spec.isStandardizedProbe &&
                (Id==SkillId.VAL_REVEAL || Id==SkillId.OW_REACQUIRE) ?
                new TransferForm(spec.deterministicSeed,spec.durationSec) : null;
            _meter=_form==null?null:new TransferMeter();
            _onTime = _visibleTime = _projectileWindowStart = _windowStart = _distance = _lastTravel = 0;
            _stoppedAt = -10;
            _nextOcclusion = 2.2f;
            _trialOpen = _hidden = _waiting = _moving = _hadYaw = _stopReady = ChangedSettings = FocusLostInterrupted = false;
            _trackingEngaged = spec.isStandardizedProbe || !SkillCatalog.IsTrack(spec.skillId) || spec.skillId == SkillId.OW_REACQUIRE;
            _unbrokenResetsAccum = 0;
            _startingSens = profile.settings.owSensitivity;
            _feedbackUntil = 0;
            _ignoreClickFrame = Time.frameCount;
            TaskHint = "";
            _kills = 0;
            _beamTickTimer = 0f;
            _burstCount = 0;
            _timeSinceLastShot = 10f;
            BurstHeat01 = 0f;
            CurrentAccuracyPreview = 0f;
            NeedsHoldLmbHint = false;
            _holdDot.Disable();
            _autoTrade.Reset();
            _botSpawnTimes.Clear();
            _pendingTradeRespawns.Clear();
            _arena.SetHoldDot(false, Vector3.zero, 0);

            _rng = spec.isStandardizedProbe
                ? new System.Random(spec.deterministicSeed)
                : new System.Random(Environment.TickCount ^ (spec.blockIndex * 7919));

            SkillMetadata meta = SkillCatalog.GetMeta(spec.skillId);
            ArenaTheme theme;
            if (spec.isStandardizedProbe || !spec.botParams.useHumanoid)
                theme = ArenaTheme.Lab;
            else if (meta.Axis == GameAxis.Valorant || (spec.skillId == SkillId.SHARED_ADS_PRECISION &&
                (profile.settings.trainingFocus == TrainingFocus.Valorant ||
                (profile.settings.trainingFocus == TrainingFocus.Mixed && spec.blockIndex % 2 == 0))))
                theme = ArenaTheme.ValorantTactical;
            else
                theme = ArenaTheme.OverwatchArena;

            _arena.SetTheme(theme);
            _arena.SetGate(Id == SkillId.VAL_REVEAL);
            _arena.SetPeekWallsVisible(spec.mode == ExerciseMode.PeekClick);
            _arena.SetHeadGlitchCover(false);
            _arena.SetMovementZoneVisible(meta.PlayerMovementEnabled);
            _rig.ResetOrientation(meta.PlayerMovementEnabled, spec.mode, meta.Axis);

            float adsScale = profile != null ? profile.settings.adsSensScale : 1.0f;
            _rig.SetAdsEnabled(spec.mode == ExerciseMode.AdsScopeClick, spec.botParams.adsZoomFovHoriz, adsScale);

            _analyzer.BeginBlock(spec.skillId, spec.botParams.requiredStopSpeed);

            int count = Mathf.Max(1, spec.botParams.targetCount);
            for (int i = 0; i < count; i++)
                SpawnOrRespawnBot(null);

            if (spec.mode == ExerciseMode.PeekClick && _bots.Count > 0)
            {
                float pz = _bots[0].transform.position.z;
                _arena.SetPeekPillarDepth(pz);
                if (!spec.isStandardizedProbe)
                {
                    _holdAnchorPos = new Vector3(0f, 1.55f, Mathf.Clamp(pz - 1.15f, 9.5f, 20.5f));
                    _holdDot.Arm(_rng);
                    _arena.SetHoldDot(true, _holdAnchorPos, 0);
                }
            }

            IsRunning = true;
            IsPaused = false;
            if (enabled) LockCursor(true);
        }

        public void SetPaused(bool paused)
        {
            IsPaused = paused;
            if (paused) _pausedDuringPractice = true;
            if (!paused) _ignoreClickFrame = Time.frameCount;
            if (_rawInput != null) _rawInput.SetPaused(paused);
            if (enabled) LockCursor(!paused && IsRunning);
        }

        public void AbortOrFinishEarly(bool savePartial)
        {
            if (!IsRunning) return;
            FinishCurrentBlock(completedFull: false, emitEvent: savePartial);
        }

        private void Update()
        {
            if (!IsRunning || IsPaused || ActiveSpec == null) return;
            if (Time.frameCount == _ignoreClickFrame) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            if (dt <= 0) return;
            TickBlock(dt, UnityEngine.Input.GetMouseButton(0), UnityEngine.Input.GetMouseButtonDown(0));
        }

        internal void TickBlock(float dt, bool fireHeld, bool fireDown)
        {
            if (!IsRunning || IsPaused || ActiveSpec == null) return;

            _blockClock += dt;
            ElapsedSec = (float)Math.Min(ActiveSpec.durationSec,_blockClock);
            _timeSinceLastShot += dt;

            if (ActiveSpec.mode == ExerciseMode.BurstRecoilClick)
            {
                float resetSec = Mathf.Max(0.15f, ActiveSpec.botParams.recoilResetSec);
                if (_timeSinceLastShot >= resetSec)
                {
                    _burstCount = 0;
                    BurstHeat01 = 0f;
                }
                else
                {
                    BurstHeat01 = Mathf.Clamp01(1f - (_timeSinceLastShot / resetSec));
                }
            }
            else
            {
                BurstHeat01 = 0f;
            }

            float owSens = _profile != null ? _profile.settings.owSensitivity : 1.6f;

            _rig.TickLookAndMove(dt, owSens, ActiveSpec.sensMultiplier);
            if (_rawInput != null)
            {
                _rawInput.DrainRawSamples(_rawScratch, owSens, ActiveSpec.sensMultiplier * _rig.EffectiveSensScale, ElapsedSec, dt);
                _analyzer.RecordRawMouseSamples(_rawScratch);
            }

            Camera cam = _rig.PlayerCamera;

            // Process queued staggered/late-swing auto-trade respawns (SHARED_SWITCH_BURST non-probe)
            if (_pendingTradeRespawns.Count > 0)
            {
                _dueTradeScratch.Clear();
                foreach (var kv in _pendingTradeRespawns)
                {
                    if (ElapsedSec >= kv.Value) _dueTradeScratch.Add(kv.Key);
                }
                for (int i = 0; i < _dueTradeScratch.Count; i++)
                {
                    TargetBot readyBot = _dueTradeScratch[i];
                    _pendingTradeRespawns.Remove(readyBot);
                    SpawnOrRespawnBot(readyBot, useTradePlacement: true);
                }
            }

            for (int i = 0; i < _bots.Count; i++)
            {
                if (_form!=null && Id==SkillId.OW_REACQUIRE)
                {
                    _form.Position(ElapsedSec,out float x,out float z);
                    _bots[i].TickTransfer(dt,cam.transform,x,z);
                }
                else if (_bots[i].IsTargetVisible)
                    _bots[i].Tick(dt, cam.transform, _rig.SignedLateralSpeed);
            }

            // Hold-Dot variable-foreperiod gate for VAL_ANGLE_PEEK (non-probe only)
            if (ActiveSpec.mode == ExerciseMode.PeekClick && !ActiveSpec.isStandardizedProbe && _bots.Count > 0)
            {
                TargetBot peekBot = _bots[0];
                if (!_holdDot.IsHolding && peekBot.IsPeekHoldingBehindCover)
                {
                    _holdAnchorPos = new Vector3(0f, 1.55f, Mathf.Clamp(peekBot.transform.position.z - 1.15f, 9.5f, 20.5f));
                    _holdDot.Arm(_rng);
                }
                if (_holdDot.IsHolding)
                {
                    float dotErr = Vector3.Angle(cam.transform.forward, _holdAnchorPos - cam.transform.position);
                    bool stillHolding = _holdDot.Step(dt, dotErr, _rng);
                    if (stillHolding)
                    {
                        int code = _holdDot.Phase == HoldDotPhase.Foreperiod ? 2
                            : (_holdDot.Phase == HoldDotPhase.Holding ? 1 : 0);
                        _arena.SetHoldDot(true, _holdAnchorPos, code);
                    }
                    else
                    {
                        _arena.SetHoldDot(false, _holdAnchorPos, 0);
                        int bias = ComputeCenterAimBiasSide(cam);
                        peekBot.ReleaseNextPeek(bias);
                    }
                }
            }

            UpdateMotion(dt);
            if (Id == SkillId.VAL_REVEAL)
            {
                // Keep the new trial out of view while the player returns behind the panel.
                _hidden = _rig.transform.position.x * _exitSide <= 0.52f;
                if (_hidden && _trialOpen && _form!=null) Withdraw();
                _bots[0].ShowTarget(!_hidden);
                if (_hidden) TaskHint=_exitSide>0 ? "D    •    Saia pela direita" : "A    •    Saia pela esquerda";
            }
            if (Id == SkillId.OW_REACQUIRE)
            {
                if (_form!=null)
                {
                    if (_maskIndex<_form.masks.Length)
                    {
                        var mask=_form.masks[_maskIndex];
                        if (!_hidden && ElapsedSec>=mask.from)
                        {
                            _hidden=true;
                            _bots[0].ShowTarget(false);
                        }
                        else if (_hidden && ElapsedSec>=mask.to)
                        {
                            _hidden=false;
                            _bots[0].ShowTarget(true);
                            _analyzer.RecordReturn(ElapsedSec);
                            _meter.Return(ElapsedSec,mask.longer);
                            _maskIndex++;
                        }
                    }
                }
                else if (!_hidden && ElapsedSec >= _nextOcclusion)
                {
                    _hidden = true;
                    _returnAt = ElapsedSec + LerpRng(0.23f,0.52f);
                    _bots[0].ShowTarget(false);
                }
                else if (_hidden && ElapsedSec >= _returnAt)
                {
                    _hidden = false;
                    _nextOcclusion = ElapsedSec + LerpRng(1.6f,3.8f);
                    _bots[0].ShowTarget(true);
                    _analyzer.RecordReturn(ElapsedSec);
                }
            }
            // Transform changes and visibility must reach PhysX before querying this frame.
            Physics.SyncTransforms();
            TickShotTracers(dt);
            for (int i = _projectiles.Count - 1; i >= 0; i--) _projectiles[i].Tick(dt);
            TargetBot primaryBot = FindClosestBotToCrosshair(cam, out float minErrDeg, out bool isOnTarget);
            SkillMetadata meta = SkillCatalog.GetMeta(Id);
            bool tracking = SkillCatalog.IsTrack(Id);
            float tYaw = 0f, tPitch = 0f, tRadiusDeg = 1.0f;
            if (primaryBot != null)
            {
                Vector3 center = tracking ? primaryBot.TrackingCenter : primaryBot.AimCenterWorld;
                ComputeTargetAngles(cam.transform.position, center, out tYaw, out tPitch, out float dist);
                tRadiusDeg = Mathf.Rad2Deg * Mathf.Atan2(primaryBot.EffectiveTargetRadius, Mathf.Max(1f, dist));
                if (tracking) ObserveVelocity(tYaw,dt);
                if (!meta.UsesContinuousBeam && Id != SkillId.OW_PROJECTILE_LEAD)
                    ObserveTrial(primaryBot, cam, minErrDeg, tRadiusDeg);
            }
            bool movementInvalid = Id == SkillId.OW_DODGE_DUEL && ElapsedSec - _lastTravel > 0.30f;
            if (Id == SkillId.OW_DODGE_DUEL)
                TaskHint = movementInvalid ? "Alterne A e D para validar o contato" : "";
            if (Id==SkillId.OW_REACQUIRE)
                _meter?.Sample(ElapsedSec,!_hidden,isOnTarget && fireHeld);
            if (Id == SkillId.OW_REACQUIRE) TaskHint = _hidden ? "Aguarde o retorno" : "";
            if (SkillCatalog.HeadOnly(Id) && isOnTarget)
                isOnTarget = Physics.Raycast(cam.transform.position,cam.transform.forward,out RaycastHit sub,95f) && sub.collider.name.Contains("Head");

            bool preEngage = false;
            if (!_trackingEngaged)
            {
                if ((isOnTarget && fireHeld) || ElapsedSec >= 2.0f)
                {
                    _trackingEngaged = true;
                    if (_task == "Trave no alvo e segure LMB para iniciar")
                        TaskHint = "";
                }
                else
                {
                    preEngage = true;
                    if (string.IsNullOrEmpty(TaskHint))
                        TaskHint = "Trave no alvo e segure LMB para iniciar";
                }
            }

            _analyzer.RecordSample(new FrameSample
            {
                time = ElapsedSec,
                yawDeg = _rig.YawDeg,
                pitchDeg = _rig.PitchDeg,
                angularErrorDeg = minErrDeg,
                targetYawDeg = tYaw,
                targetPitchDeg = tPitch,
                targetRadiusDeg = primaryBot==null ? 0 : tRadiusDeg,
                targetVelSign = _direction,
                lateralSpeed = _rig.SignedLateralSpeed,
                hidden = _hidden, movementInvalid = movementInvalid, preEngage = preEngage,
                playerHorizSpeed = _rig.CurrentHorizSpeed,
                isOnTarget = isOnTarget,
                isFiring = meta.UsesContinuousBeam ? fireHeld : fireDown
            });

            if (!_hidden && !preEngage)
            {
                _visibleTime += dt;
                if (isOnTarget && !movementInvalid) _onTime += dt;
            }

            if (meta.UsesContinuousBeam)
            {
                NeedsHoldLmbHint = ElapsedSec > 2.0f && !_hidden && !fireHeld;
                if (fireHeld && !_hidden)
                {
                    _beamTickTimer += dt;
                    if (_beamTickTimer > BeamTickInterval * 2f)
                        _beamTickTimer = BeamTickInterval;
                    if (_beamTickTimer >= BeamTickInterval)
                    {
                        _beamTickTimer -= BeamTickInterval;
                        FireShot(cam, isContinuousBeam: true, minErrDeg, primaryBot);
                    }
                }
                else
                {
                    _audio.UpdateTrackingTick(false, dt);
                }
            }
            else
            {
                NeedsHoldLmbHint = false;
                if (_trialOpen && ActiveSpec.deadlineMs > 0 && (ElapsedSec - _visibleAt) * 1000f >= ActiveSpec.deadlineMs)
                {
                    _analyzer.RecordShot(ElapsedSec,false,0,minErrDeg,timeout:true);
                    _timedOut++;
                    ShowFeedback("Tempo esgotado");
                    SpawnOrRespawnBot(primaryBot);
                }
                else if (fireDown)
                    FireShot(cam, false, minErrDeg, primaryBot);
            }

            if (meta.UsesContinuousBeam && meta.Mode != ExerciseMode.TargetSwitch)
                CurrentAccuracyPreview = _visibleTime > 0 ? _onTime / _visibleTime : 0;
            else
                CurrentAccuracyPreview = (float)_totalHits / Math.Max(1, _totalShots + _timedOut);

            if (ActiveSpec.role == BlockRole.AdaptiveCore && ActiveSpec.studyArm!=StudyArm.Stable && !ChangedSettings)
            {
                _staircaseTimer += dt;
                if (_staircaseTimer >= 8f)
                {
                    _staircaseTimer = 0f;
                    ApplyOnlineDifficultyStep(meta);
                }
            }

            if (ElapsedSec >= ActiveSpec.durationSec)
            {
                FinishCurrentBlock(completedFull: true, emitEvent: true);
            }
        }

        private void ObserveVelocity(float targetYaw, float dt)
        {
            // Observe target motion in the viewer's world-space line of sight,
            // independent of the current mouse direction and bot command time.
            if (_hadYaw && !_hidden && dt > 0)
            {
                float v = Mathf.DeltaAngle(_lastYaw, targetYaw) / dt;
                if (Mathf.Abs(v) > 3f)
                {
                    int sign = v > 0 ? 1 : -1;
                    if (_direction != 0 && _direction != sign) _analyzer.RecordTargetReversal(ElapsedSec, sign);
                    _direction = sign;
                }
            }
            else _direction = 0;
            _lastYaw = targetYaw;
            _hadYaw = !_hidden;
        }

        private void UpdateMotion(float dt)
        {
            float vx = _rig.SignedLateralSpeed;
            if (Mathf.Abs(vx) > 0.35f)
            {
                int sign = vx > 0 ? 1 : -1;
                if (sign != _lastSign) _distance = 0;
                _lastSign = sign;
                _distance += Mathf.Abs(vx) * dt;
                if (_distance > 0.25f) _lastTravel = ElapsedSec;
                _moving = true;
                _stopReady = false;
            }
            if (_moving && _rig.CurrentHorizSpeed <= ActiveSpec.botParams.requiredStopSpeed)
            {
                _stopReady = _distance >= 0.35f;
                _moving = false;
                _stoppedAt = ElapsedSec;
                _distance = 0;
            }
            if (ElapsedSec - _stoppedAt > 1.2f) _stopReady = false;
            if (SkillCatalog.NeedsStop(Id))
                TaskHint = _stopReady ? "Parada válida" : _moving ? "Pare antes de confirmar" : "Desloque-se com A ou D";
        }

        private void Withdraw()
        {
            _analyzer.RecordShot(ElapsedSec,false,0,0,timeout:true);
            _meter.Exit(_exit.wait>0,false,false);
            _timedOut++;
            SpawnOrRespawnBot(_bots[0]);
        }

        private void ObserveTrial(TargetBot bot, Camera cam, float error, float radius)
        {
            bool reveal = Id == SkillId.VAL_REVEAL;
            bool visible = true;
            if (reveal || Id == SkillId.VAL_ANGLE_PEEK)
            {
                Vector3 delta = bot.AimCenterWorld - cam.transform.position;
                visible = !Physics.Raycast(cam.transform.position,delta.normalized,out RaycastHit ray,delta.magnitude)
                    || ray.collider.GetComponentInParent<TargetBot>() == bot;
                if (reveal) visible &= !_hidden;
            }
            if (!visible)
            {
                if (reveal && _trialOpen && _form!=null) { Withdraw(); return; }
                if (_trialOpen)
                {
                    if (!_trialAttempted)
                    {
                        _analyzer.RecordShot(ElapsedSec,false,0,error,timeout:true);
                        _timedOut++;
                    }
                    _trialOpen = false;
                }
                if (reveal) TaskHint = _exitSide > 0 ? "D    •    Saia pela direita" : "A    •    Saia pela esquerda";
                else if (Id == SkillId.VAL_ANGLE_PEEK)
                {
                    if (_holdDot.IsHolding)
                    {
                        TaskHint = _holdDot.Phase == HoldDotPhase.Foreperiod
                            ? "Pronto    •    Mantenha no ponto"
                            : (_holdDot.Phase == HoldDotPhase.Holding ? "Estabilizando no ponto..." : "Centralize no ponto para iniciar o peek");
                    }
                    else TaskHint = "Aguarde o alvo aparecer";
                }
                return;
            }
            if (Id == SkillId.VAL_ANGLE_PEEK) TaskHint = "";
            if (!_trialOpen)
            {
                _visibleAt = ElapsedSec;
                _trialOpen = true;
                _trialAttempted = false;
                _waiting = reveal && (_form!=null ? _exit.wait>0 : _rng.NextDouble()<.25);
                _lockUntil = _waiting ? ElapsedSec + (_form!=null ? _exit.wait : LerpRng(.38f,.72f)) : 0;
                _analyzer.RecordTargetSpawn(ElapsedSec,error,radius*2f);
            }
            if (reveal)
            {
                if (ElapsedSec >= _lockUntil) _waiting = false;
                if (_waiting) TaskHint = "PAUSA    •    Espere o sinal";
                else if (_stopReady) TaskHint = "AGORA    •    Cabeça";
            }
        }

        private void FireShot(Camera cam, bool isContinuousBeam, float fallbackErrDeg, TargetBot closestBot)
        {
            float moveSpeed = _rig.CurrentHorizSpeed;

            if (ActiveSpec.mode == ExerciseMode.ProjectileLead)
            {
                FireProjectile(cam, closestBot);
                return;
            }

            Ray ray = new Ray(cam.transform.position, cam.transform.forward);
            bool recoilViolation = false;
            bool stopped = moveSpeed <= ActiveSpec.botParams.requiredStopSpeed;
            bool invalid = !isContinuousBeam && (!_trialOpen || _waiting ||
                !SkillCatalog.CountsHit(Id,true,_stopReady,stopped,_rig.IsZoomed));
            if (ActiveSpec.mode == ExerciseMode.BurstRecoilClick && !invalid)
            {
                _burstCount++;
                _timeSinceLastShot = 0;
                recoilViolation = _burstCount > ActiveSpec.botParams.maxBurstBeforeSpread;
                _rig.ApplyRecoilKick(recoilViolation ? 1.15f : 0.42f,ActiveSpec.botParams.recoilResetSec);
                invalid |= recoilViolation;
            }

            bool hit = false;
            bool isHeadshot = false;
            TargetBot hitBot = null;
            bool rayHitAny = Physics.Raycast(ray, out RaycastHit hitInfo, 95f);

            if (rayHitAny)
            {
                hitBot = hitInfo.collider.GetComponentInParent<TargetBot>();
                if (hitBot != null)
                {
                    hit = true;
                    isHeadshot = hitInfo.collider.gameObject.name.Contains("Head");
                }
            }

            if (_trialOpen) _trialAttempted = true;
            bool bodyError = hit && !isHeadshot && SkillCatalog.HeadOnly(Id);
            if (!isContinuousBeam)
            {
                if (recoilViolation) ShowFeedback("Aguarde a barra baixar");
                else if (invalid && SkillCatalog.NeedsStop(Id))
                    ShowFeedback(!stopped ? "Clique em movimento" : "Complete um deslocamento antes de clicar");
                else if (bodyError) ShowFeedback("Corpo   •   apenas a cabeça conta");
                else if (hit) _feedbackUntil = 0;
            }
            hit &= !bodyError && !invalid;
            if (Id==SkillId.VAL_REVEAL && _meter!=null)
            {
                if (_trialOpen) _meter.Exit(_exit.wait>0,hit,_waiting);
                else _meter.EarlyClick();
            }
            if (_profile == null || _profile.settings.showShotTracers)
            {
                bool emitTracer = !isContinuousBeam;
                if (isContinuousBeam)
                {
                    _beamTracerCounter++;
                    emitTracer = (_beamTracerCounter % 3) == 0;
                }
                if (emitTracer)
                {
                    Vector3 impactPos = rayHitAny ? hitInfo.point : ComputeMissPlanePoint(ray);
                    SpawnShotTracer(cam, impactPos, hit, showImpactDot: !hit && !isContinuousBeam);
                }
            }
            _totalShots++;
            if (hit) _totalHits++;
            float dx = 0, dy = 0;
            if (closestBot != null)
            {
                ComputeTargetAngles(cam.transform.position,closestBot.AimCenterWorld,out float y,out float p,out _);
                dx = Mathf.DeltaAngle(y,_rig.YawDeg);
                dy = _rig.PitchDeg - p;
            }
            _analyzer.RecordShot(ElapsedSec,hit,moveSpeed,fallbackErrDeg,isHeadshot,bodyError,invalid,false,
                _waiting || (!_trialOpen && !isContinuousBeam),dx,dy,recoilViolation,ActiveSpec.botParams.requiredStopSpeed,
                missingZoom: Id==SkillId.SHARED_ADS_PRECISION && !_rig.IsZoomed,
                missingStop: Id==SkillId.VAL_COUNTER_STRAFE && (!_stopReady || !stopped));
            if (Id == SkillId.VAL_COUNTER_STRAFE) { _stopReady = false; _distance = 0; }

            if (hit && hitBot != null)
            {
                float dmg = isContinuousBeam ? 8f : (isHeadshot ? 100f : 40f);
                int aimBias = ComputeBotAimBiasSide(cam, hitBot);
                bool killed = hitBot.ApplyDamage(dmg, isHeadshot, isContinuousBeam, aimBias);

                if (isContinuousBeam)
                {
                    _audio.UpdateTrackingTick(true, BeamTickInterval);
                }
                else
                {
                    if (isHeadshot) _audio.PlayHeadshot();
                    else _audio.PlayBodyHit();
                }

                if (killed)
                {
                    _unbrokenResetsAccum += hitBot.UnbrokenRegenResets;
                    _kills++;
                    _analyzer.RecordKill(ElapsedSec);
                    if (ActiveSpec.mode == ExerciseMode.TargetSwitch || !isContinuousBeam)
                        _audio.PlayKill();

                    if (ActiveSpec.skillId == SkillId.SHARED_SWITCH_BURST && !ActiveSpec.isStandardizedProbe)
                    {
                        float born = _botSpawnTimes.TryGetValue(hitBot, out float bt) ? bt : ElapsedSec - 0.8f;
                        _autoTrade.RecordKillTtk(ElapsedSec - born);
                        hitBot.ShowTarget(false);

                        int visibleRemaining = 0;
                        for (int i = 0; i < _bots.Count; i++)
                            if (_bots[i].IsTargetVisible) visibleRemaining++;

                        float delay = _autoTrade.ComputeRespawnDelay(visibleRemaining, _rng, out _);
                        _pendingTradeRespawns[hitBot] = ElapsedSec + delay;
                    }
                    else
                    {
                        SpawnOrRespawnBot(hitBot);
                    }
                }
                if (!isContinuousBeam || killed)
                    OnShotFeedback?.Invoke(true, isHeadshot, killed);
            }
            else
            {
                if (isContinuousBeam)
                    _audio.UpdateTrackingTick(false, BeamTickInterval);
                else
                {
                    _audio.PlayMiss();
                    OnShotFeedback?.Invoke(false, false, false);
                }
                if (SkillCatalog.TimedClick(Id) || (Id == SkillId.VAL_REVEAL && _trialOpen))
                    SpawnOrRespawnBot(closestBot);
            }
        }

        private void FireProjectile(Camera cam, TargetBot closestBot)
        {
            float projSpeed = Mathf.Max(20f, ActiveSpec.botParams.projectileSpeed);
            float gravity = Mathf.Max(0f, ActiveSpec.botParams.projectileGravity);
            float leadErrorDeg = 0f, predictedRadiusDeg = 0f;
            if (closestBot != null)
            {
                Vector3 toTarget = closestBot.AimCenterWorld - cam.transform.position;
                float tFlight = toTarget.magnitude / projSpeed;
                Vector3 predictedPos = closestBot.AimCenterWorld + closestBot.CurrentVelocityWorld * tFlight
                    + Vector3.up * (0.5f * gravity * tFlight * tFlight);
                leadErrorDeg = Vector3.Angle(cam.transform.forward, predictedPos - cam.transform.position);
                predictedRadiusDeg = Mathf.Rad2Deg * Mathf.Atan2(closestBot.EffectiveTargetRadius,
                    Mathf.Max(1f, (predictedPos-cam.transform.position).magnitude));
            }

            ProjectileShot proj;
            if (_projectilePool.Count > 0)
            {
                proj = _projectilePool.Pop();
            }
            else
            {
                var projGo = new GameObject("ProjectileShot");
                proj = projGo.AddComponent<ProjectileShot>();
            }
            _projectiles.Add(proj);
            _audio.PlaySpawn();

            proj.Launch(
                cam.transform.position + cam.transform.forward * 0.4f - Vector3.up * 0.08f,
                cam.transform.forward,
                projSpeed,
                gravity,
                ElapsedSec, leadErrorDeg, predictedRadiusDeg,
                _arena.HitMat,
                (p, hit, isHead, hitBot) =>
                {
                    _projectiles.Remove(p);
                    if (p != null) _projectilePool.Push(p);
                    if (!IsRunning) return;

                    RecordProjectileResult(p, hit);

                    if (hit && hitBot != null)
                    {
                        float dmg = isHead ? 100f : 50f;
                        bool killed = hitBot.ApplyDamage(dmg, isHead);
                        if (isHead) _audio.PlayHeadshot();
                        else _audio.PlayBodyHit();

                        if (killed)
                        {
                            _kills++;
                            _analyzer.RecordKill(ElapsedSec);
                            _audio.PlayKill();
                            SpawnOrRespawnBot(hitBot);
                        }
                        OnShotFeedback?.Invoke(true, isHead, killed);
                    }
                    else
                    {
                        _audio.PlayMiss();
                        OnShotFeedback?.Invoke(false, false, false);
                    }
                },
                pooled: true);
        }

        private void RecordProjectileResult(ProjectileShot p, bool hit)
        {
            _totalShots++;
            if (hit) _totalHits++;
            _analyzer.RecordProjectileShot(p.FiredAt, hit, p.LeadErrorDeg, p.PredictedRadiusDeg);
        }

        private void ApplyOnlineDifficultyStep(SkillMetadata meta)
        {
            float seconds = ElapsedSec - _windowStart;
            if (seconds < 12) return;
            // Finish only the resolved prefix. Later hits wait for the oldest shot in flight.
            bool projectile = Id == SkillId.OW_PROJECTILE_LEAD;
            float until = _projectiles.Count > 0 ? _projectiles[0].FiredAt : ElapsedSec + 0.00001f;
            KinematicSummary recentSlice = projectile
                ? _analyzer.AnalyzeProjectileWindow(_projectileWindowStart, until)
                : _analyzer.AnalyzeSince(_windowStart);
            if (!AdaptiveCoach.CanAdjust(Id,recentSlice,seconds)) return;
            _recoveryDifficulty?.Observe(_windowStart,ElapsedSec,CurrentDiffVec);
            if (projectile) _projectileWindowStart = until;
            _windowStart = ElapsedSec + 0.00001f;
            float winSuccess = AdaptiveCoach.AdjustmentRate(Id,recentSlice,_profile.GetSkill(Id));
            DifficultyVector nextVec = AdaptiveCoach.ComputeMultidimensionalAdjustment(
                ActiveSpec.skillId,
                CurrentDiffVec,
                recentSlice,
                winSuccess);

            bool changed =
                Mathf.Abs(nextVec.sizeDiff - CurrentDiffVec.sizeDiff) > 0.004f ||
                Mathf.Abs(nextVec.speedDiff - CurrentDiffVec.speedDiff) > 0.004f ||
                Mathf.Abs(nextVec.entropyDiff - CurrentDiffVec.entropyDiff) > 0.004f;

            CurrentDiffVec = nextVec;
            if (changed)
            {
                _liveChanges++;
                SkillState st = _profile != null ? _profile.GetSkill(ActiveSpec.skillId) : null;
                ActiveSpec.botParams = SkillCatalog.BuildBotParams(
                    ActiveSpec.skillId,
                    CurrentDiffVec,
                    st,
                    ActiveSpec.isStandardizedProbe,
                    ActiveSpec.deterministicSeed);
                if (ActiveSpec.individualStudy && ActiveSpec.studyArm == StudyArm.Live)
                    AdaptiveCoach.ApplyBlockTiming(ActiveSpec.botParams, st);

                for (int i = 0; i < _bots.Count; i++)
                    _bots[i].ApplyLiveParams(ActiveSpec.botParams);
            }
        }

        private void SpawnOrRespawnBot(TargetBot existing, bool useTradePlacement = false)
        {
            BotPatternParams p = ActiveSpec.botParams;
            bool hasTacticalPlan = false;
            ArenaSpawnPlan tacticalPlan = default;
            Vector3 spawnPos;

            if (!useTradePlacement && p.targetCount == 1 &&
                ArenaGeometryPlanner.TryPlanTacticalSpawn(Id, ActiveSpec.gameAxis, p, ActiveSpec.isStandardizedProbe, _rng, out tacticalPlan))
            {
                hasTacticalPlan = true;
                spawnPos = new Vector3(tacticalPlan.SpawnX, tacticalPlan.SpawnY, tacticalPlan.SpawnZ);
            }
            else
            {
                spawnPos = useTradePlacement
                    ? PickTradeSpawn(p, existing)
                    : PickNonOverlappingSpawn(p, existing);
            }

            if (!hasTacticalPlan && _arena.CurrentTheme == ArenaTheme.OverwatchArena &&
                (ActiveSpec.mode == ExerciseMode.DodgeTrack || ActiveSpec.mode == ExerciseMode.ReactiveTrack))
            {
                tacticalPlan = ArenaGeometryPlanner.OwGroundStrafe(spawnPos.x, spawnPos.z, p.depthStrafeSpan);
                spawnPos.x = tacticalPlan.SpawnX;
                hasTacticalPlan = true;
            }

            if (p.targetCount == 1)
            {
                if (hasTacticalPlan && tacticalPlan.HasHeadGlitchCover)
                    _arena.SetHeadGlitchCover(true, tacticalPlan.CoverCenterX, tacticalPlan.CoverCenterZ, tacticalPlan.CoverWidthX, tacticalPlan.CoverDepthZ, tacticalPlan.CoverTopY);
                else
                    _arena.SetHeadGlitchCover(false);
            }

            if (Id == SkillId.VAL_REVEAL)
            {
                if (_form!=null)
                {
                    _exit=_form.AtExit(_exitIndex++);
                    _exitSide=_exit.side;
                    spawnPos.x=_exit.x;
                    spawnPos.z=_exit.z;
                }
                else
                {
                    if (existing != null) _exitSide = -_exitSide;
                    spawnPos.x = LerpRng(-0.45f,0.45f);
                }
            }
            if (_form!=null && Id==SkillId.OW_REACQUIRE)
            {
                _form.Position(0,out float x,out float z);
                spawnPos.x=x;
                spawnPos.z=z;
            }
            if (SkillCatalog.NeedsStop(Id)) { _distance = 0; _stopReady = false; }
            _trialOpen = false;
            _waiting = false;

            TargetBot bot = existing;
            if (bot == null)
            {
                var go = new GameObject("TargetBot_" + _nextBotId);
                bot = go.AddComponent<TargetBot>();
                bot.Initialize(_nextBotId++, _arena.HeadMat, _arena.BodyMat, _arena.HitMat, _arena.WeaponMat, _arena.WeaponAccentMat, _arena.OwAccentMat);
                bot.OnSpatialStepCue += (pos, intensity) =>
                {
                    if (IsRunning && ActiveSpec != null && !ActiveSpec.isStandardizedProbe && !_hidden)
                        _audio.PlaySpatialStep(pos, intensity);
                };
                bot.OnSpatialJumpCue += pos =>
                {
                    if (IsRunning && ActiveSpec != null && !ActiveSpec.isStandardizedProbe && !_hidden)
                        _audio.PlaySpatialJump(pos);
                };

                _bots.Add(bot);
            }

            if (ActiveSpec.skillId == SkillId.SHARED_SWITCH_BURST && !ActiveSpec.isStandardizedProbe && _rng.NextDouble() < 0.30)
                spawnPos.y = LerpRng(1.9f, 3.0f);

            bot.HoldPeekBehindCover = ActiveSpec.mode == ExerciseMode.PeekClick && !ActiveSpec.isStandardizedProbe;
            string modelKey = (!ActiveSpec.isStandardizedProbe && AllowExternalModels && _profile != null) ? _profile.settings.botModelName : "";
            SpatialAdaptiveDirector.ComputeStrafeHoldMultipliers(_profile, ActiveSpec.isStandardizedProbe, out float leftHoldMult, out float rightHoldMult);
            bot.Configure(ActiveSpec.mode, p, spawnPos, _rng, ActiveSpec.gameAxis, ActiveSpec.skillId, ActiveSpec.isStandardizedProbe, botModelKey: modelKey, leftHoldMult: leftHoldMult, rightHoldMult: rightHoldMult);
            if (hasTacticalPlan)
                bot.ApplyArenaSpawnPlan(tacticalPlan);
            if (Id == SkillId.VAL_COUNTER_STRAFE && _arena.CurrentTheme == ArenaTheme.ValorantTactical &&
                !_arena.ClearCounterStrafeShot(_rig.PlayerCamera.transform.position, bot.AimCenterWorld))
            {
                // In front of Mid and Heaven, clear from the entire player movement zone.
                _arena.SetHeadGlitchCover(false);
                spawnPos = new Vector3(0f, 0f, 14f);
                bot.Configure(ActiveSpec.mode, p, spawnPos, _rng, ActiveSpec.gameAxis, Id, false,
                    botModelKey: modelKey, leftHoldMult: leftHoldMult, rightHoldMult: rightHoldMult);
            }
            _botSpawnTimes[bot] = ElapsedSec;
            if (ActiveSpec.mode == ExerciseMode.PeekClick)
            {
                _arena.SetPeekPillarDepth(spawnPos.z);
                if (!ActiveSpec.isStandardizedProbe)
                {
                    _holdAnchorPos = new Vector3(0f, 1.55f, Mathf.Clamp(spawnPos.z - 1.15f, 9.5f, 20.5f));
                    _holdDot.Arm(_rng);
                    _arena.SetHoldDot(true, _holdAnchorPos, 0);
                }
            }

            if (SkillCatalog.HeadOnly(Id)) bot.MarkHead();
            if (Id == SkillId.VAL_REVEAL)
            {
                bot.ShowTarget(false);
                _hidden = true;
                TaskHint = _exitSide > 0 ? "D    •    Saia pela direita" : "A    •    Saia pela esquerda";
            }
            else if (ActiveSpec.mode != ExerciseMode.PeekClick && ActiveSpec.mode != ExerciseMode.ProjectileLead &&
                !SkillCatalog.GetMeta(Id).UsesContinuousBeam)
            {
                // The replacement is already visible in this frame. Do not defer its
                // clock until the next Update, which shortens every measured attempt.
                var view = _rig.PlayerCamera.transform;
                Vector3 center = bot.AimCenterWorld;
                ComputeTargetAngles(view.position,center,out float yaw,out float pitch,out float distance);
                float radius = Mathf.Rad2Deg * Mathf.Atan2(bot.EffectiveTargetRadius,Mathf.Max(1f,distance));
                float error = Vector3.Angle(view.forward,center-view.position);
                _visibleAt = ElapsedSec;
                _trialOpen = true;
                _trialAttempted = false;
                _analyzer.RecordTargetSpawn(ElapsedSec,error,2*radius,new FrameSample {
                    time=ElapsedSec,yawDeg=_rig.YawDeg,pitchDeg=_rig.PitchDeg,
                    targetYawDeg=yaw,targetPitchDeg=pitch,angularErrorDeg=error,targetRadiusDeg=radius,
                    isOnTarget=error<=radius,lateralSpeed=_rig.SignedLateralSpeed,playerHorizSpeed=_rig.CurrentHorizSpeed
                });
            }
            if (existing != null && ActiveSpec.mode != ExerciseMode.ProjectileLead &&
                (ActiveSpec.mode != ExerciseMode.TargetSwitch || useTradePlacement))
                _audio.PlaySpawn();
        }

        private Vector3 PickTradeSpawn(BotPatternParams p, TargetBot ignore)
        {
            _activeYawScratch.Clear();
            Vector3 camPos = _rig != null && _rig.PlayerCamera != null ? _rig.PlayerCamera.transform.position : new Vector3(0f, 1.65f, 0f);
            for (int i = 0; i < _bots.Count; i++)
            {
                TargetBot b = _bots[i];
                if (b == ignore || !b.IsTargetVisible) continue;
                ComputeTargetAngles(camPos, b.AimCenterWorld, out float byaw, out _, out _);
                _activeYawScratch.Add(byaw);
            }

            float chosenYaw = _autoTrade.PickTradeYawDeg(_rig != null ? _rig.YawDeg : 0f, p.horizontalAngleSpan * 0.5f, _activeYawScratch, _rng);
            float dist = LerpRng(p.spawnDistMin, p.spawnDistMax);
            float pitch = LerpRng(-p.verticalAngleSpan * 0.35f, p.verticalAngleSpan * 0.65f);
            Vector3 dir = Quaternion.Euler(-pitch, chosenYaw, 0f) * Vector3.forward;
            return new Vector3(
                Mathf.Clamp(dir.x * dist, -14f, 14f),
                p.useHumanoid ? 0f : Mathf.Clamp(1.65f + dir.y * dist, 0.9f, 4.6f),
                Mathf.Clamp(dir.z * dist, 6f, 24.5f));
        }

        private static int ComputeCenterAimBiasSide(Camera cam)
        {
            if (cam == null) return 0;
            Vector3 fwd = cam.transform.forward;
            float yawDeg = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            if (Mathf.Abs(yawDeg) < 1.2f) return 0;
            return yawDeg > 0f ? 1 : -1;
        }

        private static int ComputeBotAimBiasSide(Camera cam, TargetBot bot)
        {
            if (cam == null || bot == null) return 0;
            Vector3 toBot = bot.AimCenterWorld - cam.transform.position;
            float botYaw = Mathf.Atan2(toBot.x, toBot.z) * Mathf.Rad2Deg;
            Vector3 fwd = cam.transform.forward;
            float camYaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            float delta = Mathf.DeltaAngle(botYaw, camYaw);
            if (Mathf.Abs(delta) < 0.25f) return 0;
            return delta > 0f ? 1 : -1;
        }

        private Vector3 PickNonOverlappingSpawn(BotPatternParams p, TargetBot ignore)
        {
            Vector3 best = new Vector3(0f, p.useHumanoid ? 0f : 1.65f, 16f);
            bool useSpatialBandit = !ActiveSpec.isStandardizedProbe
                && _profile != null
                && !SkillCatalog.IsTrack(Id)
                && Id != SkillId.VAL_REVEAL
                && ActiveSpec.mode != ExerciseMode.PeekClick;
            int desiredCell = -1;
            float amplitude = 0;
            if (useSpatialBandit)
            {
                var st = _profile.GetSkill(Id);
                if (st.spatialUpdates >= SpatialAdaptiveDirector.MinUpdatesForBandit && st.spatialAmplitudeP90 > 0)
                {
                    amplitude = st.spatialAmplitudeP90;
                    desiredCell = SpatialAdaptiveDirector.SampleCell(st,false,_rng,out _,out _);
                }
            }

            float yawMinFull = -p.horizontalAngleSpan * 0.5f;
            float yawMaxFull = p.horizontalAngleSpan * 0.5f;
            float pitchMinFull = -p.verticalAngleSpan * 0.35f;
            float pitchMaxFull = p.verticalAngleSpan * 0.65f;

            bool safeCandidate = false;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                float dist = LerpRng(p.spawnDistMin, p.spawnDistMax);
                float yaw = LerpRng(yawMinFull, yawMaxFull);
                float pitch = LerpRng(pitchMinFull, pitchMaxFull);

                Vector3 dir = Quaternion.Euler(-pitch, yaw, 0f) * Vector3.forward;
                Vector3 candidate = new Vector3(dir.x * dist, p.useHumanoid ? 0f : Mathf.Clamp(1.65f + dir.y * dist, 0.9f, 4.6f), Mathf.Clamp(dir.z * dist, 6f, 24.5f));

                bool tooClose = false;
                // Keep ground humanoid bots in ValorantTactical cleanly outside Mid Crate footprints
                if (p.useHumanoid && _arena != null && _arena.CurrentTheme == ArenaTheme.ValorantTactical)
                {
                    float ax = Mathf.Abs(candidate.x);
                    if (ax > 3.25f && ax < 6.55f && candidate.z > 13.7f && candidate.z < 16.7f)
                        tooClose = true;
                }
                for (int i = 0; i < _bots.Count && !tooClose; i++)
                {
                    if (_bots[i] == ignore) continue;
                    if (Vector3.Distance(_bots[i].transform.position, candidate) < 1.35f)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (tooClose)
                {
                    if (!safeCandidate) best = candidate;
                    continue;
                }
                if (!safeCandidate) best = candidate;
                safeCandidate = true;
                if (desiredCell < 0) break;
                // Reject samples outside the desired movement sector. If unreachable,
                // retain the first safe candidate instead of pinning to a boundary.
                var aim = candidate + (p.useHumanoid ? Vector3.up * 1.6f : Vector3.zero);
                ComputeTargetAngles(_rig.PlayerCamera.transform.position,aim,out float targetYaw,out float targetPitch,out _);
                int cell = SpatialAdaptiveDirector.MovementCell(
                    Mathf.DeltaAngle(_rig.YawDeg,targetYaw),targetPitch-_rig.PitchDeg,amplitude);
                if (cell == desiredCell) return candidate;
            }
            return best;
        }

        private TargetBot FindClosestBotToCrosshair(Camera cam, out float minErrDeg, out bool isOnTarget)
        {
            minErrDeg = 99f;
            isOnTarget = false;
            TargetBot best = null;

            Ray centerRay = new Ray(cam.transform.position, cam.transform.forward);
            TargetBot raycastBot = null;
            if (Physics.Raycast(centerRay, out RaycastHit hit, 95f))
            {
                raycastBot = hit.collider.GetComponentInParent<TargetBot>();
                if (raycastBot != null && !raycastBot.IsTargetVisible) raycastBot = null;
            }

            for (int i = 0; i < _bots.Count; i++)
            {
                TargetBot b = _bots[i];
                if (!b.IsTargetVisible) continue;
                Vector3 point = SkillCatalog.IsTrack(Id) ? b.TrackingCenter : b.AimCenterWorld;
                float err = Vector3.Angle(cam.transform.forward, point - cam.transform.position);
                if (err < minErrDeg)
                {
                    minErrDeg = err;
                    best = b;
                }
                if (raycastBot == b)
                    isOnTarget = true;
            }
            return best;
        }

        private static void ComputeTargetAngles(Vector3 camPos, Vector3 targetPos, out float yawDeg, out float pitchDeg, out float dist)
        {
            Vector3 d = targetPos - camPos;
            dist = d.magnitude;
            yawDeg = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float horiz = Mathf.Sqrt(d.x * d.x + d.z * d.z);
            pitchDeg = Mathf.Atan2(d.y, Mathf.Max(0.001f, horiz)) * Mathf.Rad2Deg;
        }

        private void FinishCurrentBlock(bool completedFull, bool emitEvent)
        {
            IsRunning = false;
            IsPaused = false;
            if (_rawInput != null) _rawInput.SetPaused(false);
            LockCursor(false);
            _audio.UpdateTrackingTick(false, 0f);
            _rig.SetAdsEnabled(false, 51f, 1.0f);
            int remainingResets = 0;
            for (int i = 0; i < _bots.Count; i++)
                if (_bots[i] != null) remainingResets += _bots[i].UnbrokenRegenResets;
            ClearBots(countPending: completedFull && emitEvent);
            _arena.SetGate(false);
            _arena.SetPeekWallsVisible(false);
            _arena.SetHeadGlitchCover(false);
            _arena.SetMovementZoneVisible(false);
            _arena.SetHoldDot(false, Vector3.zero, 0);
            _holdDot.Disable();
            _pendingTradeRespawns.Clear();
            _botSpawnTimes.Clear();
            _arena.SetTheme(ArenaTheme.Lab);

            if (!emitEvent || ActiveSpec == null)
                return;

            KinematicSummary summary = _analyzer.Analyze();
            summary.unbrokenResetCount = _unbrokenResetsAccum + remainingResets;
            SkillState st = _profile != null ? _profile.GetSkill(ActiveSpec.skillId) : null;
            var result = new BlockResult
            {
                individualStudy=ActiveSpec.individualStudy,studyArm=ActiveSpec.studyArm,liveChanges=_liveChanges,
                blockIndex = ActiveSpec.blockIndex,
                skillId = ActiveSpec.skillId,
                gameAxis = ActiveSpec.gameAxis,
                role = ActiveSpec.role,
                durationSec = ElapsedSec,
                startDifficulty = _startDiffVec != null ? _startDiffVec.Composite : ActiveSpec.initialDifficulty,
                startDiffVec = _startDiffVec != null ? _startDiffVec.Clone() : null,
                endDifficulty = CurrentDifficulty,
                endDiffVec = CurrentDiffVec.Clone(),
                sensMultiplier = ActiveSpec.sensMultiplier,
                completedFull = completedFull, sensitivity = _startingSens, fov = _profile.settings.fovHorizontal,
                settingsChanged = ChangedSettings, focusLostInterrupted = FocusLostInterrupted, seed = ActiveSpec.deterministicSeed, deadlineMs = ActiveSpec.deadlineMs,
                challengeTier = ActiveSpec.challengeTier,
                doseChangeSec = ActiveSpec.doseChangeSec, doseReason = ActiveSpec.doseReason,
                spacingSignalTicks = ActiveSpec.spacingSignalTicks,
                doseSeries = ActiveSpec.doseSeries, doseArmSec = ActiveSpec.doseArmSec,
                doseBaseSeconds = ActiveSpec.doseBaseSeconds, doseTrialNumber = ActiveSpec.doseTrialNumber,
                timestampTicks = DateTime.UtcNow.Ticks,
                transfer = _meter?.Finish(Id,_form.masks.Length,ActiveSpec.durationSec),
                kinematics = summary,
                insightPt = KinematicAnalyzer.GenerateBlockInsight(ActiveSpec.skillId, summary, st)
            };

            result.pausedDuringPractice = _pausedDuringPractice;
            if (completedFull && summary.qualified && !ChangedSettings && !FocusLostInterrupted &&
                !_pausedDuringPractice && _recoveryDifficulty != null)
            {
                _recoveryDifficulty.Observe(_windowStart,ElapsedSec,CurrentDiffVec);
                if (_recoveryDifficulty.Comparable)
                    result.recovery = _analyzer.AnalyzeRecovery(ElapsedSec);
            }
            if (!completedFull || ChangedSettings || FocusLostInterrupted)
                result.insightPt = FocusLostInterrupted
                    ? "Alt-Tab / perda de foco detectada. Bloco descartado da análise."
                    : (ChangedSettings ? "Configuração alterada. Bloco fora da comparação." : "Bloco pulado. O nível permanece igual.");
            OnBlockFinished?.Invoke(result);
        }

        private void ClearBots(bool countPending = false)
        {
            for (int i = 0; i < _bots.Count; i++)
            {
                if (_bots[i] != null)
                    Destroy(_bots[i].gameObject);
            }
            _bots.Clear();

            for (int i = 0; i < _projectiles.Count; i++)
            {
                if (_projectiles[i] != null)
                {
                    // No impact by the normal deadline = miss. Abort silently drops the shot.
                    if (countPending) RecordProjectileResult(_projectiles[i], false);
                    _projectiles[i].ForceReleaseToPool();
                    _projectilePool.Push(_projectiles[i]);
                }
            }
            if (countPending && _projectiles.Count > 0)
                CurrentAccuracyPreview = (float)_totalHits / Math.Max(1, _totalShots + _timedOut);
            _projectiles.Clear();
            HideAllTracers();
        }

        private static Vector3 ComputeMissPlanePoint(Ray ray)
        {
            float tMin = 28f;
            if (ray.direction.z > 1e-4f)
            {
                float tBack = (25.35f - ray.origin.z) / ray.direction.z;
                if (tBack > 0.5f && tBack < tMin) tMin = tBack;
            }
            if (ray.direction.y < -1e-4f)
            {
                float tFloor = (0.02f - ray.origin.y) / ray.direction.y;
                if (tFloor > 0.5f && tFloor < tMin) tMin = tFloor;
            }
            return ray.origin + ray.direction * tMin;
        }

        private void EnsureTracerSlot(int idx)
        {
            if (_tracerPool[idx].beamGo != null) return;
            var beam = GameObject.CreatePrimitive(PrimitiveType.Cube);
            beam.name = "ShotTracer_" + idx;
            Destroy(beam.GetComponent<Collider>());
            var br = beam.GetComponent<Renderer>();
            br.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            br.receiveShadows = false;
            beam.SetActive(false);

            var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dot.name = "MissPing_" + idx;
            Destroy(dot.GetComponent<Collider>());
            var dr = dot.GetComponent<Renderer>();
            dr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            dr.receiveShadows = false;
            dot.SetActive(false);

            _tracerPool[idx] = new TracerSlot
            {
                beamGo = beam,
                beamRenderer = br,
                impactGo = dot,
                impactRenderer = dr,
                beamRemaining = 0f,
                impactRemaining = 0f
            };
        }

        private void SpawnShotTracer(Camera cam, Vector3 endWorld, bool didHit, bool showImpactDot)
        {
            if (cam == null || _arena == null) return;
            int idx = _tracerCursor % _tracerPool.Length;
            _tracerCursor++;
            EnsureTracerSlot(idx);

            Vector3 startWorld = cam.transform.position
                + cam.transform.right * 0.14f
                - cam.transform.up * 0.10f
                + cam.transform.forward * 0.45f;
            Vector3 delta = endWorld - startWorld;
            float len = delta.magnitude;
            if (len < 0.25f) return;

            ref TracerSlot slot = ref _tracerPool[idx];
            slot.beamGo.transform.position = startWorld + delta * 0.5f;
            slot.beamGo.transform.rotation = Quaternion.LookRotation(delta / len, Vector3.up);
            slot.beamGo.transform.localScale = new Vector3(didHit ? 0.011f : 0.008f, didHit ? 0.011f : 0.008f, len);
            slot.beamRenderer.sharedMaterial = didHit ? _arena.TracerHitMat : _arena.TracerMissMat;
            slot.beamGo.SetActive(true);
            slot.beamRemaining = didHit ? 0.065f : 0.055f;

            if (showImpactDot)
            {
                slot.impactGo.transform.position = endWorld;
                slot.impactGo.transform.localScale = Vector3.one * 0.065f;
                slot.impactRenderer.sharedMaterial = _arena.TracerMissMat;
                slot.impactGo.SetActive(true);
                slot.impactRemaining = 0.16f;
            }
            else
            {
                slot.impactGo.SetActive(false);
                slot.impactRemaining = 0f;
            }
        }

        private void TickShotTracers(float dt)
        {
            for (int i = 0; i < _tracerPool.Length; i++)
            {
                if (_tracerPool[i].beamRemaining > 0f)
                {
                    _tracerPool[i].beamRemaining -= dt;
                    if (_tracerPool[i].beamRemaining <= 0f && _tracerPool[i].beamGo != null)
                        _tracerPool[i].beamGo.SetActive(false);
                }
                if (_tracerPool[i].impactRemaining > 0f)
                {
                    _tracerPool[i].impactRemaining -= dt;
                    if (_tracerPool[i].impactRemaining <= 0f && _tracerPool[i].impactGo != null)
                        _tracerPool[i].impactGo.SetActive(false);
                }
            }
        }

        private void HideAllTracers()
        {
            for (int i = 0; i < _tracerPool.Length; i++)
            {
                _tracerPool[i].beamRemaining = 0f;
                _tracerPool[i].impactRemaining = 0f;
                if (_tracerPool[i].beamGo != null) _tracerPool[i].beamGo.SetActive(false);
                if (_tracerPool[i].impactGo != null) _tracerPool[i].impactGo.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            while (_projectilePool.Count > 0)
            {
                var p = _projectilePool.Pop();
                if (p != null) Destroy(p.gameObject);
            }
            for (int i = 0; i < _tracerPool.Length; i++)
            {
                if (_tracerPool[i].beamGo != null) Destroy(_tracerPool[i].beamGo);
                if (_tracerPool[i].impactGo != null) Destroy(_tracerPool[i].impactGo);
            }
        }

        private float LerpRng(float min, float max) => min + (float)_rng.NextDouble() * (max - min);

        private static void LockCursor(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }
    }
}
