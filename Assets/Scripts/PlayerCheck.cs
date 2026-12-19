using System;
using System.Collections;
using System.IO;
using Kinesis.Core;
using UnityEngine;

namespace Kinesis
{
    public partial class AppBootstrap
    {
        // Explicit local QA mode. No real profile, mouse capture, external files or audio.
        private IEnumerator VerifyPlayer()
        {
            Application.runInBackground = true;
            _audio.SetVolume(0);
            _drill.enabled = false;
            var folder = Path.Combine(Path.GetDirectoryName(Application.dataPath),"Checks");
            Directory.CreateDirectory(folder);
            yield return CaptureView(folder, "home");
            Click("Goal1");
            if (_repo.LoadOrCreate().settings.trainingFocus != TrainingFocus.Valorant)
            {
                Debug.LogError("QA FAIL focus persistence");
                Application.Quit(10);
                yield break;
            }
            yield return CaptureView(folder,"home-valorant");
            Click("Goal2");
            yield return CaptureView(folder,"home-overwatch");
            Click("Goal0");
            Debug.Log("QA FOCUS OK");
            foreach (var button in _ui.GetComponentsInChildren<UnityEngine.UI.Button>())
                if (button.name == "Settings") button.onClick.Invoke();
            yield return CaptureView(folder,"settings");
            var restToggle=Array.Find(_ui.GetComponentsInChildren<UnityEngine.UI.Toggle>(),t=>t.name=="RestToggle");
            restToggle.isOn=false;
            if (!_repo.LoadOrCreate().settings.fixedRestTimes)
            {
                Debug.LogError("QA FAIL rest toggle");
                Application.Quit(14);
                yield break;
            }
            restToggle.isOn=true;
            foreach (var button in _ui.GetComponentsInChildren<UnityEngine.UI.Button>())
                if (button.name == "SndPick_Hit") button.onClick.Invoke();
            yield return CaptureView(folder,"sound-picker");
            foreach (var button in _ui.GetComponentsInChildren<UnityEngine.UI.Button>())
                if (button.name == "CloseSoundPicker") button.onClick.Invoke();
            foreach (var button in _ui.GetComponentsInChildren<UnityEngine.UI.Button>())
                if (button.name == "CloseDrawer") button.onClick.Invoke();
            foreach (var button in _ui.GetComponentsInChildren<UnityEngine.UI.Button>())
                if (button.name == "SensLabBtn") button.onClick.Invoke();
            yield return CaptureView(folder, "sens-lab-advisor");
            foreach (var button in _ui.GetComponentsInChildren<UnityEngine.UI.Button>())
                if (button.name == "LabTab_1") button.onClick.Invoke();
            yield return CaptureView(folder, "sens-lab-blind");
            foreach (var button in _ui.GetComponentsInChildren<UnityEngine.UI.Button>())
                if (button.name == "LabTab_2") button.onClick.Invoke();
            yield return CaptureView(folder, "sens-lab-dpi");
            foreach (var button in _ui.GetComponentsInChildren<UnityEngine.UI.Button>())
                if (button.name == "CloseSensLab") button.onClick.Invoke();
            _ui.ShowProgress();
            yield return CaptureView(folder,"progress");
            foreach (var button in _ui.GetComponentsInChildren<UnityEngine.UI.Button>())
            {
                if (!button.name.StartsWith("TabBtn_")) continue;
                button.onClick.Invoke();
                yield return CaptureView(folder,button.name);
            }
            void Click(string name)
            {
                foreach (var button in _ui.GetComponentsInChildren<UnityEngine.UI.Button>())
                    if (button.name==name) { button.onClick.Invoke(); return; }
                throw new System.InvalidOperationException("QA missing button "+name);
            }
            int before=_profile.matchLogs.Count;
            Click("LogMatchBtn");
            yield return CaptureView(folder,"match");
            Click("MLSave");
            if (_profile.matchLogs.Count!=before)
            {
                Debug.LogError("QA FAIL empty match data");
                Application.Quit(6);
                yield break;
            }
            foreach(var field in _ui.GetComponentsInChildren<UnityEngine.UI.InputField>())
            {
                if(field.name=="MLContext") field.text="Teste";
                if(field.name=="MLHsInp") field.text="31,7";
            }
            Click("MLSave");
            var matches=_repo.LoadOrCreate().matchLogs;
            if (matches.Count!=before+1 || matches[before].headshotPct!=31.7f || matches[before].noCritical ||
                !matches[before].noAccuracy || matches[before].context!="Teste")
            {
                Debug.LogError("QA FAIL partial match data");
                Application.Quit(6);
                yield break;
            }
            _profile.matchLogs.RemoveAt(before);
            Debug.Log("QA MATCH OK: single metric, context and comma preserved");
            _ui.ShowHome();
            Click("Energy_3");
            Click("Feel_2");
            var checkedIn = CheckInAnalyzer.GetToday(_repo.LoadOrCreate(), DateTime.Now);
            if (checkedIn == null || checkedIn.energy != 3 || checkedIn.feeling != 2)
            {
                Debug.LogError("QA FAIL check-in persistence");
                Application.Quit(9);
                yield break;
            }
            Debug.Log("QA CHECKIN OK: energy=3 feeling=2 persisted");
            Click("Duration2");
            yield return CaptureView(folder,"custom");
            Click("Duration1");
            StartNewSession();
            _ui.UpdateTelemetryOverlay(true, new TelemetrySnapshot { avgFps = 240f, onePercentLowFps = 198f, medianFrameMs = 4.17f, relativeStutters = 0, mousePollingHz = 1000f }, true);
            yield return CaptureView(folder,"flick");
            _ui.UpdateTelemetryOverlay(false, default, false);
            _state = AppState.Paused;
            _drill.SetPaused(true);
            _ui.ShowPause();
            yield return CaptureView(folder,"paused");
            ResumeFromPause();
            for (int frame=0; frame<240; frame++) _drill.TickBlock(0.01f,false,frame % 50 == 49);
            _drill.AbortOrFinishEarly(true);
            yield return CaptureView(folder,"rest");
            Click("ExtendRestBtn");
            if (_restTimer != 21 || _rests.Current.requestedSec != 15)
            {
                Debug.LogError("QA FAIL extension");
                Application.Quit(14);
                yield break;
            }
            _restTimer = 11;
            StartNextBlock();
            var elapsed = _activeSession.blockResults[0].rest;
            if (elapsed.elapsedSec != 10 || elapsed.addedSec != 4 || !elapsed.skipped)
            {
                Debug.LogError("QA FAIL rest elapsed");
                Application.Quit(14);
                yield break;
            }
            Debug.Log("QA REST OK: extension=15, manual elapsed=4, early return");
            yield return CaptureView(folder,"track");
            _drill.AbortOrFinishEarly(false);
            _state = AppState.Menu;
            _drill.OnBlockFinished -= HandleBlockFinished;
            BlockResult actual = null;
            _drill.OnBlockFinished += r=>actual=r;
            foreach (SkillId id in SkillCatalog.AllSkills)
            {
                var meta = SkillCatalog.GetMeta(id);
                var b = new BlockSpec { skillId = id, gameAxis = meta.Axis, mode = meta.Mode, durationSec = 10, role = BlockRole.AdaptiveCore, totalBlocks = 15, blockIndex = (int)id };
                AdaptiveCoach.RefreshBlock(b,_profile);
                _ui.ShowHud(b);
                _drill.StartBlock(b,_profile);
                actual = null;
                for (int i=0; i<605 && _drill.IsRunning; i++)
                {
                    _drill.TickBlock(1/60f,meta.UsesContinuousBeam,!meta.UsesContinuousBeam && i%30==27);
                    if (i==15)
                    {
                        _ui.UpdateHud(b,9.75f,0,0,0,false,0,false,_drill.TaskHint);
                        if (id == SkillId.VAL_MICRO_HEAD || id == SkillId.VAL_ANGLE_PEEK || id == SkillId.VAL_REVEAL || id == SkillId.OW_DODGE_DUEL || id == SkillId.OW_VERTICAL_AERIAL)
                            yield return CaptureView(folder,id.ToString());
                    }
                    if (i%120 == 0) yield return null;
                }
                if (actual == null || actual.kinematics.shots < 1 ||
                    (id == SkillId.OW_REACQUIRE && actual.kinematics.recoveries < 1) ||
                    (SkillCatalog.NeedsStop(id) && actual.kinematics.qualified))
                {
                    Debug.LogError("QA FAIL " + id);
                    Application.Quit(2);
                    yield break;
                }
                Debug.Log("QA OK " + id + " shots=" + actual.kinematics.shots + " first=" + actual.kinematics.firstClicks);
                yield return null;
            }
            // Exercise every rotating assessment in the compiled player, including
            // the two modes without discrete first-click events.
            var sandbox = new UserProfile();
            sandbox.settings.sessionDurationMinutes=20;
            var checkedIds = new System.Collections.Generic.HashSet<SkillId>();
            for (int cycle=0; cycle<6; cycle++)
            {
                sandbox.sessionsStarted=cycle*3+1;
                var plan=AdaptiveCoach.BuildSessionPlan(sandbox,DateTime.UtcNow);
                foreach(var check in plan.blocks)
                {
                    if (check.role!=BlockRole.SkillCheck || !checkedIds.Add(check.skillId)) continue;
                    _drill.StartBlock(check,sandbox);
                    actual=null;
                    yield return DriveCheck(check,60);
                    if(actual!=null) AdaptiveCoach.UpdateProfileAfterBlock(sandbox,actual,DateTime.UtcNow);
                    if (actual==null || !sandbox.retentionProbes.Exists(h=>h.skillId==check.skillId))
                    {
                        Debug.LogError($"QA FAIL rotating {check.skillId}, shots={actual?.kinematics.shots}, first={actual?.kinematics.firstClicks}, kills={actual?.kinematics.kills}");
                        Application.Quit(11);
                        yield break;
                    }
                    Debug.Log($"QA ROTATING OK {check.skillId}");
                    yield return null;
                }
            }
            if (checkedIds.Count!=11)
            {
                Debug.LogError("QA FAIL rotation coverage");
                Application.Quit(12);
                yield break;
            }
            // Reproduce the actual reserved context tasks at three update rates.
            sandbox.settings.useCustomDuration=true;
            sandbox.settings.customDurationMinutes=14;
            sandbox.sessionsStarted=0;
            var contextPlan=AdaptiveCoach.BuildSessionPlan(sandbox,DateTime.UtcNow);
            foreach(var check in contextPlan.blocks)
            {
                if (check.role!=BlockRole.TransferCheck) continue;
                foreach(int hz in new[]{30,60,144})
                {
                    yield return null;
                    _drill.StartBlock(check,sandbox);
                    actual=null;
                    yield return DriveCheck(check,hz);
                    var reading=actual?.transfer;
                    if (reading==null || !reading.complete || !actual.kinematics.qualified ||
                        reading.primary<=0 || check.skillId==SkillId.OW_REACQUIRE && reading.count!=12)
                    {
                        Debug.LogError($"QA FAIL context {check.skillId} {hz} {actual?.kinematics.quality} "+JsonUtility.ToJson(reading));
                        Application.Quit(16);
                        yield break;
                    }
                    Debug.Log($"QA CONTEXT OK {check.skillId} {hz} Hz "+JsonUtility.ToJson(reading));
                }
            }
            // Test end-to-end ray queries using scene geometry and the actual movement controller.
            foreach (var id in new [] { SkillId.VAL_MICRO_HEAD, SkillId.VAL_REVEAL, SkillId.VAL_COUNTER_STRAFE, SkillId.VAL_FLICK_CONFIRM })
            {
                var spec = new BlockSpec { skillId=id,mode=SkillCatalog.GetMeta(id).Mode,durationSec=10,role=BlockRole.AdaptiveCore };
                AdaptiveCoach.RefreshBlock(spec,_profile);
                _drill.StartBlock(spec,_profile);
                var bot = UnityEngine.Object.FindAnyObjectByType<Gameplay.TargetBot>();
                bool moving = SkillCatalog.NeedsStop(id);
                actual = null;
                for (int i=0;i<601 && _drill.IsRunning;i++)
                {
                    int j = i%90;
                    int side = i/90%2==0?1:-1;
                    _rig.TestAxis = moving && _rig.transform.position.x*side<1.4f ? side : 0;
                    bool click = moving ? j==83 : i%30==28;
                    if (click) _rig.FaceTestPoint(id==SkillId.VAL_MICRO_HEAD && i/30%2==0 ? bot.TrackingCenter : bot.AimCenterWorld);
                    _drill.TickBlock(1/60f,false,click);
                }
                _rig.TestAxis=0;
                var k = actual.kinematics;
                Debug.Log($"QA CONTACT {id} hits={k.hits} shots={k.shots} bodyErrors={k.bodyErrors} invalid={k.invalidActions}");
                if (k.hits<1 || id==SkillId.VAL_MICRO_HEAD && (k.hits!=10 || k.bodyErrors!=10) ||
                    id==SkillId.VAL_FLICK_CONFIRM && (k.hits!=20 || k.firstClicks!=20))
                {
                    Debug.LogError("QA FAIL valid actions " + id);
                    Application.Quit(3);
                    yield break;
                }
                yield return null;
            }
            // Boundary case: the click on the frame that expires the old target must
            // never be forwarded to its replacement.
            var late = new BlockSpec { skillId=SkillId.VAL_MICRO_HEAD,
                mode=SkillCatalog.GetMeta(SkillId.VAL_MICRO_HEAD).Mode,durationSec=1.2f,role=BlockRole.AdaptiveCore };
            AdaptiveCoach.RefreshBlock(late,_profile);
            late.deadlineMs=495;
            _drill.StartBlock(late,_profile);
            actual=null;
            for (int i=0; i<80 && _drill.IsRunning; i++)
            {
                if (i==29 || i==54) _rig.FaceTestPoint(UnityEngine.Object.FindAnyObjectByType<Gameplay.TargetBot>().AimCenterWorld);
                _drill.TickBlock(1/60f,false,i==29 || i==54);
            }
            if (actual==null || actual.kinematics.timeouts!=1 || actual.kinematics.hits!=1 || actual.kinematics.shots!=1 ||
                actual.kinematics.firstClicks!=2 || !actual.kinematics.attempts[0].timeout || !actual.kinematics.attempts[1].hit)
            {
                Debug.LogError("QA FAIL deadline attribution");
                Application.Quit(5);
                yield break;
            }
            Debug.Log("QA DEADLINE OK: late click discarded, next target hit once");
            yield return null;
            // Feed the real ADS drill a sustained loss of zoom discipline after 48 s.
            var demo = new SessionPlan();
            for (int i=0;i<12;i++)
                demo.blocks.Add(new BlockSpec { skillId=SkillId.SHARED_ADS_PRECISION, mode=ExerciseMode.AdsScopeClick,
                    gameAxis=GameAxis.Shared, focusReasonPt="Prática de precisão com zoom",
                    role=BlockRole.AdaptiveCore, durationSec=96, totalBlocks=12, blockIndex=i, deterministicSeed=91 });
            var demoBlock=demo.blocks[0];
            var temporary=new UserProfile();
            AdaptiveCoach.RefreshBlock(demoBlock,temporary);
            _drill.StartBlock(demoBlock,temporary);
            actual=null;
            yield return null;
            var demoTarget=UnityEngine.Object.FindAnyObjectByType<Gameplay.TargetBot>();
            for (int f=0;f<5800 && _drill.IsRunning;f++)
            {
                bool click=f%30==29;
                _rig.TestZoom=(f/30)%(f<2880 ? 4 : 2)!=0;
                if (click) _rig.FaceTestPoint(demoTarget.AimCenterWorld);
                _drill.TickBlock(1f/60,false,click);
                if (f%400==0) yield return null;
            }
            _rig.TestZoom=false;
            var demoRest=new RestSchedule(demo,temporary.settings);
            if (actual==null || demoRest.Begin(actual).scheduledSec!=16)
            {
                Debug.LogError("QA FAIL recovery signal " + (actual==null ? "no result" :
                    $"{actual.kinematics.quality} hits={actual.kinematics.hits} shots={actual.kinematics.shots} " +
                    JsonUtility.ToJson(actual.recovery)));
                Application.Quit(14);
                yield break;
            }
            _ui.ShowRest(16,demoRest.Insight,demo.blocks[1],null,demoRest.Message);
            yield return CaptureView(folder,"recovery");
            demoRest.Finish(0);
            Debug.Log("QA RECOVERY OK: " + JsonUtility.ToJson(actual.recovery));
            // First exercise the actual priorities in the cloned profile at a second frame rate.
            _drill.OnBlockFinished += HandleBlockFinished;
            AbortToHome();
            int oldCount = _profile.totalSessionsCompleted;
            int previousTests = _profile.retentionProbes.Count;
            _profile.settings.allowSensVariability=false;
            _profile.settings.sessionDurationMinutes=30;
            _profile.settings.useCustomDuration=false;
            yield return SimulatePlan(30,120);
            yield return CaptureView(folder,"summary30");
            var after30 = _repo.LoadOrCreate();
            if (_activePlan.blocks.Exists(x=>x.role==BlockRole.TransferCheck))
            {
                int accepted=after30.transferVisits.FindAll(v=>v.session==_activePlan.sessionIndex).Count;
                if (accepted!=2 || after30.transferSerial!=_activePlan.transferSerial)
                {
                    foreach (var b in _activeSession.blockResults)
                        if (b.role==BlockRole.TransferCheck)
                            Debug.Log("QA context record "+b.skillId+" "+JsonUtility.ToJson(b.transfer));
                    Debug.LogError("QA FAIL context persistence "+accepted);
                    Application.Quit(17);
                    yield break;
                }
                Debug.Log("QA CONTEXT HISTORY OK "+accepted);
            }
            var history = _repo.LoadRecentSessions(1);
            float restTime = 0;
            if (history.Count > 0)
                foreach (var b in history[0].blockResults)
                    if (b.rest != null) restTime += b.rest.elapsedSec;
            if (restTime != 150 || after30.settings.fixedRestTimes)
            {
                Debug.LogError("QA FAIL persisted rest durations "+restTime);
                Application.Quit(14);
                yield break;
            }
            Debug.Log("QA REST HISTORY OK: 150 s, automatic option restored");
            if (after30.totalSessionsCompleted!=oldCount+1 || after30.retentionProbes.Count!=previousTests+6 ||
                _activeSession.blockResults.Count!=18 || _state!=AppState.Debrief)
            {
                Debug.LogError("QA FAIL 30 min persistence or qualification");
                Application.Quit(7);
                yield break;
            }
            // Neutralize ranks and run the 20-minute plan at 60 Hz.
            _profile.settings.sessionDurationMinutes=20;
            _profile.settings.useCustomDuration=false;
            _profile.settings.allowSensVariability=false;
            foreach(var id in SkillCatalog.AllSkills)
            {
                var state = _profile.GetSkill(id);
                state.ratingMu=50;
                state.lastValidTicks=0;
                state.validBlocks=3;
                state.measuredFlicks=0;
                state.retentionPairs=0;
            }
            _profile.settings.fixedPracticeTime=false;
            _profile.settings.doseFocusSkill=0;
            _ui.ShowProgress();
            Click("TabBtn_2");
            yield return CaptureView(folder,"dose-normal");
            Click("DoseFocus");
            if (_repo.LoadOrCreate().settings.doseFocusSkill!=(int)SkillId.VAL_MICRO_HEAD+1)
            {
                Debug.LogError("QA FAIL dose focus selection");
                Application.Quit(13);
                yield break;
            }
            yield return CaptureView(folder,"dose-preview");
            var toggle=Array.Find(_ui.GetComponentsInChildren<UnityEngine.UI.Toggle>(),t=>t.name=="DoseToggle");
            toggle.isOn=false;
            if (!_repo.LoadOrCreate().settings.fixedPracticeTime ||
                AdaptiveCoach.BuildSessionPlan(_profile,DateTime.UtcNow).blocks.Exists(b=>b.doseChangeSec!=0))
            {
                Debug.LogError("QA FAIL dose toggle");
                Application.Quit(11);
                yield break;
            }
            toggle.isOn=true;
            yield return SimulatePlan(20,60);
            yield return CaptureView(folder,"summary");
            var reloaded = _repo.LoadOrCreate();
            if (reloaded.totalSessionsCompleted != oldCount + 2 || _repo.LoadRecentSessions(2).Count != 2 ||
                reloaded.retentionProbes.Count!=previousTests+12 || _activeSession.blockResults.Count!=14 || _state!=AppState.Debrief)
            {
                Debug.LogError("QA FAIL session persistence or qualification");
                Application.Quit(4);
                yield break;
            }
            int verified=0;
            foreach (var h in reloaded.retentionProbes)
                if (h.sessionIndex==_activeSession.sessionIndex && h.doseArmSec!=0 && h.planVerified &&
                    h.doseTrialNumber>0 && h.doseCoreBlocks>0 &&
                    h.planDoseChangeSec==h.doseArmSec && Math.Abs(h.planSeconds-h.doseBaseSeconds-h.doseArmSec)<0.5f) verified++;
            if (verified==0 || reloaded.settings.fixedPracticeTime)
            {
                Debug.LogError("QA FAIL dose persistence");
                Application.Quit(12);
                yield break;
            }
            Debug.Log("QA DOSE OK: "+verified+" planned shifts verified after reload");
            _ui.ShowProgress();
            yield return CaptureView(folder,"progress-active");
            Click("TabBtn_1");
            yield return CaptureView(folder,"mistake-replay-active");
            Click("TabBtn_2");
            yield return CaptureView(folder,"skills-active");
            Click("TabBtn_3");
            yield return CaptureView(folder,"rhythm-active");
            Click("TabBtn_6");
            yield return CaptureView(folder,"contexts");
            var savedVisits=_profile.transferVisits;
            _profile.transferVisits=new System.Collections.Generic.List<TransferVisit>();
            for (int i=0;i<24;i++)
            foreach (var id in new[]{SkillId.VAL_REVEAL,SkillId.OW_REACQUIRE})
            {
                bool val=id==SkillId.VAL_REVEAL;
                bool gain=i>=8;
                int number=1+3*i;
                var r=new TransferReading {version=1,complete=true,count=val?36:20,special=val?12:10,
                    regularRate=val?(gain?21:18)/24f:gain?.72f:.59f,
                    specialRate=val?(gain?10:8)/12f:gain?.64f:.48f};
                r.precision=(r.specialRate*r.special+r.regularRate*(r.count-r.special))/r.count;
                r.primary=val?r.precision*r.count/65:r.precision;
                _profile.transferVisits.Add(new TransferVisit{serial=number,session=number,minutes=20,
                    protocol=AdaptiveCoach.Protocol,focus=TrainingFocus.Mixed,id=id,seed=TransferForm.Seed(number,id),
                    sensitivity=_profile.settings.owSensitivity,fov=_profile.settings.fovHorizontal,
                    reference=val?(gain?2.2f:1.8f):.58f,accuracy=.82f,reading=r,ticks=DateTime.UtcNow.AddDays(-72+3*i).Ticks});
            }
            Click("TabBtn_6");
            yield return CaptureView(folder,"contexts-example");
            _profile.transferVisits=savedVisits;
            Click("TabBtn_5");
            Click("SpacingSkill12");
            yield return CaptureView(folder,"spacing-rotation");
            var spacingToggle=Array.Find(_ui.GetComponentsInChildren<UnityEngine.UI.Toggle>(),t=>t.name=="SpacingToggle");
            spacingToggle.isOn=false;
            int spacingVisits=reloaded.retentionProbes.FindAll(h=>h.spacingVersion==1 && h.spacingEndTicks>0).Count;
            if (!_repo.LoadOrCreate().settings.disableSpacingPriority || spacingVisits<4)
            {
                Debug.LogError("QA FAIL spacing persistence "+spacingVisits);
                Application.Quit(15);
                yield break;
            }
            spacingToggle.isOn=true;
            // Temporary example only in the diagnostic profile. Restore before any further save.
            int countBefore=_profile.retentionProbes.Count, sessionsBefore=_profile.sessionsStarted;
            var previousChecks=_profile.retentionProbes;
            var microState=_profile.GetSkill(SkillId.VAL_MICRO_HEAD);
            long previousTime=microState.lastPracticedTicks;
            microState.lastPracticedTicks=0;
            _profile.retentionProbes=new System.Collections.Generic.List<RetentionProbeRecord>();
            for(int i=0;i<6;i++)
            for(int j=0;j<2;j++)
            {
                bool longer=i==0 || i==3 || i==5;
                float loss=j==0 || longer ? .12f : 0;
                var date=DateTime.UtcNow.AddDays(-99+i*19+j*(longer?2:1));
                int index=101+i*15+j;
                _profile.retentionProbes.Add(new RetentionProbeRecord {
                    role=BlockRole.SkillCheck,skillId=SkillId.VAL_MICRO_HEAD,sessionIndex=index,checkPosition=2,
                    protocol=AdaptiveCoach.Protocol,focus=TrainingFocus.Mixed,spacingVersion=1,spacingMinutes=20,
                    timestampTicks=date.Ticks,spacingEndTicks=date.AddMinutes(12).Ticks,
                    activeSeconds=45,value=1-loss,accuracy=.84f-loss*.3f,observations=60,
                    sensitivity=_profile.settings.owSensitivity,fov=_profile.settings.fovHorizontal,
                    planVerified=true,planSeconds=90,exposureSeconds=index*90,doseCoreBlocks=1,
                    hasSkillError=true,skillErrorRate=.12f+loss});
                _profile.sessionsStarted=index;
            }
            Click("SpacingSkill2");
            var early=SpacingCoach.Describe(_profile,SkillId.VAL_MICRO_HEAD,DateTime.UtcNow);
            yield return CaptureView(folder,"spacing-early");
            _profile.retentionProbes=previousChecks;
            _profile.sessionsStarted=sessionsBefore;
            microState.lastPracticedTicks=previousTime;
            if (!early.due || early.signalTicks==0 || early.Bonus!=1.2f)
            {
                Debug.LogError("QA FAIL spacing rotation");
                Application.Quit(15);
                yield break;
            }
            Debug.Log("QA ROTATION OK: sparse scheduled checks and provisional review");
            var flickState=_profile.GetSkill(SkillId.VAL_FLICK_CONFIRM);
            long lastBefore=flickState.lastPracticedTicks;
            flickState.lastPracticedTicks=0;
            for(int i=0;i<12;i++)
            for(int j=0;j<2;j++)
            {
                bool longer=i%4==0 || i%4==3;
                float loss=longer && j==1 ? .12f : 0;
                var date=DateTime.UtcNow.AddDays(-92+i*8+j*(longer?2:1));
                int index=100+i*3+i/4+j;
                _profile.retentionProbes.Add(new RetentionProbeRecord {
                    role=BlockRole.DailyCalibration, skillId=SkillId.VAL_FLICK_CONFIRM, sessionIndex=index,
                    protocol=AdaptiveCoach.Protocol,focus=TrainingFocus.Mixed,spacingVersion=1,spacingMinutes=20,
                    timestampTicks=date.Ticks,spacingEndTicks=date.AddMinutes(18).Ticks,
                    activeSeconds=65, value=2*(1-loss),accuracy=.82f-loss*.3f,observations=96,
                    sensitivity=_profile.settings.owSensitivity,fov=_profile.settings.fovHorizontal,
                    planVerified=true,planSeconds=90,exposureSeconds=index*90,doseCoreBlocks=1,
                    hasSkillError=true,skillErrorRate=.18f+loss,spacingClosing=2.12f});
                _profile.sessionsStarted=index;
            }
            Click("SpacingSkill0");
            var example=SpacingCoach.Describe(_profile,SkillId.VAL_FLICK_CONFIRM,DateTime.UtcNow);
            yield return CaptureView(folder,"spacing");
            _profile.retentionProbes.RemoveRange(countBefore,_profile.retentionProbes.Count-countBefore);
            _profile.sessionsStarted=sessionsBefore;
            flickState.lastPracticedTicks=lastBefore;
            if (!example.due || _repo.LoadOrCreate().settings.disableSpacingPriority)
            {
                Debug.LogError("QA FAIL spacing decision "+example.currentBand+" matches="+example.bands[1].matches);
                Application.Quit(15);
                yield break;
            }
            Debug.Log("QA SPACING OK: "+spacingVisits+" verified visits, simulated 48h priority, toggle restored");
            Debug.Log("QA PROFILE OK: "+reloaded.totalSessionsCompleted+" completed, "+reloaded.retentionProbes.Count+" assessments");
            // Only in the temporary QA profile. Verify opt-in, assignment,
            // interruption recovery, export and actual live-vs-stable gameplay.
            Click("TabBtn_7");
            Click("StudyAction");
            if (IndividualStudy.Latest(_profile)!=null) throw new InvalidOperationException("QA consent");
            Click("StudyAction");
            var selected=IndividualStudy.Latest(_profile);
            if (selected==null || selected.status!=StudyStatus.Active)
                throw new InvalidOperationException("QA study not enrolled");
            _ui.ShowHome();
            StartNewSession();
            yield return null;
            yield return DriveCheck(_activePlan.blocks[0],60);
            if (IndividualStudy.Latest(_repo.LoadOrCreate())?.days.Count!=1)
                throw new InvalidOperationException("QA allocation not persisted");
            AbortToHome();
            var savedStudy=IndividualStudy.Latest(_repo.LoadOrCreate());
            if (savedStudy.days.Count!=1 || savedStudy.Last.outcome!=StudyOutcome.Interrupted)
                throw new InvalidOperationException("QA dropped assignment");
            _ui.ShowProgress();
            Click("TabBtn_7");
            yield return CaptureView(folder,"study-active");
            Click("StudyAction");
            Click("StudyAction");
            Click("StudyExport");
            if (IndividualStudy.Latest(_profile).status!=StudyStatus.Stopped ||
                !File.Exists(Path.Combine(_repo.DataDir,"estudo_"+savedStudy.start+".json")))
                throw new InvalidOperationException("QA study export");
            _drill.OnBlockFinished-=HandleBlockFinished;
            var exampleProfile=new UserProfile();
            foreach(var arm in new[]{StudyArm.Live,StudyArm.Stable})
            {
                var block=new BlockSpec {skillId=SkillId.VAL_FLICK_CONFIRM,mode=SkillCatalog.GetMeta(SkillId.VAL_FLICK_CONFIRM).Mode,
                    gameAxis=GameAxis.Valorant,role=BlockRole.AdaptiveCore,studyArm=arm,individualStudy=true,durationSec=90};
                AdaptiveCoach.RefreshBlock(block,exampleProfile);
                _drill.StartBlock(block,exampleProfile);
                actual=null;
                yield return null;
                yield return DriveCheck(block,60);
                if(actual==null || actual.studyArm!=arm || (arm==StudyArm.Live)!=(actual.liveChanges>0))
                    throw new InvalidOperationException("QA in-block policy "+arm+" changes="+actual?.liveChanges);
                Debug.Log("QA INDIVIDUAL OK "+arm+" live changes="+actual.liveChanges);
            }
            _drill.OnBlockFinished+=HandleBlockFinished;
            // Unity removes the previous test bot at the end of this frame.
            yield return null;
            // Optional local visual preview of Valorant agent rig + hitbox calibration if openVaim is installed locally
            if (OpenVaimAgentPack.TryLoad() != null)
            {
                _drill.AllowExternalModels = true;
                string prevModel = _profile.settings.botModelName;
                _profile.settings.botModelName = "jett";
                var previewSpec = new BlockSpec { skillId = SkillId.VAL_MICRO_HEAD, gameAxis = GameAxis.Valorant, mode = ExerciseMode.PrecisionClick, durationSec = 10, role = BlockRole.AdaptiveCore };
                AdaptiveCoach.RefreshBlock(previewSpec, _profile);
                _ui.ShowHud(previewSpec);
                _drill.StartBlock(previewSpec, _profile);
                var agentBot = UnityEngine.Object.FindAnyObjectByType<Gameplay.TargetBot>();
                if (agentBot != null)
                {
                    agentBot.transform.position = new Vector3(0f, 0f, 6.2f);
                    _drill.TickBlock(1f / 60f, false, false);
                    _rig.FaceTestPoint(agentBot.AimCenterWorld - new Vector3(0f, 0.35f, 0f));
                    _ui.UpdateHud(previewSpec, 9.9f, 0, 0, 0, false, 0, false, "");
                    yield return CaptureView(folder, "valorant-agent-preview");
                    Debug.Log($"QA AGENT PREVIEW: headY={agentBot.AimCenterWorld.y:0.00}m effRadius={agentBot.EffectiveTargetRadius:0.000}m");
                }
                _drill.AbortOrFinishEarly(false);
                _profile.settings.botModelName = prevModel;
                _drill.AllowExternalModels = false;
            }
            Debug.Log("KINESIS QA COMPLETE");
            Application.Quit(0);
        }

        private IEnumerator SimulatePlan(int minutes,int hz)
        {
            Debug.Log($"QA START {minutes} min at {hz} Hz");
            StartNewSession();
            for (int n=0;n<_activePlan.blocks.Count;n++)
            {
                if (_state == AppState.Resting)
                {
                    _restTimer = 0;
                    StartNextBlock();
                }
                yield return null;
                var spec = _activePlan.blocks[n];
                yield return DriveCheck(spec,hz);
                var result = _activeSession.blockResults[n];
                if (spec.skillId==SkillId.VAL_FLICK_CONFIRM && spec.isStandardizedProbe)
                {
                    bool timingOk = result.kinematics.attempts.Count==130 &&
                        result.kinematics.attempts.TrueForAll(a=>Mathf.Abs(a.latencyMs-500f)<0.1f);
                    Debug.Log($"QA CLOCK {hz} Hz: {result.kinematics.attempts.Count} attempts, median {result.kinematics.firstClickMs} ms, valid={timingOk}");
                    if (!timingOk)
                    {
                        Debug.LogError("QA FAIL frame-dependent timing");
                        Application.Quit(8);
                        yield break;
                    }
                }
                Debug.Log($"QA PLAN {minutes}m {n} {spec.skillId} shots={result.kinematics.shots} expired={result.kinematics.timeouts} valid={result.kinematics.qualified} {result.kinematics.quality}");
            }
        }

        private IEnumerator DriveCheck(BlockSpec spec,int hz)
        {
            var bot = UnityEngine.Object.FindAnyObjectByType<Gameplay.TargetBot>();
            bool move = SkillCatalog.NeedsStop(spec.skillId) || spec.skillId==SkillId.OW_DODGE_DUEL;
            bool beam = SkillCatalog.GetMeta(spec.skillId).UsesContinuousBeam;
            _rig.TestZoom=spec.mode==ExerciseMode.AdsScopeClick;
            int cycle=hz*3/2;
            int startSide=spec.skillId==SkillId.VAL_REVEAL && spec.role==BlockRole.TransferCheck ?
                new TransferForm(spec.deterministicSeed,spec.durationSec).AtExit(0).side:1;
            int cadence = spec.deadlineMs > 0 ? Mathf.Clamp(Mathf.FloorToInt(spec.deadlineMs*0.0008f*hz),6,hz/2) : hz/2;
            for(int f=0; f<hz*200 && _drill.IsRunning;f++)
            {
                if (bot == null || !bot.IsTargetVisible)
                {
                    foreach (var cand in UnityEngine.Object.FindObjectsByType<Gameplay.TargetBot>(FindObjectsSortMode.None))
                        if (cand.IsTargetVisible) { bot = cand; break; }
                }
                int side = f/cycle%2==0?startSide:-startSide;
                _rig.TestAxis = move && _rig.transform.position.x*side<1.4f ? side : 0;
                bool holdWaiting = _drill.PendingHoldAnchorWorld.HasValue;
                bool click = !beam && !holdWaiting && (move ? f%cycle==cycle-hz/10 : f%cadence==cadence-1);
                if (holdWaiting) _rig.FaceTestPoint(_drill.PendingHoldAnchorWorld.Value);
                else if ((click || beam) && bot != null && bot.IsTargetVisible) _rig.FaceTestPoint(beam ? bot.TrackingCenter : bot.AimCenterWorld);
                _drill.TickBlock(1f/hz,beam,click);
                if(f%400==0) yield return null;
            }
            _rig.TestAxis=0;
            _rig.TestZoom=false;
        }

        private IEnumerator CaptureView(string folder,string name)
        {
            yield return null;
            var canvas = _ui.GetComponentInChildren<Canvas>();
            var cam = _rig.PlayerCamera;
            var surface = RenderTexture.GetTemporary(1280,720,24,RenderTextureFormat.ARGB32);
            var prev = RenderTexture.active;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 0.1f;
            cam.targetTexture = surface;
            Canvas.ForceUpdateCanvases();
            cam.Render();
            RenderTexture.active = surface;
            var screenshot = new Texture2D(1280,720,TextureFormat.RGB24,false);
            screenshot.ReadPixels(new Rect(0,0,1280,720),0,0);
            screenshot.Apply();
            File.WriteAllBytes(Path.Combine(folder,name+".png"),screenshot.EncodeToPNG());
            cam.targetTexture = null;
            RenderTexture.active = prev;
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            RenderTexture.ReleaseTemporary(surface);
            Destroy(screenshot);
        }
    }
}
