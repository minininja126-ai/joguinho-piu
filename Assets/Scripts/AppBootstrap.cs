using System;
using Kinesis.Audio;
using Kinesis.Core;
using Kinesis.Gameplay;
using Kinesis.Input;
using Kinesis.UI;
using UnityEngine;

namespace Kinesis
{
    public partial class AppBootstrap : MonoBehaviour
    {
        private enum AppState
        {
            Menu,
            Playing,
            Resting,
            Paused,
            Debrief
        }

        private ProfileRepository _repo;
        private UserProfile _profile;
        private DisplaySettingsController _display;
        private RawMouseInput _rawInput;
        private AudioManager _audio;
        private ArenaBuilder _arena;
        private FirstPersonRig _rig;
        private DrillController _drill;
        private AppUI _ui;

        private AppState _state = AppState.Menu;
        private SessionPlan _activePlan;
        private SessionRecord _activeSession;
        private BlindSensProtocol _blindSens;
        private readonly DpiCalibrator _dpiCalibrator = new DpiCalibrator();
        private readonly HardwareTelemetryTracker _telemetry = new HardwareTelemetryTracker();
        private readonly DisplaySettingsPolicy.DisplayStabilityMonitor _displayStability = new DisplaySettingsPolicy.DisplayStabilityMonitor();
        private float _displayStabilityTimer;
        private bool _telemetryVisible;
        private float _telemetryRefreshTimer;
        private readonly SessionFatigueTracker _sessionFatigue = new SessionFatigueTracker();
        private int _currentBlockIdx;
        private float _restTimer;
        private RestSchedule _rests;
        private float _sessionActiveSeconds;
        private string _profileCheckpoint;
        private float _sessionSensitivity;
        private bool _diagnostics;

        private void Awake()
        {
            _diagnostics = Array.IndexOf(Environment.GetCommandLineArgs(), "-kinesisVerify") >= 0;
            _repo = new ProfileRepository(_diagnostics ? System.IO.Path.Combine(Application.temporaryCachePath,"KinesisQA",Guid.NewGuid().ToString("N")) : null);
            if (_diagnostics)
            {
                string source = System.IO.Path.Combine(ProfileRepository.GetDefaultUserDataDir(), "profile.json");
                if (System.IO.File.Exists(source)) System.IO.File.Copy(source,_repo.ProfilePath);
            }
            _profile = _repo.LoadOrCreate();

            if (_diagnostics)
            {
                _profile.kovaaksImport.attempted=true;
                _profile.individualRuns=new System.Collections.Generic.List<IndividualRun>();
            }
            else
            {
                var run=IndividualStudy.Latest(_profile);
                if (run?.status==StudyStatus.Active)
                {
                    if (run.Last?.outcome==StudyOutcome.Started || run.Last?.outcome==StudyOutcome.Awaiting &&
                        run.Last.visit!=run.visits) IndividualStudy.Interrupt(_profile,DateTime.UtcNow,StudyOutcome.Interrupted);
                    IndividualStudy.Refresh(_profile,DateTime.UtcNow);
                    _repo.SaveProfile(_profile);
                }
            }
            if (!_profile.kovaaksImport.attempted)
            {
                KovaaksImportSummary summary = KovaaksImporter.ImportIntoProfile(_profile);
                Debug.Log("[Kinesis] " + summary.summaryPt);
                _repo.SaveProfile(_profile);
            }

            _display = gameObject.AddComponent<DisplaySettingsController>();
            _display.ApplyStartupOnce(_profile.settings, _diagnostics);
            ApplyPerformanceSettings();

            if (!_diagnostics) _rawInput = gameObject.AddComponent<RawMouseInput>();
            _audio = gameObject.AddComponent<AudioManager>();
            _audio.Initialize(_profile.settings.masterVolume, _profile.settings, allowExternal: !_diagnostics);

            _arena = gameObject.AddComponent<ArenaBuilder>();
            _arena.BuildArena();

            var rigGo = new GameObject("FirstPersonRig");
            _rig = rigGo.AddComponent<FirstPersonRig>();
            _rig.Initialize(_rawInput, _profile.settings.fovHorizontal);

            _drill = gameObject.AddComponent<DrillController>();
            _drill.AllowExternalModels = !_diagnostics;
            _drill.Initialize(_arena, _rig, _rawInput, _audio);
            _drill.OnBlockFinished += HandleBlockFinished;

            OpenVaimAgentPack.GetOrLoadShared(allowExternal: !_diagnostics);

            _ui = gameObject.AddComponent<AppUI>();
            _ui.GetDisplayController = () => _display;
            _ui.GetEffectiveGraphicsCondition = () => _display != null ? _display.CaptureEffectiveGraphicsCondition(_profile.settings) : null;
            _ui.Initialize(_profile, _diagnostics ? "Verificação local" : _rawInput.StatusText, _audio, allowExternalModels: !_diagnostics);
            _display.OnPendingCountdownTick += (sec, plan) => _ui.ShowDisplayConfirmCountdown(sec, plan);
            _display.OnDisplayConfirmed += _ =>
            {
                _ui.HideDisplayConfirmOverlay();
                HandleSettingsChanged();
            };
            _display.OnDisplayReverted += (_, plan) => _ui.HideDisplayConfirmOverlay(plan);
            _ui.OnDisplayApplyRequested += (mode, w, h, num, den) =>
            {
                if (_display != null) _display.BeginPendingDisplayChange(mode, w, h, num, den, _profile.settings);
            };
            _ui.OnDisplayConfirmClicked += () =>
            {
                if (_display != null) _display.ConfirmPendingDisplayChange(_profile.settings);
            };
            _ui.OnDisplayRevertClicked += () =>
            {
                if (_display != null) _display.RevertPendingDisplayChange(timedOut: false);
            };
            _ui.OnStudyGuardRestoreClicked += HandleStudyGuardRestore;
            _ui.OnStudyGuardBackClicked += () => _ui.HideStudyGraphicsGuard();
            _ui.OnStudyGuardTrainOutsideClicked += () =>
            {
                _ui.HideStudyGraphicsGuard();
                StartNewSessionInternal(bypassStudyGuard: true);
            };
            _drill.OnShotFeedback += (hit, head, kill) =>
            {
                if (!_diagnostics && _ui != null) _ui.TriggerHitMarker(hit, head, kill);
            };

            _ui.OnStartTrainingClicked += StartNewSession;
            _ui.OnSkipRestClicked += StartNextBlock;
            _ui.OnExtendRestClicked += ExtendRest;
            _ui.OnResumeClicked += ResumeFromPause;
            _ui.OnSkipBlockClicked += SkipCurrentBlock;
            _ui.OnEndSessionSaveClicked += EndAndSaveSessionEarly;
            _ui.OnReturnHomeClicked += AbortToHome;
            _ui.OnSettingsChanged += HandleSettingsChanged;
            _ui.OnExportStudy += () => _repo.ExportStudy(_profile);
            _ui.OnQuitClicked += QuitApp;
            _ui.OnMatchLogged += HandleMatchLogged;
            _ui.OnCheckInChanged += HandleCheckInChanged;
            _ui.OnStartBlindCompareClicked += StartBlindCompareSession;
            _ui.OnStartBlindFinderClicked += StartBlindFinderSession;
            _ui.OnContinueBlindRoundClicked += ContinueBlindFinderRound;
            _ui.OnApplyLabSensitivityClicked += HandleApplyLabSensitivity;
            _ui.OnDpiSweepToggled += HandleDpiSweepToggled;
            _ui.OnSensLabClosed += _dpiCalibrator.CancelSweep;
            _ui.OnDpiTabOpened += () => _ui.UpdateDpiCalibratorStatus(_dpiCalibrator, null,
                _rawInput != null && _rawInput.IsRawInputActive);
            _ui.OnDpiResetClicked += HandleDpiReset;
            _ui.OnApplyCalibratedDpiClicked += HandleApplyCalibratedDpi;
            if (_diagnostics) StartCoroutine(VerifyPlayer());
        }

        private void ApplyPerformanceSettings()
        {
            QualitySettings.vSyncCount = _profile.settings.vsyncEnabled ? 1 : 0;
            QualitySettings.maxQueuedFrames = 1;
            Application.targetFrameRate = _profile.settings.targetFps > 0 ? _profile.settings.targetFps : -1;
        }

        private void HandleSettingsChanged()
        {
            GraphicsConditionRecord curEff = _display != null ? _display.CaptureEffectiveGraphicsCondition(_profile.settings) : null;
            bool gfxChanged = _activeSession != null &&
                (_state == AppState.Playing || _state == AppState.Resting || _state == AppState.Paused) &&
                DisplaySettingsPolicy.HasRelevantGraphicsConfigChanged(_activeSession.graphics, _profile.settings, curEff);
            if (_drill != null && _drill.IsRunning)
            {
                bool sensChanged = Math.Abs(_profile.settings.owSensitivity - _drill.StartSensitivity) > 0.0001f;
                if (sensChanged || gfxChanged)
                    _drill.InvalidateSettings();
            }
            if (gfxChanged && _activeSession.graphics != null)
                _activeSession.graphics.graphicsConfigChangesDuringSession++;
            ApplyPerformanceSettings();
            if (_audio != null)
            {
                _audio.SetVolume(_profile.settings.masterVolume);
                _audio.ApplySoundSettings(_profile.settings.hitSoundName, _profile.settings.killSoundName, _profile.settings.spawnSoundName);
            }
            _repo.SaveProfile(_profile);
        }

        private void HandleMatchLogged(ExternalMatchRecord rec)
        {
            if (rec == null) return;
            _profile.matchLogs.Add(rec);
            _repo.SaveProfile(_profile);
        }

        private void HandleCheckInChanged(int feeling, int energy)
        {
            CheckInAnalyzer.SaveCheckIn(_profile, feeling, energy, DateTime.Now);
            _repo.SaveProfile(_profile);
        }

        private void StartBlindCompareSession(float sensA, float sensB)
        {
            _audio.PlayMenuClick();
            if (IndividualStudy.Latest(_profile)?.status==StudyStatus.Active)
            {
                IndividualStudy.Interrupt(_profile,DateTime.UtcNow,StudyOutcome.OtherTraining);
                _repo.SaveProfile(_profile);
            }
            _blindSens = new BlindSensProtocol();
            _blindSens.StartCompareTwo(sensA, sensB);
            StartNextBlindMiniBlock();
        }

        private void StartBlindFinderSession()
        {
            _audio.PlayMenuClick();
            if (IndividualStudy.Latest(_profile)?.status==StudyStatus.Active)
            {
                IndividualStudy.Interrupt(_profile,DateTime.UtcNow,StudyOutcome.OtherTraining);
                _repo.SaveProfile(_profile);
            }
            _blindSens = new BlindSensProtocol();
            float dpi = _profile.settings.effectiveDpi >= 100f ? _profile.settings.effectiveDpi : 800f;
            _blindSens.StartBracketFinder(_profile.settings.owSensitivity, dpi);
            StartNextBlindMiniBlock();
        }

        private void ContinueBlindFinderRound()
        {
            if (_blindSens == null) return;
            _audio.PlayMenuClick();
            if (_blindSens.AdvanceToNextBracketRound())
                StartNextBlindMiniBlock();
        }

        private void StartNextBlindMiniBlock()
        {
            if (_blindSens == null) return;
            BlockSpec spec = _blindSens.BuildCurrentBlockSpec(_profile);
            _state = AppState.Playing;
            _ui.ShowHud(spec);
            _drill.StartBlock(spec, _profile);
        }

        private void HandleBlindSensBlockFinished(BlockResult result)
        {
            if (_blindSens == null) return;
            if (result != null && result.completedFull && !result.settingsChanged)
                _blindSens.RecordMiniBlockResult(result.kinematics);

            if (_blindSens.IsRoundComplete)
            {
                _state = AppState.Menu;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                _ui.ShowSensLabWithBlindResult(_blindSens);
                return;
            }

            _state = AppState.Resting;
            _restTimer = 3.0f;
            BlockSpec nextSpec = _blindSens.BuildCurrentBlockSpec(_profile);
            string msg = $"Etapa {result.blockIndex + 1}/{BlindSensProtocol.BlocksPerRound} concluída (sensibilidade oculta).";
            _ui.ShowRest(_restTimer, msg, nextSpec);
        }

        private void HandleApplyLabSensitivity(float newOwSens)
        {
            _profile.settings.owSensitivity = SensitivityScience.QuantizeOw(newOwSens);
            _repo.SaveProfile(_profile);
            _ui.RefreshFromProfile();
            _ui.RefreshSensLabPanel(_blindSens, _dpiCalibrator, _rawInput != null && _rawInput.IsRawInputActive);
        }

        private void HandleDpiSweepToggled(float distanceCm)
        {
            if (!_dpiCalibrator.IsRecording)
            {
                if (_rawInput != null) _rawInput.ResetAccumulator();
                _dpiCalibrator.BeginSweep(distanceCm);
                _ui.UpdateDpiCalibratorStatus(_dpiCalibrator, null, _rawInput != null && _rawInput.IsRawInputActive);
            }
            else
            {
                DpiSweepResult res = _dpiCalibrator.FinishSweep();
                _ui.UpdateDpiCalibratorStatus(_dpiCalibrator, res, _rawInput != null && _rawInput.IsRawInputActive);
            }
        }

        private void HandleDpiReset()
        {
            _dpiCalibrator.ResetAll();
            _ui.UpdateDpiCalibratorStatus(_dpiCalibrator, null, _rawInput != null && _rawInput.IsRawInputActive);
        }

        private void HandleApplyCalibratedDpi(float dpi)
        {
            if (dpi < 100f || dpi > 25600f) return;
            _profile.settings.effectiveDpi = Mathf.Round(dpi);
            _profile.settings.dpiCalibrated = true;
            _repo.SaveProfile(_profile);
            _ui.RefreshFromProfile();
            _ui.RefreshSensLabPanel(_blindSens, _dpiCalibrator, _rawInput != null && _rawInput.IsRawInputActive);
        }

        private void StartNewSession() => StartNewSessionInternal(bypassStudyGuard: false);

        private void HandleStudyGuardRestore()
        {
            var run = IndividualStudy.Latest(_profile);
            if (run == null || run.status != StudyStatus.Active || _display == null)
            {
                _ui.HideStudyGraphicsGuard();
                return;
            }
            _display.RestoreDisplayForStudy(run, _profile.settings);
            ApplyPerformanceSettings();
            _repo.SaveProfile(_profile);
            _ui.RefreshFromProfile();
            StartCoroutine(WaitRestoreThenStartStudySession());
        }

        private System.Collections.IEnumerator WaitRestoreThenStartStudySession()
        {
            float deadline = Time.realtimeSinceStartup + 2.5f;
            while (Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                var eff = _display.CaptureEffectiveGraphicsCondition(_profile.settings);
                var check = DisplaySettingsPolicy.EvaluatePreStartStudyGuard(_profile, eff, DateTime.UtcNow);
                if (!check.requiresDecision)
                {
                    yield return null;
                    _ui.HideStudyGraphicsGuard();
                    StartNewSessionInternal(bypassStudyGuard: false);
                    yield break;
                }
            }
            var finalEff = _display.CaptureEffectiveGraphicsCondition(_profile.settings);
            var finalGuard = DisplaySettingsPolicy.EvaluatePreStartStudyGuard(_profile, finalEff, DateTime.UtcNow);
            if (!finalGuard.requiresDecision)
            {
                _ui.HideStudyGraphicsGuard();
                StartNewSessionInternal(bypassStudyGuard: false);
            }
            else
            {
                _ui.ShowStudyGraphicsGuard(finalGuard);
            }
        }

        private void StartNewSessionInternal(bool bypassStudyGuard)
        {
            GraphicsConditionRecord sessionGfx = _display != null
                ? _display.CaptureEffectiveGraphicsCondition(_profile.settings)
                : new GraphicsConditionRecord();
            if (!_diagnostics && !bypassStudyGuard)
            {
                var guard = DisplaySettingsPolicy.EvaluatePreStartStudyGuard(_profile, sessionGfx, DateTime.UtcNow);
                if (guard.requiresDecision)
                {
                    _ui.ShowStudyGraphicsGuard(guard);
                    return;
                }
            }

            _audio.PlayMenuClick();
            _blindSens = null;
            _sessionFatigue.Reset();
            _displayStability.Reset(sessionGfx);
            _displayStabilityTimer = 0f;
            _profileCheckpoint = JsonUtility.ToJson(_profile);
            _sessionSensitivity = _profile.settings.owSensitivity;
            _activePlan = AdaptiveCoach.BuildSessionPlan(_profile, DateTime.UtcNow);
            _rests = new RestSchedule(_activePlan,_profile.settings);
            _activeSession = new SessionRecord
            {
                sessionIndex = _activePlan.sessionIndex,
                startTicks = DateTime.UtcNow.Ticks,
                owSensitivityUsed = _profile.settings.owSensitivity,
                trainingFocus = _profile.settings.trainingFocus,
                sensVariabilityEnabled = _profile.settings.allowSensVariability,
                graphics = sessionGfx
            };
            _currentBlockIdx = 0;
            _sessionActiveSeconds = 0f;
            _profile.sessionsStarted = _activePlan.sessionIndex;
            IndividualStudy.Begin(_profile,_activePlan,_activeSession,DateTime.UtcNow,sessionGfx);
            if (_activeSession.studyVisit!=0 && _activePlan.transferSerial==0) _repo.SaveProfile(_profile);
            // Reserve the test sequence even if this session is later discarded.
            if (_activePlan.transferSerial>0)
            {
                _profile.transferSerial=_activePlan.transferSerial;
                _repo.SaveProfile(_profile);
            }

            StartBlockAt(_currentBlockIdx);
        }

        private void StartBlockAt(int index)
        {
            if (_activePlan == null || index >= _activePlan.blocks.Count)
            {
                CompleteSession();
                return;
            }

            BlockSpec spec = _activePlan.blocks[index];
            AdaptiveCoach.RefreshBlock(spec, _profile);
            _state = AppState.Playing;
            _ui.ShowHud(spec);
            _drill.StartBlock(spec, _profile);
        }

        private void HandleBlockFinished(BlockResult result)
        {
            if (_blindSens != null)
            {
                HandleBlindSensBlockFinished(result);
                return;
            }
            result.restBeforeModified = _activeSession.blockResults.Exists(b =>
                b.pausedDuringPractice || (b.rest != null && b.rest.Modified));
            _activeSession.blockResults.Add(result);
            _sessionActiveSeconds += result.durationSec;

            result.sessionIndex = _activeSession.sessionIndex;
            result.variedSession = _activeSession.blockResults.Exists(x=>x.role == BlockRole.MotorVariability && x.durationSec > 0);
            result.trainingMinutes = _profile.settings.useCustomDuration ? _profile.settings.customDurationMinutes : _profile.settings.sessionDurationMinutes;
            if (_activePlan.blocks[result.blockIndex].isStandardizedProbe &&
                Math.Abs(_sessionSensitivity - result.sensitivity) > 0.0001f)
            {
                result.settingsChanged = true;
                result.insightPt = "Sensibilidade diferente da abertura. Teste fora da comparação.";
            }
            FatigueReport fatigue = _sessionFatigue.AddBlock(result);
            result.fatigueIndex = fatigue != null ? fatigue.fatigueIndex : 0f;
            IndividualStudy.Opening(_profile,_activePlan,_activeSession,result,
                ()=> (Guid.NewGuid().ToByteArray()[0]&1)!=0);
            AdaptiveCoach.UpdateProfileAfterBlock(_profile, result, DateTime.UtcNow);
            _repo.SaveProfile(_profile);

            _currentBlockIdx++;
            if (_currentBlockIdx >= _activePlan.blocks.Count)
            {
                CompleteSession();
            }
            else
            {
                _state = AppState.Resting;
                _restTimer = _rests.Begin(result).scheduledSec;
                _ui.ShowRest(_restTimer, _rests.Insight, _activePlan.blocks[_currentBlockIdx], fatigue, _rests.Message);
            }
        }

        private void ExtendRest()
        {
            if (_state != AppState.Resting || _blindSens != null || _rests?.Current == null) return;
            _rests.Current.requestedSec += RestSchedule.ManualSeconds;
            _restTimer += RestSchedule.ManualSeconds;
            _ui.UpdateRestCountdown(_restTimer, _rests.Current.requestedSec);
        }

        private void StartNextBlock()
        {
            if (_state != AppState.Resting) return;
            _audio.PlayMenuClick();
            if (_blindSens != null)
            {
                StartNextBlindMiniBlock();
                return;
            }
            _rests.Finish(_restTimer);
            StartBlockAt(_currentBlockIdx);
        }

        private void CompleteSession()
        {
            _rests?.Finish(_restTimer);
            _state = AppState.Debrief;
            _activeSession.endTicks = DateTime.UtcNow.Ticks;
            _activeSession.totalActiveSeconds = _sessionActiveSeconds;
            if (_activeSession.graphics != null)
            {
                TelemetrySnapshot snap = _telemetry.GetSnapshot();
                _activeSession.graphics.avgFpsObserved = snap.avgFps;
                _activeSession.graphics.onePercentLowFpsObserved = snap.onePercentLowFps;
            }
            _activeSession.finishedPlan = _activeSession.blockResults.Count == _activePlan.blocks.Count &&
                _activeSession.blockResults.TrueForAll(b=>b.completedFull && !b.settingsChanged && !b.focusLostInterrupted && b.kinematics.qualified);
            IndividualStudy.Finish(_profile,_activeSession,DateTime.UtcNow);
            AdaptiveCoach.RecordCompletedPlan(_profile,_activeSession);
            _profileCheckpoint = null;
            _activeSession.debriefSummaryPt = KinematicAnalyzer.GenerateSessionDebrief(_activeSession, _profile);

            if (_activeSession.blockResults.Count > 0)
            {
                if (_activeSession.finishedPlan) _profile.totalSessionsCompleted++;
                _profile.lastSessionTicks = DateTime.UtcNow.Ticks;
                _repo.SaveProfile(_profile);
                _repo.SaveSession(_activeSession);
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            _ui.ShowDebrief(_activeSession);
        }

        private void ResumeFromPause()
        {
            if (_state != AppState.Paused) return;
            _audio.PlayMenuClick();
            _state = AppState.Playing;
            _ui.ShowHud();
            _drill.SetPaused(false);
        }

        private void SkipCurrentBlock()
        {
            if (_state != AppState.Paused) return;
            _audio.PlayMenuClick();
            if (_blindSens != null)
            {
                AbortToHome();
                return;
            }
            _drill.AbortOrFinishEarly(savePartial: true);
        }

        private void EndAndSaveSessionEarly()
        {
            if (_state == AppState.Paused)
                _drill.AbortOrFinishEarly(savePartial: false);

            if (_activeSession != null && _activeSession.blockResults.Count > 0)
            {
                CompleteSession();
            }
            else
            {
                AbortToHome();
            }
        }

        private void AbortToHome()
        {
            _drill.AbortOrFinishEarly(savePartial: false);
            _blindSens = null;
            _dpiCalibrator.ResetAll();
            if (_profileCheckpoint != null)
            {
                var settings = JsonUtility.FromJson<UserSettings>(JsonUtility.ToJson(_profile.settings));
                IndividualStudy.Interrupt(_profile,DateTime.UtcNow,StudyOutcome.Interrupted);
                var studyLog=_profile.individualRuns;
                _profile.individualRuns=null;
                int reserved=_profile.transferSerial;
                JsonUtility.FromJsonOverwrite(_profileCheckpoint, _profile);
                _profile.individualRuns=studyLog;
                _profile.transferSerial=Math.Max(reserved,_profile.transferSerial);
                _profile.settings = settings;
                _profileCheckpoint = null;
                _repo.SaveProfile(_profile);
            }
            _state = AppState.Menu;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            _ui.ShowHome();
        }

        private void QuitApp()
        {
            _repo.SaveProfile(_profile);
            Application.Quit();
        }

        private void OnApplicationQuit()
        {
            if (_repo != null && _profile != null)
                _repo.SaveProfile(_profile);
        }

        private void OnApplicationFocus(bool focused)
        {
            if (_display != null) _display.NotifyApplicationFocus(focused);
            if (!focused && !_diagnostics && _state == AppState.Resting && _blindSens == null && _rests?.Current != null)
                _rests.Current.focusLost = true;
            if (!focused && !_diagnostics && _state == AppState.Playing)
            {
                _drill.InvalidateFocusLoss();
                _state = AppState.Paused;
                _drill.SetPaused(true);
                _ui.ShowPause();
            }
        }

        private void Update()
        {
            if (_display != null && _display.HasPendingConfirmation)
                _display.TickPendingRevert(Time.unscaledDeltaTime);
            if (_diagnostics || !Application.isFocused) return;
            if ((_state == AppState.Playing || _state == AppState.Resting) && _activeSession != null && _display != null)
            {
                _displayStabilityTimer += Time.unscaledDeltaTime;
                if (_displayStabilityTimer >= 0.5f)
                {
                    float dt = _displayStabilityTimer;
                    _displayStabilityTimer = 0f;
                    var curEff = _display.CaptureEffectiveGraphicsCondition(_profile.settings);
                    bool minimized = Screen.width < DisplaySettingsPolicy.MinWidth || Screen.height < DisplaySettingsPolicy.MinHeight;
                    bool wasConfirmed = _displayStability.ConfirmedChange;
                    if (_displayStability.Observe(_profile.settings, curEff, Application.isFocused, minimized, _display.HasPendingConfirmation, dt) && !wasConfirmed)
                    {
                        if (_activeSession.graphics != null)
                            _activeSession.graphics.graphicsConfigChangesDuringSession++;
                        if (_state == AppState.Playing && _drill != null && _drill.IsRunning)
                            _drill.InvalidateSettings();
                        Debug.Log($"[KinesisDisplay] persistent-change-detected state={_state} effective={curEff.effectiveMode} {curEff.effectiveWidth}x{curEff.effectiveHeight}@{curEff.effectiveRefreshHz:0.##}Hz");
                    }
                }
            }
            _telemetry.RecordFrameDt(Time.unscaledDeltaTime);
            if (_rawInput != null) _rawInput.DrainPollingTimestamps(_telemetry);
            if (UnityEngine.Input.GetKeyDown(KeyCode.F3))
            {
                _telemetryVisible = !_telemetryVisible;
                _telemetryRefreshTimer = 0f;
            }
            if (_telemetryVisible)
            {
                _telemetryRefreshTimer -= Time.unscaledDeltaTime;
                if (_telemetryRefreshTimer <= 0f)
                {
                    _telemetryRefreshTimer = 0.25f;
                    _ui.UpdateTelemetryOverlay(true, _telemetry.GetSnapshot(), _rawInput != null && _rawInput.IsRawInputActive);
                }
            }
            else
            {
                _ui.UpdateTelemetryOverlay(false, default, false);
            }
            if (_state == AppState.Menu && _dpiCalibrator.IsRecording)
            {
                if (_rawInput != null)
                {
                    bool hwRaw = _rawInput.ConsumeRawCounts(out int dx, out int dy);
                    if (dx != 0 || dy != 0)
                    {
                        _dpiCalibrator.AddRawDelta(dx, dy);
                        _ui.UpdateDpiCalibratorStatus(_dpiCalibrator, null, hwRaw);
                    }
                }
                if (UnityEngine.Input.GetKeyDown(KeyCode.Space))
                {
                    DpiSweepResult res = _dpiCalibrator.FinishSweep();
                    _ui.UpdateDpiCalibratorStatus(_dpiCalibrator, res, _rawInput != null && _rawInput.IsRawInputActive);
                }
            }
            if (_state == AppState.Playing)
            {
                _ui.UpdateHud(
                    _drill.ActiveSpec,
                    _drill.RemainingSec,
                    _drill.CurrentAccuracyPreview,
                    _drill.CurrentKills,
                    _drill.PlayerMoveSpeed,
                    _drill.NeedsHoldLmbHint,
                    _drill.BurstHeat01,
                    _drill.IsRigZoomed, _drill.TaskHint);

                if (UnityEngine.Input.GetKeyDown(KeyCode.Escape))
                {
                    _state = AppState.Paused;
                    _drill.SetPaused(true);
                    _ui.ShowPause();
                }
            }
            else if (_state == AppState.Paused)
            {
                if (UnityEngine.Input.GetKeyDown(KeyCode.Escape))
                    ResumeFromPause();
            }
            else if (_state == AppState.Resting)
            {
                _restTimer -= Time.unscaledDeltaTime;
                if (UnityEngine.Input.GetKeyDown(KeyCode.R)) ExtendRest();
                _ui.UpdateRestCountdown(_restTimer, _blindSens == null ? _rests.Current.requestedSec : 0);
                if (_restTimer <= 0f || UnityEngine.Input.GetKeyDown(KeyCode.Space))
                {
                    StartNextBlock();
                }
                else if (UnityEngine.Input.GetKeyDown(KeyCode.Escape))
                {
                    if (_blindSens != null) AbortToHome();
                    else EndAndSaveSessionEarly();
                }
            }
        }
    }
}
