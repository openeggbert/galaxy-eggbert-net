using System;
using System.Globalization;
using GalaxyEggbert.Editor;
using System.Text;
using System.IO;
using Microsoft.Xna.Framework.Media;
using Microsoft.Xna.Framework.Input.Touch;
using Microsoft.Xna.Framework.Input;
using System.Collections.Generic;
using GalaxyEggbert.Def;
using GalaxyEggbert.Worlds;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

public sealed partial class GalaxyEggbertGame
{
    // GalaxyEggbertGame: the resume log, the main-menu demos and the player's recordings. Split out of GalaxyEggbertGame.cpp.

    private void ReadResumeLog()
    {
        string path = ResumeLog.FilePath();
        if (!File.Exists(path)) return;
        pendingResume_ = new FileInfo(path).Length <= 128 * 1024 * 1024 && ByteText.Read(path) is { } text
            ? ResumeLog.Parse(text, ResumeBuild()) : null;
        if (pendingResume_ == null) DeleteResumeFile();
    }

    private void ResetMissionInput()
    {
        positionTrail_.Clear();
        snapPending_ = false;
        stepGate_.Reset();
        stepRunsTick_ = practiceDeath_ = false;
        warpPanel_.Close();
        pendingCheatLetters_.Clear();
        debugVelocity_ = new();
        inputPad_.ResetMissionInput();
        inputPad_.SetJumpRight(saveData_.JumpRight);
        controlsHelp_ = new();
        menuConfirmWasDown_ = false;
        jumpKeyWasDown_ = actionKeyWasDown_ = pauseKeyWasDown_ = phaseReturnKeyWasDown_ = false;
        f4KeyWasDown_ = f5KeyWasDown_ = f6KeyWasDown_ = f7KeyWasDown_ = f8KeyWasDown_ = f12KeyWasDown_ = tabKeyWasDown_ = false;
        cameraModeKeyWasDown_ = fullscreenKeyWasDown_ = false;
        turnAroundDownWasHeld_ = false;
        turnAroundRemaining_ = turnAroundStartYaw_ = 0.0f;
        turnAroundDuration_ = 0.3f;
        touchQuietFrames_ = 0;
        mouseLookActive_ = false;
        lastMouseX_ = lastMouseY_ = 0;
        lookYawOffset_ = lookPitchOffset_ = lookVertical_ = 0.0f;
        cheatMenuShown_ = false;
        holdingCrate_ = graceWasInVehicle_ = false;
        wasPushingCrate_ = helicopterDeposited_ = false;
        activeMotorLoop_ = SoundChannel.SoundChannel0;
        mockeryVariant_ = BlupiController.AnimState.Stop;
        mockeryElapsed_ = 0.0f;
        mockerySounded_ = false;
        reusablePickup_ = new();
        cameraShake_ = new CameraShake();
        chaseZoom_ = 1.0f;
        chaseZoomLingerSeconds_ = 0.0f;
        cheatZoomStep_ = 0;
        bodyPitchRadians_ = 0.0f;
        bodyHasLast_ = false;
        activeCheats_.RemoveAll(name => name.StartsWith("zoom", StringComparison.Ordinal));
        accelLastState_ = false;
        accelWaitZero_ = true;
        blupiActiveClipName_ = "";
        blupiClipTimeSeconds_ = 0.0;
        phaseTimeSeconds_ = 0.0f;
        chaseCamera_.Reset(blupi_.GetYaw());
        cameraSmoothedInitialized_ = false;
        cameraTarget_ = new Vector3(blupi_.GetX(), blupi_.GetY() + 1.0f, blupi_.GetZ());
        camera_.SetLookAt(cameraTarget_ + new Vector3(0.0f, 1.0f, -5.0f), cameraTarget_);
        sound_.StopAll();
    }

    private void StartResumeLog()
    {
        ResetMissionInput();
        KeepLocalCheats();
        backCheckpoints_.Clear();
        backPending_ = backReplaying_ = markPending_ = recallPending_ = restartPending_ = replayPending_ = false;
        rewindPending_ = null;
        rewindLabelDrawn_ = false;
        markedTick_ = null;
        practiceLanding_ = null;
        instantReplay_.Clear();
        resumeLog_ = new();
        var start = resumeLog_.Start;
        start.Build = ResumeBuild();
        start.WorldPath = loadedMissionPath_;
        start.WorldHash = loadedMissionHash_;
        start.Mission = worldRuntime_.GetMissionNumber();
        start.Lives = interaction_.Lives();
        start.Speed = (int)gameSpeed_;
        start.Seed = missionSeed_;
        start.X = blupi_.GetX(); start.Y = blupi_.GetY(); start.Z = blupi_.GetZ(); start.Yaw = blupi_.GetYaw();
        start.QuickCheat = quickCheatEnabled_;
        start.OpenDoors = cheatDoors_;
        start.ShowSecret = cheatShowSecret_;
        start.Compass = cheatCompass_;
        start.Debug = cheatDebug_;
        start.Photo = cheatPhoto_;
        start.Freeze = cheatFreeze_;
        start.Xray = cheatXray_;
        start.Hitbox = cheatHitbox_;
        start.Trail = cheatTrail_;
        start.Ids = cheatIds_;
        start.Sounds = cheatSounds_;
        start.Chunks = cheatChunks_;
        start.Step = cheatStep_;
        start.Practice = cheatPractice_;
        start.Perf = cheatPerf_;
        start.Cascades = cheatCascades_;
        start.CheatsLocked = inputPad_.IsCheatEntryLockedForRun() ? 2 : inputPad_.IsCheatEntryLocked() ? 1 : 0;
        start.CameraMode = (int)cameraMode_;
        start.SaveData = SaveDataText();
        resumeTicks_ = 0;
        // A galaxy's mission too (BD-0119): its log names the galaxy's file, BeginResume() goes back
        // into the galaxy.
        recordingResume_ = !editorPlayTestActive_ && (loadedMissionPath_.Length != 0);
        missionStartPending_ = false;
        CaptureBackCheckpoint();
        CheckWarpSave("at the new world's start");
    }

    private bool BeginResume(ResumeLog log, bool inProcess = false)
    {
        var path = MissionWorldPath(log.Start.Mission);
        int galaxy = -1; // a mission of a player's galaxy (BD-0119) continues there, from its file
        if (log.Start.WorldPath != path)
        {
            var parsed = CustomWorldStorage.ParseGalaxyWorldPath(log.Start.WorldPath);
            if (parsed is { } place && place.Mission == log.Start.Mission)
            {
                galaxy = place.Gamer;
                path = log.Start.WorldPath;
            }
        }
        var bytes = ReadWorldBytes(path);
        if (bytes == null || !log.MatchesWorld(path, ResumeLog.HashBytes(bytes)))
        {
            Log("resume world differs or is unreadable; falling back to checkpoint.");
            DeleteResumeFile();
            return false;
        }
        if (!new WorldRuntime().LoadFromVwrBytes(Encoding.Latin1.GetBytes(bytes)))
        {
            DeleteResumeFile();
            return false;
        }
        resumeReplayBegan_ = Clock.Now;
        resumeReplayTotal_ = log.TickCount();
        resumeLog_ = log;
        var start = resumeLog_.Start;
        replayingResume_ = true;
        recordingResume_ = true;
        sound_.SetReplayMuted(true);
        // Leave the current music playing. Update() does not call UpdateMusic during replay;
        // the same world's track therefore carries on without stopping/restarting at tick zero.
        saveData_ = new SaveData();
        saveData_.Read(new StringReader(start.SaveData));
        galaxyGamer_ = galaxy;
        saveData_.GalaxyMode = galaxy >= 0;
        sound_.SetEnabled(saveData_.SoundEnabled);
        sound_.SetEffectsVolume((float)(saveData_.EffectsVolume) / 100.0f);
        quickCheatEnabled_ = start.QuickCheat;
        cheatDoors_ = start.OpenDoors;
        cheatShowSecret_ = start.ShowSecret;
        cheatCompass_ = start.Compass && kCheatsEnabled;
        cheatDebug_ = start.Debug && kCheatsEnabled;
        cheatPhoto_ = start.Photo && kCheatsEnabled;
        cheatFreeze_ = start.Freeze && kCheatsEnabled;
        cheatXray_ = start.Xray && kCheatsEnabled;
        cheatHitbox_ = start.Hitbox && kCheatsEnabled;
        cheatTrail_ = start.Trail && kCheatsEnabled;
        cheatIds_ = start.Ids && kCheatsEnabled;
        cheatSounds_ = start.Sounds && kCheatsEnabled;
        cheatChunks_ = start.Chunks && kCheatsEnabled;
        cheatStep_ = start.Step && kCheatsEnabled;
        cheatPractice_ = start.Practice && kCheatsEnabled;
        cheatPerf_ = start.Perf && kCheatsEnabled;
        cheatCascades_ = start.Cascades && kCheatsEnabled;
        inputPad_.RestoreCheatEntryLock(start.CheatsLocked != 0 && kCheatsEnabled,
            start.CheatsLocked == 2 && kCheatsEnabled);
        cameraMode_ = (CameraMode)(start.CameraMode);
        gameSpeed_ = (GameSpeed)start.Speed;
        editorPlayTestActive_ = false;
        // The save is the log's start's, as this world's load left it (a warp's: the progress untouched).
        loadKeepsProgress_ = true;
        LoadMission(start.Mission, bytes);
        loadKeepsProgress_ = false;
        interaction_.SetLives(start.Lives);
        PlaceBlupi(start.X, start.Y, start.Z);
        blupi_.SetYaw(start.Yaw);
        SetPhase(GamePhase.Play, true);
        ResetMissionInput();
        activeCheats_.RemoveAll(name => name == "compass");
        if (cheatCompass_) activeCheats_.Add("compass");
        activeCheats_.RemoveAll(name => name == "debug");
        if (cheatDebug_) activeCheats_.Add("debug");
        activeCheats_.RemoveAll(name => name == "fairplay");
        activeCheats_.RemoveAll(name => name == "honest");
        if (inputPad_.IsCheatEntryLocked())
            activeCheats_.Add(inputPad_.IsCheatEntryLockedForRun() ? "honest" : "fairplay");
        if (inProcess)
        {
            ApplyLocalCheats();
        }
        else
        {
            markedTick_ = null;
            practiceLanding_ = null;
            instantReplay_.Clear();
            activeCheats_.RemoveAll(name => name is "photo" or "freeze" or "xray" or "hitbox" or "trail" or "ids" or "sounds" or "chunks" or
                "step" or "practice" or "perf" or "cascades");
            if (cheatPhoto_) activeCheats_.Add("photo");
            if (cheatFreeze_) activeCheats_.Add("freeze");
            if (cheatXray_) activeCheats_.Add("xray");
            if (cheatHitbox_) activeCheats_.Add("hitbox");
            if (cheatTrail_) activeCheats_.Add("trail");
            if (cheatIds_) activeCheats_.Add("ids");
            if (cheatSounds_) activeCheats_.Add("sounds");
            if (cheatChunks_) activeCheats_.Add("chunks");
            if (cheatStep_) activeCheats_.Add("step");
            if (cheatPractice_) activeCheats_.Add("practice");
            if (cheatPerf_) activeCheats_.Add("perf");
            if (cheatCascades_) activeCheats_.Add("cascades");
            // A Continue becomes the start of a new in-process rewind history, with exactly
            // today's fresh-process defaults for state absent from the file format.
            KeepLocalCheats();
            backCheckpoints_.Clear();
        }
        replayRun_ = 0;
        replayRepeat_ = 0;
        resumeTicks_ = 0;
        // This frame's Draw() draws nothing (the world is mid-replay): keep it from being presented,
        // as Update() does for the replay's first 0.25 s.
        SuppressDraw();
        return true;
    }

    private void ReplayBatch()
    {
        var batchStart = Clock.Now;
        if (Env("GALAXY_REPLAY_DELAY_MS") is { } slow) System.Threading.Thread.Sleep(Math.Clamp(SaveData.Atoi(slow), 0, 100)); // for checks
        for (int i = 0; i < 600 && replayRun_ < resumeLog_.Runs.Count; ++i)
        {
            var run = resumeLog_.Runs[replayRun_];
            tickInput_ = run.Input.Clone(); // the tick may take keys out of it
            UpdateTick();
            ++resumeTicks_;
            if (++replayRepeat_ == run.Count)
            {
                replayRepeat_ = 0;
                ++replayRun_;
            }
            // At least one tick, at most 600 or about 12 ms. CNA's fixed-step catch-up loop
            // consumes finite clock debt and draws if any Update does not suppress it.
            if (Clock.Now - batchStart >= 0.012) break;
        }
        if (replayRun_ != resumeLog_.Runs.Count) return;
        replayingResume_ = false;
        sound_.SetReplayMuted(false);
        resumeAccelWarmStart_ = true;
        activeMotorLoop_ = SoundChannel.SoundChannel0;
        wasPushingCrate_ = false;
        // The first visible frame must not interpolate from the abandoned future (at >60 Hz).
        tickClock_ = 0.0;
        drawAlpha_ = 1.0f;
        previousEye_ = camera_.Position;
        previousTarget_ = cameraTarget_;
        previousBlupi_ = new Vector3(blupi_.GetX(), blupi_.GetY(), blupi_.GetZ());
        previousObjects_.Clear();
        RefreshTerrainMeshIfChanged();
        if (instantReplay_.Active && resumeTicks_ < instantReplay_.End)
        {
            // replay's rebuild reached its start: the rest plays visibly, one tick a tick
            // (InstantReplayTick()); what is held now (the letters of `replay`) does not skip it.
            instantReplay_.BeginVisible();
            replaySkip_.Hold();
            backReplaying_ = false;
            Log($"replay plays ticks {resumeTicks_} to {instantReplay_.End} again.");
            return; // an "honest" typed since then locks again as its letters replay
        }
        // "honest" typed in this run after the log was written: its cheats off again, locked.
        if (noCheatsForRun_ && !inputPad_.IsCheatEntryLockedForRun()) TurnCheatsOff(/*forRun=*/true);
        if (instantReplay_.Active) FinishInstantReplay(); // skipped: the rest ran fast to its end
        else if (backReplaying_) ReportRewind();
        if ((resumeSelftestSignature_.Count != 0))
        {
            var actual = ResumeCheckSignature();
            string different = string.Join(", ", resumeSelftestSignature_.Where(part => actual.GetValueOrDefault(part.Key) != part.Value).Select(part => part.Key));
            Report(different.Length == 0 ? "RESUME SELFTEST equal\n" : $"RESUME SELFTEST different: {different}\n");
            resumeSelftestSignature_.Clear();
            if ((different.Length != 0)) { autoplayExitCode_ = 1; Exit(); }
        }
    }

    // The rewind's end: its notice and, with GALAXY_BACK_CHECKPOINTS, the QA comparison with the
    // signature play had at this tick ("BACK SELFTEST equal at tick N").
    private void ReportRewind()
    {
        backReplaying_ = false;
        ShowDemoNotice(rewindNotice_);
        if (Env("GALAXY_BACK_CHECKPOINTS") != null)
        {
            var actual = ResumeCheckSignature();
            var expected = backCheckpoints_.GetValueOrDefault(resumeTicks_);
            bool equal = expected != null && expected.SequenceEqual(actual);
            Report($"BACK SELFTEST {(equal ? "equal" : "different")} at tick {resumeTicks_}\n");
            if (!equal)
            {
                foreach (var (name, value) in actual)
                    if (expected != null && expected.GetValueOrDefault(name) != value)
                        Console.WriteLine($"BACK difference {name}: {expected.GetValueOrDefault(name)} -> {value}");
                autoplayExitCode_ = 1;
                Exit();
            }
        }
        foreach (ulong tick in backCheckpoints_.Keys.Where(tick => tick > resumeTicks_).ToList()) backCheckpoints_.Remove(tick);
    }

    /// <summary>Values as the original's stream writes them, a space between: a recorded demo's end is compared by these texts.</summary>
    private static string Line(params object[] values) => string.Join(' ', values.Select(value => value switch
    {
        bool on => on ? "1" : "0",
        float number => StdText.G9(number),
        double number => StdText.General(number, 9),
        Enum name => Convert.ToInt64(name, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    }));

    /// <summary>The whole state of the game in words, a part a line: two runs that were the same have the same.</summary>
    private SortedDictionary<string, string> ResumeSignature()
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        int chosen = inputPad_.ChosenTypedCheat();
        result["cheat input"] = (inputPad_.IsCheatEntryLocked() ? "locked" : "allowed") + (chosen >= 0 ? $" chosen {chosen}" : "");
        result["debug overlay"] = Line(cheatDebug_, debugVelocity_.X, debugVelocity_.Y, debugVelocity_.Z);
        var b = blupi_;
        result["Blupi"] = string.Join(' ',
            Line(b.GetX(), b.GetY(), b.GetZ(), b.GetYaw(), b.GetVelocityY(), b.GetVehicleSpeed(), b.GetAnimState(), b.GetRawAnimIcon(),
                b.GetVehicleMode(), b.GetSecretPower(), b.GetTimeShield(), b.IsGhost(), b.IsInverted(), b.IsDeathLocked(), b.IsOnGround(),
                b.GetWaterGaugeLevel()),
            Line([.. b.GetMovementSignature().Cast<object>()]), Line(b.IsBallooned(), b.IsEcrased(), b.IsSuspended()));
        var i = interaction_;
        result["counters"] = Line(i.TreasuresCollected(), i.LifeEggCount(), i.Lives(), i.Key1Count(), i.Key2Count(), i.Key3Count(),
            i.DynamiteCount(), i.ExitReached());
        var objects = new StringBuilder();
        int index = 0;
        foreach (var obj in worldRuntime_.GetMobileObjects())
        {
            if (obj.Active)
                objects.Append(index).Append(':')
                    .Append(Line(obj.Type, obj.CurrentX, obj.CurrentY, obj.CurrentZ, obj.Phase, obj.PatrolStep, obj.PatrolTime)).Append('\n');
            ++index;
        }
        result["objects"] = objects.ToString();
        var world = worldRuntime_.GetWorld();
        ulong hash = 14695981039346656037ul;
        for (int z = 0; z < world.BlocksPerAxis; ++z)
            for (int y = 0; y < world.BlocksPerAxis; ++y)
                for (int x = 0; x < world.BlocksPerAxis; ++x) hash = unchecked((hash ^ world.GetBlock(x, y, z).RawValue) * 1099511628211ul);
        result["blocks"] = hash.ToString(CultureInfo.InvariantCulture);
        result["clocks"] = Line(phase_, fadeOutPhase_, phaseTimeSeconds_, worldRuntime_.GetAnimPhase(), gameSpeed_);
        var eye = camera_.Position;
        result["camera"] = Line(eye.X, eye.Y, eye.Z, cameraTarget_.X, cameraTarget_.Y, cameraTarget_.Z, lookYawOffset_, lookPitchOffset_, chaseZoom_);
        result["Hide trail"] = string.Concat(hideGhosts_.Select(ghost => Line(ghost.Clip, ghost.ClipSeconds, ghost.AgeTicks) + "\n"));
        return result;
    }

    /// <summary>GALAXY_RESUME_SELFTEST=tick: resumes from the log at that tick and compares, for checks.</summary>
    private void CheckResumeSelftest()
    {
        if (resumeSelftestDone_ || Env("GALAXY_RESUME_SELFTEST") is not { } at || !ulong.TryParse(at, out ulong tick) || resumeTicks_ != tick) return;
        resumeSelftestDone_ = true;
        resumeSelftestSignature_ = ResumeCheckSignature();
        if (ResumeLog.Parse(resumeLog_.Serialize(), ResumeBuild()) is { } parsed && BeginResume(parsed, true)) return;
        Report("RESUME SELFTEST different: log could not be restored\n");
        autoplayExitCode_ = 1;
        Exit();
    }

    /// <summary>A check's result: on the console and in the autoplay's trace.</summary>
    private void Report(string line)
    {
        Console.Write(line);
        autoplayTrace_?.Write(line);
    }

    private float ResumeReplaySeconds() => (float)(Clock.Now - resumeReplayBegan_);

    /// <summary>GALAXY_BACK_CHECKPOINTS=tick,tick: keeps the state there, to compare a rewind with it.</summary>
    private void CaptureBackCheckpoint()
    {
        if (Env("GALAXY_BACK_CHECKPOINTS") is not { } list) return;
        foreach (string text in list.Split(','))
            if (ulong.TryParse(text, out ulong tick) && tick == resumeTicks_) backCheckpoints_[tick] = ResumeCheckSignature();
    }

    /// <summary>The state with what no recorded demo's end holds: the cheats added later.</summary>
    private SortedDictionary<string, string> ResumeCheckSignature()
    {
        var result = ResumeSignature();
        result["cheat toggles"] = Line(cheatTrail_, cheatIds_, cheatSounds_, cheatChunks_, cheatFps_, cheatZoomStep_, blupi_.GetCheatSuperBlupi(),
            quickCheatEnabled_, cheatDoors_, cheatShowSecret_, cheatCompass_, cheatPhoto_, cheatFreeze_, cheatFreecam_, cheatXray_, cheatHitbox_,
            inputPad_.IsCheatEntryLockedForRun(), cameraMode_, cheatStep_, cheatPractice_, cheatPerf_, cheatCascades_,
            string.Join(' ', activeCheats_.Select(ByteText.Quote)));
        result["free camera"] = Line(freecamYaw_, freecamPitch_, freecamReturnEye_.X, freecamReturnEye_.Y, freecamReturnEye_.Z,
            freecamReturnTarget_.X, freecamReturnTarget_.Y, freecamReturnTarget_.Z);
        result["position trail"] = string.Concat(positionTrail_.Points.Select(p => Line(p.X, p.Y, p.Z) + "\n"));
        result["cheat keyboard"] = inputPad_.CheatKeys().StateSignature();
        result["controls help"] = Line(controlsHelp_.Shown, controlsHelp_.Cheats, controlsHelp_.Page);
        result["step gate"] = Line(stepGate_.HeldTicks);
        result["warp panel"] = warpPanel_.StateSignature();
        return result;
    }

    private string? TimelineCheatRefusal()
    {
        if (ReplayRunning()) return "replay";
        if (demoActive_ || demoRecording_ || demoRecordArmed_) return "demo";
        if (editorPlayTestActive_) return "editor play-test";
        if (NetMatchActive()) return "network match";
        if (phase_ != GamePhase.Play ||
            fadeOutPhase_ != GamePhase.None ||
            interaction_.ExitReached() || winCheerActive_) return "mission ending or not in Play";
        if (!recordingResume_ || missionStartPending_) return "no mission log";
        return null;
    }

    // back/recall/restart/practice (and replay, @p replay): RewindToTick() (StartInstantReplay())
    // once the next frame has drawn "Loading.." over the picture (rewindPending_); at once in an
    // autoplay, which draws one frame in 30.
    private void ArmRewind(ulong target, string notice, bool replay = false)
    {
        if (autoplay_ != null)
        {
            if (replay) StartInstantReplay();
            else RewindToTick(target, notice);
            return;
        }
        rewindPending_ = new PendingRewind(target, notice, replay);
        rewindLabelDrawn_ = false;
        rewindWaitUpdates_ = 0;
    }

    private void RewindToTick(ulong target, string notice)
    {
        var log = resumeLog_.Clone();
        target = Math.Min(target, log.TickCount());
        var removed = log.DropLastTicks(log.TickCount() - target);
        if (BeginResume(log, true))
        {
            backReplaying_ = true;
            rewindNotice_ = notice;
            if (markedTick_ != null && target < markedTick_.Value) markedTick_ = null;
            if (practiceLanding_ != null && target < practiceLanding_.Value) practiceLanding_ = null;
            Log($"{notice} removed {removed} ticks, replay to {target}.");
        }
        else ShowDemoNotice(notice + ": world changed; cannot rewind");
    }

    // ---- replay (brief D): the last ten seconds again (TimelineCheats.hpp InstantReplay) ----

    private void StartInstantReplay()
    {
        var log = instantReplay_.Begin(resumeLog_);
        // The mark and practice's landing stay: the replay ends where it began.
        if (BeginResume(log, true))
        {
            backReplaying_ = true; // the picture with "Loading.." stays up while it rebuilds
            rewindNotice_ = "replay";
            Log($"replay rebuilds to tick {instantReplay_.Start} of {instantReplay_.End}.");
        }
        else
        {
            instantReplay_.Clear();
            ShowDemoNotice("replay: world changed; cannot replay");
        }
    }

    private bool ReplaySkipPressed()
    {
        // The device's live input, never recorded: Escape, Enter (a gamepad's A, Start), Space (B, X),
        // the mouse's left button, a finger; the autoplay's keys and pointer instead of the device's.

        bool down = false;
        if (autoplay_ != null)
        {
            down = autoplayKeys_.IsKeyDown(Keys.Escape) || autoplayKeys_.IsKeyDown(Keys.Enter) ||
                autoplayKeys_.IsKeyDown(Keys.Space) || (autoplayPointer_.Pointer && autoplayPointer_.PointerDown);
        }
        else if (!SuppressLiveInput())
        {
            var keys = ReadKeyboardState(false);
            down = keys.IsKeyDown(Keys.Escape) || keys.IsKeyDown(Keys.Enter) || keys.IsKeyDown(Keys.Space) ||
                ReadMouseState(false).LeftButton == ButtonState.Pressed;
            foreach (var touch in TouchPanel.GetState())
                down = down || touch.State == TouchLocationState.Pressed ||
                touch.State == TouchLocationState.Moved;
        }
        return replaySkip_.Update(down);
    }

    private void InstantReplayTick()
    {
        pendingCheatLetters_.Clear(); // live typing is not the replay's
        if (ReplaySkipPressed())
        {
            SkipInstantReplay();
            return;
        }
        if (instantReplay_.Next() is { } input)
        {
            tickInput_ = input.Clone();
            UpdateTick();
            // Appended as it plays: the log ends as the original did.
            resumeLog_.Append(tickInput_);
            ++resumeTicks_;
        }
        if (instantReplay_.Done) FinishInstantReplay();
    }

    private void SkipInstantReplay()
    {
        // The rest fast and unseen to the same end: the whole original log, the resume replay's cursor
        // where the visible one stands (its ticks so far equal the original's).
        var (run, repeat) = InstantReplay.Cursor(instantReplay_.Original, resumeTicks_);
        resumeLog_ = instantReplay_.Original.Clone();
        replayRun_ = run;
        replayRepeat_ = repeat;
        instantReplay_.EndVisible();
        replayingResume_ = true;
        backReplaying_ = true; // the last picture stays, no loading screen
        resumeReplayBegan_ = Clock.Now;
        resumeReplayTotal_ = instantReplay_.End;
        sound_.SetReplayMuted(true);
        SuppressDraw();
        Log($"replay skipped at tick {resumeTicks_}.");
    }

    private void FinishInstantReplay()
    {
        bool logEqual = resumeLog_.Start == instantReplay_.Original.Start &&
            resumeLog_.Runs.Count == instantReplay_.Original.Runs.Count &&
            resumeLog_.Runs.Zip(instantReplay_.Original.Runs).All(pair => pair.First.Count == pair.Second.Count && pair.First.Input.Same(pair.Second.Input));
        ulong ticks = instantReplay_.End;
        instantReplay_.Clear();
        rewindNotice_ = "replay";
        ReportRewind();
        if (Env("GALAXY_BACK_CHECKPOINTS") != null)
        {
            string line = "REPLAY LOG " + (logEqual ? "equal" : "different") + " (" +
                resumeLog_.TickCount() + " of " + ticks +
                " ticks)\n";
            Report(line);
            if (!logEqual || resumeLog_.TickCount() != ticks)
            {
                autoplayExitCode_ = 1;
                Exit();
            }
        }
    }

    // ---- warp (brief D): WarpPanel.hpp ----

    private void OpenWarpPanel()
    {
        warpPanel_.Open(WarpPanel.BuildWarpRows(mission => File.Exists(MissionPath(mission)), galaxyGamer_ >= 0), Tr("Cancel"));
        inputPad_.CheatKeys().Close();
        inputPad_.ResetTouchState();
        mouseLookActive_ = false;
    }

    private string SaveDataText()
    {
        using var memory = new StringWriter { NewLine = "\n" };
        saveData_.Write(memory);
        return memory.ToString();
    }

    private void WarpTo(int mission)
    {
        // A replayed log never holds this tick (the load ends the world's log before the tick is kept).
        if (ReplayRunning()) return;
        if (Env("GALAXY_WARP_CHECK") != null)
        {
            warpSaveCheck_ = (ByteText.Read(UserPath("savedata.txt")) ?? "", SaveDataText());
        }
        Log($"warp to mission {mission} (the progress as it is).");
        // As its door would (LoadMission()), with nothing of the player's progress set or saved.
        loadKeepsProgress_ = true;
        LoadMission(mission);
        loadKeepsProgress_ = false;
        ShowDemoNotice("warp " + Std.ToString(mission));
    }

    // opt-in QA: file, memory
    /// <summary>GALAXY_WARP_CHECK: whether a warp left the player's progress as it was.</summary>
    private void CheckWarpSave(string when)
    {
        if (warpSaveCheck_ is not { } before) return;
        string path = UserPath("savedata.txt"), file = ByteText.Read(path) ?? "";
        bool equal = file == before.File && SaveDataText() == before.Memory;
        Report($"WARP SAVEDATA {(equal ? "equal" : "different")} {when} ({path}, {file.Length} bytes, and in memory)\n");
        if (!equal) autoplayExitCode_ = 1;
    }

    // The autoplay's `hash` outside a network match: a hash of each part of the world's state.
    /// <summary>The autoplay's `hash`: a hash of each part of the world, but the camera and the cheats' input.</summary>
    private void LogWorldHash()
    {
        var parts = ResumeSignature().Where(part => part.Key is not ("camera" or "cheat input" or "debug overlay"));
        Report("WORLD HASH" + string.Concat(parts.Select(part => $" {part.Key}={ResumeLog.HashBytes(part.Value)}")) + "\n");
    }

    // ---- Main-menu demos (DemoReplay.hpp) ----

    // `--record-demo <file>` with `--mission` (and `--autoplay` for a scripted one): records the
    // mission from its start as a main-menu demo (DemoReplay.hpp) until Escape, the mission's
    // end, the autoplay's end, `--demo-ticks N` or the window closing, writes it and exits.
    // F-keys and Tab (game speed) are left out of the recording. tools/record_demo.sh.
    public void EnableDemoRecording(string path, int maxTicks, string title)
    {
        demoRecordPath_ = path;
        demoRecordMaxTicks_ = Std.Max(0, maxTicks);
        demoRecordTitle_ = title;
        demoRecordArmed_ = (path.Length != 0);
    }

    // `--verify-demo <file>`: replays that demo at once, undrawn and silent, compares its end
    // state with the recorded one and exits (code 0 when equal). tools/verify_demos.sh.
    public void EnableDemoVerify(string path)
    {
        demoVerifyPath_ = path;
        demoVerifyPending_ = demoVerifying_ = true;
        // One fixed step per tick as fast as the machine goes, undrawn (UpdateDemo()).
        IsFixedTimeStep = false;
    }

    // SaveData::Save() unless a resume reconstruction or a demo is playing.
    private void SavePlayerData()
    {
        // A resume reconstruction or a replay replays settings already saved; a demo is not the
        // player's game.
        if (ReplayRunning() || demoActive_) return;
        saveData_.Save();
    }

    private int CountDemos()
    {
        // The ten positions (the original's demo200 ... while files exist); an empty one is skipped.
        return kDemoSlotCount;
    }

    // Which file demo position @p slot plays: the player's recording if it is there.
    private string DemoSlotPath(int slot)
    {
        var own = UserDemoPath(slot);
        return File.Exists(own) ? own : DemoPath(slot);
    }

    private DemoLiveInput ReadDemoLiveInput(bool fromTickInput)
    {

        DemoLiveInput live = new();
        (live.KeyEvents, demoKeyEvents_) = (demoKeyEvents_, live.KeyEvents);
        var addTouch = (int state) => {
            if (state == (int)TouchLocationState.Pressed)
            {
                ++live.Touches;
                ++live.TouchPresses;
            }
            else if (state == (int)TouchLocationState.Moved)
            {
                ++live.Touches;
            }
        };
        if (fromTickInput)
        {
            // The menu's own live capture (CaptureInput()).
            live.Keys = [.. tickInput_.Keys];
            live.MouseX = tickInput_.MouseX;
            live.MouseY = tickInput_.MouseY;
            live.Wheel = tickInput_.Wheel;
            live.MouseButtons = tickInput_.Buttons;
            foreach (var touch in tickInput_.Touches) addTouch(touch.State);
        }
        else
        {
            // During a demo the game reads the recording; the player is read here only.
            foreach (var key in ReadKeyboardState(false, mergeGamepad: false).GetPressedKeys()) live.Keys.Add((int)key);
            live.Keys.Sort();
            var mouse = Mouse.GetState();
            live.MouseX = mouse.X;
            live.MouseY = mouse.Y;
            live.Wheel = mouse.ScrollWheelValue;
            ButtonState[] buttons = [mouse.LeftButton, mouse.MiddleButton,
                mouse.RightButton, mouse.XButton1, mouse.XButton2];
            for (uint i = 0; i < 5; ++i)
                if (buttons[i] == ButtonState.Pressed) live.MouseButtons |= 1u << (int)i;
            foreach (var touch in TouchPanel.GetState()) addTouch((int)touch.State);
        }
        live.PadButtons = (uint)GamepadInput.Keys(ReadGamepadFrame());
        return live;
    }

    private bool StartDemo(int number)
    {
        // The player's recording of this position (BD-0116), else -- or when it cannot be played --
        // the shipped demo.
        var own = UserDemoPath(number);
        if (File.Exists(own) && StartDemoFile(own, number)) return true;
        return StartDemoFile(DemoPath(number), number);
    }

    // The world file a demo plays in: the campaign's, or a galaxy's (BD-0119) -- the recording
    // player's, else (a demo shared with its galaxy, maybe from another platform) any player's
    // galaxy whose world has the recording's hash; @p galaxy is that player, -1 the campaign.
    // A galaxy found under another path becomes the demo's own (demo.log.start.worldPath).
    /// <summary>The file of the world a demo was recorded in: the campaign's, or the galaxy of a player that has the same world.</summary>
    private static string ResolveDemoWorld(DemoRecording demo, out int galaxy)
    {
        var start = demo.Log.Start;
        galaxy = -1;
        string campaign = MissionWorldPath(start.Mission);
        if (start.WorldPath == campaign || !CustomWorldStorage.IsGalaxyMission(start.Mission)) return campaign;
        var named = CustomWorldStorage.ParseGalaxyWorldPath(start.WorldPath);
        // A recording from another computer names that computer's folder: the player's part is the same.
        for (int g = 0; g < 3 && named == null && demo.WorldBytes != null; ++g)
        {
            string local = CustomWorldStorage.GalaxyWorldPath(g, start.Mission);
            if (start.WorldPath.EndsWith(local[local.LastIndexOf("/gamer", StringComparison.Ordinal)..], StringComparison.Ordinal)) named = (g, start.Mission);
        }
        int player = named is { } place && place.Mission == start.Mission ? place.Gamer : -1;
        List<int> players = player >= 0 ? [player] : [];
        players.AddRange(Enumerable.Range(0, 3).Where(g => g != player));
        foreach (int g in players)
        {
            string path = CustomWorldStorage.GalaxyWorldPath(g, start.Mission);
            if (ReadWorldBytes(path) is not { } bytes || ResumeLog.HashBytes(bytes) != start.WorldHash) continue;
            galaxy = g;
            start.WorldPath = path;
            return path;
        }
        if (player < 0) return campaign;
        galaxy = player; // its world changed or is gone: reported as such
        return start.WorldPath;
    }

    private bool StartDemoFile(string path, int number, bool collection = false)
    {

        // Everything is checked before anything of the player's is touched.
        DemoRecording demo = new();
        var status = ReadWorldBytes(path) is { } text
            ? DemoReplay.ParseDemo(text, DemoReplay.kDemoSimulationRevision, out demo, collection) : DemoLoadStatus.Missing;
        string? world = null;
        string worldPath = "";
        bool ownWorld = false;
        int demoGalaxy = -1; // a recording made in a player's galaxy plays from its file
        if (status == DemoLoadStatus.Ok)
        {
            worldPath = ResolveDemoWorld(demo, out demoGalaxy);
            world = ReadWorldBytes(worldPath);
            status = DemoReplay.DemoWorldStatus(demo, worldPath, world);
            if (status == DemoLoadStatus.OwnWorld)
            {
                status = DemoLoadStatus.WorldMissing;
                if (DemoReplay.CacheDemoWorld(demo) is { } cached)
                {
                    worldPath = cached;
                    world = demo.WorldBytes;
                    ownWorld = true;
                    status = DemoLoadStatus.Ok;
                }
            }
            if (status == DemoLoadStatus.Ok && !new WorldRuntime().LoadFromVwrBytes(Encoding.Latin1.GetBytes(world!))) status = DemoLoadStatus.WorldMissing;
        }
        if (status != DemoLoadStatus.Ok)
        {
            if (collection) demoSlotsMessage_ = Tr(DemoLoadStatusText(status));
            Log($"demo {path} skipped: {DemoLoadStatusText(status)}.");
            return false;
        }

        if (!demoActive_)
        {
            // The player's own state, put back by StopDemo().
            demoSaved_.SaveData = saveData_;
            demoSaved_.CameraMode = (int)cameraMode_;
            demoSaved_.GameSpeed = gameSpeed_;
            demoSaved_.QuickCheat = quickCheatEnabled_;
            demoSaved_.OpenDoors = cheatDoors_;
            demoSaved_.ShowSecret = cheatShowSecret_;
            demoSaved_.Compass = cheatCompass_;
            demoSaved_.Debug = cheatDebug_;
            demoSaved_.Photo = cheatPhoto_;
            demoSaved_.Freeze = cheatFreeze_;
            demoSaved_.Xray = cheatXray_;
            demoSaved_.Hitbox = cheatHitbox_;
            demoSaved_.Trail = cheatTrail_;
            demoSaved_.Ids = cheatIds_;
            demoSaved_.Sounds = cheatSounds_;
            demoSaved_.Chunks = cheatChunks_;
            demoSaved_.Step = cheatStep_;
            demoSaved_.Practice = cheatPractice_;
            demoSaved_.Perf = cheatPerf_;
            demoSaved_.Cascades = cheatCascades_;
            demoSaved_.CheatsLocked = inputPad_.IsCheatEntryLocked();
            demoSaved_.CheatsLockedForRun = inputPad_.IsCheatEntryLockedForRun();
            demoSaved_.Lives = interaction_.Lives();
            demoSaved_.ActiveCheats = [.. activeCheats_];
            demoSaved_.GalaxyGamer = galaxyGamer_;
        }
        demoCollectionPlayback_ = collection;
        demoActive_ = true;
        demoSessionLive_ = demoEndRequested_ = demoStopRequested_ = menuInputLatched_ = false;
        demo_ = demo;
        demoNumber_ = number;
        demoRun_ = 0;
        demoRepeat_ = 0;
        demoTicks_ = 0;
        var start = demo_.Log.Start;

        // The recording's profile (its hub doors, last world, controls), heard and drawn with the
        // player's own sound, volumes and display settings. Never saved.
        SaveData profile = new();
        profile.Read(new StringReader(start.SaveData));
        var own = demoSaved_.SaveData;
        profile.SoundEnabled = own.SoundEnabled;
        profile.EffectsVolume = own.EffectsVolume;
        profile.MusicVolume = own.MusicVolume;
        profile.TerrainRelief = own.TerrainRelief;
        profile.EffectsLevel = own.EffectsLevel;
        profile.Fullscreen = own.Fullscreen;
        profile.GalaxyMode = demoGalaxy >= 0;
        saveData_ = profile;
        galaxyGamer_ = demoGalaxy;
        sound_.SetReplayMuted(demoVerifying_);
        sound_.SetEnabled(saveData_.SoundEnabled);
        sound_.SetEffectsVolume((float)(saveData_.EffectsVolume) / 100.0f);
        ApplyMusicVolume();

        // The recorded start, as BeginResume() sets up a resume's.
        quickCheatEnabled_ = start.QuickCheat;
        cheatDoors_ = start.OpenDoors;
        cheatShowSecret_ = start.ShowSecret;
        cheatCompass_ = start.Compass && kCheatsEnabled;
        cheatDebug_ = start.Debug && kCheatsEnabled;
        cheatPhoto_ = start.Photo && kCheatsEnabled;
        cheatFreeze_ = start.Freeze && kCheatsEnabled;
        cheatXray_ = start.Xray && kCheatsEnabled;
        cheatHitbox_ = start.Hitbox && kCheatsEnabled;
        cheatTrail_ = start.Trail && kCheatsEnabled;
        cheatIds_ = start.Ids && kCheatsEnabled;
        cheatSounds_ = start.Sounds && kCheatsEnabled;
        cheatChunks_ = start.Chunks && kCheatsEnabled;
        cheatStep_ = start.Step && kCheatsEnabled;
        cheatPractice_ = start.Practice && kCheatsEnabled;
        cheatPerf_ = start.Perf && kCheatsEnabled;
        cheatCascades_ = start.Cascades && kCheatsEnabled;
        inputPad_.RestoreCheatEntryLock(start.CheatsLocked != 0 && kCheatsEnabled,
            start.CheatsLocked == 2 && kCheatsEnabled);
        cameraMode_ = (CameraMode)(start.CameraMode);
        gameSpeed_ = GameSpeed.Normal;
        editorPlayTestActive_ = false;
        controlsHelp_ = new();
        cheatMenuShown_ = false;
        LoadMission(start.Mission, world, worldPath); // the demo's seed, nothing saved, no resume log
        interaction_.SetLives(start.Lives);
        PlaceBlupi(start.X, start.Y, start.Z);
        blupi_.SetYaw(start.Yaw);
        SetPhase(GamePhase.Play, /*bypassFade=*/true);
        ResetMissionInput();
        activeCheats_.Clear();
        if (cheatPhoto_) activeCheats_.Add("photo");
        if (cheatFreeze_) activeCheats_.Add("freeze");
        if (cheatXray_) activeCheats_.Add("xray");
        if (cheatHitbox_) activeCheats_.Add("hitbox");
        if (cheatTrail_) activeCheats_.Add("trail");
        if (cheatIds_) activeCheats_.Add("ids");
        if (cheatSounds_) activeCheats_.Add("sounds");
        if (cheatChunks_) activeCheats_.Add("chunks");
        if (cheatStep_) activeCheats_.Add("step");
        if (cheatPractice_) activeCheats_.Add("practice");
        if (cheatPerf_) activeCheats_.Add("perf");
        if (cheatCascades_) activeCheats_.Add("cascades");
        if (cheatCompass_) activeCheats_.Add("compass");
        if (cheatDebug_) activeCheats_.Add("debug");
        if (inputPad_.IsCheatEntryLocked()) activeCheats_.Add("fairplay");
        // What is held as it starts (the click on Demo, say) cannot stop it.
        if (!demoVerifying_) demoLastLive_ = ReadDemoLiveInput(false);
        demoSessionLive_ = true;
        if (ownWorld) ShowDemoNotice(Tr(DemoLoadStatusText(DemoLoadStatus.OwnWorld)));
        Log($"demo {path} \"{demo_.Title}\": mission {start.Mission}, {demo_.Log.TickCount()} ticks.");
        return true;
    }

    // The demos after demoNumber_ in turn (DemoOrderAfter()); false when none can play.
    private bool StartNextDemo()
    {
        foreach (int number in DemoOrderAfter(demoNumber_, CountDemos()))
        {
            if (StartDemo(number)) return true;
        }
        return false;
    }

    // One recorded tick; false when the demo ended (EndOfDemo() or StopDemo() ran).
    private bool DemoTick()
    {
        if (demoRun_ >= demo_.Log.Runs.Count)
        {
            EndOfDemo();
            return false;
        }
        var run = demo_.Log.Runs[demoRun_];
        uint count = run.Count;
        tickInput_ = run.Input.Clone(); // the tick may take keys out of it
        try
        {
            UpdateTick();
        }
        catch (Exception error)
        {
            // A failure inside the replayed game takes the player back to the menu, never further.
            Log($"demo {demoNumber_} failed: {error.Message}");
            if (demoVerifying_)
            {
                Console.WriteLine($"DEMO VERIFY {demoVerifyPath_}: failed");
                autoplayExitCode_ = 1;
                Exit();
                return false;
            }
            StopDemo();
            return false;
        }
        ++demoTicks_;
        if (++demoRepeat_ == count)
        {
            demoRepeat_ = 0;
            ++demoRun_;
        }
        if (demoEndRequested_ || demoRun_ >= demo_.Log.Runs.Count)
        {
            EndOfDemo();
            return false;
        }
        return true;
    }

    private void UpdateDemo()
    {
        if (demoVerifying_)
        {
            for (int i = 0; i < 600 && DemoTick(); ++i) {}
            SuppressDraw();
            return;
        }
        // TreatEvent(): a new key or button stops the demo, a mouse movement does not.
        var live = ReadDemoLiveInput(false);
        bool pressed = DemoLiveInput.NewPress(demoLastLive_, live);
        demoLastLive_ = live;
        if (pressed || demoStopRequested_ || !IsActive)
        {
            StopDemo();
            return;
        }
        DemoTick();
    }

    // The demo's end: the next demo, or the menu.
    private void EndOfDemo()
    {

        var different = DemoSignatureDifferences(demo_.EndSignature, HashDemoSignature(ResumeSignature()));
        bool complete = demoRun_ >= demo_.Log.Runs.Count;
        string differences = "";
        if (!complete) differences = "stopped after tick " + demoTicks_;
        foreach (var name in different) differences += (differences.Length == 0 ? "" : ", ") + name;
        if (demoVerifying_)
        {
            Console.WriteLine($"DEMO VERIFY {demoVerifyPath_}: {(differences.Length == 0 ? "equal" : "different: " + differences)} ({demoTicks_} ticks)");
            autoplayExitCode_ = differences.Length == 0 ? 0 : 1;
            Exit();
            return;
        }
        if (differences.Length == 0)
            Log($"demo {demoNumber_} finished.");
        else
            Log($"demo {demoNumber_} ended unlike its recording ({differences}); tools/verify_demos.sh checks the demos.");
        if (demoCollectionPlayback_)
        {
            bool changed = (differences.Length != 0);
            StopDemo();
            demoSlotsMessage_ = changed ? Tr("It played differently than it was recorded.") : "";
            return;
        }
        // DemoStep(): the next demo, the first again after the last.
        if (!StartNextDemo()) StopDemo();
    }

    // Back to the main menu with the player's state, from any demo moment.
    private void StopDemo()
    {
        if (!demoActive_) return;
        demoSessionLive_ = demoEndRequested_ = demoStopRequested_ = false;
        StopVehicleMotorSound();
        sound_.StopAll();
        saveData_ = demoSaved_.SaveData;
        cameraMode_ = (CameraMode)(demoSaved_.CameraMode);
        gameSpeed_ = demoSaved_.GameSpeed;
        quickCheatEnabled_ = demoSaved_.QuickCheat;
        cheatDoors_ = demoSaved_.OpenDoors;
        cheatShowSecret_ = demoSaved_.ShowSecret;
        cheatCompass_ = demoSaved_.Compass;
        cheatDebug_ = demoSaved_.Debug;
        cheatPhoto_ = demoSaved_.Photo;
        cheatFreeze_ = demoSaved_.Freeze;
        cheatXray_ = demoSaved_.Xray;
        cheatHitbox_ = demoSaved_.Hitbox;
        cheatTrail_ = demoSaved_.Trail;
        cheatIds_ = demoSaved_.Ids;
        cheatSounds_ = demoSaved_.Sounds;
        cheatChunks_ = demoSaved_.Chunks;
        cheatStep_ = demoSaved_.Step;
        cheatPractice_ = demoSaved_.Practice;
        cheatPerf_ = demoSaved_.Perf;
        cheatCascades_ = demoSaved_.Cascades;
        inputPad_.RestoreCheatEntryLock(demoSaved_.CheatsLocked, demoSaved_.CheatsLockedForRun);
        interaction_.SetLives(demoSaved_.Lives);
        activeCheats_ = demoSaved_.ActiveCheats;
        galaxyGamer_ = demoSaved_.GalaxyGamer;
        sound_.SetReplayMuted(false);
        sound_.SetEnabled(saveData_.SoundEnabled);
        sound_.SetEffectsVolume((float)(saveData_.EffectsVolume) / 100.0f);
        ApplyMusicVolume();
        controlsHelp_ = new();
        cheatMenuShown_ = false;
        // Still demoActive_: SetPhase() leaves the resume file alone.
        SetPhase(GamePhase.Init, /*bypassFade=*/true);
        demoActive_ = false;
        demo_ = new();
        ResetMissionInput();
        // The title scene at once, so no frame shows the plain menu over the demo's world.
        if (titleSceneRequested_) LoadTitleScene();
        // DemoPlayStop() -> Init; the press that stopped it does not reach the menu.
        menuInputLatched_ = true;
        demoLastLive_ = ReadDemoLiveInput(false);
        demoIdleTimer_.Reset();
        if (demoCollectionPlayback_)
        {
            demoCollectionPlayback_ = false;
            demoSlotsShown_ = true;
            demoSlotsMode_ = 3;
            demoSlotsMessage_ = "";
            focusNavigator_.Reset();
            Log("recording stopped, back to My recordings.");
        }
        else Log("demo stopped, back to the menu.");
    }

    // The menu's idle timer and the input latch after a demo; true when a demo started.
    private bool UpdateDemoMenu()
    {

        if (SuppressLiveInput() || (demoRecordPath_.Length != 0) || phase_ != GamePhase.Init)
        {
            demoIdleTimer_.Reset();
            menuInputLatched_ = false;
            return false;
        }
        var live = ReadDemoLiveInput(true);
        bool activity = DemoLiveInput.Activity(demoLastLive_, live);
        demoLastLive_ = live;
        if (menuInputLatched_)
        {
            if (DemoLiveInput.Held(live) || (live.KeyEvents.Count != 0))
            {
                tickInput_.Keys.Clear();
                tickInput_.Buttons = 0;
                tickInput_.Touches.Clear();
            }
            else
            {
                menuInputLatched_ = false;
            }
        }
        // Only the settled main menu of the active window counts: not Play, Pause, Setup, the
        // editor, the help or a menu transition.
        bool eligible = fadeOutPhase_ == GamePhase.None && IsActive && !controlsHelp_.Shown &&
            !menuInputLatched_ && !demoSlotsShown_ && !goodbyeShown_ && !NetScreenShown();
        if (!demoIdleTimer_.Update(demoClockSeconds_, eligible, activity)) return false;
        Log($"{kDemoIdleSeconds} s without input in the main menu: the demos play.");
        demoNumber_ = 0; // DemoStep(): an automatic demo starts with the first
        if (StartNextDemo()) return true;
        Log("no demo can be played.");
        return false;
    }

    private void BeginDemoRecording()
    {
        demoRecordArmed_ = false;
        demoRecordLog_ = new();
        demoRecordLog_.Start = resumeLog_.Start with { }; // StartResumeLog() just took it
        demoRecording_ = true;
        demoEndRequested_ = false;
        Log($"recording demo {demoRecordPath_} from mission {demoRecordLog_.Start.Mission}{(demoRecordByPlayer_ ? " (leaving the mission or Play ends it)." : " (Escape ends it).")}");
    }

    private bool FinishDemoRecording()
    {
        if (!demoRecording_) return false;
        demoRecording_ = false;

        DemoRecording demo = new();
        demo.Title = demoRecordTitle_;
        demo.GameVersion = VersionString();
        demo.RecordedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        if (demoRecordByPlayer_)
        {
            demo.WorldBytes = demoRecordWorldBytes_;
            if (demo.WorldBytes == null) return false;
        }
        demo.Log = demoRecordLog_;
        demo.EndSignature = HashDemoSignature(ResumeSignature());
        string text = demo.Serialize();
        var status = ParseDemo(text, kDemoSimulationRevision, out _);
        if (status != DemoLoadStatus.Ok)
        {
            Log($"demo {demoRecordPath_} not written: {DemoLoadStatusText(status)}.");
            if (!demoRecordByPlayer_) autoplayExitCode_ = 1;
            return false;
        }
        if (demoRecordByPlayer_)
        {
            // Kept for the save panel (EndPlayerRecording()), written there under its name.
            Log($"recording ended (mission {demo.Log.Start.Mission}, {demo.Log.TickCount()} ticks).");
            pendingRecording_ = demo;
            return true;
        }
        if (!ByteText.Write(demoRecordPath_, text))
        {
            Log($"could not write demo {demoRecordPath_}.");
            autoplayExitCode_ = 1;
            return false;
        }
        Log($"demo recorded: {demoRecordPath_} (mission {demo.Log.Start.Mission}, {demo.Log.TickCount()} ticks in {demo.Log.Runs.Count} runs).");
        return true;
    }

    // ---- The player's own demo recordings (BD-0116) ----

    private List<InputPad.DemoSlotInfo> DemoSlotInfos()
    {

        List<InputPad.DemoSlotInfo> slots = [];
        for (int slot = 1; slot <= kDemoSlotCount; ++slot)
        {
            string own = UserDemoPath(slot);
            bool recorded = File.Exists(own);
            var demo = new DemoRecording();
            bool ok = ReadWorldBytes(recorded ? own : DemoPath(slot)) is { } text &&
                ParseDemo(text, kDemoSimulationRevision, out demo) == DemoLoadStatus.Ok;
            // A recording named by the player shows its name.
            string line1 = recorded ? ok && !IsAutomaticDemoTitle(demo.Title) ? demo.Title : Tr("Recorded") : Tr(ok ? "Shipped" : "Empty");
            string line2 = "";
            if (ok)
                line2 = TrFormat(demo.Log.Start.WorldPath.Contains("/galaxy/world", StringComparison.Ordinal) ? "Galaxy {0}" : "Mission {0}",
                    Std.ToString(demo.Log.Start.Mission));
            else if (recorded) line2 = Tr("(unplayable)");
            slots.Add(new InputPad.DemoSlotInfo(recorded, line1, line2));
        }
        return slots;
    }

    private void ShowDemoNotice(string text)
    {
        Log($"{text}");
        demoNotice_ = text;
        demoNoticeSeconds_ = 4.0f;
    }

    // The demo positions' screen (over Pause, or from the menu's Demos button: no recording there).
    private void UpdateDemoSlotsScreen(MouseState mouse, int viewportW, int viewportH)
    {
        if (demoNaming_)
        {
            // The name typed on the real keyboard, then the keyboard on the screen.
            foreach (var (typed, shift) in browserTypedKeys_)
                if (demoNaming_ && ScreenKeyboard.TypeKey(typed, shift, ref demoNameDraft_,
                kDemoNameMax) ==
                ScreenKeyboard.Result.Done)
                FinishDemoNaming(true);
            browserTypedKeys_.Clear();
            if (!demoNaming_) return;
            var keys = inputPad_.UpdateDemoSlots(mouse, viewportW, viewportH, demoSlotInfos_, -1, false,
                demoKeyboard_);
            if (keys.KeyboardKey >= 0)
            {
                var typed = demoKeyboard_.Press(keys.KeyboardKey, ref demoNameDraft_, kDemoNameMax);
                if (typed == ScreenKeyboard.Result.Done) FinishDemoNaming(true);
                else if (typed == ScreenKeyboard.Result.Cancel) FinishDemoNaming(false);
            }
            else if (keys.OutsideClick)
            {
                FinishDemoNaming(true);
            }
            return;
        }
        browserTypedKeys_.Clear();
        if (demoSlotsMode_ == 3 && phase_ == GamePhase.Pause)
        {
            // Pause keeps its import picker: starting a collection replay here would replace
            // the still-live paused mission. My recordings is entered from the main menu.

            int first = demoImportPage_ * InputPad.kDemoListRows;
            int count = Std.Clamp((int)demoImports_.Count - first, 0, InputPad.kDemoListRows);
            var picked = inputPad_.UpdateDemoSlots(mouse, viewportW, viewportH, demoSlotInfos_, count,
                DemoImportPages() > 1);
            if (PlatformFiles.ConsumeUploadDone()) ListDemoImports();
            if (picked.CancelPressed) CancelDemoSlotsStep();
            else if (picked.ImportRow > 0)
            {
                demoImportIndex_ = (int)(first + picked.ImportRow - 1);
                demoSlotsMode_ = 2;
                demoSlotsMessage_ = "";
                demoDeleteArmed_ = -1;
            }
            else if (picked.DeleteRow > 0)
            {
                int index = first + picked.DeleteRow - 1;
                var entry = demoCollection_[(int)index];
                if (demoDeleteArmed_ == index)
                {
                    bool removed = DeleteDemoFile(entry.Path);
                    ListDemoImports();
                    demoSlotsMessage_ = TrFormat(removed ? "{0} deleted." : "{0} could not be deleted.", entry.Name);
                }
                else
                {
                    demoDeleteArmed_ = index;
                    demoSlotsMessage_ = TrFormat("Delete {0}? Click its bin again.", entry.Name);
                }
            }
            else if (picked.PrevPage || picked.NextPage)
            {
                demoDeleteArmed_ = -1;
                demoImportPage_ = Std.Clamp(demoImportPage_ + (picked.NextPage ? 1 : -1), 0, DemoImportPages() - 1);
            }
            else if (picked.ExportPressed || picked.NamePressed || picked.ImportPressed)
            {
                demoDeleteArmed_ = -1;
                demoSlotsMode_ = picked.ExportPressed ? 1 : picked.NamePressed ? 4 : 0;
                demoSlotsMessage_ = "";
            }
            return;
        }
        if (demoSlotsMode_ == 3)
        {
            UpdateRecordings(mouse, viewportW, viewportH);
            return;
        }
        var slots = inputPad_.UpdateDemoSlots(mouse, viewportW, viewportH, demoSlotInfos_);
        if (demoSlotsMode_ == 2)
        {
            if (slots.CancelPressed) CancelDemoSlotsStep();
            else if (slots.RecordSlot > 0) HandleDemoSlotClick(slots.RecordSlot);
            return;
        }
        if (slots.RecordSlot > 0)
        {
            HandleDemoSlotClick(slots.RecordSlot);
        }
        else if (slots.ExportPressed)
        {
            demoSlotsMode_ = demoSlotsMode_ == 1 ? 0 : 1;
            demoSlotsMessage_ = demoSlotsMode_ == 1 ? Tr("Click a position to export its demo.") : "";
        }
        else if (slots.ImportPressed)
        {
            ToggleDemoImport();
        }
        else if (slots.NamePressed)
        {
            demoSlotsMode_ = demoSlotsMode_ == 4 ? 0 : 4;
            demoSlotsMessage_ = demoSlotsMode_ == 4 ? Tr("Click a recorded position to name its demo.") : "";
        }
        else if (slots.RestoreSlot > 0)
        {
            ByteText.Remove(UserDemoPath(slots.RestoreSlot));
            demoSlotInfos_ = DemoSlotInfos();
            demoSlotsMessage_ = TrFormat("Position {0} plays its shipped demo again.", Std.ToString(slots.RestoreSlot));
            Log($"{demoSlotsMessage_}");
        }
        else if (slots.CancelPressed)
        {
            // Cancel leaves Export, Import or Name first, then the positions.
            CancelDemoSlotsStep();
        }
    }

    private void StartGoodbye()
    {
        goodbyeShown_ = true;
        goodbyeSeconds_ = 0.0f;
        demoSlotsShown_ = false;
        goodbyeInputWas_ = ReadDemoLiveInput(true); // what closed the menu is not what closes the game
        Log("goodbye (a key, a click, a button or a touch closes the game).");
    }

    // Leaving the screen a step: the naming, then Export/Import/Name, then the positions.
    private void CancelDemoSlotsStep()
    {
        demoCollectionStartDelay_ = 0;
        demoDeleteArmed_ = -1;
        if (demoNaming_)
        {
            FinishDemoNaming(false);
        }
        else if (demoSlotsMode_ == 2)
        {
            demoSlotsMode_ = 3;
            demoSlotsMessage_ = "";
        }
        else if (demoSlotsMode_ != 0)
        {
            demoSlotsMode_ = 0;
            demoSlotsMessage_ = "";
        }
        else
        {
            demoSlotsShown_ = false;
        }
    }

    private void StartDemoNaming(int slot)
    {

        string title = slot == 0 && SelectedRecording() != null ? SelectedRecording()!.Name : DemoTitle(UserDemoPath(slot));
        demoNaming_ = true;
        demoNameSlot_ = slot;
        demoNameDraft_ = slot == 0 ? SanitizeDemoName(title) : IsAutomaticDemoTitle(title) ? "" : SanitizeDemoName(title);
        browserTypedKeys_.Clear();
        typedShiftPending_ = false;
        demoKeyboard_.Layout(InputPad.DemoKeyboardRect(tickInput_.ViewportWidth, tickInput_.ViewportHeight));
        demoKeyboard_.Begin(demoNameDraft_);
        demoSlotsMessage_ = Tr("Type its name or use the keys: OK keeps it, Cancel leaves it.");
    }

    private void FinishDemoNaming(bool keep)
    {

        demoNaming_ = false;
        if (demoNameSlot_ == 0)
        {
            demoSlotsMode_ = 3;
            demoSlotsMessage_ = "";
            if (!keep || SelectedRecording() == null) return;
            var path = RenameDemoFile(SelectedRecording()!.Path, demoNameDraft_);
            if (path.Length == 0)
                demoSlotsMessage_ = Tr("The recording could not be renamed. Use a name with a letter or digit.");
            else
            {
                demoImports_[demoImportIndex_] = path;
                ListDemoImports();
            }
            return;
        }
        demoSlotsMode_ = 0;
        string position = Std.ToString(demoNameSlot_);
        string name = SanitizeDemoName(demoNameDraft_);
        if (!keep)
        {
            demoSlotsMessage_ = "";
            return;
        }
        if (name.Length == 0)
        {
            demoSlotsMessage_ = TrFormat("Position {0}: a name needs a letter or a digit; it was left as it was.", position);
            return;
        }
        demoSlotsMessage_ = RenameDemo(UserDemoPath(demoNameSlot_), name)
            ? TrFormat("Position {0} is named {1}.", position, name)
            : TrFormat("Position {0} could not be named.", position);
        demoSlotInfos_ = DemoSlotInfos();
        Log($"{demoSlotsMessage_}");
    }

    // The demo positions' buttons for the arrows, as the screen shows them now.
    private List<Rect> DemoSlotsFocusTargets(int w, int h)
    {

        if (demoNaming_) return demoKeyboard_.Rects();
        List<Rect> targets = [];
        if (demoSlotsMode_ == 3 && phase_ == GamePhase.Pause)
        {
            int first = demoImportPage_ * InputPad.kDemoListRows;
            for (int i = 0; i < InputPad.kDemoListRows && first + i < (int)demoImports_.Count; ++i)
            {
                targets.Add(InputPad.DemoListRowRect(i, w, h));
                targets.Add(InputPad.DemoListDeleteRect(i, w, h));
            }
            if (DemoImportPages() > 1)
            {
                targets.Add(InputPad.DemoListPrevRect(w, h));
                targets.Add(InputPad.DemoListNextRect(w, h));
            }
            foreach (var r in (Rect[])[InputPad.DemoExportRect(w, h), InputPad.DemoImportRect(w, h),
                InputPad.DemoNameRect(w, h), InputPad.DemoCancelRect(w, h)]) targets.Add(r);
            return targets;
        }
        if (demoSlotsMode_ == 3)
        {
            foreach (var button in RecordingButtons(w, h))
                if (button.Enabled) targets.Add(button.Rect);
            return targets;
        }
        else
        {
            for (int i = 0; i < (int)demoSlotInfos_.Count && i < 10; ++i)
            {
                targets.Add(InputPad.DemoSlotRect(i, w, h));
                if (demoSlotsMode_ != 2 && demoSlotInfos_[(int)i].Recorded)
                    targets.Add(InputPad.DemoRestoreRect(i, w, h));
            }
        }
        if (demoSlotsMode_ == 2)
        {
            targets.Add(InputPad.DemoCancelRect(w, h));
            return targets;
        }
        foreach (var r in (Rect[])[InputPad.DemoExportRect(w, h), InputPad.DemoImportRect(w, h), InputPad.DemoNameRect(w, h),
            InputPad.DemoCancelRect(w, h)])
            targets.Add(r);
        return targets;
    }

    private void DrawDemoSlotsScreen(GraphicsDevice device, int viewportW, int viewportH)
    {

        if (demoSlotsMode_ == 3 && !demoNaming_ && phase_ == GamePhase.Init)
        {
            inputPad_.DrawRecordings(device, viewportW, viewportH, demoCollection_, demoImportPage_,
                SelectedRecording() != null ? (int)demoImportIndex_ : -1,
                demoSlotsMessage_, PlatformFiles.FileUploadAvailable(), focusHighlight_);
            return;
        }
        DemoSlotsExtras extras = new();
        extras.Focus = focusHighlight_;
        extras.CollectionLink = phase_ == GamePhase.Init;
        if (demoSlotsMode_ == 3 && !demoNaming_)
        {
            List<string> rows = [];
            int first = demoImportPage_ * InputPad.kDemoListRows;
            for (int i = first; i < (int)demoCollection_.Count && i < first + InputPad.kDemoListRows; ++i)
            {
                var entry = demoCollection_[(int)i];
                rows.Add(entry.Name + " - " + entry.Metadata + " " + InputPad.RecordingState(entry));
            }
            inputPad_.DrawDemoSlots(device, viewportW, viewportH, demoSlotInfos_, demoSlotsMessage_,
                Tr("Import a demo: choose the file"), 2, rows,
                demoDeleteArmed_ - first,
                DemoImportPages() > 1 ? Std.ToString(demoImportPage_ + 1) + " / " +
                Std.ToString(DemoImportPages()) : "", extras);
            return;
        }
        extras.PositionChoice = demoSlotsMode_ == 2;
        if (demoNaming_)
        {
            extras.Keyboard = demoKeyboard_;
            extras.Draft = demoNameDraft_;
        }
        string title = demoNaming_ ? (demoNameSlot_ == 0 ? Tr("Rename") :
        TrFormat("Name the demo in position {0}", Std.ToString(demoNameSlot_)))
            : demoSlotsMode_ == 2 && SelectedRecording() != null
            ? TrFormat("Menu demo: choose the position for {0}", SelectedRecording()!.Name)
            : (demoSlotsMode_ == 4 ? Tr("Name a demo: choose its position")
            : demoSlotsMode_ == 1 ? Tr("Export a demo: choose its position")
            : phase_ == GamePhase.Init ? Tr("The demo positions")
            : Tr("Record a demo: choose its position"));
        inputPad_.DrawDemoSlots(device, viewportW, viewportH, demoSlotInfos_, demoSlotsMessage_, title,
            demoSlotsMode_ == 4 ? 3 : demoSlotsMode_, null, -1, "", extras);
    }

    private string DemoImportPrompt()
    {
        if (demoImports_.Count == 0)
            return PlatformFiles.FileUploadAvailable() ? Tr("Choose a .gdemo file: it is listed here.")
            : TrFormat("Put .gdemo files in {0}/ to import them.", SharedDemoDir());
        return Tr("Choose a recording first.");
    }

    private int DemoImportPages()
    {
        const int kRows = InputPad.kDemoListRows;
        return Std.Max(1, ((int)demoImports_.Count + kRows - 1) / kRows);
    }

    // the collection index awaiting a second Delete
    private void ListDemoImports()
    {

        string selected = demoImportIndex_ < demoImports_.Count ? demoImports_[demoImportIndex_] : "";
        demoCollection_ = ListDemoCollection(demo => ResolveDemoWorld(demo, out _));
        demoImports_ = demoCollection_.ConvertAll(entry => entry.Path);
        demoImportIndex_ = demoImports_.IndexOf(selected);
        if (demoImportIndex_ < 0) demoImportIndex_ = demoImports_.Count;
        demoDeleteArmed_ = -1;
        demoImportPage_ = Std.Min(demoImportPage_, DemoImportPages() - 1);
        if (SelectedRecording() != null) demoImportPage_ = (int)demoImportIndex_ / InputPad.kDemoListRows;
    }

    private DemoCollectionEntry? SelectedRecording()
    {
        return demoImportIndex_ < demoCollection_.Count ? demoCollection_[demoImportIndex_] : null;
    }

    private List<PanelButton> RecordingButtons(int w, int h)
    {

        int first = demoImportPage_ * InputPad.kDemoListRows;
        int count = Std.Clamp((int)demoCollection_.Count - first, 0, InputPad.kDemoListRows);
        return InputPad.RecordingButtons(w, h, count, SelectedRecording() != null ? (int)demoImportIndex_ - first : -1,
            DemoImportPages() > 1, PlatformFiles.FileUploadAvailable());
    }

    private void ToggleDemoImport()
    {
        demoSlotsMode_ = 3;
        demoImportPage_ = 0;
        demoImportIndex_ = demoImports_.Count; // opening the collection selects nothing
        ListDemoImports();
        demoSlotsMessage_ = DemoImportPrompt();
        if (phase_ == GamePhase.Pause &&
            PlatformFiles.RequestUpload(SharedDemoDir(), ".gdemo"))
            demoSlotsMessage_ = Tr("Choose a .gdemo file: it is listed here.");
        focusNavigator_.Reset();
    }

    private void PlaySelectedRecording()
    {
        if (SelectedRecording() == null) return;
        bool older = SelectedRecording()!.OlderRevision;
        var path = SelectedRecording()!.Path;
        if (StartDemoFile(path, 0, true) && older)
            ShowDemoNotice(Tr("Recorded with an older version: it may play differently."));
    }

    private void UpdateRecordings(MouseState mouse, int w, int h)
    {

        if (PlatformFiles.ConsumeUploadDone())
        {
            ListDemoImports();
            demoImportPage_ = 0;
            demoSlotsMessage_ = DemoImportPrompt();
        }
        int action = inputPad_.UpdatePanel(mouse, RecordingButtons(w, h)).Button;
        if (action < 0)
        {
            if (demoCollectionStartDelay_ > 0 && --demoCollectionStartDelay_ == 0) PlaySelectedRecording();
            return;
        }
        demoCollectionStartDelay_ = 0;
        int armed = demoDeleteArmed_;
        demoDeleteArmed_ = -1; // every other action disarms deletion
        if (action < InputPad.kDemoListRows)
        {
            demoImportIndex_ = (int)(demoImportPage_ * InputPad.kDemoListRows + action);
            demoSlotsMessage_ = InputPad.RecordingState(SelectedRecording()!);
        }
        else if (action == InputPad.RecordingCancel) CancelDemoSlotsStep();
        else if (action == InputPad.RecordingPrev || action == InputPad.RecordingNext)
            demoImportPage_ = Std.Clamp(demoImportPage_ + (action == InputPad.RecordingNext ? 1 : -1), 0, DemoImportPages() - 1);
        else if (action == InputPad.RecordingAdd)
        {
            if (PlatformFiles.RequestUpload(SharedDemoDir(), ".gdemo"))
                demoSlotsMessage_ = Tr("Choose a .gdemo file: it is listed here.");
        }
        else if (SelectedRecording() == null) demoSlotsMessage_ = Tr("Choose a recording first.");
        else
        {
            var entry = SelectedRecording()!;
            if (action == InputPad.RecordingRename) StartDemoNaming(0);
            else if (action == InputPad.RecordingDelete)
            {
                if (armed != (int)demoImportIndex_)
                {
                    demoDeleteArmed_ = (int)demoImportIndex_;
                    demoSlotsMessage_ = TrFormat("Delete {0}? Press Delete again.", entry.Name);
                }
                else
                {
                    bool removed = DeleteDemoFile(entry.Path);
                    ListDemoImports();
                    demoSlotsMessage_ = TrFormat(removed ? "{0} deleted." : "{0} could not be deleted.", entry.Name);
                }
            }
            else if (action == InputPad.RecordingExport)
            {
                var name = Path.GetFileName(entry.Path);
                if (PlatformFiles.OfferDownload(entry.Path, name)) demoSlotsMessage_ = name;
                else demoSlotsMessage_ = TrFormat("It is the file {0}.", Path.GetFullPath(entry.Path));
            }
            else if (action == InputPad.RecordingMenu && entry.OlderRevision)
                demoSlotsMessage_ = Tr("A recording of an older version cannot be a menu demo.");
            else if (!entry.Playable) demoSlotsMessage_ = InputPad.RecordingState(entry);
            else if (action == InputPad.RecordingMenu)
            {
                demoSlotsMode_ = 2;
                demoSlotsMessage_ = "";
                focusNavigator_.Reset();
            }
            else if (action == InputPad.RecordingPlay)
            {
                if (entry.OlderRevision)
                {
                    demoSlotsMessage_ = Tr("Recorded with an older version: it may play differently.");
                    demoCollectionStartDelay_ = 60; // show the warning before starting, with Cancel still available
                }
                else PlaySelectedRecording();
            }
        }
        if ((demoSlotsMessage_.Length != 0)) Log($"{demoSlotsMessage_}");
    }

    private void HandleDemoSlotClick(int slot)
    {

        string position = Std.ToString(slot);
        if (demoSlotsMode_ == 4)
        {
            if (!File.Exists(UserDemoPath(slot)))
                demoSlotsMessage_ = TrFormat("Position {0} has no recording of yours to name.", position);
            else if (DemoTitle(UserDemoPath(slot)).Length == 0)
                demoSlotsMessage_ = TrFormat("The recording in position {0} cannot be read.", position);
            else
                StartDemoNaming(slot);
            return;
        }
        if (demoSlotsMode_ == 0)
        {
            // Replays 3/3: a recording goes into My recordings, a position gets it from there.
            demoSlotsMessage_ = Tr("Recordings are made in a mission with Pause > Record and kept in My recordings.");
            return;
        }
        if (demoSlotsMode_ == 1)
        {
            demoSlotsMode_ = 0;
            var exported = ExportDemo(DemoSlotPath(slot), saveData_.SelectedGamer, slot);
            if (exported.Length == 0)
            {
                demoSlotsMessage_ = TrFormat("Position {0} has no demo to export.", position);
                return;
            }
            string name = Path.GetFileName(exported);
            demoSlotsMessage_ = PlatformFiles.OfferDownload(exported, name)
                ? TrFormat("Demo {0} exported: downloaded as {1}.", Std.ToString(slot), name)
                : TrFormat("Demo {0} exported to {1}.", Std.ToString(slot), exported);
            Log($"{demoSlotsMessage_}");
            return;
        }
        if (SelectedRecording() == null) return;
        var entry = SelectedRecording()!;
        // Re-read at action time: a file may have been replaced while the picker was open.
        ListDemoImports();
        demoSlotsMode_ = 3;
        if (SelectedRecording() == null) { demoSlotsMessage_ = Tr(DemoLoadStatusText(DemoLoadStatus.Missing)); return; }
        if (SelectedRecording()!.OlderRevision)
        { demoSlotsMessage_ = Tr("A recording of an older version cannot be a menu demo."); return; }
        if (!SelectedRecording()!.Playable) { demoSlotsMessage_ = InputPad.RecordingState(SelectedRecording()!); return; }
        var status = ImportDemo(entry.Path, slot);
        demoSlotsMessage_ = status == DemoLoadStatus.Ok
            ? TrFormat("Position {0} plays {1} now.", position, entry.Name)
            : TrFormat("{0} cannot be imported: {1}.", entry.Name, Tr(DemoLoadStatusText(status)));
        demoSlotInfos_ = DemoSlotInfos();
        Log($"{demoSlotsMessage_}");
    }

    private void StartPlayerRecording()
    {

        demoSlotsShown_ = false;
        int mission = worldRuntime_.GetMissionNumber();
        // Speedy Blupi's DemoRecStart(): the mission from its start, at the normal speed.
        demoRecordByPlayer_ = true;
        demoRecordWorldBytes_ = null;
        demoRecordPath_ = ""; // kept in memory at its end, then named (EndPlayerRecording())
        demoRecordMaxTicks_ = 0; // kDemoMaxTicks, ten minutes
        demoRecordTitle_ = "Recorded by player " + (char)('A' + saveData_.SelectedGamer) +
            (galaxyGamer_ >= 0 ? ": " + CustomWorldStorage.GalaxyMissionName(mission) + " of a galaxy"
            : ": mission " + Std.ToString(mission));
        // The name offered when it is saved (letters, digits, spaces: SanitizeDemoName()).
        recordingSaveDefault_ = galaxyGamer_ >= 0 ? SanitizeDemoName(CustomWorldStorage.GalaxyMissionName(mission))
            : "Mission " + Std.ToString(mission);
        if (recordingSaveDefault_.Length == 0) recordingSaveDefault_ = "Mission " + Std.ToString(mission);
        demoRecordArmed_ = true;
        deferredMission_ = 0;
        gameSpeed_ = GameSpeed.Normal;
        LoadMission(mission);
        if (!missionStartPending_)
        {
            // Its world could not be loaded again: nothing is armed, the game goes on as it was.
            demoRecordByPlayer_ = false;
            demoRecordTitle_ = "";
            demoRecordArmed_ = false;
            ShowDemoNotice(Tr("The demo could not be recorded."));
            return;
        }
        SetPhase(GamePhase.Play, /*bypassFade=*/true);
        Log($"recording mission {mission} again from its start.");
    }

    // After FinishDemoRecording() of the player's recording: the save panel (or the notice that
    // it failed and the held-back mission).
    private void EndPlayerRecording(bool written)
    {
        demoRecordWorldBytes_ = null;
        demoRecordByPlayer_ = false;
        demoRecordPath_ = "";
        demoRecordTitle_ = "";
        demoRecordArmed_ = false;
        demoEndRequested_ = false;
        if (written && pendingRecording_ != null)
        {
            OpenRecordingSave(); // the held-back mission once it is saved or discarded
            return;
        }
        pendingRecording_ = null;
        ShowDemoNotice(Tr("The demo could not be recorded."));
        LoadDeferredMission();
    }

    private void LoadDeferredMission()
    {
        int mission = Std.Exchange(ref deferredMission_, 0);
        if (mission != 0)
        {
            LoadMission(mission); // where the recorded mission was going
        }
    }

    // ---- The "Save the recording" panel (replays 3/3) ----

    private void OpenRecordingSave()
    {

        recordingSaveOpen_ = true;
        recordingDiscardArmed_ = false;
        recordingSaveKeysWas_ = true;
        recordingSavePointerHeld_ = true;
        recordingAutosavedPath_ = "";
        demoNameDraft_ = recordingSaveDefault_;
        browserTypedKeys_.Clear();
        typedShiftPending_ = false;
        demoKeyboard_.Layout(InputPad.DemoKeyboardRect(tickInput_.ViewportWidth, tickInput_.ViewportHeight));
        demoKeyboard_.Begin(demoNameDraft_);
        demoKeyboard_.SetActionLabels(Tr("Save"), Tr("Discard"));
        focusNavigator_.Reset();
        focusHighlight_ = null;
        recordingSaveMessage_ = Tr("Name it: Save keeps it in My recordings, Discard drops it.");
        mouseLookActive_ = false;
        inputPad_.ResetTouchState();
    }

    // Writes the pending recording into My recordings under the draft (or the default); its path.
    private string WritePendingRecording()
    {
        if (pendingRecording_ == null) return "";
        return SaveDemoToCollection(pendingRecording_, demoNameDraft_, recordingSaveDefault_);
    }

    private void FinishRecordingSave(bool keep)
    {
        if (keep)
        {
            // Saved already when the game was deactivated: that file gives way to the chosen name.
            if ((recordingAutosavedPath_.Length != 0)) ByteText.Remove(recordingAutosavedPath_);
            var path = WritePendingRecording();
            if (path.Length == 0)
            {
                recordingSaveMessage_ = Tr("The recording could not be saved.");
                return; // the panel stays: Save again, or Discard
            }
            string name = SanitizeDemoName(demoNameDraft_).Length == 0 ? recordingSaveDefault_
                : SanitizeDemoName(demoNameDraft_);
            ShowDemoNotice(TrFormat("Saved in My recordings: {0}.", name));
            Log($"recording saved: {path}.");
        }
        else
        {
            if ((recordingAutosavedPath_.Length != 0)) ByteText.Remove(recordingAutosavedPath_);
            ShowDemoNotice(Tr("The recording was discarded."));
            Log("recording discarded.");
        }
        recordingSaveOpen_ = false;
        pendingRecording_ = null;
        recordingAutosavedPath_ = "";
        demoKeyboard_.SetActionLabels("", "");
        focusNavigator_.Reset();
        focusHighlight_ = null;
        browserTypedKeys_.Clear();
        // What ended it is still held (Enter, Escape, A, B, a touch): the screen under it waits for
        // its release (the menu's latch; Pause's own edges).
        menuInputLatched_ = true;
        menuConfirmWasDown_ = pauseKeyWasDown_ = focusPadBWas_ = true;
        LoadDeferredMission();
    }

    private void UpdateRecordingSave()
    {

        int w = tickInput_.ViewportWidth, h = tickInput_.ViewportHeight;
        demoKeyboard_.Layout(InputPad.DemoKeyboardRect(w, h)); // the window may have changed
        var keys = CurrentKeyboardState();
        GamepadFrame pad = ReadGamepadFrame();
        // Escape and the gamepad's B discard (twice); Enter (the typed keys) or A on a key press it.
        bool escape = keys.IsKeyDown(Keys.Escape) || pad.B;
        bool escapePressed = escape && !recordingSaveKeysWas_;
        var discard = () => {
            if (recordingDiscardArmed_)
            {
                FinishRecordingSave(false);
                return;
            }
            recordingDiscardArmed_ = true;
            recordingSaveMessage_ = Tr("Discard the recording? Press Discard again.");
        };
        // The name typed on the real keyboard (Enter saves).
        foreach (var (typed, shift) in browserTypedKeys_)
        {
            if (!recordingSaveOpen_) break;
            if (recordingSaveKeysWas_ && typed == Keys.Enter) continue; // the Enter that was held
            var typing = ScreenKeyboard.TypeKey(typed, shift, ref demoNameDraft_, kDemoNameMax);
            if (typing == ScreenKeyboard.Result.Done) FinishRecordingSave(true);
            else if (typing == ScreenKeyboard.Result.Edited) recordingDiscardArmed_ = false;
        }
        browserTypedKeys_.Clear();
        if (!recordingSaveOpen_) return;
        if (escapePressed)
        {
            discard();
            recordingSaveKeysWas_ = escape || keys.IsKeyDown(Keys.Enter) || pad.A;
            return;
        }
        recordingSaveKeysWas_ = escape || keys.IsKeyDown(Keys.Enter) || pad.A;
        // The arrows (and the d-pad) choose a key, A presses it (FocusNavigator, as the naming panel).
        FocusNavigator.Input input = new();
        input.Up = keys.IsKeyDown(Keys.Up) || pad.DpadUp;
        input.Down = keys.IsKeyDown(Keys.Down) || pad.DpadDown;
        input.Left = keys.IsKeyDown(Keys.Left) || pad.DpadLeft;
        input.Right = keys.IsKeyDown(Keys.Right) || pad.DpadRight;
        input.Confirm = pad.A;
        uint now = (input.Up ? 1u : 0u) | (input.Down ? 2u : 0u) | (input.Left ? 4u : 0u) | (input.Right ? 8u : 0u) |
            (input.Confirm ? 16u : 0u);
        uint pressed = now & ~focusKeysWas_;
        focusKeysWas_ = now;
        input.Up = (pressed & 1u) != 0;
        input.Down = (pressed & 2u) != 0;
        input.Left = (pressed & 4u) != 0;
        input.Right = (pressed & 8u) != 0;
        input.Confirm = (pressed & 16u) != 0;
        bool pointerDown = (tickInput_.Buttons & 1u) != 0 || (tickInput_.Touches.Count != 0);
        input.Pointer = pointerDown;
        var targets = demoKeyboard_.Rects();
        var focus = focusNavigator_.Update(targets, input);
        focusHighlight_ = null;
        if (focus.Active && focus.Focused >= 0 && (int)focus.Focused < targets.Count)
            focusHighlight_ = targets[(int)focus.Focused];
        // The mouse (or a finger) on the keys; a press already down when the panel opened is not one.
        var mouse = CurrentMouseState();
        foreach (var touch in tickInput_.Touches)
        {

            if (touch.State == (int)TouchLocationState.Pressed || touch.State == (int)TouchLocationState.Moved)
            {
                mouse = new MouseState((int)touch.X, (int)touch.Y, 0, ButtonState.Pressed,
                    ButtonState.Released, ButtonState.Released,
                    ButtonState.Released, ButtonState.Released);
                break;
            }
        }
        if (recordingSavePointerHeld_)
        {
            if (pointerDown && !focus.Active) return;
            recordingSavePointerHeld_ = false;
            // Its press tracking from the screen before (a stale press) is let go here, unused.
            _ = inputPad_.UpdateDemoSlots(CurrentMouseState(), w, h, new(), -1, false, demoKeyboard_);
            return;
        }
        if (focus.Active)
        {

            mouse = new MouseState(
                (int)focus.X, (int)focus.Y, 0,
                focus.Pressed ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released,
                ButtonState.Released, ButtonState.Released, ButtonState.Released);
        }
        var click = inputPad_.UpdateDemoSlots(mouse, w, h, new(), -1, false, demoKeyboard_);
        if (click.KeyboardKey < 0) return;
        var result = demoKeyboard_.Press(click.KeyboardKey, ref demoNameDraft_, kDemoNameMax);
        if (result == ScreenKeyboard.Result.Done) FinishRecordingSave(true);
        else if (result == ScreenKeyboard.Result.Cancel) discard();
        else if (result == ScreenKeyboard.Result.Edited) recordingDiscardArmed_ = false;
    }

    private void DrawRecordingSave(GraphicsDevice device)
    {
        DemoSlotsExtras extras = new();
        extras.Keyboard = demoKeyboard_;
        extras.Draft = demoNameDraft_;
        extras.Focus = focusHighlight_;
        var viewport = device.Viewport;
        inputPad_.DrawDemoSlots(device, viewport.Width, viewport.Height, new(),
            recordingSaveMessage_, Tr("Save the recording"), 0, null, -1, "",
            extras);
    }

    private KeyboardState CurrentKeyboardState()
    {
        return new KeyboardState([.. tickInput_.Keys.Select(key => (Keys)key)]);
    }
}
