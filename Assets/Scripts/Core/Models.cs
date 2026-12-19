using System;
using System.Collections.Generic;

namespace Kinesis.Core
{
    public enum GameAxis
    {
        Valorant = 0,
        Overwatch = 1,
        Shared = 2
    }

    public enum SkillId
    {
        VAL_MICRO_HEAD = 0,
        VAL_ANGLE_PEEK = 1,
        VAL_COUNTER_STRAFE = 2,
        VAL_FLICK_CONFIRM = 3,

        OW_REACTIVE_STRAFE = 4,
        OW_SMOOTH_CONTROL = 5,
        OW_VERTICAL_AERIAL = 6,
        OW_DODGE_DUEL = 7,

        SHARED_SWITCH_BURST = 8,
        SHARED_DYNAMIC_CLICK = 9,

        // v2 skills (appended to preserve enum integer IDs)
        VAL_BURST_RECOIL = 10,
        OW_PROJECTILE_LEAD = 11,
        SHARED_ADS_PRECISION = 12,
        VAL_REVEAL = 13,
        OW_REACQUIRE = 14
    }

    public enum TrainingFocus { Mixed = 0, Valorant = 1, Overwatch = 2 }

    public enum DoseReason { Standard, Trial, Confirmed, Balance }

    public enum ChallengeTier
    {
        AtLevel = 0,
        Stretch = 1,
        Easy = 2
    }

    public enum BlockRole
    {
        DailyCalibration = 0,
        AdaptiveCore = 1,
        MotorVariability = 2,
        RetentionProbe = 3,
        OverloadPush = 4,
        TransferCheck = 5,
        SkillCheck = 6
    }

    public enum ExerciseMode
    {
        PrecisionClick = 0,
        PeekClick = 1,
        CounterStrafeClick = 2,
        ReactiveTrack = 3,
        SmoothTrack = 4,
        AerialTrack = 5,
        DodgeTrack = 6,
        TargetSwitch = 7,
        DynamicClick = 8,

        // v2 modes
        BurstRecoilClick = 9,
        ProjectileLead = 10,
        AdsScopeClick = 11
    }

    public struct RawMouseSample
    {
        public double timestampSec;
        public float deltaYawDeg;
        public float deltaPitchDeg;
    }

    [Serializable]
    public class DifficultyVector
    {
        public float sizeDiff = 0.45f;
        public float speedDiff = 0.45f;
        public float entropyDiff = 0.45f;

        public float sizeSigma = 0.20f;
        public float speedSigma = 0.20f;
        public float entropySigma = 0.20f;

        public float Composite => (sizeDiff + speedDiff + entropyDiff) / 3f;

        public bool IsInitialized()
        {
            return sizeSigma > 0.001f && speedSigma > 0.001f && entropySigma > 0.001f;
        }

        public void SetUniform(float diff01)
        {
            float d = Clamp01(diff01);
            sizeDiff = d;
            speedDiff = d;
            entropyDiff = d;
            sizeSigma = 0.20f;
            speedSigma = 0.20f;
            entropySigma = 0.20f;
        }

        public DifficultyVector Clone()
        {
            return new DifficultyVector
            {
                sizeDiff = sizeDiff,
                speedDiff = speedDiff,
                entropyDiff = entropyDiff,
                sizeSigma = sizeSigma,
                speedSigma = speedSigma,
                entropySigma = entropySigma
            };
        }

        private static float Clamp01(float v) => v < 0.05f ? 0.05f : (v > 0.98f ? 0.98f : v);
    }

    [Serializable]
    public class FlickTraceRecord
    {
        public SkillId skillId;
        public long timestampTicks;
        public float overshootDeg;
        public float pathEfficiency;
        public int stopPointIndex;
        public float targetRadiusNorm = 0.08f;
        public List<float> xs = new List<float>();
        public List<float> ys = new List<float>();
    }

    [Serializable]
    public class ExternalMatchRecord
    {
        public long timestampTicks;
        public GameAxis gameAxis;
        public float accuracyPct;
        public float headshotPct;
        public int feelRating1To5 = 3;
        public string notes = "";
        public string context = "";
        public bool noAccuracy;
        public bool noCritical;
    }

    [Serializable]
    public class FatigueReport
    {
        public float fatigueIndex;
        public bool isFatigued;
        public string level = "fresh"; // fresh | declining | fatigued
        public float slopePerRun;
        public int evaluatedRuns;
        public float reactionDriftPct;
        public float jitterDriftPct;
        public string reasonPt = "";
    }

    [Serializable]
    public class CheckInRecord
    {
        public long timestampTicks;
        public string dayKey = "";
        public int feeling; // 0=unset, 1=Baixo, 2=Normal, 3=Bem
        public int energy;  // 0=unset, 1=Cansado, 2=Normal, 3=Disposto
        public bool lockedByRun;
    }

    [Serializable]
    public class DailyPerfRecord
    {
        public long timestampTicks;
        public string dayKey = "";
        public int feeling;
        public int energy;
        public float perfRatio; // successRate / targetSuccessRate
    }

    [Serializable]
    public class GainSampleRecord
    {
        public float amplitudeDeg;
        public float primaryDispDeg;
        public float sensitivity;
        public float fov;
    }

    [Serializable]
    public class BotPatternParams
    {
        public float targetRadius = 0.28f;
        public float headRadius = 0.14f;
        public float spawnDistMin = 12f;
        public float spawnDistMax = 20f;
        public float horizontalAngleSpan = 35f;
        public float verticalAngleSpan = 10f;
        public float moveSpeedMin = 0f;
        public float moveSpeedMax = 0f;
        public float accel = 28f;
        public float reversalIntervalMin = 0.25f;
        public float reversalIntervalMax = 0.75f;
        public float jumpRate = 0f;
        public float peekDuration = 0.75f;
        public int targetCount = 1;
        public float targetHp = 100f;
        public float requiredStopSpeed = 0.45f;
        public float timeWindowSec = 1.0f;
        public bool useHumanoid = true;
        public int deterministicSeed = 0;

        // v2 mechanical fidelity parameters
        public float crouchSpamRate = 0f;
        public float projectileSpeed = 0f;
        public float recoilResetSec = 0.38f;
        public int maxBurstBeforeSpread = 2;
        public float adsZoomFovHoriz = 51f;
        public float archetypeScale = 1.0f;

        // v3 depth/flight/gravity/jiggle fidelity parameters
        public bool useSustainedFlight = false;
        public float depthStrafeSpan = 0f;
        public float projectileGravity = 0f;
        public float jigglePeekRate = 0f;
    }

    [Serializable]
    public class SkillState
    {
        public SkillId skillId;
        public float ratingMu = 50f;
        public float uncertaintySigma = 18f;
        public float difficultyLevel = 0.45f;
        public DifficultyVector diffVec = new DifficultyVector();
        public float memoryStabilityDays = 2.0f;
        public long lastPracticedTicks = 0;
        public int practiceCount = 0;

        // Rolling kinematic EMAs
        public float emaReactionMs = 240f;
        public float emaOvershootRate = 0.22f;
        public float emaUndershootRate = 0.18f;
        public float emaMicroCorrectionMs = 115f;
        public float emaReversalLagMs = 210f;
        public float emaPredictionBias = 0.15f;
        public float emaSmoothnessJitter = 0.25f;
        public float emaMovingShotRate = 0.10f;
        public float emaFittsThroughput = 3.2f;
        public float emaMeanErrorDeg = 2.1f;

        // v2 EMAs
        public float emaNormalizedJerk = 18f;
        public float emaInitialDirErrorDeg = 6f;
        public float emaRecoilViolationRate = 0.08f;
        public float emaProjectileLeadErrorDeg;
        public int validBlocks, measuredFlicks, measuredReversals, measuredShots;
        public float paceMs, practiceSeconds, retainedRate;
        public int retentionPairs;
        public float exposureSeconds;
        public int feedbackVersion;
        public int lastExposureSession;
        public int lastVariedSession;
        public float feedbackSensitivity, feedbackFov, feedbackAds;
        public TrainingFocus feedbackFocus;
        public long lastValidTicks;
        // A verified practice times the next review. It never supplies a test score.
        public long spacingPracticeTicks, spacingSignalUsed;
        public int spacingPracticeSession, spacingPracticeMinutes;
        public TrainingFocus spacingPracticeFocus;
        public float spacingPracticeSens, spacingPracticeFov, spacingPracticeAds;

        // v7 situational tracking, beam-break & strafe-rhythm diagnostic EMAs (purely observational)
        public float emaPostReversalAcc;
        public float postReversalSecTotal;
        public float emaSustainedStrafeAcc;
        public float sustainedStrafeSecTotal;
        public float emaMirrorAcc;
        public float mirrorSecTotal;
        public float emaAntiMirrorAcc;
        public float antiMirrorSecTotal;
        public float emaBeamReconnectMs;
        public int measuredBeamBreaks;
        public float emaAdSpamRate;
        public float emaStrafePredictability;
        public int measuredStrafeSegments;

        // v9 Pacote 1: 3x3 spatial Thompson-sampling bandit, directional strafe bias, OU anti-autopilot & 240Hz DSP EMAs
        public float[] spatialMean = new float[9];
        public float[] spatialVar = new float[9];
        public int spatialUpdates;
        public float spatialAmplitudeP90;
        public float emaDirectionalBias;
        public int directionalBiasBlocks;
        public float ouState;

        public float emaPrimaryGain;
        public float emaDspCorrectionsNc;
        public float emaDwellMs;
        public float emaPrematureClickRate;
        public float emaSnapShotMissRate;
        public float emaIsoThroughputBps;
        public float emaLeftRightAsymmetryDeg;
        public int measuredDspFlicks;
        public int measuredIsoBlocks;
        public float emaTrackingJitter;
        public float emaTrackingLagTauMs;
        public float emaSpeedMatchShare;
        public float emaTrackingCenteringNorm;
        public float emaTrackingEdgeShare;
        public float trackingDspSecTotal;

        public SkillState() { }

        public SkillState(SkillId id)
        {
            skillId = id;
            diffVec = new DifficultyVector();
        }
    }

    [Serializable]
    public class KinematicSummary
    {
        public float accuracy = 0f;
        public int kills = 0;
        public int shots = 0;
        public int hits = 0;
        public float rawScore = 0f;
        public int sampleCount = 0;
        public int validFlicks, reactionCount, validReversals, earlyReversals, lagCount;
        public int movementChanges, invalidActions, headHits, bodyErrors, timeouts;
        public int firstClicks, firstHits, recoveries, falseStarts, starts;
        public float firstClickMs, responseMs, firstAccuracy, successRate, hitsPerSec;
        public float preAimDeg, movingSeconds, eligibleSeconds, firingSeconds, onTargetSeconds, recoveryMs;
        public bool qualified;
        public string quality = "";
        public List<Attempt> attempts = new List<Attempt>();

        // Discrete clicking / switching kinematics
        public float reactionMs = 0f;
        public float primaryStopErrorDeg = 0f;
        public float overshootRate = 0f;
        public float undershootRate = 0f;
        public float correctiveSubmovements = 0f;
        public float microCorrectionMs = 0f;
        public float pathEfficiency = 1f;
        public float fittsThroughputBitsPerSec = 0f;
        public float movingShotRate = 0f;

        // Continuous tracking / dodge kinematics
        public float timeOnTarget = 0f;
        public float meanAngularErrorDeg = 0f;
        public float reversalLagMs = 0f;
        public float predictionBiasRate = 0f;
        public float smoothnessJitter = 0f;
        public float selfStrafeCouplingError = 0f;

        // v2 high-frequency & fidelity metrics
        public float normalizedJerk = 0f;
        public float initialDirectionErrorDeg = 0f;
        public float timeToFirstDamageMs = 0f;
        public float recoilViolationRate = 0f;
        public int missingZoomShots, missingStopShots, leadEvaluated, leadOutside;
        public float verticalSeconds, verticalOutsideSeconds, dodgeSeconds, dodgeMissSeconds;
        public float switchWaitSeconds, speedEvaluatedSeconds;
        public float projectileLeadErrorDeg = 0f;
        public List<FlickTraceRecord> capturedFlicks = new List<FlickTraceRecord>();

        // v7 situational tracking, beam-break recovery & player strafe pattern diagnostics
        public float postReversalAccuracy = 0f;
        public float postReversalSeconds = 0f;
        public float sustainedStrafeAccuracy = 0f;
        public float sustainedStrafeSeconds = 0f;
        public float mirrorAccuracy = 0f;
        public float mirrorSeconds = 0f;
        public float antiMirrorAccuracy = 0f;
        public float antiMirrorSeconds = 0f;
        public int beamBreaks = 0;
        public float beamReconnectMs = 0f;
        public float adSpamRate = 0f;
        public float strafeRhythmPredictability = 0f;
        public int evaluatedStrafeSegments = 0;

        // v9 Pacote 1: 240Hz Butterworth DSP, Meyer submovements, ISO 9241-9 throughput, measurement_mask & 3x3 spatial deficits
        public int dspStationaryFlicks = 0;
        public bool flickMicrostructureMasked = false;
        public float dspPrimaryGain = 0f;
        public float dspOvershootShare = 0f; // direction among off-target primary endpoints only
        public float dspPrimaryErrorRate;
        public List<float> comparableFlickCosts = new List<float>();
        public float dspMeanCorrectionsNc = 0f;
        public float dspMedianMicroAdjustMs = 0f;
        public float dspMedianDwellMs = 0f;
        public float dspPrematureClickRate = 0f;
        public float dspSnapShotMissRate = 0f;
        public float dspPathEfficiency = 0f;
        public float leftRightAsymmetryDeg = 0f;
        public float directionalBias = 0f;
        public bool directionalBiasValid = false;
        public float isoThroughputBps = 0f;
        public int isoConditionCount = 0;
        public float spatialAmplitudeP90;
        public float[] spatialDeficitZ = new float[9];
        public int[] spatialCellCounts = new int[9];

        // v9 Pacote 1: tracking 240Hz spectral jitter, cross-correlation lag tau, speed match & centering/edge share
        public float trackingJitter = 0f;
        public float trackingCrossCorrLagMs = 0f;
        public float trackingSpeedMatchShare = 0f;
        public float trackingSpeedUnderShare = 0f;
        public float trackingSpeedOverShare = 0f;
        public float trackingCenteringNorm = 0f;
        public float trackingEdgeShare = 0f;
        public float trackingDspSeconds = 0f;

        // v10 Pacote 2: Unbroken tracking & initial contact acquisition gate (purely observational)
        public float longestUnbrokenContactSec = 0f;
        public float initialAcquireMs = 0f;
        public int unbrokenResetCount = 0;

        // v11 Pacote 3A: post-transient stationary (A, primaryDisp) pairs for no-intercept OLS gain regression
        public List<GainSampleRecord> gainSamples = new List<GainSampleRecord>();
    }

    [Serializable]
    public class Attempt
    {
        public int id;
        public float visibleAt, latencyMs, distanceDeg, widthDeg, errorDeg, errorX, errorY;
        public float onsetMs, firstStopMs, entryMs, correctionMs;
        public bool hit, head, bodyError, invalid, timeout, premature;
    }

    [Serializable]
    public class RetentionProbeRecord
    {
        public bool individualStudy;
        public long timestampTicks;
        public int sessionIndex;
        public SkillId skillId;
        public GameAxis gameAxis;
        public int protocol;
        public BlockRole role;
        public float sensitivity, fov, value, speedMs, activeSeconds, gapHours, practicedSeconds;
        public int[] timedCount = new int[5], timedHit = new int[5];
        public int observations;
        public bool hasSkillError;
        public float skillErrorRate;
        public bool delayed, varied, previousVaried;
        public bool speedAccuracyTrade;
        public float priorAccuracy;
        public TrainingFocus focus;
        public float adsScale;
        public int checkPosition;
        public bool measuredPractice;
        // These measurements describe different sessions. A recheck can itself
        // be the start of a new practice prescription.
        // Trial allocation belongs to the opening, including a missed follow-up.
        public int doseSeries, doseArmSec, planDoseChangeSec, responseDoseChangeSec, doseTrialNumber, doseCoreBlocks;
        public float doseBaseSeconds;
        public bool planVerified, planOverload, responseVerified, responseOverload;
        public bool restModified;
        // Independent of the 22-72 h learning, tier and dose protocol.
        // A zero version has no verified visit metadata, including older saves.
        public int transferVersion;
        public int spacingVersion, spacingMinutes;
        public long spacingEndTicks;
        public float spacingClosing, spacingWarmupSec;
        public ChallengeTier planTier, responseTier;
        public float planSeconds, responseSeconds, gainPerMinute;
        public float openingGapHours;
        public float exposureSeconds;
        public float priorOpening, priorEnd;
        public float recoveryMs, preAimDeg;
        public int recoveries, falseStarts;
        public int trainingMinutes;
        public float fittsThroughput;
        public float meanAngularErrorDeg;
        public float reversalLagMs;
        public float reactionMs;
        public float overshootRate;
        public float accuracy;
    }

    [Serializable]
    public class BlockSpec
    {
        public bool individualStudy;
        public StudyArm studyArm;
        public int blockIndex;
        public int totalBlocks;
        public SkillId skillId;
        public GameAxis gameAxis;
        public BlockRole role;
        public ExerciseMode mode;
        public float durationSec;
        public float initialDifficulty;
        public DifficultyVector initialDiffVec = new DifficultyVector();
        public float sensMultiplier = 1.0f;
        public bool isStandardizedProbe = false;
        public bool isBlindTest = false;
        public int deterministicSeed = 0;
        public float deadlineMs;
        public ChallengeTier challengeTier = ChallengeTier.AtLevel;
        public int doseChangeSec;
        public DoseReason doseReason;
        public long spacingSignalTicks;
        // Only the opening test carries the planned trial, its duration stays fixed.
        public int doseSeries, doseArmSec;
        public float doseBaseSeconds;
        public int doseTrialNumber;
        public string focusReasonPt = "";
        public BotPatternParams botParams = new BotPatternParams();
    }

    [Serializable]
    public class BlockResult
    {
        [NonSerialized] internal bool placementSessionEligible;
        public bool individualStudy;
        public StudyArm studyArm;
        public int liveChanges;
        public int blockIndex;
        public SkillId skillId;
        public GameAxis gameAxis;
        public BlockRole role;
        public float durationSec;
        public float startDifficulty;
        public DifficultyVector startDiffVec;
        public float endDifficulty;
        public DifficultyVector endDiffVec = new DifficultyVector();
        public float persistentDifficulty;
        public DifficultyVector persistentDiffVec;
        public bool studyRecalibrationApplied;
        public float fatigueIndex = 0f;
        public float sensMultiplier = 1.0f;
        public bool completedFull = true;
        public bool variedSession, settingsChanged, focusLostInterrupted;
        public int sessionIndex, trainingMinutes;
        public float sensitivity, fov, deadlineMs;
        public ChallengeTier challengeTier = ChallengeTier.AtLevel;
        public int doseChangeSec;
        public DoseReason doseReason;
        public long spacingSignalTicks;
        // Only the opening test carries the planned trial, its duration stays fixed.
        public int doseSeries, doseArmSec;
        public float doseBaseSeconds;
        public int doseTrialNumber;
        public int seed;
        public TransferReading transfer;
        public long timestampTicks;
        public KinematicSummary kinematics = new KinematicSummary();
        public string insightPt = "";
        public bool pausedDuringPractice, restBeforeModified;
        public RecoveryReading recovery;
        public RestRecord rest;
    }

    [Serializable]
    public class SessionPlan
    {
        public bool individualStudy;
        public SkillId studyTarget;
        public int transferSerial;
        public int sessionIndex;
        public long createdTicks;
        public float readinessMultiplier = 1.0f;
        public string sessionRationalePt = "";
        public List<BlockSpec> blocks = new List<BlockSpec>();
    }

    public enum DisplayModeSetting
    {
        FullScreenWindow = 0,
        ExclusiveFullScreen = 1,
        Windowed = 2
    }

    [Serializable]
    public class GraphicsConditionRecord
    {
        public bool captured;
        public DisplayModeSetting effectiveMode;
        public int effectiveWidth;
        public int effectiveHeight;
        public int effectiveRefreshNum;
        public int effectiveRefreshDen;
        public float effectiveRefreshHz;
        public bool refreshRateUncertain;
        public bool vsyncEnabled;
        public int targetFps;
        public bool cliDisplayOverride;
        public bool displayConfigured;
        public int graphicsConfigChangesDuringSession;
        // Informational recent rolling-window telemetry (up to 240 frames from HardwareTelemetryTracker),
        // not a full-session average and never used to invalidate sessions or studies.
        public float avgFpsObserved;
        public float onePercentLowFpsObserved;
    }

    [Serializable]
    public class SessionRecord
    {
        public bool individualStudy;
        public int studyVisit;
        public int sessionIndex;
        public long startTicks;
        public long endTicks;
        public float readinessMultiplier = 1.0f;
        public float owSensitivityUsed = 1.6f;
        public bool sensVariabilityEnabled = true;
        public TrainingFocus trainingFocus;
        public bool finishedPlan;
        public float totalActiveSeconds = 0f;
        public string debriefSummaryPt = "";
        public GraphicsConditionRecord graphics = new GraphicsConditionRecord();
        public List<BlockResult> blockResults = new List<BlockResult>();
    }

    [Serializable]
    public class UserSettings
    {
        public float owSensitivity = 1.6f;
        public float fovHorizontal = 103f;
        public float adsSensScale = 1.0f;
        public bool allowSensVariability = false;
        public bool fixedPracticeTime;
        public bool fixedRestTimes;
        public bool disableSpacingPriority;
        public int doseFocusSkill; // 0 keeps the ordinary rotation, otherwise SkillId + 1
        public TrainingFocus trainingFocus = TrainingFocus.Mixed;
        public float masterVolume = 0.65f;
        public string crosshairName = "lmbSmolPlus";
        public float crosshairScale = 0.45f;
        public string crosshairColorHex = "#00FFF0";
        public int sessionDurationMinutes = 30;
        public bool useCustomDuration = false;
        public int customDurationMinutes = 30;
        public int targetFps = 330;
        public string hitSoundName = "";
        public string killSoundName = "";
        public string spawnSoundName = "";
        public string botModelName = "";
        public float effectiveDpi = 800f;
        public bool dpiCalibrated = false;
        public bool showShotTracers = true;
        public bool displayConfigured = false;
        public DisplayModeSetting displayMode = DisplayModeSetting.FullScreenWindow;
        public int displayWidth = 0;
        public int displayHeight = 0;
        public int displayRefreshNum = 0;
        public int displayRefreshDen = 0;
        public bool vsyncEnabled = false;
    }

    [Serializable]
    public class KovaaksImportSummary
    {
        public bool attempted = false;
        public bool succeeded = false;
        public int filesParsed = 0;
        public int scenariosMapped = 0;
        public float detectedOwSens = 1.6f;
        public string detectedTierLabel = "";
        public string summaryPt = "";
    }

    [Serializable]
    public class UserProfile
    {
        public List<IndividualRun> individualRuns = new List<IndividualRun>();
        public int version = 4;
        public int sessionsStarted;
        public int transferSerial;
        public List<TransferVisit> transferVisits = new List<TransferVisit>();
        public int totalSessionsCompleted = 0;
        public long createdTicks = 0;
        public long lastSessionTicks = 0;
        public float baselineReactionMs = 235f;
        public float baselineThroughput = 3.2f;
        public UserSettings settings = new UserSettings();
        public KovaaksImportSummary kovaaksImport = new KovaaksImportSummary();
        public List<SkillState> skills = new List<SkillState>();
        public List<RetentionProbeRecord> retentionProbes = new List<RetentionProbeRecord>();
        public List<FlickTraceRecord> recentFlickTraces = new List<FlickTraceRecord>();
        public List<ExternalMatchRecord> matchLogs = new List<ExternalMatchRecord>();
        public List<CheckInRecord> checkIns = new List<CheckInRecord>();
        public List<DailyPerfRecord> dailyPerformance = new List<DailyPerfRecord>();
        public List<GainSampleRecord> gainSamples = new List<GainSampleRecord>();

        public SkillState GetSkill(SkillId id)
        {
            for (int i = 0; i < skills.Count; i++)
            {
                if (skills[i].skillId == id)
                    return skills[i];
            }
            var created = new SkillState(id);
            skills.Add(created);
            return created;
        }
    }

    [Serializable]
    public class HonestProgressReport
    {
        public int delayedCount;
        public int retentionProbeCount;
        public int sessionsCompleted;
        public string confidenceLabelPt;
        public string summaryPt;
        public float throughputDeltaPct;
        public float errorDeltaPct;
        public float reversalLagDeltaPct;
        public float reactionDeltaPct;
        public List<string> topBottlenecksPt = new List<string>();
        public List<string> strongestSkillsPt = new List<string>();
    }
}
