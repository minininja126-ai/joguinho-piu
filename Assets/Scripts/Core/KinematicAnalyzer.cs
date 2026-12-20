using System;
using System.Collections.Generic;

namespace Kinesis.Core
{
    public struct FrameSample
    {
        public float time;
        public float yawDeg;
        public float pitchDeg;
        public float angularErrorDeg;
        public float targetYawDeg;
        public float targetPitchDeg;
        public float targetRadiusDeg;
        public int targetVelSign;
        public float playerHorizSpeed;
        public bool isOnTarget;
        public bool isFiring;
        public bool hidden, movementInvalid, preEngage;
        public float lateralSpeed;
    }

    public class KinematicAnalyzer
    {
        private struct ShotEvent
        {
            public float time;
            public bool hit;
            public float playerHorizSpeed;
            public float angularErrorDeg;
            public bool recoilViolation;
            public float projectileLeadErrorDeg, predictedRadiusDeg;
            public bool missingZoom, missingStop;
            public bool hasProjectileLead, head, bodyError, invalid, timeout, premature;
            public float errorX, errorY, stopThreshold;
        }

        private struct ReversalEvent
        {
            public float time;
            public int newSign;
        }

        private readonly List<FrameSample> _samples = new List<FrameSample>(4096);
        private readonly List<RawMouseSample> _rawSamples = new List<RawMouseSample>(16384);
        // A new trial starts at the next event index, even if its timestamp equals the last hit.
        private readonly List<int> _trialStarts = new List<int>();
        private readonly List<int> _trialSampleStarts = new List<int>();
        private readonly List<float> _returns = new List<float>();
        private readonly List<float> _targetSpawnTimes = new List<float>(256);
        private readonly List<float> _targetSpawnDistDeg = new List<float>(256);
        private readonly List<float> _targetSpawnWidthDeg = new List<float>(256);
        private readonly List<ShotEvent> _shots = new List<ShotEvent>(512);
        private readonly List<ReversalEvent> _reversals = new List<ReversalEvent>(512);
        private readonly List<float> _killTimes = new List<float>(256);

        private SkillId _skillId;
        private float _requiredStopSpeed = 0.45f;

        public void BeginBlock(SkillId skillId, float requiredStopSpeed = 0.45f)
        {
            _skillId = skillId;
            _requiredStopSpeed = requiredStopSpeed;
            _samples.Clear();
            _rawSamples.Clear();
            _trialStarts.Clear();
            _trialSampleStarts.Clear();
            _returns.Clear();
            _targetSpawnTimes.Clear();
            _targetSpawnDistDeg.Clear();
            _targetSpawnWidthDeg.Clear();
            _shots.Clear();
            _reversals.Clear();
            _killTimes.Clear();
        }

        public void RecordSample(FrameSample s)
        {
            _samples.Add(s);
        }

        public void RecordRawMouseSamples(List<RawMouseSample> samples)
        {
            if (samples == null || samples.Count == 0) return;
            for (int i = 0; i < samples.Count; i++)
                _rawSamples.Add(samples[i]);
        }

        public void RecordTargetSpawn(float time, float angularDistDeg, float targetWidthDeg, FrameSample? newTarget = null)
        {
            // A replacement may be drawn on the same frame as the old click. Its
            // zero-duration sample has its own geometry and never adds elapsed time.
            _trialSampleStarts.Add(newTarget.HasValue ? _samples.Count : -1);
            if (newTarget.HasValue) _samples.Add(newTarget.Value);
            _trialStarts.Add(_shots.Count);
            _targetSpawnTimes.Add(time);
            _targetSpawnDistDeg.Add(Math.Max(0f, angularDistDeg));
            _targetSpawnWidthDeg.Add(Math.Max(0.2f, targetWidthDeg));
        }

        public void RecordTargetReversal(float time, int newSign)
        {
            _reversals.Add(new ReversalEvent { time = time, newSign = newSign });
        }

        public void RecordReturn(float time) => _returns.Add(time);

        public void RecordShot(float time, bool hit, float playerHorizSpeed, float angularErrorDeg,
            bool head = false, bool bodyError = false, bool invalid = false, bool timeout = false,
            bool premature = false, float errorX = 0, float errorY = 0, bool recoilViolation = false, float stopThreshold = 0,
            bool missingZoom = false, bool missingStop = false)
        {
            _shots.Add(new ShotEvent { time = time, hit = hit, playerHorizSpeed = playerHorizSpeed,
                missingZoom = missingZoom, missingStop = missingStop,
                angularErrorDeg = angularErrorDeg, head = head, bodyError = bodyError, invalid = invalid,
                timeout = timeout, premature = premature, errorX = errorX, errorY = errorY, recoilViolation = recoilViolation,
                stopThreshold = stopThreshold > 0 ? stopThreshold : _requiredStopSpeed });
        }

        public void RecordBurstShot(float time, bool hit, float playerHorizSpeed, float angularErrorDeg, bool recoilViolation)
        {
            RecordShot(time, hit, playerHorizSpeed, angularErrorDeg, recoilViolation: recoilViolation);
        }

        public void RecordProjectileShot(float time, bool hit, float leadErrorDeg, float predictedRadiusDeg = 0)
        {
            // Impacts and timeouts can arrive out of order. Keep launch times sorted for recovery.
            int index = _shots.Count;
            while (index > 0 && _shots[index - 1].time > time) index--;
            _shots.Insert(index, new ShotEvent
            {
                time = time,
                hit = hit,
                playerHorizSpeed = 0f,
                angularErrorDeg = leadErrorDeg,
                recoilViolation = false,
                projectileLeadErrorDeg = leadErrorDeg, predictedRadiusDeg = predictedRadiusDeg,
                hasProjectileLead = true
            });
        }

        public void RecordKill(float time)
        {
            _killTimes.Add(time);
        }

        public KinematicSummary Analyze() => AnalyzeSince(0f);

        // Only at block end. Reuse the existing event definitions and one scratch
        // buffer. Disjoint windows [from,to) give every event exactly one owner.
        private KinematicAnalyzer quarter;

        public RecoveryReading AnalyzeRecovery(float duration)
        {
            if (duration < 60 || _samples.Count < 40 || SkillExecution.Label(_skillId).Length == 0)
                return new RecoveryReading();
            if (quarter == null) quarter = new KinematicAnalyzer();
            var q = new KinematicSummary[4];
            int frame = 0, shot = 0, raw = 0;
            for (int i=0; i<4; i++)
            {
                float from = i * duration / 4, to = (i+1) * duration / 4;
                bool In(float time) => time >= from && (time < to || (i == 3 && time <= to + 0.001f));
                quarter.BeginBlock(_skillId,_requiredStopSpeed);
                int frameOffset = frame, shotOffset = shot;
                while (frame < _samples.Count && In(_samples[frame].time)) quarter._samples.Add(_samples[frame++]);
                while (shot < _shots.Count && In(_shots[shot].time)) quarter._shots.Add(_shots[shot++]);
                if (_skillId == SkillId.VAL_FLICK_CONFIRM)
                {
                    while (raw < _rawSamples.Count && _rawSamples[raw].timestampSec < to)
                    {
                        if (_rawSamples[raw].timestampSec >= from) quarter._rawSamples.Add(_rawSamples[raw]);
                        raw++;
                    }
                }
                foreach (var r in _reversals) if (In(r.time)) quarter._reversals.Add(r);
                foreach (float t in _killTimes) if (In(t)) quarter._killTimes.Add(t);
                for (int t=0; t<_targetSpawnTimes.Count; t++)
                {
                    if (!In(_targetSpawnTimes[t])) continue;
                    quarter._targetSpawnTimes.Add(_targetSpawnTimes[t]);
                    quarter._targetSpawnDistDeg.Add(_targetSpawnDistDeg[t]);
                    quarter._targetSpawnWidthDeg.Add(_targetSpawnWidthDeg[t]);
                    quarter._trialStarts.Add(Math.Max(0,Math.Min(shot,_trialStarts[t])-shotOffset));
                    int j = _trialSampleStarts[t];
                    quarter._trialSampleStarts.Add(j >= frameOffset && j < frame ? j-frameOffset : -1);
                }
                q[i] = quarter.AnalyzeSince(from,true);
                if (!q[i].qualified) return new RecoveryReading();
            }
            return RecoveryCheck.Evaluate(_skillId,duration,q);
        }

        public KinematicSummary AnalyzeSince(float minTimeSec) => AnalyzeSince(minTimeSec,false);

        public KinematicSummary AnalyzeProjectileWindow(float from, float until) =>
            AnalyzeSince(from, false, until);

        private KinematicSummary AnalyzeSince(float minTimeSec, bool recoveryOnly, float shotEnd = float.PositiveInfinity)
        {
            int sampleStart = _samples.Count > 0 && minTimeSec > 0.001f ? LowerBoundSample(minTimeSec) : 0;
            int sampleLen = _samples.Count - sampleStart;

            var summary = new KinematicSummary
            {
                sampleCount = sampleLen
            };

            if (sampleLen < 4)
                return summary;

            int kills = 0;
            for (int i = 0; i < _killTimes.Count; i++)
                if (_killTimes[i] >= minTimeSec) kills++;
            summary.kills = kills;

            SkillMetadata meta = SkillCatalog.GetMeta(_skillId);
            int shotCount = 0;
            int hitShots = 0;
            int movingShots = 0;
            int recoilViolations = 0;
            float leadErrSum = 0f;
            int leadErrCount = 0;

            for (int i = 0; i < _shots.Count; i++)
            {
                if (_shots[i].time >= shotEnd) break;
                if (_shots[i].time < minTimeSec) continue;
                var shot = _shots[i];
                if (shot.timeout) { summary.timeouts++; continue; }
                if (shot.invalid) summary.invalidActions++;
                if (shot.missingZoom) summary.missingZoomShots++;
                if (shot.missingStop) summary.missingStopShots++;
                if (shot.hasProjectileLead && shot.predictedRadiusDeg>0)
                {
                    summary.leadEvaluated++;
                    if (shot.projectileLeadErrorDeg > shot.predictedRadiusDeg) summary.leadOutside++;
                }
                if (shot.premature) summary.falseStarts++;
                if (shot.head && shot.hit) summary.headHits++;
                if (shot.bodyError) summary.bodyErrors++;
                shotCount++;
                if (_shots[i].hit) hitShots++;
                if (Math.Abs(shot.playerHorizSpeed) > (shot.stopThreshold > 0 ? shot.stopThreshold : _requiredStopSpeed)) movingShots++;
                if (_shots[i].recoilViolation) recoilViolations++;
                if (_shots[i].hasProjectileLead)
                {
                    leadErrSum += _shots[i].projectileLeadErrorDeg;
                    leadErrCount++;
                }
            }
            summary.shots = shotCount;
            summary.hits = hitShots;
            summary.movingShotRate = shotCount > 0 ? (float)movingShots / shotCount : 0f;
            summary.recoilViolationRate = shotCount > 0 ? (float)recoilViolations / shotCount : 0f;
            summary.projectileLeadErrorDeg = leadErrCount > 0 ? leadErrSum / leadErrCount : 0f;

            float span = Math.Max(0.001f, _samples[_samples.Count - 1].time - minTimeSec);
            if (_skillId==SkillId.SHARED_SWITCH_BURST)
            {
                // A kill shot cannot be the next damaging contact. Include the
                // unfinished last transition up to the end of the visible sample.
                int j=0;
                float end=_samples[_samples.Count-1].time;
                foreach (float kill in _killTimes)
                {
                    if (kill<minTimeSec || kill>end) continue;
                    while (j<_shots.Count && (_shots[j].time<=kill || !_shots[j].hit)) j++;
                    float next=j<_shots.Count ? Math.Min(end,_shots[j].time) : end;
                    summary.switchWaitSeconds+=next-kill;
                }
            }
            double errorSum = 0;
            bool sawPreEngage = false;
            float firstEngagedTime = -1f;
            float curStreakSec = 0f;
            float maxStreakSec = 0f;
            for (int i = sampleStart; i < _samples.Count; i++)
            {
                FrameSample f = _samples[i];
                float dt = Math.Min(0.05f, Math.Max(0, f.time - Math.Max(minTimeSec, i == 0 ? 0 : _samples[i - 1].time)));
                if (Math.Abs(f.lateralSpeed) > 0.35f) summary.movingSeconds += dt;
                if (f.preEngage)
                {
                    sawPreEngage = true;
                    curStreakSec = 0f;
                    continue;
                }
                if (sawPreEngage && firstEngagedTime < 0f)
                    firstEngagedTime = f.time;
                if (f.hidden)
                {
                    curStreakSec = 0f;
                    continue;
                }
                summary.eligibleSeconds += dt;
                if (_skillId==SkillId.OW_VERTICAL_AERIAL && f.targetRadiusDeg>0)
                {
                    summary.verticalSeconds+=dt;
                    if (Math.Abs(f.pitchDeg-f.targetPitchDeg)>f.targetRadiusDeg)
                        summary.verticalOutsideSeconds+=dt;
                }
                if (_skillId==SkillId.OW_DODGE_DUEL && Math.Abs(f.lateralSpeed)>0.35f)
                {
                    summary.dodgeSeconds+=dt;
                    if (!f.isOnTarget || f.movementInvalid) summary.dodgeMissSeconds+=dt;
                }
                if (f.isFiring) summary.firingSeconds += dt;
                if (f.isOnTarget && !f.movementInvalid)
                {
                    summary.onTargetSeconds += dt;
                    curStreakSec += dt;
                    if (curStreakSec > maxStreakSec) maxStreakSec = curStreakSec;
                }
                else
                {
                    curStreakSec = 0f;
                }
                errorSum += f.angularErrorDeg * dt;
            }
            summary.longestUnbrokenContactSec = maxStreakSec;
            if (sawPreEngage && firstEngagedTime >= 0f)
                summary.initialAcquireMs = Math.Max(0f, (firstEngagedTime - _samples[sampleStart].time) * 1000f);
            if (summary.eligibleSeconds > 0)
            {
                summary.timeOnTarget = summary.onTargetSeconds / summary.eligibleSeconds;
                summary.meanAngularErrorDeg = (float)(errorSum / summary.eligibleSeconds);
            }
            summary.hitsPerSec = hitShots / span;

            if (meta.UsesContinuousBeam && meta.Mode != ExerciseMode.TargetSwitch)
            {
                summary.accuracy = summary.timeOnTarget;
                if (!recoveryOnly) AnalyzeContinuousTracking(summary, minTimeSec, sampleStart);
                else if (_skillId == SkillId.OW_REACTIVE_STRAFE) AnalyzeSituationalTracking(summary,minTimeSec,sampleStart);
                else if (_skillId == SkillId.OW_SMOOTH_CONTROL) AnalyzeTrackingDspAndPrecision(summary,minTimeSec,sampleStart);
                else if (_skillId == SkillId.OW_DODGE_DUEL)
                {
                    int previous = 0;
                    foreach (var f in _samples)
                    {
                        if (Math.Abs(f.lateralSpeed) <= 0.35f) continue;
                        int sign = Math.Sign(f.lateralSpeed);
                        if (previous != 0 && previous != sign) summary.movementChanges++;
                        previous = sign;
                    }
                }
                summary.rawScore = summary.timeOnTarget * 1000f;
            }
            else
            {
                summary.accuracy = shotCount > 0 ? (float)hitShots / shotCount : 0f;
                if (_skillId != SkillId.SHARED_SWITCH_BURST && _skillId != SkillId.OW_PROJECTILE_LEAD)
                {
                    if (!recoveryOnly) AnalyzeDiscreteAiming(summary, minTimeSec);
                    else
                    {
                        for (int t=0; t<_trialStarts.Count; t++)
                        {
                            int first = _trialStarts[t];
                            int limit = t+1 < _trialStarts.Count ? _trialStarts[t+1] : _shots.Count;
                            if (first >= limit) continue;
                            summary.firstClicks++;
                            if (_shots[first].hit) summary.firstHits++;
                        }
                        if (_skillId == SkillId.VAL_FLICK_CONFIRM) AnalyzeFlickDspAndSpatial(summary,minTimeSec);
                    }
                }
                summary.rawScore = summary.kills * 100f + summary.accuracy * 200f;
            }

            summary.successRate = SkillCatalog.IsTrack(_skillId) ? summary.timeOnTarget :
                (float)hitShots / Math.Max(1, shotCount + summary.timeouts);
            if (summary.firstClicks > 0)
                summary.firstAccuracy = (float)summary.firstHits / summary.firstClicks;

            if (SkillCatalog.IsTrack(_skillId))
            {
                var recoveries = new List<float>();
                foreach (float t in _returns)
                {
                    if (t < minTimeSec || t + 1f > _samples[_samples.Count-1].time) continue;
                    float elapsed = 1f;
                    for (int i = LowerBoundSample(t); i < _samples.Count && _samples[i].time < t+1f; i++)
                    {
                        if (_samples[i].hidden)
                        {
                            if (_samples[i].time <= t + 0.0001f) continue;
                            break;
                        }
                        if (_samples[i].isOnTarget) { elapsed = Math.Max(0, _samples[i].time - t); break; }
                    }
                    recoveries.Add(elapsed * 1000f);
                }
                summary.recoveries = recoveries.Count;
                summary.recoveryMs = Median(recoveries, 0);
            }
            summary.quality = QualityIssue(_skillId, summary, span);
            summary.qualified = summary.quality.Length == 0;
            return summary;
        }

        public static string QualityIssue(SkillId id, KinematicSummary k, float duration)
        {
            if (duration < 8 || k.sampleCount < 10) return "Bloco curto demais para avaliar";
            if (id == SkillId.OW_DODGE_DUEL && (k.movementChanges < 2 || k.movingSeconds < duration * 0.20f))
                return "Alterne A e D durante o acompanhamento";
            if (SkillCatalog.IsTrack(id) || id == SkillId.SHARED_SWITCH_BURST)
                return k.eligibleSeconds < 6 || k.shots < 20 || k.firingSeconds < k.eligibleSeconds * 0.50f ? "Segure o botão esquerdo durante o acompanhamento" : "";
            if (k.shots < 6) return "Poucas tentativas para avaliar";
            if (id == SkillId.VAL_ANGLE_PEEK && k.shots-k.invalidActions<4) return "Clique quando o alvo já estiver visível";
            if ((SkillCatalog.NeedsStop(id) || id == SkillId.SHARED_ADS_PRECISION) && k.shots - k.invalidActions < 4)
                return id == SkillId.SHARED_ADS_PRECISION ? "Use o zoom para validar as tentativas" : "Faltaram ciclos completos de deslocamento e parada";
            return "";
        }

        private void AnalyzeDiscreteAiming(KinematicSummary summary, float minTimeSec)
        {
            var reactionTimesMs = new List<float>();
            var ttdMsList = new List<float>();
            var microCorrMsList = new List<float>();
            var submovementsList = new List<float>();
            var pathEffList = new List<float>();
            var throughputs = new List<float>();
            var stopErrors = new List<float>();
            var jerkList = new List<float>();
            var initDirErrList = new List<float>();
            var allFlickTraces = new List<FlickTraceRecord>();

            int overshoots = 0;
            int undershoots = 0;
            int evaluatedFlicks = 0;

            var firstTimes = new List<float>();
            var responseTimes = new List<float>();
            var preAim = new List<float>();
            for (int t = 0; t < _targetSpawnTimes.Count; t++)
            {
                float startTime = _targetSpawnTimes[t];
                int first = _trialStarts[t];
                int limit = t + 1 < _trialStarts.Count ? _trialStarts[t + 1] : _shots.Count;
                if (first >= limit || startTime < minTimeSec) continue;
                ShotEvent opening = _shots[first];
                int startIdx = _trialSampleStarts[t] >= 0 ? _trialSampleStarts[t] : LowerBoundSample(startTime);
                int resolveIdx = LowerBoundSample(opening.time);
                var trial = new Attempt {
                    id = t + 1, visibleAt = startTime, distanceDeg = _targetSpawnDistDeg[t], widthDeg = _targetSpawnWidthDeg[t],
                    latencyMs = Math.Max(0, (float)Math.Round((opening.time - startTime) * 1000f, 2)), hit = opening.hit, head = opening.head,
                    errorDeg = opening.angularErrorDeg, errorX = opening.errorX, errorY = opening.errorY,
                    timeout = opening.timeout, bodyError = opening.bodyError, invalid = opening.invalid, premature = opening.premature
                };
                summary.attempts.Add(trial);
                summary.firstClicks++;
                if (opening.hit) summary.firstHits++;
                preAim.Add(trial.distanceDeg);
                if (!opening.timeout && !opening.premature) firstTimes.Add(trial.latencyMs);
                for (int j = first; j < limit; j++)
                {
                    if (!_shots[j].hit) continue;
                    ttdMsList.Add((_shots[j].time - startTime) * 1000f);
                    break;
                }
                if (opening.timeout || opening.invalid || resolveIdx - startIdx < 4) continue;
                for (int j = startIdx; j <= resolveIdx; j++)
                {
                    if (_samples[j].isOnTarget) { trial.entryMs = (_samples[j].time - startTime) * 1000f; break; }
                }
                float resolveTime = opening.time;
                float movementTime = Math.Max(0.08f, resolveTime - startTime);
                float distDeg = _targetSpawnDistDeg[t];
                float widthDeg = _targetSpawnWidthDeg[t];
                float idBits = (float)Math.Log(distDeg / Math.Max(0.2f, widthDeg) + 1.0, 2.0);
                if (opening.hit) throughputs.Add(idBits / movementTime);

                // Reconstruct high-resolution trajectory if _rawSamples covers this window, else use _samples
                BuildHighResCurve(startTime, resolveTime, startIdx, resolveIdx, out float[] times, out float[] yaws, out float[] pitches);
                int n = times.Length;
                if (n < 5) continue;

                float initialYaw = yaws[0];
                float initialPitch = pitches[0];
                float targetYaw = _samples[resolveIdx].targetYawDeg;
                float targetPitch = _samples[resolveIdx].targetPitchDeg;

                float straightYaw = DeltaAngleDeg(initialYaw, targetYaw);
                float straightPitch = targetPitch - initialPitch;
                float straightDist = (float)Math.Sqrt(straightYaw * straightYaw + straightPitch * straightPitch);

                // 5-point Savitzky-Golay velocity & jerk over uniform resampled 5ms (200Hz) curve
                ComputeSavitzkyGolayKinematics(times, yaws, pitches, out float[] sgSpeed, out float normJerk);
                if (normJerk > 0.1f && normJerk < 300f)
                    jerkList.Add(normJerk);

                float reactionTime = -1f;
                int reactionIdx = 0;
                float peakSpeed = 0f;
                int peakIdx = 0;
                float pathLen = 0f;

                for (int i = 1; i < n; i++)
                {
                    float dy = DeltaAngleDeg(yaws[i - 1], yaws[i]);
                    float dp = pitches[i] - pitches[i - 1];
                    pathLen += (float)Math.Sqrt(dy * dy + dp * dp);

                    float speed = sgSpeed[i];
                    if (reactionTime < 0f && speed > 15f)
                    {
                        float errNow = DistanceDeg(yaws[i], pitches[i], targetYaw, targetPitch);
                        float errStart = DistanceDeg(initialYaw, initialPitch, targetYaw, targetPitch);
                        if (errNow < errStart + 0.5f)
                        {
                            reactionTime = (times[i] - startTime) * 1000f;
                            reactionIdx = i;
                        }
                    }

                    if (speed >= peakSpeed - 1e-3f)
                    {
                        peakSpeed = speed;
                        peakIdx = i;
                    }
                }

                if (reactionTime > 20f && reactionTime < 1200f)
                {
                    reactionTimesMs.Add(reactionTime);
                    trial.onsetMs = reactionTime;
                    responseTimes.Add(trial.latencyMs - reactionTime);
                }

                // Initial ballistic planning direction error (first ~50ms after reaction onset)
                if (straightDist > 2.0f && reactionIdx > 0)
                {
                    float lookAheadTime = times[reactionIdx] + 0.05f;
                    int launchIdx = reactionIdx;
                    while (launchIdx + 1 < n && times[launchIdx] < lookAheadTime) launchIdx++;
                    float ly = DeltaAngleDeg(yaws[reactionIdx], yaws[launchIdx]);
                    float lp = pitches[launchIdx] - pitches[reactionIdx];
                    float lMag = (float)Math.Sqrt(ly * ly + lp * lp);
                    if (lMag > 0.5f)
                    {
                        float dot = (ly * straightYaw + lp * straightPitch) / (lMag * straightDist);
                        dot = Math.Max(-1f, Math.Min(1f, dot));
                        float angleErr = (float)(Math.Acos(dot) * (180.0 / Math.PI));
                        initDirErrList.Add(angleErr);
                    }
                }

                float pathEff = (pathLen > 0.2f && straightDist > 0.2f) ? Math.Min(1f, straightDist / pathLen) : 1f;
                if (pathLen > 0.2f && straightDist > 0.2f)
                    pathEffList.Add(pathEff);

                // Submovement decomposition after peak velocity: find first deceleration trough
                int troughIdx = peakIdx;
                int submovements = 1;
                bool inDecel = true;
                bool sawDecel = false;
                float prevSpeed = peakSpeed;

                for (int i = peakIdx + 1; i < n; i++)
                {
                    float speed = sgSpeed[i];
                    if (speed < peakSpeed * 0.5f)
                        sawDecel = true;

                    if (sawDecel && inDecel && speed > prevSpeed + 6f && speed > 8f)
                    {
                        if (troughIdx == peakIdx) troughIdx = i - 1;
                        submovements++;
                        inDecel = false;
                    }
                    else if (!inDecel && speed < prevSpeed - 4f)
                    {
                        inDecel = true;
                    }
                    prevSpeed = speed;
                }
                if (troughIdx == peakIdx) troughIdx = n - 1;

                submovementsList.Add(submovements);
                float microMs = Math.Max(0f, (resolveTime - times[troughIdx]) * 1000f);
                trial.firstStopMs = (times[troughIdx] - startTime) * 1000f;
                trial.correctionMs = microMs;
                microCorrMsList.Add(microMs);

                // Signed overshoot vs undershoot along initial -> target vector at primary stop (troughIdx)
                float signedErr = 0f;
                if (straightDist > 1.0f)
                {
                    float ux = straightYaw / straightDist;
                    float uy = straightPitch / straightDist;
                    float curYaw = DeltaAngleDeg(initialYaw, yaws[troughIdx]);
                    float curPitch = pitches[troughIdx] - initialPitch;
                    float proj = curYaw * ux + curPitch * uy;
                    signedErr = proj - straightDist; // >0 = overshoot, <0 = undershoot

                    evaluatedFlicks++;
                    stopErrors.Add(Math.Abs(signedErr));
                    float halfTarget = Math.Max(0.35f, widthDeg * 0.5f);
                    if (signedErr > halfTarget) overshoots++;
                    else if (signedErr < -halfTarget) undershoots++;

                    // Capture normalized trajectory for visual Flick Replay
                    allFlickTraces.Add(BuildNormalizedFlickTrace(
                        _skillId, yaws, pitches, initialYaw, initialPitch, straightYaw, straightPitch, straightDist,
                        troughIdx, signedErr, pathEff, widthDeg));
                }
            }

            summary.validFlicks = evaluatedFlicks;
            summary.reactionCount = reactionTimesMs.Count;
            summary.reactionMs = Median(reactionTimesMs, 0);
            summary.firstClickMs = Median(firstTimes, 0);
            summary.preAimDeg = Median(preAim, 0);
            summary.responseMs = Median(responseTimes, 0);
            summary.timeToFirstDamageMs = Median(ttdMsList, 0f);
            summary.microCorrectionMs = Median(microCorrMsList, 0f);
            summary.correctiveSubmovements = Mean(submovementsList, 0f);
            summary.pathEfficiency = Mean(pathEffList, 0f);
            summary.fittsThroughputBitsPerSec = Mean(throughputs, 0f);
            summary.primaryStopErrorDeg = Mean(stopErrors, 0f);
            summary.overshootRate = evaluatedFlicks > 0 ? (float)overshoots / evaluatedFlicks : 0f;
            summary.undershootRate = evaluatedFlicks > 0 ? (float)undershoots / evaluatedFlicks : 0f;
            summary.normalizedJerk = Mean(jerkList, 0f);
            summary.initialDirectionErrorDeg = Mean(initDirErrList, 0f);

            // Pick up to 6 representative traces (3 highest |overshoot| + 3 cleanest)
            if (allFlickTraces.Count > 0)
            {
                allFlickTraces.Sort((a, b) => Math.Abs(b.overshootDeg).CompareTo(Math.Abs(a.overshootDeg)));
                for (int i = 0; i < Math.Min(3, allFlickTraces.Count); i++)
                    summary.capturedFlicks.Add(allFlickTraces[i]);
                for (int i = allFlickTraces.Count - 1; i >= Math.Max(3, allFlickTraces.Count - 3); i--)
                    summary.capturedFlicks.Add(allFlickTraces[i]);
            }

            // 240 Hz Butterworth DSP submovement decomposition, ISO 9241-9 effective throughput,
            // measurement_mask stationary guard & 3x3 spatial region deficits (strictly observational)
            AnalyzeFlickDspAndSpatial(summary, minTimeSec);
        }

        private struct SpatialFlickObs
        {
            public bool offTarget;
            public float widthDeg;
            public float ux, uy, ampDeg, overshootFrac, durationSec;
            public int correctionsNc;
        }

        private struct IsoTrialObs
        {
            public float distDeg, widthDeg, alongErrDeg, mtSec;
        }

        private void AnalyzeFlickDspAndSpatial(KinematicSummary summary, float minTimeSec)
        {
            var gains = new List<float>();
            var ncList = new List<float>();
            var microAdjMsList = new List<float>();
            var dwellMsList = new List<float>();
            var etaList = new List<float>();
            var leftSigned = new List<float>();
            var rightSigned = new List<float>();
            var leftBadness = new List<float>();
            var rightBadness = new List<float>();
            var spatialObs = new List<SpatialFlickObs>();
            var isoBins = new Dictionary<int, List<IsoTrialObs>>();

            int stationaryCount = 0;
            int maskedCount = 0;
            int overCount = 0;
            int underCount = 0;
            int missCount = 0;
            int prematureMissCount = 0;
            int snapShotMissCount = 0;

            for (int t = 0; t < _targetSpawnTimes.Count; t++)
            {
                float startTime = _targetSpawnTimes[t];
                int first = _trialStarts[t];
                int limit = t + 1 < _trialStarts.Count ? _trialStarts[t + 1] : _shots.Count;
                if (first >= limit || startTime < minTimeSec) continue;

                ShotEvent opening = _shots[first];
                if (opening.timeout || opening.invalid) continue;

                int startIdx = _trialSampleStarts[t] >= 0 ? _trialSampleStarts[t] : LowerBoundSample(startTime);
                int maxSampleIdx = _samples.Count - 1;
                if (t + 1 < _targetSpawnTimes.Count)
                {
                    int nextStart = _trialSampleStarts[t + 1] >= 0 ? _trialSampleStarts[t + 1] : LowerBoundSample(_targetSpawnTimes[t + 1]);
                    if (nextStart > startIdx)
                        maxSampleIdx = Math.Min(maxSampleIdx, nextStart - 1);
                }
                int resolveIdx = Math.Min(LowerBoundSample(opening.time), maxSampleIdx);
                while (resolveIdx > startIdx && _samples[resolveIdx].time > opening.time + 1e-4f)
                    resolveIdx--;
                if (resolveIdx - startIdx < 4) continue;

                // measurement_mask: flick microstructure, overshoot, and spatial deficits require a stationary view frame.
                // If the player is actively strafing, mouse deltas mix strafe counter-compensation with flick overshoot.
                float maxPlayerSpeed = 0f;
                double sumPlayerSpeed = 0.0;
                int speedSamples = 0;
                for (int j = startIdx; j <= resolveIdx; j++)
                {
                    float spd = Math.Max(Math.Abs(_samples[j].playerHorizSpeed), Math.Abs(_samples[j].lateralSpeed));
                    if (spd > maxPlayerSpeed) maxPlayerSpeed = spd;
                    sumPlayerSpeed += spd;
                    speedSamples++;
                }
                float meanPlayerSpeed = speedSamples > 0 ? (float)(sumPlayerSpeed / speedSamples) : 0f;
                if (maxPlayerSpeed > 0.80f || meanPlayerSpeed > 0.35f)
                {
                    maskedCount++;
                    continue;
                }

                float resolveTime = opening.time;
                BuildHighResCurve(startTime, resolveTime, startIdx, resolveIdx, out float[] times, out float[] yaws, out float[] pitches);
                int n = times.Length;
                if (n < 5) continue;

                float dur = times[n - 1] - times[0];
                if (dur < 0.04f || dur > 3.0f) continue;

                float initialYaw = yaws[0];
                float initialPitch = pitches[0];
                float targetYaw = _samples[resolveIdx].targetYawDeg;
                float targetPitch = _samples[resolveIdx].targetPitchDeg;

                float straightYaw = DeltaAngleDeg(initialYaw, targetYaw);
                float straightPitch = targetPitch - initialPitch;
                float straightDist = (float)Math.Sqrt(straightYaw * straightYaw + straightPitch * straightPitch);
                if (straightDist < 1.5f) continue;

                float ux = straightYaw / straightDist;
                float uy = straightPitch / straightDist;
                float widthDeg = _targetSpawnWidthDeg[t];
                float targetRad = Math.Max(0.25f, widthDeg * 0.5f);

                // Uniform 240 Hz resampling + 5th-order zero-phase Butterworth 7 Hz low-pass for submovement segmentation only
                float[] unwrappedYaw = DspSignal.UnwrapAnglesDeg(yaws);
                int gN = Math.Min(768, Math.Max(10, (int)Math.Floor(dur * DspSignal.Fs) + 1));
                float[] gYaw = DspSignal.Resample(times, unwrappedYaw, times[0], gN);
                float[] gPitch = DspSignal.Resample(times, pitches, times[0], gN);

                float[] lpYaw = DspSignal.LowPassZeroPhase(gYaw, 7.0, order: 5);
                float[] lpPitch = DspSignal.LowPassZeroPhase(gPitch, 7.0, order: 5);
                float[] vx = DspSignal.Derivative(lpYaw);
                float[] vy = DspSignal.Derivative(lpPitch);

                var omega = new float[gN];
                var vAlong = new float[gN];
                for (int i = 0; i < gN; i++)
                {
                    omega[i] = (float)Math.Sqrt(vx[i] * vx[i] + vy[i] * vy[i]);
                    vAlong[i] = vx[i] * ux + vy[i] * uy;
                }

                // Meyer (1988) submovement segmentation: onset > 8 deg/s, stop < 4 deg/s (min 80 ms),
                // split overlapping submovements at clear speed valleys (< 0.5 * min neighbor peaks) or along-axis sign flips.
                var subStarts = new List<int>(8);
                var subEnds = new List<int>(8);
                bool active = false;
                int segStart = 0;
                int minSegSamples = 19; // ~80 ms at 240 Hz
                int minSplitSamples = 10; // ~42 ms at 240 Hz
                int segSign = 0;
                int reverseStreak = 0;

                for (int i = 0; i < gN; i++)
                {
                    if (!active)
                    {
                        if (omega[i] > 8f)
                        {
                            active = true;
                            segStart = i;
                            segSign = Math.Abs(vAlong[i]) > 2f ? Math.Sign(vAlong[i]) : 1;
                            reverseStreak = 0;
                        }
                        continue;
                    }

                    int segAge = i - segStart;
                    if (segSign == 0 && Math.Abs(vAlong[i]) > 4f)
                        segSign = Math.Sign(vAlong[i]);

                    // Natural stop
                    if (omega[i] < 4f && segAge >= minSegSamples)
                    {
                        subStarts.Add(segStart);
                        subEnds.Add(i);
                        active = false;
                        reverseStreak = 0;
                        continue;
                    }

                    // Overlapping submovement split: along-axis direction reversal sustained >= 3 samples (12.5 ms)
                    if (segAge >= minSplitSamples && segSign != 0 && vAlong[i] * segSign < -4f)
                    {
                        reverseStreak++;
                        if (reverseStreak >= 3)
                        {
                            int splitAt = Math.Max(segStart + 1, i - 2);
                            subStarts.Add(segStart);
                            subEnds.Add(splitAt);
                            segStart = splitAt;
                            segSign = Math.Sign(vAlong[i]);
                            reverseStreak = 0;
                            continue;
                        }
                    }
                    else
                    {
                        reverseStreak = 0;
                    }

                    // Overlapping submovement split: local speed minimum < 0.5 * min(leftPeak, rightPeak)
                    if (segAge >= minSplitSamples && i >= 1 && i < gN - 1 &&
                        omega[i] <= omega[i - 1] && omega[i] < omega[i + 1])
                    {
                        float leftPeak = 0f;
                        for (int k = segStart; k <= i; k++)
                            if (omega[k] > leftPeak) leftPeak = omega[k];

                        float rightPeak = 0f;
                        for (int k = i + 1; k < gN; k++)
                        {
                            if (omega[k] > rightPeak) rightPeak = omega[k];
                            else if (rightPeak >= 8f && omega[k] < rightPeak * 0.7f) break;
                            if (omega[k] < 4f && k - i >= minSplitSamples) break;
                        }

                        if (leftPeak >= 8f && rightPeak >= 8f && omega[i] < 0.5f * Math.Min(leftPeak, rightPeak))
                        {
                            subStarts.Add(segStart);
                            subEnds.Add(i);
                            segStart = i;
                            segSign = Math.Abs(vAlong[i + 1]) > 2f ? Math.Sign(vAlong[i + 1]) : segSign;
                            reverseStreak = 0;
                        }
                    }
                }
                if (active && gN - 1 - segStart >= minSplitSamples)
                {
                    subStarts.Add(segStart);
                    subEnds.Add(gN - 1);
                }

                if (subStarts.Count == 0) continue;

                // Primary submovement P: first submovement covering >= 0.30 * A along flick axis (fallback: largest >= 0.15 * A)
                int pIdx = -1;
                int bestIdx = -1;
                float bestDisp = float.NegativeInfinity;
                for (int s = 0; s < subStarts.Count; s++)
                {
                    float disp = (gYaw[subEnds[s]] - gYaw[subStarts[s]]) * ux + (gPitch[subEnds[s]] - gPitch[subStarts[s]]) * uy;
                    if (disp > bestDisp)
                    {
                        bestDisp = disp;
                        bestIdx = s;
                    }
                    if (pIdx < 0 && disp >= 0.30f * straightDist)
                        pIdx = s;
                }
                if (pIdx < 0)
                {
                    if (bestIdx >= 0 && bestDisp >= 0.15f * straightDist) pIdx = bestIdx;
                    else continue;
                }

                int pStart = subStarts[pIdx];
                int pEnd = subEnds[pIdx];
                stationaryCount++;

                // Unfiltered primary endpoint error along flick axis
                float projEndP = (gYaw[pEnd] - gYaw[0]) * ux + (gPitch[pEnd] - gPitch[0]) * uy;
                float signedPrimaryErr = projEndP - straightDist;
                float primaryGain = (straightDist + signedPrimaryErr) / straightDist;
                gains.Add(primaryGain);
                // Exclude first 6 transient warmup flicks per block from OLS gain regression
                if (stationaryCount > SensitivityScience.TransientFlicksToSkip)
                {
                    summary.gainSamples.Add(new GainSampleRecord
                    {
                        amplitudeDeg = straightDist,
                        primaryDispDeg = projEndP
                    });
                }

                if (signedPrimaryErr > targetRad) overCount++;
                else if (signedPrimaryErr < -targetRad) underCount++;

                int nc = Math.Max(0, subStarts.Count - 1 - pIdx);
                ncList.Add(nc);

                float tEndP = times[0] + pEnd * (float)DspSignal.Dt;
                float microAdjMs = Math.Max(0f, (resolveTime - tEndP) * 1000f);
                microAdjMsList.Add(microAdjMs);

                // Dwell time on target immediately preceding click
                if (_samples[resolveIdx].isOnTarget)
                {
                    int enterIdx = resolveIdx;
                    while (enterIdx > startIdx && _samples[enterIdx - 1].isOnTarget)
                        enterIdx--;
                    dwellMsList.Add(Math.Max(0f, (resolveTime - _samples[enterIdx].time) * 1000f));
                }

                // Raw mean speed over last 3 intervals before click (unfiltered, for premature click detection)
                float rawClickSpeed = 0f;
                int clickSteps = Math.Min(3, n - 1);
                if (clickSteps > 0)
                {
                    double spdSum = 0.0;
                    for (int k = n - clickSteps; k < n; k++)
                    {
                        float dtStep = Math.Max(0.0005f, times[k] - times[k - 1]);
                        float dyStep = unwrappedYaw[k] - unwrappedYaw[k - 1];
                        float dpStep = pitches[k] - pitches[k - 1];
                        spdSum += Math.Sqrt(dyStep * dyStep + dpStep * dpStep) / dtStep;
                    }
                    rawClickSpeed = (float)(spdSum / clickSteps);
                }

                float primaryPeak = 0f;
                for (int k = pStart; k <= pEnd; k++)
                    if (omega[k] > primaryPeak) primaryPeak = omega[k];

                if (!opening.hit)
                {
                    missCount++;
                    if (rawClickSpeed > Math.Max(30f, 0.25f * primaryPeak))
                        prematureMissCount++;
                    if (nc == 0 && (resolveTime - tEndP) < 0.080f && opening.angularErrorDeg > targetRad)
                        snapShotMissCount++;
                }

                // Path efficiency from primary onset to click
                double pathLen = 0.0;
                for (int k = pStart + 1; k < gN; k++)
                {
                    double dy = gYaw[k] - gYaw[k - 1];
                    double dp = gPitch[k] - gPitch[k - 1];
                    pathLen += Math.Sqrt(dy * dy + dp * dp);
                }
                if (pathLen > 0.2)
                    etaList.Add((float)Math.Min(1.0, straightDist / pathLen));

                // Final click endpoint error along flick axis -> ISO 9241-9 Effective Throughput (hits + misses!)
                // Uses exact unresampled final click sample to avoid 240 Hz grid endpoint truncation.
                float projClick = (unwrappedYaw[n - 1] - unwrappedYaw[0]) * ux + (pitches[n - 1] - pitches[0]) * uy;
                float finalAlongErr = projClick - straightDist;
                float mtSec = Math.Max(0.05f, resolveTime - startTime);

                int dBin = straightDist < 6f ? 0 : (straightDist < 14f ? 1 : (straightDist < 26f ? 2 : 3));
                int wBin = widthDeg < 1.0f ? 0 : (widthDeg < 2.0f ? 1 : 2);
                int binKey = dBin * 4 + wBin;
                if (!isoBins.TryGetValue(binKey, out var binList))
                {
                    binList = new List<IsoTrialObs>(16);
                    isoBins[binKey] = binList;
                }
                binList.Add(new IsoTrialObs { distDeg = straightDist, widthDeg = widthDeg, alongErrDeg = finalAlongErr, mtSec = mtSec });

                // Left vs right asymmetry & directional badness
                float overshootFrac = Math.Max(0f, signedPrimaryErr) / Math.Max(1f, straightDist);
                if (Math.Abs(straightYaw) >= 2.0f)
                {
                    float flickBad = overshootFrac + 0.15f * nc;
                    if (straightYaw > 0f)
                    {
                        rightSigned.Add(signedPrimaryErr);
                        rightBadness.Add(flickBad);
                    }
                    else
                    {
                        leftSigned.Add(signedPrimaryErr);
                        leftBadness.Add(flickBad);
                    }
                }

                spatialObs.Add(new SpatialFlickObs
                {
                    ux = ux,
                    uy = uy,
                    ampDeg = straightDist,
                    overshootFrac = overshootFrac,
                    offTarget = Math.Abs(signedPrimaryErr) > targetRad,
                    widthDeg = widthDeg,
                    durationSec = mtSec,
                    correctionsNc = nc
                });
            }

            summary.dspStationaryFlicks = stationaryCount;
            summary.flickMicrostructureMasked = maskedCount > 0 && stationaryCount == 0;

            if (stationaryCount == 0)
                return;

            summary.dspPrimaryGain = DspSignal.Mean(gains, 0f);
            int offTarget = overCount + underCount;
            summary.dspOvershootShare = offTarget > 0 ? (float)overCount / offTarget : 0f;
            summary.dspPrimaryErrorRate = (float)offTarget / stationaryCount;
            // Short, disjoint groups within this block. Require similar movement geometry
            // and enough observations before interpreting any change of execution.
            const int window = 20;
            if (spatialObs.Count >= window * SessionFatigueTracker.MinRunsForTrend)
            {
                float reference = 0;
                for (int start = 0; start + window <= spatialObs.Count; start += window)
                {
                    float cost = 0, geometry = 0;
                    for (int i = start; i < start + window; i++)
                    {
                        var obs = spatialObs[i];
                        cost += (obs.offTarget ? 1f : 0f) + SessionFatigueTracker.DurationWeight * obs.durationSec;
                        geometry += (float)Math.Log(1 + obs.ampDeg / Math.Max(0.2f, obs.widthDeg), 2);
                    }
                    if (start == 0) reference = geometry;
                    if (Math.Abs(geometry - reference) <= 0.12f * reference)
                        summary.comparableFlickCosts.Add(cost / window);
                }
            }
            summary.dspMeanCorrectionsNc = DspSignal.Mean(ncList, 0f);
            summary.dspMedianMicroAdjustMs = DspSignal.Median(microAdjMsList, 0f);
            summary.dspMedianDwellMs = DspSignal.Median(dwellMsList, 0f);
            summary.dspPrematureClickRate = missCount > 0 ? (float)prematureMissCount / missCount : 0f;
            summary.dspSnapShotMissRate = missCount > 0 ? (float)snapShotMissCount / missCount : 0f;
            summary.dspPathEfficiency = DspSignal.Mean(etaList, 0f);

            if (rightSigned.Count >= 4 && leftSigned.Count >= 4)
                summary.leftRightAsymmetryDeg = DspSignal.Mean(rightSigned, 0f) - DspSignal.Mean(leftSigned, 0f);

            if (leftBadness.Count >= 3 && rightBadness.Count >= 3)
            {
                summary.directionalBiasValid = true;
                float bL = DspSignal.Mean(leftBadness, 0f);
                float bR = DspSignal.Mean(rightBadness, 0f);
                float denom = bL + bR;
                if (denom > 1e-5f)
                {
                    float bias = (bL - bR) / denom; // >0 = left is weaker
                    summary.directionalBias = Math.Max(-1f, Math.Min(1f, bias));
                }
            }

            // ISO 9241-9 Effective Throughput: We = 4.133 * SD(endpointAlong) per (A, W) condition (min 5 trials per bin)
            var condThroughputs = new List<float>();
            foreach (var kv in isoBins)
            {
                var bin = kv.Value;
                if (bin.Count < 5) continue;

                var alongErrs = new List<float>(bin.Count);
                double sumA = 0.0, sumW = 0.0, sumMt = 0.0;
                for (int i = 0; i < bin.Count; i++)
                {
                    alongErrs.Add(bin[i].alongErrDeg);
                    sumA += bin[i].distDeg;
                    sumW += bin[i].widthDeg;
                    sumMt += bin[i].mtSec;
                }
                double meanA = sumA / bin.Count;
                double meanW = sumW / bin.Count;
                double meanMt = sumMt / bin.Count;
                if (meanMt <= 0.01) continue;

                float sd = DspSignal.StdDevSample(alongErrs);
                double we = Math.Max(meanW * 0.25, 4.133 * sd);
                double ide = Math.Log(meanA / we + 1.0, 2.0);
                condThroughputs.Add((float)(ide / meanMt));
            }
            summary.isoConditionCount = condThroughputs.Count;
            summary.isoThroughputBps = DspSignal.Mean(condThroughputs, 0f);

            // 3x3 Spatial Region Deficits (direction + amplitude ring relative to p90, z-scored across cells with >= 2 flicks)
            if (spatialObs.Count >= 6)
            {
                var durs = new List<float>(spatialObs.Count);
                var amps = new List<float>(spatialObs.Count);
                for (int i = 0; i < spatialObs.Count; i++)
                {
                    durs.Add(spatialObs[i].durationSec);
                    amps.Add(spatialObs[i].ampDeg);
                }
                float medDur = Math.Max(0.05f, DspSignal.Median(durs, 0.4f));
                float p90Amp = Math.Max(1.0f, DspSignal.Percentile(amps, 0.90f, 10f));

                summary.spatialAmplitudeP90 = p90Amp;
                var cellSum = new double[9];
                var cellCount = new int[9];
                for (int i = 0; i < spatialObs.Count; i++)
                {
                    SpatialFlickObs o = spatialObs[i];
                    int idx = SpatialAdaptiveDirector.MovementCell(o.ux*o.ampDeg,o.uy*o.ampDeg,p90Amp);
                    float slowness = Math.Max(0f, o.durationSec / medDur - 1.0f);
                    double deficit = o.overshootFrac + 0.15 * o.correctionsNc + 0.25 * slowness;
                    cellSum[idx] += deficit;
                    cellCount[idx]++;
                }

                var populatedMeans = new List<float>(9);
                var cellMean = new float[9];
                for (int i = 0; i < 9; i++)
                {
                    summary.spatialCellCounts[i] = cellCount[i];
                    if (cellCount[i] >= 2)
                    {
                        cellMean[i] = (float)(cellSum[i] / cellCount[i]);
                        populatedMeans.Add(cellMean[i]);
                    }
                }

                if (populatedMeans.Count >= 2)
                {
                    float grandMean = DspSignal.Mean(populatedMeans, 0f);
                    float grandSd = DspSignal.StdDevSample(populatedMeans);
                    if (grandSd > 1e-4f)
                    {
                        for (int i = 0; i < 9; i++)
                        {
                            if (cellCount[i] >= 2)
                                summary.spatialDeficitZ[i] = Math.Max(-3f, Math.Min(3f, (cellMean[i] - grandMean) / grandSd));
                        }
                    }
                }
            }
        }

        private void BuildHighResCurve(
            float startTime,
            float resolveTime,
            int startIdx,
            int resolveIdx,
            out float[] times,
            out float[] yaws,
            out float[] pitches)
        {
            // Check if _rawSamples covers this flick densely
            int lo = RawBoundary(_samples[startIdx].time);
            int rawStart = lo, rawEnd = lo - 1;
            while (rawEnd + 1 < _rawSamples.Count && _rawSamples[rawEnd + 1].timestampSec <= resolveTime) rawEnd++;

            if (rawEnd - rawStart >= 8 && Math.Abs(_rawSamples[rawEnd].timestampSec - resolveTime) < 0.050 &&
                _skillId != SkillId.SHARED_ADS_PRECISION && _skillId != SkillId.VAL_BURST_RECOIL)
            {
                int count = (rawEnd - rawStart) + 2;
                times = new float[count];
                yaws = new float[count];
                pitches = new float[count];

                times[0] = startTime;
                yaws[0] = _samples[startIdx].yawDeg;
                pitches[0] = _samples[startIdx].pitchDeg;

                float curY = yaws[0];
                float curP = pitches[0];
                for (int i = 0; i <= rawEnd - rawStart; i++)
                {
                    RawMouseSample rs = _rawSamples[rawStart + i];
                    curY += rs.deltaYawDeg;
                    curP = Math.Max(-89f, Math.Min(89f, curP + rs.deltaPitchDeg));
                    times[i + 1] = (float)rs.timestampSec;
                    yaws[i + 1] = curY;
                    pitches[i + 1] = curP;
                }
                return;
            }

            // Fallback to per-frame samples
            int len = (resolveIdx - startIdx) + 1;
            times = new float[len];
            yaws = new float[len];
            pitches = new float[len];
            for (int i = 0; i < len; i++)
            {
                FrameSample fs = _samples[startIdx + i];
                times[i] = fs.time;
                yaws[i] = fs.yawDeg;
                pitches[i] = fs.pitchDeg;
            }
        }

        private static void ComputeSavitzkyGolayKinematics(
            float[] times,
            float[] yaws,
            float[] pitches,
            out float[] speedsOut,
            out float normalizedJerkOut)
        {
            int n = times.Length;
            speedsOut = new float[n];
            normalizedJerkOut = 0f;
            if (n < 5) return;

            // Compute raw speeds first
            float[] rawVx = new float[n];
            float[] rawVy = new float[n];
            for (int i = 1; i < n; i++)
            {
                float dt = Math.Max(0.0005f, times[i] - times[i - 1]);
                rawVx[i] = DeltaAngleDeg(yaws[i - 1], yaws[i]) / dt;
                rawVy[i] = (pitches[i] - pitches[i - 1]) / dt;
            }
            rawVx[0] = rawVx[1];
            rawVy[0] = rawVy[1];

            // 5-point Savitzky-Golay smoothing on velocity [-3, 12, 17, 12, -3] / 35
            float[] smoothVx = new float[n];
            float[] smoothVy = new float[n];
            for (int i = 0; i < n; i++)
            {
                if (i >= 2 && i < n - 2)
                {
                    smoothVx[i] = (-3f * rawVx[i - 2] + 12f * rawVx[i - 1] + 17f * rawVx[i] + 12f * rawVx[i + 1] - 3f * rawVx[i + 2]) / 35f;
                    smoothVy[i] = (-3f * rawVy[i - 2] + 12f * rawVy[i - 1] + 17f * rawVy[i] + 12f * rawVy[i + 1] - 3f * rawVy[i + 2]) / 35f;
                }
                else
                {
                    smoothVx[i] = rawVx[i];
                    smoothVy[i] = rawVy[i];
                }
                speedsOut[i] = (float)Math.Sqrt(smoothVx[i] * smoothVx[i] + smoothVy[i] * smoothVy[i]);
            }

            // Resample onto uniform grid (5ms) to compute dimensionless normalized jerk cleanly
            float t0 = times[0];
            float t1 = times[n - 1];
            float dur = t1 - t0;
            if (dur < 0.04f) return;

            const float gridDt = 0.005f;
            int gN = Math.Min(256, Math.Max(7, (int)(dur / gridDt) + 1));
            float[] gSpeed = new float[gN];
            int cursor = 0;
            float pathLen = 0f;

            for (int g = 0; g < gN; g++)
            {
                float tg = t0 + g * (dur / (gN - 1));
                while (cursor + 1 < n && times[cursor + 1] < tg) cursor++;
                if (cursor + 1 < n)
                {
                    float span = Math.Max(0.0001f, times[cursor + 1] - times[cursor]);
                    float frac = Math.Max(0f, Math.Min(1f, (tg - times[cursor]) / span));
                    gSpeed[g] = speedsOut[cursor] + (speedsOut[cursor + 1] - speedsOut[cursor]) * frac;
                }
                else
                {
                    gSpeed[g] = speedsOut[n - 1];
                }
                if (g > 0) pathLen += gSpeed[g] * (dur / (gN - 1));
            }

            if (pathLen < 0.5f) return;

            // 5-point SG 2nd derivative of speed (= jerk!) -> [2, -1, -2, -1, 2] / (7 * dt^2)
            float uDt = dur / (gN - 1);
            double jerkSqIntegral = 0.0;
            for (int g = 2; g < gN - 2; g++)
            {
                float jerk = (2f * gSpeed[g - 2] - gSpeed[g - 1] - 2f * gSpeed[g] - gSpeed[g + 1] + 2f * gSpeed[g + 2]) / (7f * uDt * uDt);
                jerkSqIntegral += jerk * jerk * uDt;
            }
            double nj = Math.Sqrt(0.5 * jerkSqIntegral * Math.Pow(dur, 5.0) / (pathLen * pathLen));
            normalizedJerkOut = (float)Math.Min(300.0, nj);
        }

        private static FlickTraceRecord BuildNormalizedFlickTrace(
            SkillId skillId,
            float[] yaws,
            float[] pitches,
            float initialYaw,
            float initialPitch,
            float straightYaw,
            float straightPitch,
            float straightDist,
            int troughIdx,
            float overshootDeg,
            float pathEff,
            float widthDeg)
        {
            var rec = new FlickTraceRecord
            {
                skillId = skillId,
                timestampTicks = DateTime.UtcNow.Ticks,
                overshootDeg = overshootDeg,
                pathEfficiency = pathEff,
                targetRadiusNorm = Math.Max(0.03f, (widthDeg * 0.5f) / Math.Max(1f, straightDist))
            };

            float ux = straightYaw / straightDist;
            float uy = straightPitch / straightDist;
            float vx = -uy;
            float vy = ux;

            int n = yaws.Length;
            int outPoints = Math.Min(32, n);
            rec.stopPointIndex = Math.Max(0, Math.Min(outPoints - 1, (troughIdx * (outPoints - 1)) / Math.Max(1, n - 1)));

            for (int k = 0; k < outPoints; k++)
            {
                int idx = (k * (n - 1)) / Math.Max(1, outPoints - 1);
                float dx = DeltaAngleDeg(initialYaw, yaws[idx]);
                float dy = pitches[idx] - initialPitch;
                float normX = (dx * ux + dy * uy) / straightDist;
                float normY = (dx * vx + dy * vy) / straightDist;
                rec.xs.Add(normX);
                rec.ys.Add(normY);
            }
            return rec;
        }

        private int RawBoundary(float time)
        {
            int lo = 0, hi = _rawSamples.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (_rawSamples[mid].timestampSec <= time) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        private void AnalyzeContinuousTracking(KinematicSummary summary, float minTimeSec, int sampleStart)
        {
            // Build 1000Hz+ Savitzky-Golay velocity/acceleration series from _rawSamples when available
            int rawStart = RawBoundary(minTimeSec);
            int count = _rawSamples.Count - rawStart;
            var rawTimes = new List<float>(count);
            var rawYawVels = new List<float>(count);
            var rawTotalVels = new List<float>(count);
            for (int i = rawStart; i < _rawSamples.Count; i++)
            {
                double t = _rawSamples[i].timestampSec;
                double prevT = i > 0 ? _rawSamples[i - 1].timestampSec : (t - 0.002);
                float dt = (float)Math.Max(0.0005, t - prevT);
                float vy = _rawSamples[i].deltaYawDeg / dt;
                float vp = _rawSamples[i].deltaPitchDeg / dt;
                rawTimes.Add((float)t);
                rawYawVels.Add(vy);
                rawTotalVels.Add((float)Math.Sqrt(vy * vy + vp * vp));
            }

            bool useHighFreqRaw = rawTimes.Count >= 20;
            float[] hfSmoothYawVel = null;
            float[] hfSmoothTotalVel = null;
            if (useHighFreqRaw)
            {
                int rn = rawTimes.Count;
                hfSmoothYawVel = new float[rn];
                hfSmoothTotalVel = new float[rn];
                for (int i = 0; i < rn; i++)
                {
                    if (i >= 2 && i < rn - 2)
                    {
                        hfSmoothYawVel[i] = (-3f * rawYawVels[i - 2] + 12f * rawYawVels[i - 1] + 17f * rawYawVels[i] + 12f * rawYawVels[i + 1] - 3f * rawYawVels[i + 2]) / 35f;
                        hfSmoothTotalVel[i] = (-3f * rawTotalVels[i - 2] + 12f * rawTotalVels[i - 1] + 17f * rawTotalVels[i] + 12f * rawTotalVels[i + 1] - 3f * rawTotalVels[i + 2]) / 35f;
                    }
                    else
                    {
                        hfSmoothYawVel[i] = rawYawVels[i];
                        hfSmoothTotalVel[i] = rawTotalVels[i];
                    }
                }
            }

            // 1. Reversal lag and Prediction bias
            var lagsMs = new List<float>();
            int earlyReversals = 0;
            int evaluatedReversals = 0;

            for (int r = 0; r < _reversals.Count; r++)
            {
                float revTime = _reversals[r].time;
                if (revTime < minTimeSec) continue;
                int newSign = _reversals[r].newSign;
                if (newSign == 0) continue;

                int idx = LowerBoundSample(revTime);
                if (idx < sampleStart + 3 || idx >= _samples.Count - 4) continue;

                evaluatedReversals++;
                bool predictedEarly = false;

                if (useHighFreqRaw)
                {
                    int rIdx = LowerBoundFloat(rawTimes, revTime);
                    for (int k = rIdx - 1; k >= 1 && (revTime - rawTimes[k]) <= 0.09f; k--)
                    {
                        if (Math.Sign(hfSmoothYawVel[k]) == newSign && Math.Abs(hfSmoothYawVel[k]) > 6f)
                        {
                            predictedEarly = true;
                            break;
                        }
                    }

                    if (predictedEarly)
                    {
                        earlyReversals++;
                    }
                    else
                    {
                        float foundLag = -1f;
                        for (int k = rIdx + 1; k < rawTimes.Count && (rawTimes[k] - revTime) <= 0.55f; k++)
                        {
                            if (Math.Sign(hfSmoothYawVel[k]) == newSign && Math.Abs(hfSmoothYawVel[k]) > 4f)
                            {
                                foundLag = (rawTimes[k] - revTime) * 1000f;
                                break;
                            }
                        }
                        if (foundLag > 0f) lagsMs.Add(foundLag);
                    }
                }
                else
                {
                    for (int k = idx - 1; k >= sampleStart + 1 && (_samples[idx].time - _samples[k].time) <= 0.09f; k--)
                    {
                        float dt = Math.Max(0.0005f, _samples[k].time - _samples[k - 1].time);
                        float yawVel = DeltaAngleDeg(_samples[k - 1].yawDeg, _samples[k].yawDeg) / dt;
                        if (Math.Sign(yawVel) == newSign && Math.Abs(yawVel) > 6f)
                        {
                            predictedEarly = true;
                            break;
                        }
                    }

                    if (predictedEarly)
                    {
                        earlyReversals++;
                    }
                    else
                    {
                        float foundLag = -1f;
                        for (int k = idx + 1; k < _samples.Count && (_samples[k].time - revTime) <= 0.55f; k++)
                        {
                            float dt1 = Math.Max(0.0005f, _samples[k].time - _samples[k - 1].time);
                            float vel1 = DeltaAngleDeg(_samples[k - 1].yawDeg, _samples[k].yawDeg) / dt1;
                            if (Math.Sign(vel1) == newSign && Math.Abs(vel1) > 4f)
                            {
                                foundLag = (_samples[k].time - revTime) * 1000f;
                                break;
                            }
                        }
                        if (foundLag > 0f) lagsMs.Add(foundLag);
                    }
                }
            }

            summary.validReversals = evaluatedReversals;
            summary.earlyReversals = earlyReversals;
            summary.lagCount = lagsMs.Count;
            summary.reversalLagMs = Median(lagsMs, 0);
            summary.predictionBiasRate = evaluatedReversals > 0 ? (float)earlyReversals / evaluatedReversals : 0f;

            // 2. Smoothness jitter (Savitzky-Golay smoothed RMS acceleration while tracking)
            double accelSqSum = 0;
            int accelCount = 0;
            if (useHighFreqRaw)
            {
                int sIdx = sampleStart;
                for (int i = 2; i < rawTimes.Count - 2; i++)
                {
                    while (sIdx < _samples.Count-1 && _samples[sIdx].time < rawTimes[i]) sIdx++;
                    if (_samples[sIdx].hidden || !_samples[sIdx].isOnTarget) continue;
                    float dt = Math.Max(0.0008f, rawTimes[i + 1] - rawTimes[i - 1]) * 0.5f;
                    float acc = (hfSmoothTotalVel[i + 1] - hfSmoothTotalVel[i - 1]) / (2f * dt);
                    accelSqSum += acc * acc;
                    accelCount++;
                }
            }
            else
            {
                float prevVel = 0f;
                for (int i = sampleStart + 1; i < _samples.Count; i++)
                {
                    float dt = Math.Max(0.0005f, _samples[i].time - _samples[i - 1].time);
                    float dy = DeltaAngleDeg(_samples[i - 1].yawDeg, _samples[i].yawDeg);
                    float dp = _samples[i].pitchDeg - _samples[i - 1].pitchDeg;
                    float vel = (float)Math.Sqrt(dy * dy + dp * dp) / dt;
                    if (i > sampleStart + 1 && _samples[i].isOnTarget)
                    {
                        float acc = (vel - prevVel) / dt;
                        accelSqSum += acc * acc;
                        accelCount++;
                    }
                    prevVel = vel;
                }
            }
            float rmsAcc = accelCount > 0 ? (float)Math.Sqrt(accelSqSum / accelCount) : 0f;
            summary.smoothnessJitter = Math.Min(1f, rmsAcc / 900f);
            summary.normalizedJerk = rmsAcc * 0.08f;

            // 3. Self-strafe coupling error (for Dodge Duel)
            var baselineErrors = new List<float>();
            var switchWindowErrors = new List<float>();
            int prevMoveSign = 0;
            float lastPlayerFlipTime = -10f;

            for (int i = sampleStart; i < _samples.Count; i++)
            {
                int moveSign = Math.Abs(_samples[i].lateralSpeed) > 0.35f ? Math.Sign(_samples[i].lateralSpeed) : 0;
                if (moveSign != 0 && prevMoveSign != 0 && moveSign != prevMoveSign)
                {
                    lastPlayerFlipTime = _samples[i].time;
                    summary.movementChanges++;
                }
                if (moveSign != 0) prevMoveSign = moveSign;

                if (_samples[i].time - lastPlayerFlipTime <= 0.22f)
                    switchWindowErrors.Add(_samples[i].angularErrorDeg);
                else
                    baselineErrors.Add(_samples[i].angularErrorDeg);
            }

            float baseErr = Mean(baselineErrors, summary.meanAngularErrorDeg);
            float swErr = Mean(switchWindowErrors, baseErr);
            summary.selfStrafeCouplingError = Math.Max(0f, swErr - baseErr);

            // 4. Situational tracking breakdown, beam-break reconnect time & player strafe diagnostics
            AnalyzeSituationalTracking(summary, minTimeSec, sampleStart);

            // 5. 240 Hz Butterworth spectral jitter, cross-correlation lag tau, speed match & centering/edge share
            AnalyzeTrackingDspAndPrecision(summary, minTimeSec, sampleStart);

            // Continuous tracking has no discrete movement throughput.
        }

        private void AnalyzeTrackingDspAndPrecision(KinematicSummary summary, float minTimeSec, int sampleStart)
        {
            if (_samples.Count - sampleStart < 6) return;

            // A. Time-weighted centering & edge share while visibly on target
            double onZoneSec = 0.0;
            double centeringWeighted = 0.0;
            double edgeSec = 0.0;

            for (int i = sampleStart + 1; i < _samples.Count; i++)
            {
                FrameSample prev = _samples[i - 1];
                FrameSample cur = _samples[i];
                if (cur.hidden || prev.hidden || cur.preEngage || prev.preEngage) continue;
                float dt = cur.time - prev.time;
                if (dt <= 0f) continue;
                if (dt > 0.1f) dt = 0.1f;

                if (cur.isOnTarget && !cur.movementInvalid && cur.targetRadiusDeg > 0.05f)
                {
                    float normR = Math.Min(1.5f, cur.angularErrorDeg / cur.targetRadiusDeg);
                    onZoneSec += dt;
                    centeringWeighted += normR * dt;
                    if (normR > 0.65f) edgeSec += dt;
                }
            }

            if (onZoneSec >= 0.5)
            {
                summary.trackingCenteringNorm = (float)(centeringWeighted / onZoneSec);
                summary.trackingEdgeShare = (float)(edgeSec / onZoneSec);
            }

            // B. Contiguous visible segments resampled uniformly at 240 Hz for frame-rate invariant
            // spectral jitter (4-22 Hz band), cross-correlation lag tau (0-400 ms), and speed matching
            const int maxLagK = 96; // 96 / 240 Hz = 400 ms
            const int trimSamples = 12; // 50 ms edge guard

            var lagN = new long[maxLagK + 1];
            var lagSumCX = new double[maxLagK + 1];
            var lagSumTX = new double[maxLagK + 1];
            var lagSumCCX = new double[maxLagK + 1];
            var lagSumTTX = new double[maxLagK + 1];
            var lagSumCTX = new double[maxLagK + 1];
            var lagSumCY = new double[maxLagK + 1];
            var lagSumTY = new double[maxLagK + 1];
            var lagSumCCY = new double[maxLagK + 1];
            var lagSumTTY = new double[maxLagK + 1];
            var lagSumCTY = new double[maxLagK + 1];

            double jitterSqSum = 0.0;
            double targetSpeedAbsSum = 0.0;
            long jitterCount = 0;

            double speedMatchSec = 0.0;
            double speedUnderSec = 0.0;
            double speedOverSec = 0.0;
            double totalDspSec = 0.0;

            int idx = sampleStart;
            while (idx < _samples.Count)
            {
                while (idx < _samples.Count && (_samples[idx].hidden || _samples[idx].preEngage)) idx++;
                int segStart = idx;
                while (idx < _samples.Count && !_samples[idx].hidden && !_samples[idx].preEngage) idx++;
                int segEnd = idx - 1;
                if (segEnd - segStart < 6) continue;

                float t0 = _samples[segStart].time;
                float t1 = _samples[segEnd].time;
                float segDur = t1 - t0;
                if (segDur < 0.6f) continue;

                int rawLen = segEnd - segStart + 1;
                var segT = new float[rawLen];
                var segCY = new float[rawLen];
                var segCP = new float[rawLen];
                var segTY = new float[rawLen];
                var segTP = new float[rawLen];
                for (int i = 0; i < rawLen; i++)
                {
                    FrameSample s = _samples[segStart + i];
                    segT[i] = s.time;
                    segCY[i] = s.yawDeg;
                    segCP[i] = s.pitchDeg;
                    segTY[i] = s.targetYawDeg;
                    segTP[i] = s.targetPitchDeg;
                }

                float[] uCY = DspSignal.UnwrapAnglesDeg(segCY);
                float[] uTY = DspSignal.UnwrapAnglesDeg(segTY);

                int gN = Math.Min(16384, (int)Math.Floor(segDur * DspSignal.Fs) + 1);
                if (gN <= trimSamples * 2 + 24) continue;

                float[] gCY = DspSignal.Resample(segT, uCY, t0, gN);
                float[] gCP = DspSignal.Resample(segT, segCP, t0, gN);
                float[] gTY = DspSignal.Resample(segT, uTY, t0, gN);
                float[] gTP = DspSignal.Resample(segT, segTP, t0, gN);

                float[] vCYraw = DspSignal.Derivative(gCY);
                float[] vCPraw = DspSignal.Derivative(gCP);
                float[] vTYraw = DspSignal.Derivative(gTY);
                float[] vTPraw = DspSignal.Derivative(gTP);

                // Band-limit target velocity (10 Hz) and crosshair velocity (22 Hz for tremor, 10 Hz for speed match, 7 Hz for lag)
                float[] vTY10 = DspSignal.LowPassZeroPhase(vTYraw, 10.0, order: 4);
                float[] vTP10 = DspSignal.LowPassZeroPhase(vTPraw, 10.0, order: 4);
                float[] vCY10 = DspSignal.LowPassZeroPhase(vCYraw, 10.0, order: 4);
                float[] vCP10 = DspSignal.LowPassZeroPhase(vCPraw, 10.0, order: 4);
                float[] vCY22 = DspSignal.LowPassZeroPhase(vCYraw, 22.0, order: 4);
                float[] vCP22 = DspSignal.LowPassZeroPhase(vCPraw, 22.0, order: 4);

                var vErrY = new float[gN];
                var vErrP = new float[gN];
                for (int i = 0; i < gN; i++)
                {
                    vErrY[i] = vCY22[i] - vTY10[i];
                    vErrP[i] = vCP22[i] - vTP10[i];
                }
                float[] hpErrY = DspSignal.HighPassZeroPhase(vErrY, 4.0, order: 4);
                float[] hpErrP = DspSignal.HighPassZeroPhase(vErrP, 4.0, order: 4);

                int lo = trimSamples;
                int hi = gN - trimSamples;
                double dt = DspSignal.Dt;
                totalDspSec += (hi - lo) * dt;

                for (int i = lo; i < hi; i++)
                {
                    // 2D spectral jitter accumulator (reduces identically to 1D yaw when pitch is constant)
                    double ey = hpErrY[i];
                    double ep = hpErrP[i];
                    jitterSqSum += ey * ey + ep * ep;
                    float vtm = (float)Math.Sqrt(vTY10[i] * vTY10[i] + vTP10[i] * vTP10[i]);
                    targetSpeedAbsSum += vtm;
                    jitterCount++;

                    // Speed-match projection along target angular velocity vector
                    if (vtm >= 4.0f)
                    {
                        float vAlong = (vCY10[i] * vTY10[i] + vCP10[i] * vTP10[i]) / vtm;
                        float tol = Math.Max(0.25f * vtm, 6.0f);
                        if (Math.Abs(vAlong - vtm) <= tol) speedMatchSec += dt;
                        else if (vAlong < vtm - tol) speedUnderSec += dt;
                        else speedOverSec += dt;
                    }
                }

                // 2D cross-correlation lag tau over 7 Hz low-pass velocities (corr(vC(t), vT(t - tau)))
                float[] vCY7 = DspSignal.LowPassZeroPhase(vCYraw, 7.0, order: 4);
                float[] vTY7 = DspSignal.LowPassZeroPhase(vTYraw, 7.0, order: 4);
                float[] vCP7 = DspSignal.LowPassZeroPhase(vCPraw, 7.0, order: 4);
                float[] vTP7 = DspSignal.LowPassZeroPhase(vTPraw, 7.0, order: 4);
                for (int k = 0; k <= maxLagK; k++)
                {
                    int startI = Math.Max(lo, lo + k);
                    for (int i = startI; i < hi; i++)
                    {
                        double cx = vCY7[i];
                        double tx = vTY7[i - k];
                        double cy = vCP7[i];
                        double ty = vTP7[i - k];
                        lagN[k]++;
                        lagSumCX[k] += cx;
                        lagSumTX[k] += tx;
                        lagSumCCX[k] += cx * cx;
                        lagSumTTX[k] += tx * tx;
                        lagSumCTX[k] += cx * tx;
                        lagSumCY[k] += cy;
                        lagSumTY[k] += ty;
                        lagSumCCY[k] += cy * cy;
                        lagSumTTY[k] += ty * ty;
                        lagSumCTY[k] += cy * ty;
                    }
                }
            }

            summary.trackingDspSeconds = (float)totalDspSec;

            double speedEvalSec = speedMatchSec + speedUnderSec + speedOverSec;
            summary.speedEvaluatedSeconds=(float)speedEvalSec;
            if (speedEvalSec >= 1.0)
            {
                summary.trackingSpeedMatchShare = (float)(speedMatchSec / speedEvalSec);
                summary.trackingSpeedUnderShare = (float)(speedUnderSec / speedEvalSec);
                summary.trackingSpeedOverShare = (float)(speedOverSec / speedEvalSec);
            }

            if (jitterCount >= 120)
            {
                double meanAbsTarget = targetSpeedAbsSum / jitterCount;
                if (meanAbsTarget >= 3.0)
                {
                    double rmsHp = Math.Sqrt(jitterSqSum / jitterCount);
                    summary.trackingJitter = (float)(rmsHp / meanAbsTarget);
                }
            }

            var corr = new double[maxLagK + 1];
            int bestK = -1;
            double bestCorr = 0.25; // minimum correlation gate so noise/static targets remain 0 ms
            for (int k = 0; k <= maxLagK; k++)
            {
                long n = lagN[k];
                if (n < 120) continue;
                double num = (n * lagSumCTX[k] - lagSumCX[k] * lagSumTX[k]) + (n * lagSumCTY[k] - lagSumCY[k] * lagSumTY[k]);
                double varC = (n * lagSumCCX[k] - lagSumCX[k] * lagSumCX[k]) + (n * lagSumCCY[k] - lagSumCY[k] * lagSumCY[k]);
                double varT = (n * lagSumTTX[k] - lagSumTX[k] * lagSumTX[k]) + (n * lagSumTTY[k] - lagSumTY[k] * lagSumTY[k]);
                if (varC <= 1e-6 || varT <= 1e-6) continue;
                double r = num / Math.Sqrt(varC * varT);
                corr[k] = r;
                if (r > bestCorr)
                {
                    bestCorr = r;
                    bestK = k;
                }
            }

            if (bestK >= 0)
            {
                double refinedK = bestK;
                if (bestK > 0 && bestK < maxLagK)
                {
                    double denom = corr[bestK - 1] - 2.0 * corr[bestK] + corr[bestK + 1];
                    if (denom < -1e-9)
                    {
                        double delta = 0.5 * (corr[bestK - 1] - corr[bestK + 1]) / denom;
                        if (delta < -0.5) delta = -0.5;
                        else if (delta > 0.5) delta = 0.5;
                        refinedK = bestK + delta;
                    }
                }
                summary.trackingCrossCorrLagMs = (float)(refinedK * (1000.0 / DspSignal.Fs));
            }
        }

        private void AnalyzeSituationalTracking(KinematicSummary summary, float minTimeSec, int sampleStart)
        {
            if (_samples.Count - sampleStart < 2) return;

            double postRevTime = 0, postRevOn = 0;
            double sustainedTime = 0, sustainedOn = 0;
            double mirrorTime = 0, mirrorOn = 0;
            double antiMirrorTime = 0, antiMirrorOn = 0;

            // Advance pointer through recorded target reversals to know exact time since last reversal
            int revCursor = 0;
            float lastRevTime = -100f;
            int prevTargetSign = 0;
            float sameDirStartTime = _samples[sampleStart].time;

            // Beam-break tracking (exclude occlusions and sub-40ms micro-flickers)
            bool prevOnTarget = false;
            bool hasPrevVisible = false;
            bool inBreak = false;
            float breakStartTime = 0f;
            var reconnectMsList = new List<float>();

            // Player lateral strafe segment tracking (A/D spam & rhythm predictability)
            int curPlayerSign = 0;
            float segStartTime = 0f;
            var strafeDurations = new List<float>();

            for (int i = sampleStart + 1; i < _samples.Count; i++)
            {
                FrameSample prev = _samples[i - 1];
                FrameSample cur = _samples[i];
                float dt = cur.time - prev.time;
                if (dt <= 0f) continue;
                if (dt > 0.1f) dt = 0.1f;

                while (revCursor < _reversals.Count && _reversals[revCursor].time <= cur.time)
                {
                    if (_reversals[revCursor].time >= minTimeSec)
                        lastRevTime = _reversals[revCursor].time;
                    revCursor++;
                }

                // Track target sustained direction duration using both explicit reversals and targetVelSign
                if (cur.targetVelSign != 0)
                {
                    if (prevTargetSign != 0 && cur.targetVelSign != prevTargetSign)
                    {
                        sameDirStartTime = cur.time;
                        if (cur.time > lastRevTime) lastRevTime = cur.time;
                    }
                    else if (prevTargetSign == 0)
                    {
                        sameDirStartTime = prev.time;
                    }
                    prevTargetSign = cur.targetVelSign;
                }

                // Player lateral strafe segmentation (for movement-enabled tracking drills)
                int pSign = Math.Abs(cur.lateralSpeed) > 0.35f ? Math.Sign(cur.lateralSpeed) : 0;
                if (pSign != curPlayerSign)
                {
                    if (curPlayerSign != 0)
                    {
                        float segDur = cur.time - segStartTime;
                        if (segDur >= 0.04f && segDur <= 4.0f)
                            strafeDurations.Add(segDur);
                    }
                    curPlayerSign = pSign;
                    segStartTime = cur.time;
                }

                // Exclude occluded and pre-engagement frames from situational tracking & beam-break timing
                if (cur.hidden || prev.hidden || cur.preEngage || prev.preEngage)
                {
                    inBreak = false;
                    hasPrevVisible = false;
                    continue;
                }

                bool validOn = cur.isOnTarget && !cur.movementInvalid;

                // Post-reversal window (<= 250ms after reversal) vs sustained strafe (>= 450ms same direction)
                float sinceRev = cur.time - lastRevTime;
                if (lastRevTime >= minTimeSec && sinceRev >= 0f && sinceRev <= 0.25f)
                {
                    postRevTime += dt;
                    if (validOn) postRevOn += dt;
                }
                else if (prevTargetSign != 0 && (cur.time - sameDirStartTime) >= 0.45f)
                {
                    sustainedTime += dt;
                    if (validOn) sustainedOn += dt;
                }

                // Mirror vs anti-mirror (requires both player and target moving laterally)
                if (pSign != 0 && cur.targetVelSign != 0)
                {
                    if (pSign == cur.targetVelSign)
                    {
                        mirrorTime += dt;
                        if (validOn) mirrorOn += dt;
                    }
                    else
                    {
                        antiMirrorTime += dt;
                        if (validOn) antiMirrorOn += dt;
                    }
                }

                // Beam break & reconnect recovery
                if (!hasPrevVisible)
                {
                    prevOnTarget = validOn;
                    hasPrevVisible = true;
                }
                else
                {
                    if (prevOnTarget && !validOn)
                    {
                        inBreak = true;
                        breakStartTime = prev.time;
                    }
                    else if (inBreak && validOn)
                    {
                        float durSec = cur.time - breakStartTime;
                        if (durSec >= 0.04f && durSec <= 2.50f)
                        {
                            summary.beamBreaks++;
                            reconnectMsList.Add(durSec * 1000f);
                        }
                        inBreak = false;
                    }
                    prevOnTarget = validOn;
                }
            }

            summary.postReversalSeconds = (float)postRevTime;
            summary.postReversalAccuracy = postRevTime > 0.001 ? (float)(postRevOn / postRevTime) : 0f;
            summary.sustainedStrafeSeconds = (float)sustainedTime;
            summary.sustainedStrafeAccuracy = sustainedTime > 0.001 ? (float)(sustainedOn / sustainedTime) : 0f;
            summary.mirrorSeconds = (float)mirrorTime;
            summary.mirrorAccuracy = mirrorTime > 0.001 ? (float)(mirrorOn / mirrorTime) : 0f;
            summary.antiMirrorSeconds = (float)antiMirrorTime;
            summary.antiMirrorAccuracy = antiMirrorTime > 0.001 ? (float)(antiMirrorOn / antiMirrorTime) : 0f;
            summary.beamReconnectMs = Median(reconnectMsList, 0f);

            summary.evaluatedStrafeSegments = strafeDurations.Count;
            if (strafeDurations.Count >= 4)
            {
                int spamCount = 0;
                double sum = 0;
                for (int i = 0; i < strafeDurations.Count; i++)
                {
                    if (strafeDurations[i] < 0.22f) spamCount++;
                    sum += strafeDurations[i];
                }
                summary.adSpamRate = (float)spamCount / strafeDurations.Count;
                double mean = sum / strafeDurations.Count;
                if (mean > 0.01)
                {
                    double varSum = 0;
                    for (int i = 0; i < strafeDurations.Count; i++)
                    {
                        double d = strafeDurations[i] - mean;
                        varSum += d * d;
                    }
                    double cv = Math.Sqrt(varSum / strafeDurations.Count) / mean;
                    // CV == 0 (metronome rhythm) -> predictability 1.0; CV >= 0.45 (varied human timing) -> 0.0
                    double pred = 1.0 - Math.Max(0.0, Math.Min(1.0, cv / 0.45));
                    summary.strafeRhythmPredictability = (float)pred;
                }
            }
        }

        private static int LowerBoundFloat(List<float> list, float target)
        {
            int lo = 0, hi = list.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (list[mid] < target) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        private int LowerBoundSample(float time)
        {
            int lo = 0, hi = _samples.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (_samples[mid].time < time) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        private static float DistanceDeg(float y1, float p1, float y2, float p2)
        {
            float dy = DeltaAngleDeg(y1, y2);
            float dp = p2 - p1;
            return (float)Math.Sqrt(dy * dy + dp * dp);
        }

        private static float DeltaAngleDeg(float a, float b)
        {
            float d = (b - a) % 360f;
            if (d > 180f) d -= 360f;
            if (d < -180f) d += 360f;
            return d;
        }

        private static float Mean(List<float> list, float fallback)
        {
            if (list == null || list.Count == 0) return fallback;
            double sum = 0;
            for (int i = 0; i < list.Count; i++) sum += list[i];
            return (float)(sum / list.Count);
        }

        private static float Median(List<float> list, float fallback)
        {
            if (list == null || list.Count == 0) return fallback;
            list.Sort();
            int mid = list.Count / 2;
            return (list.Count % 2 == 1) ? list[mid] : 0.5f * (list[mid - 1] + list[mid]);
        }

        public static string DirectionalHint(KinematicSummary k)
        {
            int n=0, right=0, left=0, high=0, low=0;
            foreach (var a in k.attempts)
            {
                if (a.timeout || a.hit || a.invalid || a.premature || a.widthDeg <= 0) continue;
                n++;
                float limit = a.widthDeg * 0.375f;
                if (a.errorX > limit) right++;
                if (a.errorX < -limit) left++;
                if (a.errorY > limit) high++;
                if (a.errorY < -limit) low++;
            }
            int peak=Math.Max(Math.Max(left,right),Math.Max(high,low));
            if (n<10 || peak*10<n*7) return "";
            string side = peak==low ? "abaixo" : peak==high ? "acima" : peak==left ? "à esquerda" : "à direita";
            return $"{peak} de {n} erros ficaram {side} do centro.";
        }

        public static string GenerateBlockInsight(SkillId id, KinematicSummary k, SkillState state)
        {
            if (!k.qualified) return k.quality + ". Bloco fora da progressão.";
            if (SkillCatalog.IsTrack(id))
            {
                string extra;
                if (id == SkillId.OW_REACQUIRE && k.recoveries > 0)
                    extra = $"Retomada em {k.recoveryMs:0} ms • {k.recoveries} retornos";
                else if (id == SkillId.OW_DODGE_DUEL)
                {
                    extra = $"{k.movementChanges} inversões suas • erro adicional de {k.selfStrafeCouplingError:0.00}°";
                    if (k.mirrorSeconds >= 3f && k.antiMirrorSeconds >= 3f)
                        extra += $"   |   Espelho {k.mirrorAccuracy:P0} vs Anti {k.antiMirrorAccuracy:P0}";
                    if (k.evaluatedStrafeSegments >= 6 && k.adSpamRate >= 0.45f)
                        extra += $"   •   A/D curto {k.adSpamRate:P0}";
                }
                else if (k.lagCount >= 5)
                {
                    extra = $"Resposta em {k.reversalLagMs:0} ms • {k.lagCount} inversões";
                    if (k.postReversalSeconds >= 2f && k.sustainedStrafeSeconds >= 3f)
                        extra += $"   |   Pós-virada {k.postReversalAccuracy:P0} vs Contínuo {k.sustainedStrafeAccuracy:P0}";
                    if (k.beamBreaks >= 3 && k.beamReconnectMs > 0f)
                        extra += $"   •   Reconexão {k.beamReconnectMs:0} ms";
                    if (k.longestUnbrokenContactSec >= 1.0f)
                        extra += $"   •   Seq. contínua {k.longestUnbrokenContactSec:0.0} s";
                }
                else
                {
                    extra = "Amostra pequena para estimar a resposta";
                }
                return $"Contato {k.timeOnTarget:P0}   /   Erro médio {k.meanAngularErrorDeg:0.00}°\n{extra}";
            }
            string line = $"{k.hits}/{k.shots} acertos   /   {k.hitsPerSec:0.00} por segundo";
            if (id == SkillId.VAL_REVEAL) return $"{line}\nDesvio ao aparecer {k.preAimDeg:0.00}°   /   {k.falseStarts} cliques antecipados";
            if (SkillCatalog.NeedsStop(id)) return $"{line}\n{k.invalidActions} ações inválidas   /   {k.movingShotRate:P0} em movimento";
            if (id == SkillId.OW_PROJECTILE_LEAD) return $"{line}\nDesvio da projeção linear {k.projectileLeadErrorDeg:0.00}°";
            if (id == SkillId.SHARED_SWITCH_BURST)
                return k.unbrokenResetCount > 0
                    ? $"{line}\n{k.kills} alvos concluídos   •   {k.unbrokenResetCount} regenerações por quebra de contato"
                    : $"{line}\n{k.kills} alvos concluídos";
            if (SkillCatalog.TimedClick(id))
            {
                string direction = DirectionalHint(k);
                if (direction.Length > 0) return $"{line}   /   {k.timeouts} expirados\n{direction}";
            }
            string extraClick = k.bodyErrors > 0 ? $"   /   {k.bodyErrors} no corpo" : "";
            string click = k.firstClickMs > 0 ? $"{k.firstClickMs:0} ms" : "sem medida";
            return $"{line}\nPrimeiro clique {click}   /   {k.timeouts} expirados{extraClick}";
        }

        public static string GenerateSessionDebrief(SessionRecord record, UserProfile p)
        {
            int valid = 0;
            var opening = new Dictionary<SkillId,KinematicSummary>();
            var lines = new List<string>();
            foreach (var b in record.blockResults)
            {
                var k = b.kinematics;
                if (!b.completedFull || b.settingsChanged || b.focusLostInterrupted || !k.qualified) continue;
                valid++;
                if (b.role == BlockRole.DailyCalibration) opening[b.skillId] = k;
                else if (b.role == BlockRole.RetentionProbe && opening.TryGetValue(b.skillId,out var first))
                    lines.Add(SkillCatalog.IsTrack(b.skillId) ?
                        $"Tempo no alvo    {first.timeOnTarget:P0}  →  {k.timeOnTarget:P0}" :
                        $"Flick    {first.hitsPerSec:0.00}  →  {k.hitsPerSec:0.00} acertos/s     •     precisão {first.firstAccuracy:P0}  →  {k.firstAccuracy:P0}");
                else if (b.role==BlockRole.TransferCheck && b.transfer!=null && b.transfer.complete)
                    lines.Add(b.skillId==SkillId.VAL_REVEAL ?
                        $"Cobertura    {b.transfer.primary:0.00} acertos/s   •   {b.transfer.early} antecipações" :
                        $"Retomada visual    {b.transfer.primary:P0} de contato com disparo no primeiro segundo");
                else if (b.skillId == SkillId.VAL_REVEAL)
                    lines.Add($"Cobertura    {k.preAimDeg:0.00}° de ajuste inicial   •   {k.falseStarts} antecipações");
                else if (b.skillId == SkillId.OW_REACQUIRE && k.recoveries > 0)
                    lines.Add($"Retomada visual    {k.recoveryMs:0} ms em {k.recoveries} retornos");
            }
            string title = record.finishedPlan ? "Plano concluído" : "Sessão parcial";
            string evidence = lines.Count > 0 ? string.Join("\n",lines) : "Sem comparações pareadas nesta sessão.";
            string detail = "";
            foreach (var b in record.blockResults)
            {
                var k = b.kinematics;
                if (b.completedFull && !b.settingsChanged && !b.focusLostInterrupted && k.qualified) continue;
                string reason = b.focusLostInterrupted ? "Alt-Tab / perda de foco" : !b.completedFull ? "bloco interrompido" : b.settingsChanged ? "configuração alterada" : k.quality;
                detail = $"Fora da análise    /    {SkillCatalog.GetMeta(b.skillId).NamePt}   •   {reason}";
                break;
            }
            if (detail.Length==0)
            {
                foreach (var b in record.blockResults)
                {
                    if (!SkillCatalog.TimedClick(b.skillId) || b.role!=BlockRole.AdaptiveCore) continue;
                    var hint = DirectionalHint(b.kinematics);
                    if (hint.Length==0) continue;
                    detail = $"{SkillCatalog.GetMeta(b.skillId).NamePt}    /    {hint}";
                    break;
                }
            }
            if (detail.Length==0)
                detail = $"Próximos focos previstos    /    {AdaptiveCoach.BuildSessionPlan(p,DateTime.UtcNow).sessionRationalePt}";
            FatigueReport fatigue = SessionFatigueTracker.EvaluateSession(record.blockResults);
            if (fatigue != null && (fatigue.level == "fatigued" || fatigue.level == "declining") && !string.IsNullOrEmpty(fatigue.reasonPt))
                detail += "\n" + fatigue.reasonPt;
            string reminder = opening.Count == 0 ? (record.blockResults.Exists(b => b.role == BlockRole.DailyCalibration) ?
                "A abertura não teve dados suficientes. O próximo treino poderá criar uma referência." :
                "Use 10 minutos ou mais para comparar abertura e encerramento.") :
                "O resultado do dia inclui aquecimento. " + AdaptiveCoach.NextReview(p,DateTime.UtcNow);
            return $"{title}   /   {record.totalActiveSeconds / 60f:0.0} min ativos   /   {valid} de {record.blockResults.Count} blocos válidos\n{RestSchedule.Summary(record)}\n\n{evidence}\n\n{detail}\n{reminder}";
        }
    }
}
