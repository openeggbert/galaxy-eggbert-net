using VM = GalaxyEggbert.Game.BlupiController.VehicleMode;
using TC = GalaxyEggbert.Game.InputPad.TypedCheat;
using AnimState = GalaxyEggbert.Game.BlupiController.AnimState;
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
    private static float GameSpeedFactor(GameSpeed speed) => HostHelpers.GameSpeedFactor(speed);

    /// <summary>The whole picture as it was drawn.</summary>
    private static Color[] ReadPicture(GraphicsDevice device, out int width, out int height)
    {
        width = device.PresentationParameters.BackBufferWidth;
        height = device.PresentationParameters.BackBufferHeight;
        if (PlatformWindow.ReadPicture is { } read) return read(width, height);
        var picture = new Color[width * height];
        device.GetBackBufferData(picture);
        return picture;
    }

    private static void SavePng(GraphicsDevice device, Color[] picture, int width, int height, string path)
    {
        using var texture = new Texture2D(device, width, height);
        texture.SetData(picture);
        if (Path.GetDirectoryName(path) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
        using var file = File.Create(path);
        texture.SaveAsPng(file, width, height);
    }

    /// <summary>A saved world's thumbnail: the middle of the editor's view, clear of the palette and the bars, in 64 x 64.</summary>
    private static void SaveEditorThumbnail(GraphicsDevice device, string path)
    {
        const int kSize = 64;
        var picture = ReadPicture(device, out int w, out int h);
        if (w <= 0 || h <= 0) return;
        int side = Math.Min(w, h * 3 / 4), x0 = (w - side) / 2, y0 = Math.Min(h * 3 / 20, h - side);
        var small = new Color[kSize * kSize];
        for (int ty = 0; ty < kSize; ++ty)
            for (int tx = 0; tx < kSize; ++tx)
            {
                int r = 0, g = 0, b = 0, n = 0;
                for (int y = y0 + ty * side / kSize; y < y0 + (ty + 1) * side / kSize; ++y)
                    for (int x = x0 + tx * side / kSize; x < x0 + (tx + 1) * side / kSize; ++x)
                    {
                        var c = picture[y * w + x];
                        r += c.R;
                        g += c.G;
                        b += c.B;
                        ++n;
                    }
                small[ty * kSize + tx] = n != 0 ? new Color(r / n, g / n, b / n, 255) : Color.Black;
            }
        SavePng(device, small, kSize, kSize, path);
    }

    private new void Exit()
    {
        if (PlatformWindow.Leave is { } leave) leave();
        else base.Exit();
    }

    public GalaxyEggbertGame()
    {
        Window.Title = "Galaxy Eggbert";
        Window.AllowUserResizing = true;
        IsMouseVisible = true; // FNA hides the cursor unless told so, CNA shows it
        perfEnabled_ = Env("GALAXY_PERF") is ['1', ..];
        modelCulling_ = Env("GALAXY_MODEL_CULL") is not ['0', ..];
        sound_ = new Sound(soundDevice_);
        if (Env("GALAXY_SOUND_LOG") is not (null or ['0', ..])) sound_.Requested = LogSound;
        graphics_ = new GraphicsDeviceManager(this) { GraphicsProfile = GraphicsProfile.HiDef };
        saveData_.Load();
        ApplyLanguage();
        graphics_.IsFullScreen = saveData_.Fullscreen || OperatingSystem.IsAndroid();
        camera_.SetLookAt(new Vector3(0.0f, 2.0f, 5.0f), cameraTarget_);
        inputPad_.SetMultiplayerShown(NetAvailable());
        inputPad_.SetFullscreenShown(!OperatingSystem.IsAndroid());
        tilt_ = ScriptedTiltSensor.FromEnvironment() ?? TiltSensors.Default();
        AskForTiltSensor();
        Log($"accelerometer {(tiltSupported_ ? "present" : "not present")}.");
        keyWatcher_ = new KeyWatcher(Window, KeyPressed);
    }

    /// <summary>GALAXY_SOUND_LOG=1: a line per sound asked for and one per sound started, to see a sound fired again and again
    /// (tools/verify_death_sounds.sh).</summary>
    private static void LogSound(SoundRequest request)
    {
        if (request.Outcome == SoundOutcome.OutOfReach) return;
        Log($"sound request {request.Channel}");
        if (request.Outcome == SoundOutcome.Played) Log($"sound {request.Channel} at {(long)(Clock.Now * 1000.0)} ms");
    }

    /// <summary>A key going down, in the order they come, also when it is up again before the next tick.</summary>
    private void KeyPressed(Keys key)
    {
        // A demo or the menu's idle timer sees presses shorter than a tick; a demo's typed letters are not cheats.
        if (!SuppressLiveInput() && (demoActive_ || phase_ == GamePhase.Init))
        {
            if (demoKeyEvents_.Count < 64) demoKeyEvents_.Add((int)key);
            if (demoActive_) return;
        }
        if (recordingSaveOpen_ && !SuppressLiveInput())
        {
            TypeKey(key);
            return;
        }
        if (SuppressLiveInput() || controlsHelp_.Shown || ReplayRunning() || fadeOutPhase_ != GamePhase.None) return;
        if (phase_ == GamePhase.Editor)
        {
            if (!worldEditor_.IsBrowsing()) editorCommandKeys_.Record(key);
            else if (worldEditor_.WantsText()) TypeKey(key);
            return;
        }
        if (key == Keys.Enter && NetMatchActive() && !NetWantsText() && phase_ == GamePhase.Play && autoplay_ == null)
        {
            NetStartMatchTyping(); // a chat line over the play
            return;
        }
        if (NetWantsText() || nicknameEditing_ || demoNaming_ && demoSlotsShown_)
        {
            TypeKey(key);
            return;
        }
        if (!kCheatsEnabled || phase_ != GamePhase.Play) return;
        if (key is >= Keys.A and <= Keys.Z && pendingCheatLetters_.Count < 256) pendingCheatLetters_.Enqueue((char)('a' + (key - Keys.A)));
    }

    /// <summary>A key of a text being typed: a name, a nickname, a line of the chat.</summary>
    private void TypeKey(Keys key)
    {
        if (key is Keys.LeftShift or Keys.RightShift)
        {
            typedShiftPending_ = true;
            return;
        }
        var keys = Keyboard.GetState();
        bool shift = typedShiftPending_ || keys.IsKeyDown(Keys.LeftShift) || keys.IsKeyDown(Keys.RightShift);
        typedShiftPending_ = false;
        if (NetWantsText() && !recordingSaveOpen_ && phase_ != GamePhase.Editor) NetTypedKey(key, shift);
        else if (browserTypedKeys_.Count < 64) browserTypedKeys_.Add((key, shift));
    }

    // After a won mission: unlocks what it opens and loads where it leads (the hub, the main
    // hub after a golden key, 199 after the main hub's exit).
    private void AdvanceAfterWin()
    {
        // Where a won mission leads (Decor.cpp:6411-6434, Game1::Update): the golden key ends
        // the world (Decor::OpenGoldsWin(), m_doors[180 + world]) and goes back to the main hub,
        // where one more gold bar opens and the world's sign changes; any other win opens the
        // next mission's bar in the world's hub (OpenDoorsWin(), m_doors[mission + 1]) and goes
        // there; mission 1's exit leads to 199 (ComputeWinExitTarget()).
        int currentMission = worldRuntime_.GetMissionNumber();
        if (interaction_.ExitWasGoldenKey() && currentMission != 1 && currentMission != 199)
        {
            saveData_.UnlockMissionDoor(180 + currentMission / 10);
            LoadMission(1);
            return;
        }
        if (currentMission % 10 != 0)
        {
            saveData_.UnlockMissionDoor(currentMission + 1);
        }
        LoadMission(WorldRuntime.ComputeWinExitTarget(currentMission));
    }

    // `--autoplay <script>` with `--mission`: the QA autoplay (Autoplay.hpp) plays instead of
    // the keyboard and mouse, one fixed 1/60 s step per Update() as fast as the machine runs,
    // writes `autoplay_trace.txt` and exits when the script ends (code 0 when it passed). False
    // when the script cannot be read or parsed.
    /// <summary>Plays a script instead of the devices; false when it can not be read.</summary>
    public bool EnableAutoplay(string scriptPath)
    {
        var autoplay = new Autoplay();
        if (autoplay.Load(scriptPath) is { } error)
        {
            Log($"--autoplay: {scriptPath}: {error}");
            return false;
        }
        try
        {
            autoplayTrace_ = new StreamWriter("autoplay_trace.txt") { AutoFlush = true, NewLine = "\n" };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log("--autoplay: cannot write autoplay_trace.txt");
            return false;
        }
        autoplay_ = autoplay;
        IsFixedTimeStep = Env("AUTOPLAY_REALTIME") == "1";
        autoplayShotEvery_ = Env("AUTOPLAY_SHOTS") is { } shots ? Math.Max(0, SaveData.Atoi(shots)) : 0;
        return true;
    }

    // The body's lean, render only (Decor::BlupiSearchIcon, m_blupiRealRotation; OR-0080): the
    // helicopter leans into its horizontal speed, a swimmer turns to his direction and bobs, a
    // surfer bobs. Called after each Step.
    private void UpdateBodyTilt(float dt)
    {
        const float kDegToRad = 3.14159265358979f / 180.0f;
        const float kTicksPerSecond = 20.0f;
        bodyTiltTicks_ += dt * kTicksPerSecond;
        float x = blupi_.GetX(), y = blupi_.GetY(), z = blupi_.GetZ();
        float dx = bodyHasLast_ ? x - bodyLastX_ : 0.0f;
        float dy = bodyHasLast_ ? y - bodyLastY_ : 0.0f;
        float dz = bodyHasLast_ ? z - bodyLastZ_ : 0.0f;
        bodyLastX_ = x;
        bodyLastY_ = y;
        bodyLastZ_ = z;
        bodyHasLast_ = true;
        float approachStep = 10.0f * dt * kTicksPerSecond; // the original's 10 degrees a tick
        var approach = (float value, float target) =>
        {
            return value < target ? Std.Min(value + approachStep, target) : Std.Max(value - approachStep, target);
        };
        float pitchDegrees = 0.0f;
        if (blupi_.IsNage())
        {
            // Decor.cpp:2276-2312: the direction he moved since the last tick picks the angle the
            // sprite turns to (up 0, up and sideways 45, sideways 90, down and sideways 135, down
            // 180, plus 15), approached 10 degrees a tick; real = that - 90, bobbing 20 degrees.
            const float kMoved = 0.0004f; // cells in a frame
            bool sideways = Std.Hypot(dx, dz) > kMoved;
            int down = dy < -kMoved ? 1 : (dy > kMoved ? -1 : 0); // the original's Y points down
            float target = 0.0f;
            if (down >= 0 || sideways)
            {
                target = (down < 0 && sideways)    ? 45.0f
                    : (down == 0 && sideways) ? 90.0f
                    : (down > 0 && sideways)  ? 135.0f
                    : (down > 0)              ? 180.0f
                    : 0.0f;
            }
            target += 15.0f;
            bodySwimLogicDegrees_ = approach(bodySwimLogicDegrees_, target);
            pitchDegrees = bodySwimLogicDegrees_ - 90.0f + MathF.Sin(bodyTiltTicks_ / 6.0f) * 20.0f;
        }
        else if (blupi_.IsSurf())
        {
            // Decor.cpp:2325-2330: the angle settles to 0, bobbing 10 degrees.
            bodySwimLogicDegrees_ = approach(bodySwimLogicDegrees_, 0.0f);
            pitchDegrees = bodySwimLogicDegrees_ + MathF.Sin(bodyTiltTicks_ / 10.0f) * 10.0f;
        }
        else if (blupi_.GetVehicleMode() == BlupiController.VehicleMode.Helicopter)
        {
            // Decor.cpp:2161: rotation = horizontal speed (px a tick) x 2 degrees, leaning into the
            // way it goes (nose down forward); the speed here is cells a second, 20/64 per px a tick.
            pitchDegrees = blupi_.GetVehicleSpeed() * (64.0f / 20.0f) * 2.0f;
        }
        else
        {
            bodySwimLogicDegrees_ = approach(bodySwimLogicDegrees_, 15.0f);
        }
        // A 3D body turned past upright would tumble: held to a quarter turn either way.
        bodyPitchRadians_ = Std.Clamp(pitchDegrees, -90.0f, 90.0f) * kDegToRad;
    }

    private Matrix BlupiModelWorld(CharredShape charred)
    {
        const float kPlaceholderModelScale = 0.009095f;
        const float kPlaceholderModelYOffset = -0.5f;
        const float kPlaceholderModelDepthOffset = 0.6f;
        // The real model (kRealModelScale) has its feet at local y = 0
        // like the fox's, so it shares kPlaceholderModelYOffset; it is
        // centred on Blupi, so no depth offset.
        float modelScale = blupiModelIsReal_ ? kRealModelScale : kPlaceholderModelScale;
        float modelDepthOffset = blupiModelIsReal_ ? 0.0f : kPlaceholderModelDepthOffset;
        // The real model faces +Z, while GetYaw() moves Blupi along
        // (sin yaw, 0, -cos yaw). CreateRotationY(a) turns +Z to
        // (sin a, 0, cos a), so a = pi - yaw makes him face the way he
        // walks; plain yaw agreed only at +-90 degrees and otherwise
        // walked him sideways or backwards, the symmetric egg body
        // showing the wrong turn as his face sliding around it.
        const float kPi = 3.14159265358979f;
        // Hanging, along the bar's row with his right hand on his pipe (BarRows.hpp).
        bool hanging = blupi_.IsSuspended() && blupiModelIsReal_;
        float facingYaw = hanging ? blupi_.GetHangFacingYaw() : blupi_.GetYaw();
        float modelYaw = blupiModelIsReal_ ? kPi - facingYaw : facingYaw;
        float hangShift = hanging ? HangingModelShift(blupi_.GetAnimIcon()) : 0.0f;
        // No render-only Balloon offset here: Blupi's own physics
        // now genuinely lift him while ballooned (BlupiController's
        // kBalloonRiseSpeed, a direct port of the real
        // Decor.cpp:4039-4058 rising block), so GetY() itself already
        // carries the whole effect. An earlier cosmetic sine "bob"
        // added here on 2026-07-18 -- while the physics were still
        // wrongly modelled as a fixed-height freeze -- was an invented
        // stand-in with no real-source basis, and is removed now that
        // the real behaviour is in place (CLAUDE.md's faithful-remake
        // rule: nothing that isn't in mobile-eggbert).
        // Hanging, he is drawn 6 px lower than standing in the bar's cell: the original sets
        // his position 12 px under the bar cell's top (BLUPISUSPEND, Decor.cpp:5442), where
        // standing in a cell puts it 6 px under (BLUPIOFFY); so his hands hold the pipe
        // (owner 2026-11-02: they were above it). Render only, as the original's sprite.
        const float kSuspendModelDrop = 6.0f / 64.0f;
        float suspendDrop = blupi_.IsSuspended() ? kSuspendModelDrop : 0.0f;
        return
            Matrix.CreateScale(modelScale) *
            Matrix.CreateScale(charred.Spread, charred.Height, charred.Spread) *
            Matrix.CreateTranslation(hangShift, 0.0f, modelDepthOffset) *
        // The jeep tipping over an edge, nose down (+Z is the model's front; BD-0071).
            Matrix.CreateRotationX(blupi_.GetVehicleTilt()) *
        // The helicopter's lean and the swimmer's and surfer's turn, about his middle (OR-0080).
            Matrix.CreateTranslation(0.0f, -0.4f, 0.0f) *
            Matrix.CreateRotationX(bodyPitchRadians_) *
            Matrix.CreateTranslation(0.0f, 0.4f, 0.0f) *
            Matrix.CreateRotationY(modelYaw) *
            Matrix.CreateTranslation(
            blupi_.GetX() + blupiDrawOffset_.X, blupi_.GetY() + kPlaceholderModelYOffset - suspendDrop + blupiDrawOffset_.Y,
            blupi_.GetZ() + blupiDrawOffset_.Z);
    }

    private bool FrameRateInterpolates()
    {
        // The captures, the demos and the replays step once a loop pass, at its own pace.
        return saveData_.FrameRate > 60 && autoplay_ == null && !goldenCaptureMode_ && !goldenTraceMode_ &&
            !demoVerifying_ && !replayingResume_;
    }

    // The texts' language (Localization.hpp, the owner's Q-023): the Setup's choice, else the
    // system's (CNA's UI culture, from the platform's preferred languages, as Mobile Eggbert's
    // MyResource reads the system's), else English. The language picker (InputPad::DrawLanguagePicker,
    // the owner, 2026-11-12), over the main menu or the Setup: opened by the menu's flag and the Setup's
    // Language button; a flag chooses its language (saved at once), Back, Escape or a click off it closes.
    private void ApplyLanguage()
    {
        string system = CultureInfo.CurrentUICulture.Name;
        SetLanguage(ParseLanguage(saveData_.Language) ?? ParseLanguage(system) ?? Language.English);
        Log($"language {LanguageCode(CurrentLanguage())} (chosen \"{saveData_.Language}\", system \"{system}\").");
    }

    private void ChooseLanguage(Language language)
    {
        saveData_.Language = LanguageCode(language);
        SavePlayerData();
        ApplyLanguage();
    }

    private void OpenLanguagePicker()
    {
        languagePicking_ = true;
        inputPad_.ResetLanguagePicker(); // the press that opened it does not choose
    }

    private void UpdateLanguagePicker(MouseState mouse, bool escapePressed)
    {
        var viewport = GraphicsDevice.Viewport;
        var input = inputPad_.UpdateLanguagePicker(mouse, viewport.Width, viewport.Height);
        if (input.Chosen >= 0 && (int)input.Chosen < kLanguageCount)
        {
            ChooseLanguage(kLanguages[(int)input.Chosen]);
            languagePicking_ = false;
        }
        else if (input.BackPressed || escapePressed)
        {
            languagePicking_ = false;
        }
    }

    // The frame-rate setting's vertical sync before Run() creates the device (ApplyFrameRate()'s choice).
    public void PrepareVerticalSync()
    {
        // Before Run() creates the device, with the capture and replay modes known (main.cpp): the
        // vertical sync ApplyFrameRate() chooses in the first update, so that it has nothing to change
        // there. Above 60 fps it used to reset the device in that update -- in full screen a second
        // switch of the display's mode at every start (the owner's flash at the start, 2026-11-14).
        int rate = FrameRateInterpolates() ? saveData_.FrameRate : 60;
        if (graphics_ != null) graphics_.SynchronizeWithVerticalRetrace = rate <= 60;
    }

    // The Setup's frame rate (SaveData::GetFrameRate): above 60 the loop draws that often while the
    // game still steps 60 times a second (Update's tick gate); the frames between two steps show the
    // camera and Blupi part way between them (drawAlpha_). Never in the captures, demos and
    // replays, whose ticks must be the loop's.
    private void ApplyFrameRate()
    {
        bool interpolate = FrameRateInterpolates();
        int rate = interpolate ? saveData_.FrameRate : 60;
        if (interpolate != frameRateInterpolating_ || interpolate)
        {
            tickClock_ = 0.0;
            drawAlpha_ = 1.0f;
            previousEye_ = camera_.Position;
            previousTarget_ = cameraTarget_;
            previousBlupi_ = new Vector3(blupi_.GetX(), blupi_.GetY(), blupi_.GetZ());
        }
        frameRateInterpolating_ = interpolate;
        if (autoplay_ == null)
        {
            TargetElapsedTime = System.TimeSpan.FromSeconds(1.0 / (double)(rate));
        }
        // Above 60 the screen's refresh must not hold the frames back (most are 60 Hz).
        if (graphics_ != null && graphics_.SynchronizeWithVerticalRetrace != (rate <= 60))
        {
            graphics_.SynchronizeWithVerticalRetrace = rate <= 60;
            graphics_.ApplyChanges();
        }
        Log($"frame rate {rate}{(interpolate ? " (the steps between interpolated)" : "")}.");
    }

    private Texture2D? BlupiFaceTexture()
    {
        // The real model's face for this frame of the active clip.
        return BlupiFaceFor(blupiActiveClipName_, blupiClipTimeSeconds_);
    }

    // The real model's face for a clip at a time (BlupiFaceTexture() for his own).
    private Texture2D? BlupiFaceFor(string clip, double seconds)
    {
        if (!blupiModelIsReal_ || !blupiClipFaces_.TryGetValue(clip, out var faces) || faces.Count == 0) return null;
        int index = faces[(int)((long)(Math.Max(0.0, seconds) * blupiFaceRate_) % faces.Count)];
        return index >= 0 && index < blupiFaces_.Count ? blupiFaces_[index] : null;
    }

    private void RecordHideGhost()
    {
        if (cameraMode_ != CameraMode.ThirdPersonModel || !blupiModelLoaded_ ||
            blupi_.IsDeathHidden() || blupi_.IsAnimIconInvisible() || BlupiDrawnAsDeathSprite()) return;
        // Hide's trail (BD-0056): a copy of his pose every 10 px he moves while hidden (the
        // original's Manhattan distance, over X, Y and Z here), each fading from 30 % to
        // nothing over its 20 ticks (UpdateTick ages them; Decor.cpp:5236-5250).
        bool hidden = blupi_.GetSecretPower() == SecretPower.Hide;
        if (hidden && !hideGhostTracking_)
        {
            hideGhostTracking_ = true;
            hideGhostX_ = blupi_.GetX();
            hideGhostY_ = blupi_.GetY();
            hideGhostZ_ = blupi_.GetZ();
        }
        hideGhostTracking_ = hidden;
        if (hidden && MathF.Abs(blupi_.GetX() - hideGhostX_) + MathF.Abs(blupi_.GetY() - hideGhostY_) +
            MathF.Abs(blupi_.GetZ() - hideGhostZ_) >=
            10.0f / 64.0f)
        {
            hideGhosts_.Add(new HideGhost
            {
                World = BlupiModelWorld(BlupiCharredShape()),
                Clip = blupiActiveClipName_,
                ClipSeconds = blupiClipTimeSeconds_,
                Face = BlupiFaceTexture(),
            });
            hideGhostX_ = blupi_.GetX();
            hideGhostY_ = blupi_.GetY();
            hideGhostZ_ = blupi_.GetZ();
        }
    }

    private void CaptureInput()
    {

        tickInput_ = new();
        var keys = autoplay_ != null ? autoplayKeys_ : ReadKeyboardState(SuppressLiveInput(),
            phase_ != GamePhase.Editor && phase_ != GamePhase.Init,
            phase_ == GamePhase.Play &&
            blupi_.GetVehicleMode()==BlupiController.VehicleMode.Tank);
        if (!SuppressLiveInput() && phase_ == GamePhase.Editor)
            keys = editorCommandKeys_.Next(keys);
        // The match's chat line takes the keyboard (Q-022): Blupi stands, Escape does not pause.
        if (!NetTypingInMatch())
            foreach (var key in keys.GetPressedKeys()) tickInput_.Keys.Add((int)key);
        tickInput_.Keys.Sort();
        var mouse = ReadMouseState(SuppressLiveInput());
        tickInput_.MouseX = mouse.X;
        tickInput_.MouseY = mouse.Y;
        tickInput_.Wheel = mouse.ScrollWheelValue;
        ButtonState[] buttons = [mouse.LeftButton, mouse.MiddleButton,
            mouse.RightButton, mouse.XButton1, mouse.XButton2];
        for (uint i = 0; i < 5; ++i)
            if (buttons[i] == ButtonState.Pressed) tickInput_.Buttons |= 1u << (int)i;
        if (autoplay_ != null && autoplayPointer_.Pointer)
        {
            tickInput_.MouseX = autoplayPointer_.PointerX;
            tickInput_.MouseY = autoplayPointer_.PointerY;
            tickInput_.Buttons = autoplayPointer_.PointerDown ? 1u : 0u;
        }
        var viewport = GraphicsDevice.Viewport;
        tickInput_.ViewportWidth = viewport.Width;
        tickInput_.ViewportHeight = viewport.Height;
        if (!SuppressLiveInput())
        {
            tickInput_.TouchControlsEnabled = TouchPanel.GetCapabilities().IsConnected;
            foreach (var touch in TouchPanel.GetState())
                tickInput_.Touches.Add(new(touch.Id, touch.Position.X,
                touch.Position.Y, (int)touch.State));
#if !FNA && !DESKTOP
            touchMouse_.Apply(tickInput_);
#endif
        }
        // QA: GALAXY_TOUCH_CONTROLS=1 plays as on a touch screen (its controls, the cheats' help in large
        // text on more pages), autoplay too; recorded as the real capability would be.
        if (forceTouch_) tickInput_.TouchControlsEnabled = true;

        // Physical presses arrive in event order, even if released between updates.
        // They work with a touch screen too, without starting an on-screen keyboard/IME.
        // Autoplay keeps its recorded keyboard-snapshot path.
        if (!SuppressLiveInput() && kCheatsEnabled)
        {
            tickInput_.CheatLetter = 0;
            if (pendingCheatLetters_.TryDequeue(out char letter)) tickInput_.CheatLetter = letter;
        }
    }

    private MouseState CurrentMouseState()
    {
        ButtonState Button(int bit) => (tickInput_.Buttons & (1u << bit)) != 0 ? ButtonState.Pressed : ButtonState.Released;
        return new MouseState(tickInput_.MouseX, tickInput_.MouseY, tickInput_.Wheel, Button(0), Button(1), Button(2), Button(3), Button(4));
    }

    private void DeleteResumeFile()
    {
        // A demo never touches the player's resume file (DemoReplay.hpp).
        if (demoActive_) return;
        ByteText.Remove(ResumeLog.FilePath());
    }

#if KNI
    protected override void OnDeactivated(EventArgs args)
#else
    protected override void OnDeactivated(object sender, EventArgs args)
#endif
    {
        pendingCheatLetters_.Clear();
        editorCommandKeys_.Reset();
        if (demoActive_)
        {
            // A demo is not the player's game: nothing is written or deleted, and the menu returns.
            demoStopRequested_ = true;
#if KNI
            base.OnDeactivated(args);
#else
            base.OnDeactivated(sender, args);
#endif
            return;
        }
        // The save panel open (replays 3/3): kept at once under the name typed so far, in case the
        // game does not come back (Android); Save renames it, Discard deletes it (FinishRecordingSave()).
        if (recordingSaveOpen_ && pendingRecording_ != null && recordingAutosavedPath_.Length == 0)
        {
            string draft = demoNameDraft_;
            if (SanitizeDemoName(demoNameDraft_).Length == 0) demoNameDraft_ = recordingSaveDefault_;
            recordingAutosavedPath_ = WritePendingRecording();
            demoNameDraft_ = draft;
            Log($"recording kept while away: {(recordingAutosavedPath_.Length == 0 ? "failed" : recordingAutosavedPath_)}.");
        }
        // Game1.cpp:186-198: only deactivation during Play writes CurrentWrite.
        if (phase_ == GamePhase.Play && missionStartPending_ &&
            fadeOutPhase_ == GamePhase.None)
        {
            StartResumeLog();
            if (demoRecordArmed_) BeginDemoRecording(); // as Update() would have, from this start
        }
        if ((ReplayRunning() || phase_ == GamePhase.Play) &&
            recordingResume_ && !missionStartPending_)
        {
            // Keep the complete source log if deactivated while reconstruction is in progress (replay's:
            // the whole original, whose end the replay is going back to).
            if (!ByteText.Write(ResumeLog.FilePath(), (instantReplay_.Active ? instantReplay_.Original : resumeLog_).Serialize()))
            {
                Log("could not write resume log");
                DeleteResumeFile();
            }
        }
        else
        {
            DeleteResumeFile();
        }
#if KNI
        base.OnDeactivated(args);
#else
        base.OnDeactivated(sender, args);
#endif
    }

#if KNI
    protected override void OnExiting(EventArgs args)
#elif MONOGAME
    protected override void OnExiting(object sender, ExitingEventArgs args)
#else
    protected override void OnExiting(object sender, EventArgs args)
#endif
    {
        // A recording being made is written when the window closes (--record-demo); the player's
        // (Pause > Record) is kept in My recordings under its name so far, no panel being possible.
        FinishDemoRecording();
        if (pendingRecording_ != null && recordingAutosavedPath_.Length == 0)
        {
            if (demoNameDraft_.Length == 0 || !recordingSaveOpen_) demoNameDraft_ = recordingSaveDefault_;
            var path = WritePendingRecording();
            Log($"recording saved on exit: {(path.Length == 0 ? "failed" : path)}.");
        }
        // Game1.cpp:205-208: a clean exit deletes CurrentWrite (not during a demo: DeleteResumeFile()).
        DeleteResumeFile();
        tilt_.Dispose();
        CheckWarpSave("at exit");
        net_?.Session.Dispose(); // the others are told, what was sent last arrives
#if KNI
        base.OnExiting(args);
#else
        base.OnExiting(sender, args);
#endif
    }

    // Voyage (plan.md `158`) -- a no-op unless
    // `FindInteractionEvent(InteractionSystem::EventKind::VoyageRequested)` finds one. Projects
    // whichever endpoint is still a 3D world position (via
    // `Hud::ProjectWorldToHudSpace()`, using `camera_` and the real
    // GraphicsDevice's current viewport -- accessible here via
    // `getGraphicsDeviceProperty()`, the same base-Game accessor
    // already used elsewhere in this file for on-screen touch-control
    // hit-testing) and calls `interaction_.BeginVoyage()` with both
    // fully-resolved endpoints. Called right after BOTH
    // `interaction_.Update()` and `interaction_.TryPerso()` (idempotent
    // if neither set a pending request) since `TryPerso()`'s own call
    // site runs BEFORE `Update()`'s own per-frame flag reset.
    private void ResolvePendingVoyage()
    {
        var found = FindInteractionEvent(InteractionSystem.EventKind.VoyageRequested);
        if (found is not { } voyageEvent) return;
        var viewport = GraphicsDevice.Viewport;
        viewport.Width = tickInput_.ViewportWidth;
        viewport.Height = tickInput_.ViewportHeight;
        int viewportW = viewport.Width;
        int viewportH = viewport.Height;

        bool worldIsStart = voyageEvent.VoyageWorldIsStart;
        bool projected = Hud.ProjectWorldToHudSpace(
            new Vector3(voyageEvent.VoyageWorldX, voyageEvent.VoyageWorldY,
            voyageEvent.VoyageWorldZ),
            camera_.View, camera_.Projection, viewportW, viewportH, out float projectedX, out float projectedY);
        // Clear2Ascend (real death-VFX coinflip, plan.md `158` follow-up):
        // BOTH endpoints derive from the SAME projected world point (start
        // = Blupi's projected position, end = straight up from there by a
        // fixed HUD-space offset) -- there is no independent "fixed" point
        // to fall back to if projection fails, so an un-projectable
        // ascend request is simply dropped (a dying Blupi behind the
        // camera is not a real scenario this needs to handle robustly).
        if (voyageEvent.VoyageIsAscend)
        {
            if (projected)
            {
                interaction_.BeginVoyage(worldRuntime_, voyageEvent.VoyageKind, voyageEvent.VoyageIconId, false,
                    projectedX, projectedY, projectedX,
                    projectedY - voyageEvent.VoyageAscendOffsetY, sound_,
                    voyageEvent.VoyageWorldX, voyageEvent.VoyageWorldY,
                    voyageEvent.VoyageWorldZ);
            }
            return;
        }

        if (!projected)
        {
            // Behind the camera (shouldn't happen for a just-touched
            // pickup) -- fall back to collapsing this endpoint onto the
            // OTHER (fixed) one, giving a real total=0 (the reward applies
            // on the very next tick) rather than leaving the voyage stuck.
            projectedX = voyageEvent.VoyageFixedX;
            projectedY = voyageEvent.VoyageFixedY;
        }

        float startX = worldIsStart ? projectedX : voyageEvent.VoyageFixedX;
        float startY = worldIsStart ? projectedY : voyageEvent.VoyageFixedY;
        float endX = worldIsStart ? voyageEvent.VoyageFixedX : projectedX;
        float endY = worldIsStart ? voyageEvent.VoyageFixedY : projectedY;
        interaction_.BeginVoyage(worldRuntime_, voyageEvent.VoyageKind, voyageEvent.VoyageIconId,
            voyageEvent.VoyageIsButtonChannel, startX, startY, endX, endY, sound_);
    }

    // Takes Blupi off the vehicle he rides with the action button and puts its pickup back
    // into the world where he is. The skateboard goes down 12 ticks into DeposeSkate, as the
    // original's (Decor.cpp:4527-4533): until then it is in his hands (OR-0003). A no-op if
    // not in a vehicle; plays no sound.
    private void DismountAndDepositVehicle()
    {
        if (!blupi_.IsInVehicle())
        {
            return;
        }
        ObjectType depositType = VehicleModeToObjectType(blupi_.GetVehicleMode());
        MobileObjSpec deposited = new();
        deposited.Type = depositType;
        deposited.Active = true;
        deposited.PosStartX = deposited.PosEndX = deposited.CurrentX = blupi_.GetX();
        deposited.PosStartY = deposited.PosEndY = deposited.CurrentY = blupi_.GetY();
        deposited.PosStartZ = deposited.PosEndZ = deposited.CurrentZ = blupi_.GetZ();
        // Real DeposeSkate anim (plan.md BLUPI-091 gap, table_blupi ID 43, wired 2026-07-19) --
        // Skateboard is the only vehicle with a dedicated dismount pose. Its board goes down on
        // the clip's tick 12 (Decor.cpp:4527-4533); the others appear at once (ObjectStart in the
        // same tick as the dismount).
        if (blupi_.GetVehicleMode() == BlupiController.VehicleMode.Skateboard)
        {
            blupi_.TriggerOneShotAnim(BlupiController.AnimState.DeposeSkate,
                BlupiController.kDeposeSkateDuration);
            blupi_.TriggerDismount();
            pendingSkate_ = new();
            pendingSkate_.Active = true;
            pendingSkate_.Take = false;
            pendingSkate_.Seconds = 12.0f / 20.0f;
            pendingSkate_.Deposit = deposited;
            return;
        }
        helicopterDeposited_ = blupi_.GetVehicleMode() == BlupiController.VehicleMode.Helicopter;
        blupi_.TriggerDismount();
        PlaceMobileObject(worldRuntime_, deposited);
    }

    /// <summary>Whether there is a sensor to tilt, for the Setup's switch.</summary>
    private void AskForTiltSensor()
    {
        double now = Clock.Now;
        if (now - tiltAskedAt_ < 1.0) return;
        tiltAskedAt_ = now;
        tiltSupported_ = !tiltFailed_ && tilt_.Supported;
        inputPad_.SetAccelerometerSupported(tiltSupported_);
    }

    /// <summary>The live sensor's reading into this tick's input.</summary>
    private void ReadTilt()
    {
        AskForTiltSensor();
        bool wanted = saveData_.AccelActive && autoplay_ == null && tiltSupported_;
        if (wanted && !tiltRunning_)
        {
            if (!tilt_.Start())
            {
                Log("accelerometer did not start.");
                tiltFailed_ = true;
                tiltAskedAt_ = double.NegativeInfinity;
                return;
            }
            Log("accelerometer started.");
            tiltRunning_ = true;
            tiltReported_ = false;
            tiltTicksWithoutData_ = 0;
            tickInput_.AccelReset = !resumeAccelWarmStart_;
            resumeAccelWarmStart_ = false;
        }
        else if (!wanted && tiltRunning_)
        {
            tilt_.Stop();
            tiltRunning_ = tiltReading_ = false;
            resumeAccelWarmStart_ = false;
        }
        if (!tiltRunning_) return;
        tiltReading_ = tilt_.TryRead(out var acceleration);
        if (tiltReading_)
        {
            // In the screen's frame: the right side lowered reads x < 0, a turn right.
            tickInput_.AccelValid = true;
            tickInput_.AccelY = acceleration.X;
            if (tiltReported_) return;
            tiltReported_ = true;
            Log($"accelerometer reading ({acceleration.X}, {acceleration.Y}, {acceleration.Z}) g.");
        }
        else if (++tiltTicksWithoutData_ == 180) Log("accelerometer started but no reading in 3 s.");
    }

    private float AccelTurnInput()
    {
        // A replay (resume, replay or demo) reads the recorded accelerometer, never the device.
        if (!ReplayRunning() && !demoActive_) ReadTilt();
        if (tickInput_.AccelReset)
        {
            accelLastState_ = false;
            accelWaitZero_ = true;
        }
        if (!tickInput_.AccelValid) return 0.0f;
        // HandleAccelSensorCurrentValueChanged: a dead zone from the sensitivity (GameData data[7],
        // 50 by default; the Setup's slider), narrower while already tilted, a speed from a quarter
        // up; nothing until the device has once been level (accelWaitZero).
        float sensitivity = saveData_.AccelSensitivity / 100.0f;
        float y = tickInput_.AccelY;
        float threshold = (1.0f - sensitivity) * 0.06f + 0.04f;
        float adjusted = accelLastState_ ? threshold * 0.6f : threshold;
        float speed = 0.0f;
        if (y > adjusted)
        {
            speed = -Std.Min(y * 0.25f / threshold + 0.25f, 1.0f);
        }
        else if (y < -adjusted)
        {
            speed = Std.Min(-y * 0.25f / threshold + 0.25f, 1.0f);
        }
        bool started = speed != 0.0f && !accelLastState_;
        accelLastState_ = speed != 0.0f;
        if (accelWaitZero_)
        {
            if (speed == 0.0f)
            {
                accelWaitZero_ = false;
                if (!ReplayRunning() && !demoActive_)
                {
                    Log($"accelerometer level ({y} g): tilting turns.");
                }
            }
            return 0.0f;
        }
        if (started && !ReplayRunning() && !demoActive_ && accelTurnsReported_ < 4)
        {
            ++accelTurnsReported_;
            Log($"accelerometer turns {(speed > 0.0f ? "right" : "left")} ({y} g).");
        }
        return speed;
    }

    // The power drawn on him (Decor.cpp:782-818): the shield's orb and sparkles, the power's
    // stars (element.png), the Cloud's three sparks (explo.png), shown while the shared count is
    // over 25 and every other pair of ticks after; behind him, as the original draws them
    // first. Returns the power to draw, None for none.
    private SecretPower BlupiAuraShown()
    {

        SecretPower power = blupi_.GetSecretPower();
        if (power != SecretPower.Shield && power != SecretPower.Power && power != SecretPower.Cloud)
        {
            return SecretPower.None;
        }
        if (cameraMode_ != CameraMode.ThirdPersonModel || blupi_.IsDeathLocked() || blupi_.IsTeleporting())
        {
            return SecretPower.None;
        }
        // m_blupiTimeShield > 25 || (m_time / ScaleDiv(1)) % 4 < 2
        bool shown = blupi_.GetTimeShield() > 25 || worldRuntime_.GetAnimPhase() % 4 < 2;
        return shown ? power : SecretPower.None;
    }

    // Whether Blupi's death is shown by his element.png sprite instead of the model (OR-0015).
    private bool BlupiDrawnAsDeathSprite()
    {
        // Clear1 (lightning, mines, dynamite: charred, crumbling to smoking ash), Clear3 (lava)
        // and Glu (glue) are drawn from element.png in the original (Decor.cpp:2403-2410), not
        // from Blupi's sheet; the 3D clips built from those icon numbers took Blupi-sheet icons
        // instead -- 46/47 are his raised-arms wave, so he seemed to cheer as he died (OR-0015).
        // The charred frames are his model now (BlupiCharredShape()); the original's sprite stands
        // in for the rest (Glu's).
        return cameraMode_ == CameraMode.ThirdPersonModel && blupiModelIsReal_ &&
            blupi_.GetAnimState() == BlupiController.AnimState.DeathLocked &&
            blupi_.AnimIconUsesElementSheet() && !blupi_.IsAnimIconInvisible() && !blupi_.IsDeathHidden() &&
            !BlupiCharredShape().Charred && BlupiGlueModel() == null;
    }

    // The glue death's model for this frame (element 168-171 as Blupi/glu.rd4, recoloured green
    // at conversion as the sprites were), or null: then the sprite stands in. While it is
    // drawn, his own model lies flattened under it as the puddle of glue.
    private ObjectModelPose? BlupiGlueModel()
    {
        if (cameraMode_ != CameraMode.ThirdPersonModel || !blupiModelIsReal_ ||
            blupi_.GetAnimState() != BlupiController.AnimState.DeathLocked ||
            blupi_.GetDeathCause() != BlupiController.DeathCause.Glu || !blupi_.AnimIconUsesElementSheet() ||
            blupi_.IsAnimIconInvisible() || blupi_.IsDeathHidden())
        {
            return null;
        }
        return objectModelTable_.Find(ObjectTextureSource.Element, blupi_.GetRawAnimIcon());
    }

    // His charred frames (element.png 40-47, Clear1 and Clear3) drawn as his model
    // (CharredBlupi.hpp); not charred otherwise, or without the real model.
    private CharredShape BlupiCharredShape()
    {
        if (cameraMode_ != CameraMode.ThirdPersonModel || !blupiModelIsReal_ ||
            blupi_.GetAnimState() != BlupiController.AnimState.DeathLocked ||
            !blupi_.AnimIconUsesElementSheet() || blupi_.IsDeathHidden())
        {
            return CharredShape.None;
        }
        return CharredShape.OfIcon(blupi_.GetRawAnimIcon());
    }

    // The mockery's sound at its tick, cut when he leaves it (mockeryVariant_).
    private void UpdateMockerySound(float dt)
    {
        if (blupi_.MockeryStarted())
        {
            // A taunt began this frame (one may follow another at once: Mockeryp has no cooldown).
            var before = mockeryVariant_ == AnimState.Mockeryp ? SoundChannel.SoundChannel47
                : SoundChannel.SoundChannel65;
            if (mockeryVariant_ != AnimState.Stop && mockerySounded_)
            {
                sound_.Stop(before);
            }
            mockeryVariant_ = blupi_.GetAnimState();
            mockeryElapsed_ = 0.0f;
            mockerySounded_ = false;
        }
        if (mockeryVariant_ == AnimState.Stop)
        {
            return;
        }
        // Mockery and Mockeryi play channel 65 (at ticks 1 and 6), Mockeryp channel 47 (at tick 4),
        // Decor.cpp:3147-3183; leaving the action stops it (6457-6470).
        var channel = mockeryVariant_ == AnimState.Mockeryp ? SoundChannel.SoundChannel47
            : SoundChannel.SoundChannel65;
        if (blupi_.GetAnimState() != mockeryVariant_)
        {
            if (mockerySounded_)
            {
                sound_.Stop(channel);
            }
            mockeryVariant_ = AnimState.Stop;
            return;
        }
        float tick = mockeryVariant_ == AnimState.Mockery ? 1.0f : mockeryVariant_ == AnimState.Mockeryi ? 6.0f : 4.0f;
        mockeryElapsed_ += dt;
        if (!mockerySounded_ && mockeryElapsed_ * 20.0f >= tick)
        {
            sound_.Play(channel);
            mockerySounded_ = true;
        }
    }

    private void UpdateMusic()
    {

        bool inWorld = phase_ == GamePhase.Play || phase_ == GamePhase.Pause ||
            phase_ == GamePhase.PlaySetup ||
            (phase_ == GamePhase.Editor && !worldEditor_.IsBrowsing());
        uint wanted =
            inWorld && sound_.IsEnabled && autoplay_ == null && !replayingResume_ && !demoVerifying_
            ? worldRuntime_.GetWorld().MusicTrack : 0u;
        if (wanted == musicPlaying_)
        {
            return;
        }
        if (music_ != null)
        {
            MediaPlayer.Stop();
            music_.Dispose();
            music_ = null;
        }
        string path = $"Content/music/music{wanted - 1:000}.ogg";
        musicPlaying_ = wanted == 0 || PlatformFiles.IsHere(path) ? wanted : 0u; // still on its way: asked again in the next tick
        if (musicPlaying_ == 0) return;
        try
        {
            music_ = Song.FromUri("music", MusicPlace(path));
            MediaPlayer.IsRepeating = true;
            ApplyMusicVolume();
            MediaPlayer.Play(music_);
            Console.WriteLine($"GalaxyEggbert: music {path} playing.");
        }
        catch (Exception e)
        {
            Console.WriteLine($"GalaxyEggbert: music {path} not played: {e.Message}");
            music_ = null;
        }
    }

    /// <summary>Where the engine takes a piece of music from: a file, on Android with file:// before it; KNI's page has it from its server.</summary>
    private static Uri MusicPlace(string path) => OperatingSystem.IsBrowser() && PlatformFiles.Fetched == null ? new Uri(path, UriKind.Relative)
        : OperatingSystem.IsAndroid() ? new Uri("file://" + Path.GetFullPath(path)) : new Uri(Path.GetFullPath(path));

    // MediaPlayer's volume from the Setup's music slider (0.5 at 100, OR-0014's mix).
    private void ApplyMusicVolume()
    {
        // Half volume under the effects (OR-0014's mix), scaled by the Setup's music slider.
        MediaPlayer.Volume =
            0.5f * (float)(saveData_.MusicVolume) / 100.0f;
    }

    // The vehicle he rides is wrecked: gone, an explosion (ObjectType9), a small shake, sound
    // 10 -- water (Decor.cpp:5415-5435), a spring (2835-2893) and the helicopter's ceiling
    // (5264-5283).
    private void WreckVehicle()
    {
        if (!blupi_.IsInVehicle())
        {
            return;
        }
        interaction_.SpawnWreck(worldRuntime_, blupi_.GetX(), blupi_.GetY(), blupi_.GetZ());
        blupi_.TriggerDismount();
        cameraShake_.Trigger(CameraShakeType.Small);
        sound_.Play(SoundChannel.SoundChannel10);
    }

    private void TickPendingSkate(float dt)
    {
        if (!pendingSkate_.Active)
        {
            return;
        }
        pendingSkate_.Seconds -= dt;
        if (pendingSkate_.Seconds > 0.0f)
        {
            return;
        }
        pendingSkate_.Active = false;
        var objects = worldRuntime_.GetMobileObjectsMutable();
        if (pendingSkate_.Take)
        {
            if (pendingSkate_.ObjectIndex < objects.Count &&
                objects[pendingSkate_.ObjectIndex].Type == ObjectType.ObjectType24)
            {
                objects[pendingSkate_.ObjectIndex].Active = false;
            }
        }
        else
        {
            PlaceMobileObject(worldRuntime_, pendingSkate_.Deposit);
        }
    }

    private void StopVehicleMotorSound()
    {

        foreach (var channel in (SoundChannel[])[SoundChannel.SoundChannel15, SoundChannel.SoundChannel16,
            SoundChannel.SoundChannel17, SoundChannel.SoundChannel18,
            SoundChannel.SoundChannel28, SoundChannel.SoundChannel29,
            SoundChannel.SoundChannel30, SoundChannel.SoundChannel31])
            sound_.Stop(channel);
        activeMotorLoop_ = SoundChannel.SoundChannel0;
    }

    // Real vehicle motor sound crossfade (plan.md SOUND-007/008, `BlupiController::
    // HasVehicleMotor()`/`IsVehicleMotorHigh()`, found 2026-07-17) -- ports
    // `Decor::AdaptMotorVehicleSound()` exactly: computes the desired loop channel (none,
    // or the mode's own high/low variant), and if it differs from `activeMotorLoop_`, plays
    // the one-shot start sound (silence->motor) or stop sound (motor->silence), stops the
    // old loop, and starts the new one. A no-op when the desired loop already matches the
    // active one (matches the real early-out exactly). Called once per frame.
    private void UpdateVehicleMotorSound()
    {

        SoundChannel desiredLoop = SoundChannel.SoundChannel0;
        SoundChannel startSound = SoundChannel.SoundChannel0;
        SoundChannel stopSound = SoundChannel.SoundChannel0;
        switch (blupi_.GetVehicleMode())
        {
            case BlupiController.VehicleMode.Helicopter:
            desiredLoop = blupi_.IsVehicleMotorHigh() ? SoundChannel.SoundChannel16 : SoundChannel.SoundChannel18;
            startSound = SoundChannel.SoundChannel15;
            stopSound = SoundChannel.SoundChannel17;
            break;
            case BlupiController.VehicleMode.Jeep:
            case BlupiController.VehicleMode.Tank:
            case BlupiController.VehicleMode.Overcraft:
            desiredLoop = blupi_.IsVehicleMotorHigh() ? SoundChannel.SoundChannel29 : SoundChannel.SoundChannel31;
            startSound = SoundChannel.SoundChannel28;
            stopSound = SoundChannel.SoundChannel30;
            break;
            default:
            break; // None/Skateboard: no motor sound in real source either
        }

        if (activeMotorLoop_ == desiredLoop)
        {
            return;
        }
        if (activeMotorLoop_ == SoundChannel.SoundChannel0 && desiredLoop != SoundChannel.SoundChannel0)
        {
            sound_.Play(startSound);
        }
        if (activeMotorLoop_ != SoundChannel.SoundChannel0 && desiredLoop == SoundChannel.SoundChannel0)
        {
            sound_.Play(stopSound);
        }
        if (activeMotorLoop_ != SoundChannel.SoundChannel0)
        {
            sound_.Stop(activeMotorLoop_);
        }
        activeMotorLoop_ = desiredLoop;
        if (activeMotorLoop_ != SoundChannel.SoundChannel0)
        {
            sound_.Play(activeMotorLoop_, /*loop=*/true);
        }
    }

    // Death-lock/life-loss-Voyage follow-up -- a no-op unless
    // `FindInteractionEvent(InteractionSystem::EventKind::DeathLockRequested)` finds one
    // (the generic-hazard-contact/dynamite/projectile/large-creature-grab pending
    // signal from inside `interaction_.Update()`, see
    // `InteractionSystem::EventKind::DeathLockRequested`'s own
    // comment) OR `blupi_.ConsumeDeathLockResolved()` fires (an
    // ALREADY-active lock, possibly started a previous frame,
    // elapsing). Starts a new lock via `blupi_.TriggerDeathLock()` for
    // the former; for the latter, applies the real respawn (if
    // requested), predicts game-over via `interaction_.Lives() <= 1`
    // (skipping the Voyage entirely, matching real `DoorsLost()`'s "no
    // Voyage" path), and otherwise starts the real icon-48 life-loss
    // Voyage (`VoyageKind::LifeLoss`, which itself calls
    // `interaction_.LoseLife()` -- see `BeginVoyage()`'s own comment).
    // Called right after `interaction_.Update()` returns, alongside
    // `ResolvePendingVoyage()` above.
    private void ResolveDeathLock()
    {
        // Starts a NEW lock for the 4 real trigger sites living inside
        // interaction_.Update() itself (see InteractionSystem::
        // EventKind::DeathLockRequested's own comment for the exact
        // shouldRespawn/PendingDeathKind->DeathCause mapping).
        if (FindInteractionEvent(InteractionSystem.EventKind.DeathLockRequested) is { } deathLockEvent)
        {

            InteractionSystem.PendingDeathKind pendingKind = deathLockEvent.DeathLockKind;
            BlupiController.DeathCause cause = (pendingKind == InteractionSystem.PendingDeathKind.Clear1)
                ? BlupiController.DeathCause.Clear1
                : (pendingKind == InteractionSystem.PendingDeathKind.Clear2)
                ? BlupiController.DeathCause.Clear2
                : BlupiController.DeathCause.Glu;
            blupi_.TriggerDeathLock(cause, deathLockEvent.DeathLockShouldRespawn);
        }

        // Resolves an ALREADY-active lock (possibly started a prior frame)
        // that just elapsed -- see TriggerDeathLock()'s own comment for the
        // real mechanic (respawn, then the life-loss Voyage; or game over
        // with no Voyage at all if this was Blupi's last life).
        bool shouldRespawn = false;
        if (!blupi_.ConsumeDeathLockResolved(ref shouldRespawn))
        {
            return;
        }
        // In a network game every death starts again where he last stood safely (decblupi.cpp:4078,
        // `if (m_blupiRestart || m_bMulti)`).
        if (shouldRespawn || NetMatchActive())
        {
            PlaceBlupi(blupi_.GetValidX(), blupi_.GetValidY(), blupi_.GetValidZ());
        }
        // Real `if (m_nbVies > 0) { ...Voyage... } else { ...DoorsLost(), no
        // Voyage... }` (Decor.cpp:6382-6392) -- predict which branch BEFORE
        // calling anything that decrements, since LoseLife() itself is what
        // performs the decrement (inside BeginVoyage()'s own LifeLoss case
        // below, matching real VoyageInit's inline `m_nbVies--`).
        // The lives row shows the lives in reserve: with none left this death ends the game; with
        // one or more, one of them flies to him and he plays on (Decor.cpp:6379-6396).
        if (interaction_.Lives() <= 0)
        {
            interaction_.LoseLife();
            return;
        }

        var viewport = GraphicsDevice.Viewport;
        viewport.Width = tickInput_.ViewportWidth;
        viewport.Height = tickInput_.ViewportHeight;
        float endX = 0.0f, endY = 0.0f;
        bool projected = Hud.ProjectWorldToHudSpace(
            new Vector3(blupi_.GetX(), blupi_.GetY(), blupi_.GetZ()), camera_.View,
            camera_.Projection, viewport.Width, viewport.Height, out endX, out endY);
        // Real `VoyageGetPosVie(m_nbVies)` uses the PRE-decrement life count (evaluated as a call
        // argument before VoyageInit's body runs) -- kLivesX/Y/Step match Hud.cpp's own
        // constants exactly (already reused this way for Egg's own dynamic end point in `158`).
        const float kLivesX = 210.0f, kLivesY = 417.0f, kLivesStep = 16.0f;
        float startX = kLivesX + kLivesStep * (float)(interaction_.Lives());
        if (!projected)
        {
            // Behind the camera -- collapse onto the start point, same
            // fallback idiom as ResolvePendingVoyage() above.
            endX = startX;
            endY = kLivesY;
        }
        interaction_.BeginVoyage(worldRuntime_, InteractionSystem.VoyageKind.LifeLoss, 48,
            false, startX, kLivesY, endX, endY, sound_);
        // PK_DIE with the lives left (decblupi.cpp:4086), after VoyageInit's decrement.
        NetSendDie(interaction_.Lives());
    }

    // INFRA-007 (plan.md §7, step 2/3): InteractionSystem's 11 simple/position-payload
    // *ThisFrame() signals are now one typed EventsThisFrame() queue instead of 11 parallel
    // booleans -- this finds the (at most one, per-Kind) event of a given Kind this frame, or
    // nullptr if none fired. Returns a pointer rather than bool so payload-carrying kinds
    // (PowerGranted/CloudGranted/HideGranted) can read their pickup position straight off the
    // returned Event, same call site, no separate position getter needed.
    private InteractionSystem.Event? FindInteractionEvent(InteractionSystem.EventKind kind)
    {
        foreach (var e in interaction_.EventsThisFrame())
            if (e.Kind == kind) return e;
        return null;
    }

    // Sucette/Drink/Charge real 2-stage pickup delay (plan.md `173`) --
    // Starts when FindInteractionEvent() finds a PowerGranted/
    // CloudGranted/HideGranted event this frame (plays the real
    // immediate "grab" sound, starts `blupi_.TriggerPickupFreeze()`,
    // and stashes the event's own pickup position into
    // `reusablePickup_` since the freeze outlives this frame) OR
    // `blupi_.ConsumePickupFreezeResolved()` fires (plays the real
    // "complete" sound, grants Power/Hide via `blupi_.TriggerPower()`/
    // `TriggerHide()` -- Cloud's own buff already granted at contact,
    // matching real source -- and re-spawns the item at the stashed
    // position via `interaction_.RespawnPickupItem()`). Called right
    // after `interaction_.Update()` returns, alongside
    // `ResolveDeathLock()` above. Interruption returns the reusable item without granting a power.
    private void ResolvePickupFreeze()
    {

        // Finish the previous action before accepting another pickup. Death cancels
        // the controller's completion event, but must still put its reusable item back.
        BlupiController.PickupFreezeKind kind = new();
        if (blupi_.ConsumePickupFreezeResolved(out kind))
        {
            switch (kind)
            {
                case BlupiController.PickupFreezeKind.Sucette:
                blupi_.TriggerPower();
                sound_.Play(SoundChannel.SoundChannel44);
                interaction_.ResetMagicTrail(blupi_.GetX(), blupi_.GetY(), blupi_.GetZ());
                break;
                case BlupiController.PickupFreezeKind.Drink:
                blupi_.TriggerHide();
                sound_.Play(SoundChannel.SoundChannel62);
                break;
                case BlupiController.PickupFreezeKind.Charge:
                blupi_.TriggerCloud();
                sound_.Play(SoundChannel.SoundChannel55);
                break;
            }
        }
        reusablePickup_.RestoreIfReady(worldRuntime_, interaction_, blupi_.IsPickupFrozen());

        // Taking dynamite: TakeDynamite for 18 ticks without focus (Decor.cpp:6116-6128).
        if (FindInteractionEvent(InteractionSystem.EventKind.DynamiteTaken) != null)
            blupi_.TriggerOneShotAnim(BlupiController.AnimState.TakeDynamite, BlupiController.kTakeDynamiteDuration);

        var start = (InteractionSystem.EventKind eventKind, BlupiController.PickupFreezeKind pickupKind, ObjectType type, SoundChannel sound) =>
        {
            if (FindInteractionEvent(eventKind) is not { } @event) return false;
            reusablePickup_ = new ReusablePickup { X = @event.PickupX, Y = @event.PickupY, Z = @event.PickupZ, Type = type };
            if (blupi_.TriggerPickupFreeze(pickupKind))
            {
                sound_.Play(sound);
                // Charge grants Cloud at contact too (Decor.cpp:6069-6087).
                if (pickupKind == BlupiController.PickupFreezeKind.Charge) blupi_.TriggerCloud();
            }
            // Also covers a hit in the very frame the item was taken: the action
            // cannot start while death-locked, yet the interaction already hid the item.
            reusablePickup_.RestoreIfReady(worldRuntime_, interaction_, blupi_.IsPickupFrozen());
            return true;
        };
        if (!start(InteractionSystem.EventKind.PowerGranted, BlupiController.PickupFreezeKind.Sucette,
            ObjectType.ObjectType26, SoundChannel.SoundChannel50) &&
            !start(InteractionSystem.EventKind.HideGranted, BlupiController.PickupFreezeKind.Drink,
            ObjectType.ObjectType30, SoundChannel.SoundChannel57))
            start(InteractionSystem.EventKind.CloudGranted, BlupiController.PickupFreezeKind.Charge,
            ObjectType.ObjectType31, SoundChannel.SoundChannel58);
    }

    /// <summary>The model of a vehicle nobody rides, and the clip it stands in.</summary>
    private (SkinnedModel Model, string Clip)? ParkedVehicleModel(ObjectType type)
    {
        if (!blupiModelIsReal_) return null;
        foreach (var parked in kParkedVehicles)
            if (parked.Type == type)
                foreach (var (name, model) in blupiVehicles_)
                    if (name == parked.Model && model.Clips.ContainsKey(parked.Clip)) return (model, parked.Clip);
        return null;
    }

    // The sheet and icon a MoveObject's billboard shows this frame, picked
    // as the billboard passes pick them; false when it shows none (hidden,
    // inactive, a cube, a parked vehicle, an invisible frame).
    /// <summary>The sheet and the picture an object is drawn with, null when it is no picture now.</summary>
    private (ObjectTextureSource Sheet, int Icon)? ObjectSprite(MobileObjSpec obj)
    {
        var visual = ResolveObjectVisual(obj.Type, (int)obj.Phase, obj.VisualIcon);
        if (!obj.Active || !visual.Visible || visual.RenderMode != ObjectRenderMode.Billboard || ParkedVehicleModel(obj.Type) != null) return null;
        return (visual.TextureSource, PatrolIcon(obj.Type, obj.PosStartX > obj.PosEndX, obj.PatrolStep, (int)obj.PatrolTime) ?? visual.Icon);
    }

    // A cell's quarter turns from the editor (PlateRotationMetadata.hpp, OR-0071); world coordinates.
    /// <summary>A place's cell in the world's blocks, null outside it.</summary>
    private (int X, int Y, int Z)? CellAt(float x, float y, float z)
    {
        int n = worldRuntime_.GetWorld().BlocksPerAxis;
        int rx = Std.Lround(x) + WorldRuntime.kWorldCenterX, ry = Std.Lround(y), rz = Std.Lround(z) + WorldRuntime.kWorldCenterZ;
        return rx < 0 || ry < 0 || rz < 0 || rx >= n || ry >= n || rz >= n ? null : (rx, ry, rz);
    }

    private int CellQuarterTurns(float x, float y, float z) =>
        CellAt(x, y, z) is { } cell ? QuarterTurns(worldRuntime_.GetWorld(), cell.X, cell.Y, cell.Z) : 0;

    // An object's or BigDecor's quarter turns at its cell (kObjectTurnMetadataType, OR-0071).
    private int CellObjectQuarterTurns(float x, float y, float z) =>
        CellAt(x, y, z) is { } cell ? ObjectQuarterTurns(worldRuntime_.GetWorld(), cell.X, cell.Y, cell.Z) : 0;

    private bool EnemyBlupiModelDrawn(MobileObjSpec obj)
    {
        return (obj.Type == ObjectType.ObjectType32 ||
            obj.Type == ObjectType.ObjectType33) &&
            assets_.Models != null && (enemyBlupiTextures_.Count != 0);
    }

    // A conveyor lift's (47/48) tread model for its current frame (Decor/chenille.rds,
    // table_chenille/chenillei's 311-316), or the plain lift's (1, Decor/techno29.rd4), or
    // null: then it is drawn as a textured cube (the plain lift as its bar and stem).
    private ObjectModelPose? ConveyorLiftModel(MobileObjSpec obj)
    {
        // The plain lift (1) too: Decor/techno29.rd4 for its tile 29 (lift29), else its bar and stem.
        if (obj.Type != ObjectType.ObjectType47 &&
            obj.Type != ObjectType.ObjectType48 &&
            obj.Type != ObjectType.ObjectType1)
        {
            return null;
        }
        var visual = ResolveObjectVisual(obj.Type, (int)obj.Phase, obj.VisualIcon);
        if (!obj.Active || !visual.Visible)
        {
            return null;
        }
        return objectModelTable_.Find(ObjectTextureSource.ObjectM, visual.Icon);
    }

    // Dispatches cheat 1-9 (plan.md CHEAT-001..009) -- verified
    // directly against the real `Decor::CheatAction(Tables::
    // CheatCodes)`, correcting several wrong/imprecise draft
    // descriptions from an earlier, unverified plan.md pass (see
    // InteractionSystem.hpp's own per-cheat comments for exactly
    // what each one corrects). Cheat3 "ShowSecret" toggles m_bDrawSecret: the flight
    // barrier (214) is drawn (Decor.cpp:930). The original also stamps icon 214 over crates
    // (ObjectType12) whose icon is not 32-34 (Decor.cpp:896); Galaxy's crates are 3D models
    // without that icon field, so that half is not reproduced.
    private void ToggleFullscreen()
    {
        if (graphics_ == null || ReplayRunning() || demoActive_ || OperatingSystem.IsAndroid()) return;
        graphics_.ToggleFullScreen();
        saveData_.Fullscreen = graphics_.IsFullScreen;
        SavePlayerData();
    }

    private void ApplyCheat(int cheatNumber)
    {
        if (!kCheatsEnabled || inputPad_.IsCheatEntryLocked()) return;
        switch (cheatNumber)
        {
            case 1: // OpenDoors: Decor::CheatAction flips m_bCheatDoors and calls AdaptDoors(): in a
            // hub every door slides up (sound 33); elsewhere nothing opens (the typed
            // word also gives the keys, ApplyTypedCheat()).
            cheatDoors_ = !cheatDoors_;
            AdaptHubDoors(worldRuntime_.GetMissionNumber());
            RefreshTerrainMeshIfChanged();
            break;
            case 2: // SuperBlupi -- pure invincibility toggle, NOT "all abilities" (an earlier draft was wrong)
            blupi_.SetCheatSuperBlupi(!blupi_.GetCheatSuperBlupi());
            break;
            case 3: // ShowSecret: draws the flight barrier (214), invisible in play (Decor.cpp:930)
            cheatShowSecret_ = !cheatShowSecret_;
            RefreshTerrainMeshIfChanged();
            break;
            case 4: // "LayEgg" -- real effect sets lives to 9 (the enum name is misleading, no egg is spawned)
            interaction_.SetLives(9);
            break;
            case 5: // Reset gamer progress
            saveData_.Reset();
            SavePlayerData();
            inputPad_.SetJumpRight(saveData_.JumpRight);
            break;
            case 6: // Trial mode simulate-toggle -- no observable effect here, Trial phase is unreachable
            break;
            case 7: // CleanAll
            if (interaction_.CheatCleanAll(worldRuntime_))
            {
                cameraShake_.Trigger(CameraShakeType.Small);
                sound_.Play(SoundChannel.SoundChannel10); // each enemy's explosion
            }
            break;
            case 8: // AllTreasure
            interaction_.CheatAllTreasure(worldRuntime_, sound_);
            break;
            case 9: // EndGoal -- teleports to the exit; the EXISTING exit-contact check
            // re-evaluates the real win/no-win gate next frame, no forcing needed
            {
                float exitX = 0.0f, exitY = 0.0f, exitZ = 0.0f;
                if (interaction_.CheatFindExit(worldRuntime_, ref exitX, ref exitY, ref exitZ))
                {
                    blupi_.SetPosition(exitX, exitY, exitZ);
                }
                break;
            }
            default:
            break;
        }
    }

    private void StopFreecam()
    {
        if (!cheatFreecam_) return;
        if ((freecamWorldCheck_.Count != 0))
        {
            var now = ResumeSignature();
            bool equal = freecamWorldPhase_ == worldRuntime_.GetAnimPhase();
            foreach (var key in (string[])["Blupi","counters","objects","blocks","Hide trail"])
                equal = equal && now[key] == freecamWorldCheck_[key];
            Console.WriteLine($"FREECAM HOLD {(equal ? "equal" : "different")}: Blupi, counters, objects, blocks, trails, world clock.");
            freecamWorldCheck_.Clear();
            if (!equal) { autoplayExitCode_ = 1; Exit(); }
        }
        cheatFreecam_ = false;
        camera_.SetLookAt(freecamReturnEye_, freecamReturnTarget_);
        cameraTarget_ = freecamReturnTarget_;
        previousEye_ = freecamReturnEye_;
        previousTarget_ = freecamReturnTarget_;
        mouseLookActive_ = false;
        freecamYaw_ = freecamPitch_ = 0.0f;
        freecamReturnEye_ = freecamReturnTarget_ = new();
        activeCheats_.RemoveAll(other => other == "freecam");
    }

    // The original's typed cheats (InputPad::TypedCheat; `Decor::CheatAction` for each word,
    // OR-0007); the menu's nine go through ApplyCheat().
    private void ApplyTypedCheat(InputPad.TypedCheat cheat)
    {
        if (!kCheatsEnabled) return;
        if (inputPad_.IsCheatEntryLocked() && (inputPad_.IsCheatEntryLockedForRun() || cheat != TC.FairPlay)) return;

        var vehicle = (VM mode) =>
        {
            blupi_.CheatVehicle(mode, worldRuntime_.GetWorld());
            activeCheats_.RemoveAll(name => name == "ghost");
        };
        // Sucette/Charge/Drink without a pickup: the clip, then the power (ResolvePickupFreeze(),
        // no item to put back).
        var action = (BlupiController.PickupFreezeKind kind, SoundChannel sound) =>
        {
            blupi_.CheatClearForAction();
            if (blupi_.TriggerPickupFreeze(kind))
            {
                sound_.Play(sound);
                reusablePickup_ = new();
            }
        };
        switch (cheat)
        {
            case TC.Restart:
            case TC.Back:
            case TC.Mark:
            case TC.Recall:
            case TC.Replay:
            {
                string word = cheat == TC.Restart ? "restart" : cheat == TC.Back ? "back" : cheat == TC.Mark ? "mark"
                    : cheat == TC.Replay ? "replay" : "recall";
                if (TimelineCheatRefusal() is { } reason)
                    Log($"{word} ignored: {reason}.");
                else if (cheat == TC.Restart) restartPending_ = true;
                else if (cheat == TC.Replay) replayPending_ = true;
                else if (cheat == TC.Back) backPending_ = true;
                else if (cheat == TC.Mark) markPending_ = true;
                else if (markedTick_ != null) recallPending_ = true;
                else ShowDemoNotice("recall: no mark");
                break;
            }
            case TC.Freecam:
            if (NetMatchActive())
                Log("freecam refused: network match.");
            else if (cheatFreecam_) StopFreecam();
            else
            {
                cheatFreecam_ = true;
                if (Env("GALAXY_FREECAM_CHECK") != null)
                {
                    freecamWorldCheck_ = ResumeSignature();
                    freecamWorldPhase_ = worldRuntime_.GetAnimPhase();
                }
                freecamReturnEye_ = camera_.Position;
                freecamReturnTarget_ = cameraTarget_;
                var direction = cameraTarget_ - camera_.Position;
                freecamYaw_ = MathF.Atan2(direction.X, -direction.Z);
                freecamPitch_ = MathF.Asin(Std.Clamp(direction.Y / direction.Length(), -1.0f, 1.0f));
                mouseLookActive_ = false;
            }
            break;
            case TC.Snap:
            if (!ReplayRunning() && !demoActive_ && !demoRecording_ && !demoRecordArmed_) snapPending_ = true;
            break;
            case TC.Step:
            // Kept from world to world (ResumeStart::step); the gate is UpdateTick()'s.
            if (NetMatchActive())
                Log("step refused: network match.");
            else
            {
                cheatStep_ = !cheatStep_;
                stepGate_.Reset();
            }
            break;
            case TC.Practice:
            // A toggle anywhere; it acts only where back would (Update(), TimelineCheatRefusal()).
            cheatPractice_ = !cheatPractice_;
            break;
            case TC.Warp:
            {
                // Opened as the help is, also in a replay of the world's log (the panel is part of the
                // replayed tick; its load never is, WarpTo()).
                string? reason = null;
                if (NetMatchActive()) reason = "network match";
                else if (demoActive_ || demoRecording_ || demoRecordArmed_) reason = "demo";
                else if (editorPlayTestActive_) reason = "editor play-test";
                else if (phase_ != GamePhase.Play ||
                    fadeOutPhase_ != GamePhase.None ||
                    interaction_.ExitReached() || winCheerActive_) reason = "mission ending or not in Play";
                if (reason != null) Log($"warp ignored: {reason}.");
                else OpenWarpPanel();
                break;
            }
            case TC.Here:
            if (NetMatchActive()) ShowDemoNotice("here: network match");
            else if (!cheatFreecam_) ShowDemoNotice("here: freecam is off");
            else if (blupi_.FindStandingGroundBelow(worldRuntime_.GetWorld(), camera_.Position.X, camera_.Position.Y + .5f, camera_.Position.Z, WorldRuntime.IsTempPassableAtPhase(worldRuntime_.GetAnimPhase())) is { } ground)
            {
                // The diagnostic hold assertion ends before this intentional change of place.
                var eye = camera_.Position;
                StopFreecam();
                PlaceBlupi(eye.X, ground, eye.Z);
                cameraMode_ = CameraMode.ThirdPersonModel;
                chaseCamera_.Reset(blupi_.GetYaw());
                cameraSmoothedInitialized_ = false;
                lookYawOffset_ = lookPitchOffset_ = lookVertical_ = 0.0f;
                ShowDemoNotice("here");
            }
            else ShowDemoNotice("here: no standing room below");
            break;
            case TC.Trail: cheatTrail_ = !cheatTrail_; break;
            case TC.Ids: cheatIds_ = !cheatIds_; break;
            case TC.Sounds: cheatSounds_ = !cheatSounds_; break;
            case TC.Chunks: cheatChunks_ = !cheatChunks_; break;
            case TC.Xray: cheatXray_ = !cheatXray_; break;
            case TC.Hitbox: cheatHitbox_ = !cheatHitbox_; break;
            case TC.Photo:
            cheatPhoto_ = !cheatPhoto_;
            if (cheatPhoto_) cheatMenuShown_ = false;
            break;
            case TC.Freeze:
            if (NetMatchActive())
                Log("freeze ignored: network match.");
            else cheatFreeze_ = !cheatFreeze_;
            break;
            case TC.OpenDoors:
            // As the PC originals (the owner, 2026-11-14): SB1 event.cpp:4244-4249 and SB2
            // event.cpp:4916 SetAllMissions() -- the hubs' doors, no keys (Mobile Eggbert's port
            // added every key, InputPad.cpp:838-841; BD-0128). The keys are `wellkeys`.
            ApplyCheat(1);
            break;
            case TC.CleanAll: ApplyCheat(7); break;
            case TC.MegaBlupi: ApplyCheat(2); break;
            case TC.LayEgg: ApplyCheat(4); break;
            case TC.KillEgg: break; // no case in Decor::CheatAction
            case TC.FunSkate: vehicle(VM.Skateboard); break;
            case TC.GiveCopter:
            vehicle(VM.Helicopter);
            Log("givecopter activated.");
            break;
            case TC.JeepDrive: vehicle(VM.Jeep); break;
            case TC.DriveTank: vehicle(VM.Tank); break;
            case TC.IOvercraft: vehicle(VM.Overcraft); break;
            case TC.AllTreasure: ApplyCheat(8); break;
            case TC.EndGoal: ApplyCheat(9); break;
            case TC.ShowSecret: ApplyCheat(3); break;
            case TC.RoundShield:
            sound_.Play(SoundChannel.SoundChannel42);
            blupi_.CheatShield();
            interaction_.ResetMagicTrail(blupi_.GetX(), blupi_.GetY(), blupi_.GetZ());
            break;
            case TC.QuickLollipop:
            action(BlupiController.PickupFreezeKind.Sucette, SoundChannel.SoundChannel50);
            break;
            case TC.PowerCharge:
            action(BlupiController.PickupFreezeKind.Charge, SoundChannel.SoundChannel58);
            break;
            case TC.HideDrink:
            action(BlupiController.PickupFreezeKind.Drink, SoundChannel.SoundChannel57);
            break;
            case TC.TenBombs:
            interaction_.CheatSetPerso(10);
            sound_.Play(SoundChannel.SoundChannel60);
            break;
            case TC.BirdLime: interaction_.CheatSetBullets(10); break;
            case TC.UDynamite:
            interaction_.CheatSetDynamite(1);
            sound_.Play(SoundChannel.SoundChannel60);
            break;
            case TC.WellKeys: interaction_.CheatAllKeys(); break; // SB2 decdesign.cpp:1594-1596
            case TC.Zoom:
            cheatZoomStep_ = (cheatZoomStep_ + 1) % 5; // 1x, 2x, 4x, 8x, 16x (6 %), back to 1x
            break;
            case TC.Help:
            controlsHelp_.OpenCheats();
            break;
            case TC.Compass:
            cheatCompass_ = !cheatCompass_;
            break;
            case TC.Debug:
            cheatDebug_ = !cheatDebug_;
            break;
            case TC.Fps:
            cheatFps_ = !cheatFps_;
            break;
            case TC.Perf:
            // Display only (brief E): the graph starts afresh, its first frame from the next draw.
            cheatPerf_ = !cheatPerf_;
            perfHistory_.Clear();
            perfFrameEnd_ = new();
            perfUpdateMs_ = 0.0;
            perfTicks_ = 0;
            break;
            case TC.Cascades:
            // Display only (brief E): off always goes; on only where the sun's shadow map is drawn.
            if (!cheatCascades_ && !CascadesShadowsOn()) ShowDemoNotice("cascades: shadows off");
            else cheatCascades_ = !cheatCascades_;
            break;
            case TC.XMission:
            // Speedy Blupi's XMISSION (BD-0118): the editor on this world, after this tick. Not in
            // a replay (a demo, a resume reconstruction), a recording or a play-test.
            if (!demoActive_ && !ReplayRunning() && !demoRecording_ && !demoRecordArmed_ && !editorPlayTestActive_)
                xmissionPending_ = true;
            break;
            case TC.Honest:
            // Every cheat off, as fairplay's lock, and locked until the game quits: no word is taken
            // any more (fairplay, honest again) (the owner, 2026-11-09). A demo's is its own.
            if (!demoActive_) noCheatsForRun_ = true;
            TurnCheatsOff(/*forRun=*/true);
            break;
            case TC.FairPlay:
            if (!inputPad_.IsCheatEntryLocked())
                TurnCheatsOff(/*forRun=*/false);
            else
            {
                inputPad_.SetCheatEntryLocked(false);
                cheatMenuShown_ = false;
                activeCheats_.RemoveAll(name => name == "fairplay");
            }
            break;
            case TC.Ghost:
            case TC.Quick:
            case TC.Position: // the active-cheat list itself is the position toggle
            case TC.None:
            break; // ghost and quick: handled by the caller
        }
    }

    // fairplay's lock (forRun false) or honest's (true, until the application quits): every cheat off.
    private void TurnCheatsOff(bool forRun)
    {
        if (forRun) inputPad_.LockCheatEntryForRun();
        else inputPad_.SetCheatEntryLocked(true);
        cheatMenuShown_ = false;
        blupi_.DisablePersistentCheats(worldRuntime_.GetWorld());
        StopFreecam();
        cheatXray_ = cheatHitbox_ = false;
        cheatTrail_ = cheatIds_ = cheatSounds_ = cheatChunks_ = false;
        cheatStep_ = cheatPractice_ = false;
        stepGate_.Reset();
        warpPanel_.Close();
        cheatPerf_ = cheatCascades_ = false;
        cheatDoors_ = cheatShowSecret_ = cheatCompass_ = cheatDebug_ = cheatFps_ = quickCheatEnabled_ = cheatPhoto_ = cheatFreeze_ = false;
        cheatZoomStep_ = 0;
        if (IsBeyondFast(gameSpeed_))
            gameSpeed_ = GameSpeed.Normal;
        activeCheats_.Clear();
        activeCheats_.Add(forRun ? "honest" : "fairplay");
        AdaptHubDoors(worldRuntime_.GetMissionNumber());
        RefreshTerrainMeshIfChanged();
    }

}
