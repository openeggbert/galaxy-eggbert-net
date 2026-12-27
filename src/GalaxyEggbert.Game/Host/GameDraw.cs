using VM = GalaxyEggbert.Game.BlupiController.VehicleMode;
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
using GalaxyEggbert.Net;
using GalaxyEggbert.Worlds;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

public sealed partial class GalaxyEggbertGame
{
    // GalaxyEggbertGame's frame: the 3D world (DrawWorld), the HUD, menus and editor over it
    // (DrawOverlay) and the frame captures (DrawFrameCaptures). Split out of GalaxyEggbertGame.cpp.

    protected override void Draw(GameTime gameTime)
    {

        if (replayingResume_)
        {
            float seconds = ResumeReplaySeconds();
            if (!ResumeLoadingShown()) return;
            var device = GraphicsDevice;
            device.SetRenderTarget(null);
            device.Clear(new Color(0, 35, 98));
            var viewport = device.Viewport;
            float progress = resumeReplayTotal_ == 0 ? 1.0f
                : (float)((double)(resumeTicks_) / resumeReplayTotal_);
            inputPad_.DrawGalaxyLoading(device, viewport.Width, viewport.Height,
                seconds, false, progress);
            return;
        }
        var perfStart = Clock.Now;
        // Above 60 frames a second, between two steps: the camera and Blupi drawn part way between them.
        bool between = frameRateInterpolating_ && drawAlpha_ < 0.999f && phase_ == GamePhase.Play;
        var eye = camera_.Position;
        var target = cameraTarget_;
        if (between)
        {
            float t = drawAlpha_;
            var lerp = (Vector3 a, Vector3 b) =>
            { return a + (b - a) * t; };
            Vector3 blupi = new(blupi_.GetX(), blupi_.GetY(), blupi_.GetZ());
            var drawnEye = lerp(previousEye_, eye);
            var drawnTarget = lerp(previousTarget_, target);
            if (drawnEye != drawnTarget)
            {
                camera_.SetLookAt(drawnEye, drawnTarget);
            }
            blupiDrawOffset_ = lerp(previousBlupi_, blupi) - blupi;
            particleLag_ = 1.0f - t;
        }
        // Every moving object too (the lifts, the enemies, the mines...): part way from where the step
        // found it, unless it was not the same one then or jumped (a respawn, a teleport).
        List<(int Index, ObjectPlace Place)> moved = [];
        if (between)
        {
            var objects = worldRuntime_.GetMobileObjectsMutable();
            float t = drawAlpha_;
            for (int i = 0; i < objects.Count && i < previousObjects_.Count; ++i)
            {
                var obj = objects[i];
                var before = previousObjects_[i];
                float dx = obj.CurrentX - before.X, dy = obj.CurrentY - before.Y, dz = obj.CurrentZ - before.Z;
                if (!obj.Active || !before.Active || obj.Type != before.Type || dx * dx + dy * dy + dz * dz > 4.0f ||
                    (dx == 0.0f && dy == 0.0f && dz == 0.0f))
                {
                    continue;
                }
                moved.Add((i, new ObjectPlace(obj.Type, obj.Active, obj.CurrentX, obj.CurrentY, obj.CurrentZ)));
                obj.CurrentX = before.X + dx * t;
                obj.CurrentY = before.Y + dy * t;
                obj.CurrentZ = before.Z + dz * t;
            }
        }
        TraceInterpolation(between, moved);
        DrawFrame();
        if (between)
        {
            camera_.SetLookAt(eye, target);
            blupiDrawOffset_ = new Vector3(0.0f);
            particleLag_ = 0.0f;
            var objects = worldRuntime_.GetMobileObjectsMutable();
            foreach (var (i, place) in moved)
            {
                objects[i].CurrentX = place.X;
                objects[i].CurrentY = place.Y;
                objects[i].CurrentZ = place.Z;
            }
        }
        if (cheatPerf_)
        {
            // The `perf` cheat's frame: from the last drawn frame's end to this one's (PerfGraph.hpp); the
            // first after turning it on only starts the clock.
            var end = Clock.Now;
            if (perfFrameEnd_ != 0.0)
            {
                PerfSample sample = new();
                sample.FrameMs = (float)((end - perfFrameEnd_) * 1000.0);
                sample.UpdateMs = (float)perfUpdateMs_;
                sample.DrawMs = (float)((end - perfStart) * 1000.0);
                sample.Ticks = perfTicks_;
                perfHistory_.Push(sample);
            }
            perfFrameEnd_ = end;
            perfUpdateMs_ = 0.0;
            perfTicks_ = 0;
        }
        else if (perfFrameEnd_ != 0.0)
        {
            // Off (typed, or put back by a rewind or a demo's end): on again, it starts afresh.
            perfFrameEnd_ = 0.0;
            perfHistory_.Clear();
        }
        if (perfEnabled_)
        {
            double drawSeconds = (Clock.Now - perfStart);
            if (drawSeconds > 0.020)
            {
                Console.WriteLine($"GalaxyEggbertCNA perf: long draw {drawSeconds * 1000.0} ms (after update {perfUpdates_})");
            }
            if (perfUpdatesSinceDraw_ > 1)
            {
                Console.WriteLine($"GalaxyEggbertCNA perf: {perfUpdatesSinceDraw_} updates caught up before a draw (update {perfUpdates_})");
            }
            perfUpdatesSinceDraw_ = 0;
            perfDrawSeconds_ += drawSeconds;
            if (++perfFrames_ >= 120)
            {
                Console.WriteLine($"GalaxyEggbertCNA perf: draw {perfDrawSeconds_ * 1000.0 / perfFrames_} ms, models {perfModelDraws_ / perfFrames_} ({perfModelTriangles_ / perfFrames_} triangles), culled {perfModelCulled_ / perfFrames_} a frame");
                perfFrames_ = 0;
                perfDrawSeconds_ = 0.0;
                perfModelDraws_ = perfModelTriangles_ = perfModelCulled_ = 0;
            }
        }
    }

    private StreamWriter? interpTrace_;

    /// <summary>GALAXY_INTERP_TRACE: a line for every picture with the place of the camera and of one moving object.</summary>
    private void TraceInterpolation(bool between, List<(int Index, ObjectPlace Place)> moved)
    {
        if (interpTrace_ == null && Env("GALAXY_INTERP_TRACE") is { Length: > 0 } path) interpTrace_ = new StreamWriter(path) { AutoFlush = true, NewLine = "\n" };
        if (interpTrace_ == null || phase_ != GamePhase.Play) return;
        var eye = camera_.Position;
        string F(double value, int digits) => StdText.Fixed(value, digits);
        string line = $"step {interpolatedTicks_} alpha {F(drawAlpha_, 3)} between {(between ? 1 : 0)} eye {F(eye.X, 4)} {F(eye.Y, 4)} {F(eye.Z, 4)} " +
            $"shake {F(cameraShake_.OffsetX, 2)} {F(cameraShake_.OffsetY, 2)} lag {F(particleLag_, 3)} moved {moved.Count}";
        if (moved.Count != 0)
        {
            // A bullet if there is one: it moves the fastest.
            int bullet = moved.FindIndex(entry => entry.Place.Type == ObjectType.ObjectType23);
            int shown = moved[Math.Max(bullet, 0)].Index;
            var obj = worldRuntime_.GetMobileObjects()[shown];
            line += $" object {shown} type {(int)obj.Type} at {F(obj.CurrentX, 4)} {F(obj.CurrentY, 4)} {F(obj.CurrentZ, 4)}";
        }
        interpTrace_.WriteLine(line);
    }

    private void DrawPositionAxes(GraphicsDevice device, int viewportW, int viewportH, float left, float top)
    {
        // The "position" cheat's axes (the owner, 2026-11-09): the world's X, Y and Z as three arrows in
        // the editor's colours (red, green, blue), under the cheats' list, turning as the camera turns --
        // which way to face to go along X, Y or Z. Drawn in the world a little in front of the camera
        // (so they turn with it), over everything, about two lines of text high.

        float s = (float)viewportH / 480.0f;
        // Their foot: under the list, a little in from its left.
        float footX = left + 36.0f * s;
        float footY = top + 44.0f * s;
        float ndcX = footX / (float)viewportW * 2.0f - 1.0f;
        float ndcY = 1.0f - footY / (float)viewportH * 2.0f;
        const float kDepth = 2.0f;
        float tanY = MathF.Tan(camera_.FieldOfView * 0.5f);
        float tanX = tanY * camera_.AspectRatio;
        Vector3 forward = camera_.Forward;
        Vector3 right = camera_.Right;
        Vector3 up = camera_.Up;
        Vector3 foot = camera_.Position + forward * kDepth + right * (ndcX * kDepth * tanX) + up * (ndcY * kDepth * tanY);
        // About 22 reference pixels long on the screen.
        float length = 22.0f / 480.0f * 2.0f * kDepth * tanY;
        (Vector3 Direction, Color Colour, string Name)[] axes = [(new Vector3(1.0f, 0.0f, 0.0f), new Color(235, 70, 60), "X"),
            (new Vector3(0.0f, 1.0f, 0.0f), new Color(70, 215, 95), "Y"),
            (new Vector3(0.0f, 0.0f, 1.0f), new Color(70, 135, 250), "Z")];
        positionAxes_.Clear();
        List<InputPad.ScreenLabel> labels = [];
        var viewProjection = camera_.ViewProjection;
        foreach (var axis in axes)
        {
            Vector3 tip = foot + axis.Direction * length;
            // A thicker shaft (three lines a hair apart across the view) and an arrowhead facing the camera.
            Vector3 across = Xna.Cross(axis.Direction, forward);
            if (across.LengthSquared() < 1e-4f)
            {
                across = up;
            }
            across = Xna.Normalize(across);
            float hair = length * 0.03f;
            foreach (float o in (float[])[-hair, 0.0f, hair])
            {
                positionAxes_.Line(foot + across * o, tip + across * o, axis.Colour);
            }
            Vector3 back = tip - axis.Direction * (length * 0.28f);
            positionAxes_.Line(tip, back + across * (length * 0.14f), axis.Colour);
            positionAxes_.Line(tip, back - across * (length * 0.14f), axis.Colour);
            positionAxes_.Line(back + across * (length * 0.14f), back - across * (length * 0.14f), axis.Colour);
            // Its name past its tip, where the camera sees it.
            Vector3 at = foot + axis.Direction * (length * 1.35f);
            Vector4 clip = Vector4.Transform(new Vector4(at.X, at.Y, at.Z, 1.0f), viewProjection);
            if (clip.W > 0.01f)
            {
                labels.Add(new((clip.X / clip.W * 0.5f + 0.5f) * (float)viewportW,
                    (0.5f - clip.Y / clip.W * 0.5f) * (float)viewportH, axis.Name,
                    new Vector3(axis.Colour.R / 255.0f, axis.Colour.G / 255.0f,
                    axis.Colour.B / 255.0f)));
            }
        }
        positionAxes_.Draw(device, camera_.View, camera_.Projection, false);
        inputPad_.DrawLabels(device, viewportW, viewportH, labels);
    }

    // The other players' names over their heads (GalaxyEggbertGameDraw.cpp).
    private void DrawNetNames(GraphicsDevice device, int viewportW, int viewportH)
    {
        // The other players' names over their heads, in their colours (a Galaxy addition, the owner's
        // Q-021: in 3D another Blupi is easily lost from sight, behind a wall or far off; BD-0120).
        // Through walls, as far as 30 cells; not a hidden one (the drink's Hide, SEC_HIDE).

        if (!NetMatchActive() || viewportW <= 0 || viewportH <= 0) return;
        var n = net_!;
        Vector3[] kTeamColours = [new Vector3(1.0f, 0.88f, 0.15f), new Vector3(1.0f, 0.55f, 0.10f),
            new Vector3(0.35f, 0.60f, 1.0f), new Vector3(0.35f, 0.90f, 0.35f)];
        var viewProjection = camera_.ViewProjection;
        float s = (float)viewportH / 480.0f;
        List<InputPad.ScreenLabel> labels = [];
        for (int i = 0; i < n.Peers.Count; ++i)
        {
            var peer = n.Peers[i];
            var p = peer.Pose;
            if (!peer.Present || !peer.HasPose || (p.Flags & NetProtocol.kPoseHidden) != 0 ||
                p.Aura == (byte)SecretPower.Hide)
                continue;
            float t = NetPoseBlend(n, i);
            Vector3 at = new(peer.Previous.X + (p.X - peer.Previous.X) * t, peer.Previous.Y + (p.Y - peer.Previous.Y) * t + 0.7f,
                peer.Previous.Z + (p.Z - peer.Previous.Z) * t);
            float dx = at.X - blupi_.GetX(), dy = at.Y - blupi_.GetY(), dz = at.Z - blupi_.GetZ();
            if (dx * dx + dy * dy + dz * dz > 30.0f * 30.0f) continue;
            Vector4 clip = Vector4.Transform(new Vector4(at.X, at.Y, at.Z, 1.0f), viewProjection);
            if (clip.W <= 0.01f) continue;
            float x = (clip.X / clip.W * 0.5f + 0.5f) * (float)viewportW;
            float y = (0.5f - clip.Y / clip.W * 0.5f) * (float)viewportH;
            if (x < -50.0f || x > (float)viewportW + 50.0f || y < -20.0f || y > (float)viewportH + 20.0f)
                continue;
            labels.Add(new(x + 1.2f * s, y + 1.2f * s, peer.Name, new Vector3(0.0f)));
            labels.Add(new(x, y, peer.Name, kTeamColours[peer.Team % NetProtocol.kTeams]));
        }
        inputPad_.DrawLabels(device, viewportW, viewportH, labels);
    }

    private void DrawDiagnostics(GraphicsDevice device, int w, int h)
    {

        if (cheatIds_)
        {
            List<InputPad.ScreenLabel> labels = [];
            var vp = camera_.ViewProjection;
            var objects = worldRuntime_.GetMobileObjects();
            float s = (float)h/480;
            for (int i=0;i<objects.Count;++i)
            {
                var @object=objects[i];
                if (!@object.Active) continue;
                Vector3 at = new(@object.CurrentX,@object.CurrentY+.8f,@object.CurrentZ);
                if ((at-camera_.Position).LengthSquared()>25*25) continue;
                var clip=Vector4.Transform(new Vector4(at.X,at.Y,at.Z,1),vp);
                if (clip.W<=.01f || Std.Abs(clip.X)>clip.W || Std.Abs(clip.Y)>clip.W) continue;
                float x=(clip.X/clip.W*.5f+.5f)*w, y=(.5f-clip.Y/clip.W*.5f)*h;
                string text=Std.ToString(i)+" / "+Std.ToString((int)(@object.Type));
                labels.Add(new(x+s,y+s,text,new Vector3(0,0,0),.4f));
                labels.Add(new(x,y,text,new Vector3(1,1,.5f),.4f));
            }
            inputPad_.DrawLabels(device,w,h,labels);
        }
        if (cheatSounds_)
        {
            List<string> lines = ["Sound requests (oldest first)"];
            var history=sound_.History;
            for (int i=0;i<history.Size;++i)
            {
                var request=history.At(i);
                string At(float value) => StdText.Fixed(value, 1);
                lines.Add(request.Positional
                    ? $"ch {request.Channel} @ {At(request.X)},{At(request.Y)},{At(request.Z)} d={At(request.Distance)}"
                    : $"ch {request.Channel} Blupi d=0");
                lines.Add(SoundDevice.OutcomeName(request.Outcome));
            }
            inputPad_.DrawDebug(device,w,h,lines,false);
        }
    }

    // the steps they ran
    private void DrawPerf(GraphicsDevice device, int w, int h)
    {
        // The `perf` cheat's graph (brief E): the last four seconds of drawn frames, the newest at the
        // right, each a column as wide as it lasted and as tall as its time (grey; red when it took half
        // as long again as the frame rate's target or more), the time of its updates (blue) and of its
        // draw (orange) stacked at its foot; a line at 1/60 s (white) and one at the target (cyan); under
        // it each frame's steps of the game (none grey, one green, two yellow, more red); the numbers
        // below. Bottom left over the HUD's row (the lives, the chests' counter), or under the hints'
        // banner when the touch controls take the corners.
        if (w <= 0 || h <= 0) return;
        float s = (float)h / 480.0f;
        var stats = perfHistory_.Stats();
        int count = perfHistory_.WindowCount();
        int rate = frameRateInterpolating_ ? saveData_.FrameRate : 60;
        float targetMs = 1000.0f / (float)rate;
        float scaleMs = PerfHistory.GraphScaleMs(stats.WorstMs);
        const float kWidth = 300.0f, kHeight = 126.0f;
        float panelW = Std.Min(kWidth * s, (float)w - 12.0f * s);
        float left = tickInput_.TouchControlsEnabled ? ((float)w - panelW) * 0.5f : 6.0f * s;
        float top = tickInput_.TouchControlsEnabled ? 44.0f * s : (float)h - (44.0f + kHeight) * s;
        float gx0 = left + 6.0f * s, gx1 = left + panelW - 40.0f * s;
        float gy0 = top + 18.0f * s, gy1 = gy0 + 56.0f * s;
        float pixel = Std.Max(1.0f, MathF.Floor(s));
        var yOf = (float ms) => { return gy1 - Std.Min(Std.Max(ms, 0.0f), scaleMs) / scaleMs * (gy1 - gy0); };
        List<Rect> frames = [], slow = [], updates = [], draws = [];
        List<Rect>[] steps = [[], [], [], []];
        float since = 0.0f; // milliseconds back from the newest frame's end
        for (int k = 0; k < count; ++k)
        {
            var sample = perfHistory_[perfHistory_.Count - 1 - k];
            float xb = gx1 - since / PerfHistory.kWindowMs * (gx1 - gx0);
            since += sample.FrameMs;
            if (xb <= gx0) break;
            float xa = Std.Max(gx0, Std.Min(gx1 - since / PerfHistory.kWindowMs * (gx1 - gx0), xb - pixel));
            (sample.FrameMs >= targetMs * 1.5f ? slow : frames).Add(new(xa, yOf(sample.FrameMs), xb, gy1));
            float yUpdate = yOf(sample.UpdateMs);
            if (yUpdate < gy1) updates.Add(new(xa, yUpdate, xb, gy1));
            float yDraw = yOf(sample.UpdateMs + sample.DrawMs);
            if (yDraw < yUpdate) draws.Add(new(xa, yDraw, xb, yUpdate));
            steps[Std.Clamp(sample.Ticks, 0, 3)].Add(new(xa, gy1 + 2.0f * s, xb, gy1 + 7.0f * s));
        }
        float y60 = yOf(1000.0f / 60.0f), yTarget = yOf(targetMs);
        inputPad_.DrawRects(device, w, h, [new(left, top, left + panelW, top + kHeight * s)], new Vector3(0.0f), 0.62f);
        inputPad_.DrawRects(device, w, h, [new(gx0, gy0, gx1, gy1)], new Vector3(0.12f, 0.12f, 0.16f), 0.7f);
        inputPad_.DrawRects(device, w, h, frames, new Vector3(0.72f, 0.72f, 0.76f), 0.9f);
        inputPad_.DrawRects(device, w, h, slow, new Vector3(1.0f, 0.3f, 0.25f), 0.95f);
        inputPad_.DrawRects(device, w, h, updates, new Vector3(0.3f, 0.55f, 1.0f), 1.0f);
        inputPad_.DrawRects(device, w, h, draws, new Vector3(1.0f, 0.6f, 0.15f), 1.0f);
        inputPad_.DrawRects(device, w, h, [new(gx0, y60 - pixel * 0.5f, gx1, y60 + pixel * 0.5f)], new Vector3(1.0f), 0.85f);
        if (rate != 60)
            inputPad_.DrawRects(device, w, h, [new(gx0, yTarget - pixel * 0.5f, gx1, yTarget + pixel * 0.5f)],
            new Vector3(0.3f, 0.95f, 1.0f), 0.9f);
        Vector3[] kStepColours = [new Vector3(0.4f, 0.4f, 0.42f), new Vector3(0.3f, 0.85f, 0.35f),
            new Vector3(1.0f, 0.85f, 0.2f), new Vector3(1.0f, 0.3f, 0.25f)];
        for (int i = 0; i < 4; ++i) inputPad_.DrawRects(device, w, h, steps[i], kStepColours[i], 1.0f);

        // The words: left-aligned runs of coloured text (DrawLabels centres each).
        List<InputPad.ScreenLabel> labels = [];
        Vector3 white = new(1.0f, 1.0f, 1.0f);
        var text = (string value, float x, float yTop, Vector3 colour, float scale = 0.36f) => {
            float width = (float)(TextMetrics.Width(value)) * scale * s;
            labels.Add(new(x + width * 0.5f, yTop + 16.0f * scale * s, value, colour, scale));
            return x + width;
        };
        string number(string before, double value, string after = "", int digits = 1) => before + StdText.Fixed(value, digits) + after;
        float x = text("perf", left + 6.0f * s, top + 3.0f * s, white, 0.4f);
        x = text(fpsShown_ > 0.0f ? number("  ", fpsShown_, " fps", 0) : "  -- fps", x, top + 3.0f * s, white);
        text(" (target " + Std.ToString(rate) + ")", x, top + 3.0f * s, new Vector3(0.3f, 0.95f, 1.0f));
        text(number("", scaleMs, " ms", 0), gx1 + 3.0f * s, gy0 - 5.0f * s, white, 0.3f);
        text("1/60", gx1 + 3.0f * s, y60 - 5.0f * s, white, 0.3f);
        if (rate != 60 && Std.Abs(yTarget - y60) >= 9.0f * s)
            text("1/" + Std.ToString(rate), gx1 + 3.0f * s, yTarget - 5.0f * s, new Vector3(0.3f, 0.95f, 1.0f), 0.3f);
        float line = 13.0f * s;
        float y = gy1 + 9.0f * s;
        text("frame " + number("avg ", stats.AverageMs, " ms") + number(", worst ", stats.WorstMs) +
            number(", 1% slowest ", stats.SlowestPercentMs),
            left + 6.0f * s, y, white);
        y += line;
        x = text("update", left + 6.0f * s, y, new Vector3(0.45f, 0.65f, 1.0f));
        x = text(number(" avg ", stats.UpdateAverageMs) + number(" worst ", stats.UpdateWorstMs, "   "), x, y, white);
        x = text("draw", x, y, new Vector3(1.0f, 0.65f, 0.2f));
        text(number(" avg ", stats.DrawAverageMs) + number(" worst ", stats.DrawWorstMs), x, y, white);
        y += line;
        x = text("steps a frame:", left + 6.0f * s, y, white);
        x = text("  0: " + Std.ToString(stats.Ticks[0]), x, y, new Vector3(0.62f, 0.62f, 0.66f));
        x = text("  1: " + Std.ToString(stats.Ticks[1]), x, y, kStepColours[1]);
        text("  2+: " + Std.ToString(stats.Ticks[2]), x, y, kStepColours[2]);
        inputPad_.DrawLabels(device, w, h, labels);
    }

    private List<string> ActiveCheatNames()
    {
        // The cheats' names as listed; the "fps" cheat's with its reading, the "position" cheat's with
        // Blupi's place (the editor's cells: x and z from the world's corner, y up).
        List<string> names = [.. activeCheats_];
        for (int i = 0; i < names.Count; ++i)
            names[i] = names[i] switch
            {
                "fps" => fpsShown_ > 0.0f ? "fps " + StdText.Fixed(fpsShown_, 0) : "fps --", // before its first half second
                "step" => "step " + resumeTicks_, // the world log's tick
                "cascades" when !CascadesShadowsOn() => "cascades: shadows off", // turned on at High, the level lowered since
                "position" => $"x={StdText.Fixed(blupi_.GetX() + WorldRuntime.kWorldCenterX, 1)} y={StdText.Fixed(blupi_.GetY(), 1)} " +
                    $"z={StdText.Fixed(blupi_.GetZ() + WorldRuntime.kWorldCenterZ, 1)}",
                var name => name,
            };
        return names;
    }

    private static PanelLine Line(string text, float x, float y, float size, bool centred = false, bool faint = false) =>
        new() { Text = text, X = x, Y = y, Size = size, Centred = centred, Faint = faint };

    private void DrawWarpPanel(GraphicsDevice device, int w, int h)
    {
        // The `warp` cheat's panel (WarpPanel.hpp) as the network game's and the demo positions' screens.
        warpPanel_.Layout(w, h);
        var panelButtons = warpPanel_.Buttons();
        List<PanelButton> buttons = [];
        for (int i = 0; i < panelButtons.Count; ++i)
        {
            PanelButton button = new();
            button.Rect = panelButtons[i].Rect;
            button.Label = panelButtons[i].Label;
            button.Size = panelButtons[i].Label.Length > 3 ? 0.55f : 0.5f;
            button.Held = warpPanel_.Pressed() == (int)i;
            buttons.Add(button);
        }
        List<PanelLine> lines = [];
        float s = (float)h / 480.0f;
        lines.Add(Line("Arrows and Enter / A, or a click: go there; your progress stays. Esc / B: close.",
            (float)w * 0.5f, 60.0f * s, 0.36f, true));
        foreach (var caption in warpPanel_.Captions())
            lines.Add(Line(caption.Text, caption.X, caption.Y, caption.Size));
        Rect? focus = null;
        int at = warpPanel_.Focused();
        if (at >= 0 && (int)at < panelButtons.Count)
            focus = panelButtons[(int)at].Rect;
        inputPad_.DrawPanel(device, w, h, galaxyGamer_ >= 0 ? "warp: this galaxy" : "warp", buttons, lines, null,
            focus);
    }

    // Draw()'s body; Draw() times it for GALAXY_PERF.
    private void DrawFrame()
    {
        var device = GraphicsDevice;
        // The frames drawn a second, for the "fps" cheat: counted always (cheap), read every half second.
        {
            var now = Clock.Now;
            if (fpsFrames_ == 0 && fpsSince_ == 0.0)
            {
                fpsSince_ = now;
            }
            ++fpsFrames_;
            float elapsed = (float)(now - fpsSince_);
            if (elapsed >= 0.5f)
            {
                fpsShown_ = (float)fpsFrames_ / elapsed;
                fpsFrames_ = 0;
                fpsSince_ = now;
            }
        }
        // Root-caused 2026-07-13 (NEXT.md §5's "screenshot_hud.png blue-
        // background anomaly", Vulkan-only): calling GetBackBufferData()
        // mid-frame -- as the terrain-visibility diagnostic below does --
        // corrupts the REST of that same frame's rendering on CNA's Vulkan
        // backend specifically (subsequent billboards lose alpha blending
        // and render as opaque white boxes, and the terrain itself reads
        // back as flat blue by the time the end-of-frame HUD screenshot
        // below captures it). Confirmed by temporarily disabling the
        // mid-frame readback: the HUD screenshot rendered perfectly on
        // Vulkan once that mid-frame GetBackBufferData call was removed.
        // Not fixable here (the bug is inside ../cna's Vulkan backend,
        // which needs separate approval to modify) -- worked around by
        // simply never letting both one-shot diagnostics fire within the
        // same frame: drawFrameIndex_ lets the HUD screenshot wait for a
        // frame strictly after whichever frame the terrain diagnostic
        // fired on (a fresh frame that never called GetBackBufferData
        // mid-draw), so it always captures an uncorrupted frame.
        ++drawFrameIndex_;

        // Dark navy (2026-07-18, user-reported: pillarbox margins around
        // Wait's/Init's menu screens should be dark blue, not the generic
        // XNA/MonoGame "CornflowerBlue" template default this was
        // previously left at). Matches Content/backgrounds/init.png's own
        // corner pixel color exactly (sampled directly: RGB(0,35,98)), so
        // the pillarbox seamlessly matches that background's own edge tone
        // instead of showing a visible seam between a lighter placeholder
        // blue and the actual (darker) menu artwork.
        //
        // Clears the DEPTH buffer as well, and must keep doing so: this is the
        // only Clear() in the whole frame, so without it stale depth values
        // survive from frame to frame and every depth-tested draw below --
        // terrain, billboards, the background quad, the whole 3D world -- gets
        // rejected, leaving just this clear colour under the depth-test-free
        // HUD (`SetDepthTestEnabled(false)` further down).
        //
        // That is exactly what happened (user-reported 2026-08-21: "nevidim 3d
        // svet, misto toho modrou barvu"). This used to read
        // `Clear(0.0f, 0.1373f, 0.3843f, 1.0f)`, and on EasyGL that four-float
        // overload cleared depth too -- as an undocumented side effect the
        // engine has since removed on purpose (`../cna` REMED-GFX-142,
        // 2026-07-28: "COLOUR ONLY ... it used to add ClearFlags::Depth -- so
        // asking XNA to clear only the colour target silently wiped the depth
        // buffer with it"). Upstream is right and this code was the one leaning
        // on the side effect, so the fix belongs here.
        //
        // The single-argument overload is real XNA's own
        // `Target | DepthBuffer | Stencil` at the viewport's MaxDepth, so it
        // states the intent instead of re-deriving flags. RGB(0,35,98) is the
        // same colour as the float triple it replaces (0.1373*255 = 35,
        // 0.3843*255 = 98), still init.png's sampled corner pixel.
        //
        // At the start, until the title scene is up (it is built in the first update, LoadTitleScene()),
        // the window stays black: the logo's loading screen drawn meanwhile flashed for a fraction of a
        // second before the scene's own, looking like a magnified loading screen (the owner,
        // 2026-11-14). The night sky of the title scene follows black smoothly. Without the scene
        // (worlds3d/title.vwr unavailable) the logo's loading screen is drawn as before.
        device.Clear(TitleScenePending() ? new Color(0, 0, 0)
            : new Color(0, 35, 98));
        device.DepthStencilState = DepthStencilState.Default;

        // Reported live (2026-07-13): the 3D world was visible bleeding
        // through the pillarbox margins around Wait's loading-gauge screen
        // and Init's gamer-select menu -- both occur before any Play
        // session exists (Wait is a fake progress screen since
        // LoadContent() already loaded everything up front; Init is the
        // gamer-select menu, entered before any level/world is actually
        // being played), so unlike Pause/Win/Lost/Setup/Resume (which
        // legitimately freeze and show the in-progress game world behind
        // their overlay), there is no real game world to show here at all.
        // Skipping this whole block for those two phases removes the
        // bleed-through entirely instead of just papering over it with an
        // opaque quad. The Editor phase's own browser screen (plan.md
        // EDITOR-107, worldEditor_.IsBrowsing()) is the same situation --
        // no world is loaded yet while browsing -- so it's skipped too;
        // once a world is actually being edited, IsBrowsing() is false and
        // this block draws it same as any other phase.
        // The menu (Init) shows the world when it is Galaxy's title scene.
        // The Clear2 death's soul drawn as its 3D model this frame: the HUD leaves out its sprite.
        bool soulDrawnIn3D = false;
        // Nor under the Setup, which covers the whole screen (setup.png and its bars): with the 3D effects
        // the hidden world cost a whole frame's shadows and finish there.
        if ((phase_ != GamePhase.Wait || titleSceneActive_) &&
            (phase_ != GamePhase.Init || titleSceneActive_) &&
            phase_ != GamePhase.MainSetup && phase_ != GamePhase.PlaySetup &&
            !(phase_ == GamePhase.Editor && worldEditor_.IsBrowsing() && !titleSceneActive_))
        {
            // What to draw (GalaxyEggbertGameScene.cpp); with the 3D effects, first the sun's shadow map
            // (it has its own target, so before the frame's).
            BuildSceneFrame(sceneFrame_, ref soulDrawnIn3D);
            // Ultra draws the world at the window's own pixels, not the 800x480 logical surface's (which
            // CNA scales up to the window); the HUD after it stays on the logical surface. Its frames are
            // moved by a fraction of a pixel each (the TAA's samples).
            int targetW = 0, targetH = 0;
            if (sceneFrame_.Effects.Ultra)
            {
                var client = Window.ClientBounds;
                targetW = client.Width;
                targetH = client.Height;
                // The reference pictures: the samples do not depend on how many frames the computer has managed to draw.
                if (goldenCaptureAwaitingDraw_) ultraFinish_.HoldFrame(2 * goldenCaptureNextIndex_ + 2);
                sceneFrame_.Camera.Projection = ultraFinish_.Jitter(sceneFrame_.Camera.Projection, targetW, targetH);
            }
            var assets = SceneAssets();
            var finish = BeginEffects(device, assets, targetW, targetH);
            if (sceneFrame_.Effects.Enabled) device.DepthStencilState = DepthStencilState.Default;
            worldIntoTarget_ = finish != Finish.None;
            DrawWorld(device, assets);
            // The editor's gizmos with the world, against its depth (in the effects' target when there is one).
            if (phase_ == GamePhase.Editor && !worldEditor_.IsBrowsing())
            {
                worldEditor_.DrawWorldOverlays(device, camera_, worldRuntime_.GetWorld());
            }
            worldIntoTarget_ = false;
            EndEffects(device, finish);
            sceneFrame_.Camera.Projection = camera_.Projection; // aids use the unjittered view
            worldRenderer_.DrawAids(device, sceneFrame_, assets);
        }

        // Restore opaque state after the AlphaBlend block above (billboards
        // only) -- Hud manages its own blend state, but this keeps device
        // state predictable for anything drawn after this point.
        device.BlendState = BlendState.Opaque;

        // HUD quads must not be depth-tested against the 3D scene (Draw()
        // re-enables depth at the top of every frame regardless).
        device.DepthStencilState = DepthStencilState.None;

        DrawOverlay(device, soulDrawnIn3D);
        DrawFrameCaptures(device);
    }

    // The game's loaded content the world is drawn with, lent to the renderer.
    private WorldRenderAssets SceneAssets()
    {
        assets_.Ultra = UltraAssetsForFrame(GraphicsDevice);
        return assets_;
    }

    // DrawFrame's parts (GalaxyEggbertGameDraw.cpp): the 3D world, then the HUD, menus and editor
    // over it, then the frame's captures (screenshots, golden frames, autoplay shots).
    private void DrawWorld(GraphicsDevice device, WorldRenderAssets assets)
    {
        // The renderer draws the frame built (BuildSceneFrame) from the game's content (SceneAssets).
        worldRenderer_.ResetStatistics();
        worldRenderer_.Draw(device, sceneFrame_, assets,
            (GraphicsDevice drawn) => { CheckTerrainVisibility(drawn); });
        var statistics = worldRenderer_.Statistics;
        perfModelDraws_ += statistics.ModelDraws;
        perfModelTriangles_ += statistics.ModelTriangles;
        perfModelCulled_ += statistics.ModelsCulled;
    }

    // A one-shot check that the terrain is drawn textured (and screenshot.png of it), once the terrain and
    // every model are drawn and before the billboards.
    private void CheckTerrainVisibility(GraphicsDevice device)
    {
        if (worldIntoTarget_)
        {
            return; // the backbuffer cannot be read while the world goes into the effects' target
        }
        if (terrainPixelPrinted_ || !goldenCaptureMode_) return;
        terrainPixelPrinted_ = true;
        terrainPixelPrintedFrame_ = drawFrameIndex_;
        var (w, h, pixels) = ReadPicture(device);
        int nonBackgroundCount = 0;
        HashSet<uint> distinctTerrainColors = [];
        const int kGridSize = 5;
        for (int gy = 0; gy < kGridSize; ++gy)
        {
            for (int gx = 0; gx < kGridSize; ++gx)
            {
                int px = w / 2 + (gx - kGridSize / 2) * (w / 10);
                int py = h / 2 + (gy - kGridSize / 2) * (h / 10);
                var pixel = pixels[py * w + px];
                if (Math.Abs(pixel.R - 100) <= 10 && Math.Abs(pixel.G - 149) <= 10 && Math.Abs(pixel.B - 237) <= 10) continue;
                ++nonBackgroundCount;
                distinctTerrainColors.Add(((uint)pixel.R << 16) | ((uint)pixel.G << 8) | pixel.B);
            }
        }
        Log($"terrain visibility check — {nonBackgroundCount}/{kGridSize * kGridSize} sampled screen points show non-background (terrain) color, " +
            $"{distinctTerrainColors.Count} distinct color(s) among them.");
        SaveDevelopmentPicture("screenshot.png", w, h, pixels);
    }

    /// <summary>A development aid only: a folder that cannot be written to is no reason to stop the game.</summary>
    private void SaveDevelopmentPicture(string name, int w, int h, Color[] pixels)
    {
        try
        {
            SavePng(name, w, h, pixels);
            Log($"wrote {name} ({w}x{h}).");
        }
        catch (Exception failure)
        {
            Log($"no {name} ({failure.Message}).");
        }
    }

    private static (int Width, int Height, Color[] Pixels) ReadPicture(GraphicsDevice device)
    {
        var pixels = ReadPicture(device, out int width, out int height);
        return (width, height, pixels);
    }

    private void SavePng(string path, int width, int height, Color[] pixels) => SavePng(GraphicsDevice, pixels, width, height, path);

    private void DrawOverlay(GraphicsDevice device, bool soulDrawnIn3D)
    {
        if (phase_ == GamePhase.Play)
        {
            var viewport = device.Viewport;
            var eye = camera_.Position;
            hud_.DrawUnderwaterTint(device, viewport.Width, viewport.Height,
                WaterViewImmersion(worldRuntime_.GetWorld(),
                eye.X + WorldRuntime.kWorldCenterX, eye.Y, eye.Z + WorldRuntime.kWorldCenterZ));
        }

        // Real mobile-eggbert bottom HUD + interim animation-state
        // indicator (2026-07-10, see Hud.hpp for the full layout AND for
        // why this is real 3D quads instead of SpriteBatch -- CNA's Vulkan
        // backend records every SpriteBatch batch before every 3D draw, so
        // a sprite HUD is always painted over by the scene; that was the
        // real cause of the twice-reported "icon visible for a second,
        // then gone" bug, which the earlier depth-test fix addressed only
        // for EasyGL). Drawn LAST so it wins submission order on both
        // backends.
        {
            var viewport = device.Viewport;
            // Pause/Win/Lost (2026-07-13, plan.md MENU-028..039/046..057):
            // the real HUD is skipped entirely, replaced by
            // inputPad_.DrawPause()/DrawWinLost()'s real background/
            // character/buttons below -- fully hiding the normal HUD
            // outside Play via a dedicated draw call instead of a generic
            // text message.
            // Whether the training hint's banner (Hud, the top 40 reference pixels) is up: Galaxy's own
            // notices are drawn under it then (the cheats keep the original's place).
            bool trainingHintShown = false;
            bool phaseHasRealScreen = phase_ == GamePhase.Pause ||
                phase_ == GamePhase.Win ||
                phase_ == GamePhase.Lost ||
                phase_ == GamePhase.PlaySetup ||
                phase_ == GamePhase.MainSetup ||
                phase_ == GamePhase.Resume ||
                phase_ == GamePhase.Wait ||
                phase_ == GamePhase.Init ||
                phase_ == GamePhase.Editor;
            bool photo = cheatPhoto_ && phase_ == GamePhase.Play;
            if (phase_ == GamePhase.Play && !photo)
            {
                DrawDiagnostics(device,viewport.Width,viewport.Height);
                if (cheatPerf_) DrawPerf(device, viewport.Width, viewport.Height);
            }
            if (!phaseHasRealScreen && !photo)
            {
                // Training-hint lookup (plan.md HUD-024): real grid position
                // (not render-centered, WorldRuntime::kWorldCenterX/Z offset
                // reversed, matching every other grid<->render conversion this
                // session).
                int hintGridX = (int)(Std.Lround(blupi_.GetX())) + WorldRuntime.kWorldCenterX;
                int hintGridZ = (int)(Std.Lround(blupi_.GetZ())) + WorldRuntime.kWorldCenterZ;
                // A 3D world that places its own hint zones (HintZoneRecord)
                // uses them; otherwise the original tables' 2D rects apply.
                int hintGridY = (int)(MathF.Floor(blupi_.GetY()));
                var hintZones = worldRuntime_.GetHintZones();
                // The accelerometer's texts with it on (Decor.cpp:1287-1291).
                bool hintAccel = saveData_.AccelActive;
                string trainingHint = hintZones.Count == 0
                    ? TrainingHints.Find(worldRuntime_.GetMissionNumber(), hintGridX, hintGridZ,
                    interaction_.TreasuresCollected(), blupi_.IsInVehicle(),
                    interaction_.DynamiteCount() > 0, hintAccel)
                    : TrainingHints.FindInZones(worldRuntime_.GetMissionNumber(), hintZones, hintGridX, hintGridY,
                    hintGridZ, interaction_.TreasuresCollected(), blupi_.IsInVehicle(),
                    interaction_.DynamiteCount() > 0, hintAccel);
                trainingHintShown = (trainingHint.Length != 0);
                // Real treasure-counter hub gate (SCORE-017, Decor.cpp:1236)
                // -- same "mission != 1 && mission % 10 != 0" expression
                // already used for the Pause-menu showRestart gate above.
                int hudMission = worldRuntime_.GetMissionNumber();
                bool showTreasureCounter = hudMission != 1 && hudMission % 10 != 0;
                hud_.SetPersoTeam(NetTeam()); // his team's bomb icon in a network game
                hud_.Draw(device, viewport.Width, viewport.Height, new HudFrame
            {
                Lives = interaction_.Lives(),
                Key1 = interaction_.Key1Count() > 0,
                Key2 = interaction_.Key2Count() > 0,
                Key3 = interaction_.Key3Count() > 0,
                Treasures = interaction_.TreasuresCollected(),
                TotalTreasures = interaction_.TotalTreasures(),
                ShowTreasureCounter = showTreasureCounter,
                Bullets = interaction_.BulletCount(),
                Dynamite = interaction_.DynamiteCount(),
                Perso = interaction_.PersoCount(),
                WaterGauge = blupi_.IsNage() ? blupi_.GetWaterGaugeLevel() : null,
                // One gauge for every timed power, as the original's m_blupiTimeShield.
                PowerGauge = blupi_.GetSecretPower() != SecretPower.None || blupi_.IsInverted() || blupi_.IsBallooned() || blupi_.IsEcrased()
                    ? blupi_.GetTimeShield() : null,
                TrainingHint = trainingHint,
                AnimIcon = cameraMode_ == CameraMode.FirstPerson ? blupi_.GetDisplayAnimIcon() : -1,
                AnimIconUsesElementSheet = blupi_.AnimIconUsesElementSheet(),
                VoyageActive = interaction_.VoyageActive() && interaction_.VoyageIconVisible() && !soulDrawnIn3D,
                VoyageIconId = interaction_.VoyageIconId(),
                VoyageIsButtonChannel = interaction_.VoyageIsButtonChannel(),
                VoyageIsBlupiChannel = interaction_.VoyageIsBlupiChannel(),
                VoyageX = interaction_.VoyageDrawX(),
                VoyageY = interaction_.VoyageDrawY(),
                GameSpeed = gameSpeed_,
                AnimOpacity = blupi_.GetDrawOpacity(worldRuntime_.GetAnimPhase()),
                Objective = cheatCompass_ && kCheatsEnabled
                    ? InteractionSystem.NearestObjective(worldRuntime_, blupi_.GetX(), blupi_.GetY(), blupi_.GetZ()) : null,
                RightTouchControls = tickInput_.TouchControlsEnabled,
                BlupiYaw = blupi_.GetYaw(),
            });
            }

            // On-screen touch controls (2026-07-13, plan.md
            // MENU-021..027/028..039/046..057, see InputPad.hpp): the
            // real Pause screen (background/character/5 real buttons)
            // while paused, the real Win/Lost screen (background/
            // character animation/Return button) while won/lost, or the
            // real D-pad/Jump/Action/Pause overlay on top of the live 3D
            // scene + HUD while playing.
            if (phase_ == GamePhase.Pause)
            {
                int mission = worldRuntime_.GetMissionNumber();
                bool showBack = mission != 1 && !NetMatchActive();
                bool showRestart = mission != 1 && mission % 10 != 0 && !NetMatchActive();
                if (NetTypingInMatch())
                    DrawNetMatchKeyboard(device, viewport.Width, viewport.Height);
                else
                    inputPad_.DrawPause(
                    device, viewport.Width, viewport.Height, showBack, showRestart,
                    phaseTimeSeconds_, fadeOutPhase_, CanRecordDemo() && !demoSlotsShown_ && !recordingSaveOpen_,
                    !demoSlotsShown_ && !recordingSaveOpen_,
                    (CanRevertWorld() || NetMatchActive()) && !demoSlotsShown_ && !recordingSaveOpen_,
                    NetMatchActive() ? TrMark("Message") : revertArmed_ ? TrMark("Sure?") : TrMark("Original"));
                if (demoSlotsShown_)
                    DrawDemoSlotsScreen(device, viewport.Width, viewport.Height);
                else if (demoNoticeSeconds_ > 0.0f)
                    inputPad_.DrawActiveCheats(device, viewport.Width, viewport.Height,
                [demoNotice_]);
            }
            else if (NetSpectating())
            {
                // The spectator (Q-022): the world under the one watched, his name, the notices.
                var watched = net_!.Peers[net_.Watched];
                List<string> lines = [TrCount("Watching {0}  ({1} life)", "Watching {0}  ({1} lives)", watched.Lives,
                    watched.Name, Std.ToString(watched.Lives)),
                    Tr("Left / right: another player.  Space: the results.")];
                var notices = NetNotices();
                lines.AddRange(notices);
                inputPad_.DrawActiveCheats(device, viewport.Width, viewport.Height, lines);
                DrawNetNames(device, viewport.Width, viewport.Height);
            }
            else if (phase_ == GamePhase.Win || phase_ == GamePhase.Lost)
            {
                inputPad_.DrawWinLost(device, viewport.Width, viewport.Height,
                    phase_ == GamePhase.Win, phaseTimeSeconds_);
                if (NetMatchActive())
                {
                    // The match's results under the original's text (Q-021).
                    List<string> lines = [];
                    bool won = phase_ == GamePhase.Win;
                    if (net_!.TimeUp)
                    {
                        // The time limit's end (Q-022): a first place alone or shared.
                        int firsts = 0;
                        foreach (var place in net_.FinalPlaces) if (place == 1) ++firsts;
                        lines.Add(Tr(!won ? NetTexts.kTextTimeUp
                            : firsts > 1 ? NetTexts.kTextTimeUpShared
                            : NetTexts.kTextTimeUpWon));
                    }
                    else if (won) lines.Add(Tr(NetTexts.kTextWon));
                    if (NetHostHoldsClock())
                        lines.Add(TrFormat("The others play on: time left {0} (the host waits for the end).",
                    NetTexts.ClockText(net_.LimitSeconds - net_.MatchSeconds)));
                    var results = NetResultLines();
                    lines.AddRange(results);
                    inputPad_.DrawActiveCheats(device, viewport.Width, viewport.Height, lines);
                }
                else if (demoNoticeSeconds_ > 0.0f)
                    inputPad_.DrawActiveCheats(device, viewport.Width, viewport.Height,
                [demoNotice_]);
            }
            else if (phase_ == GamePhase.PlaySetup ||
                phase_ == GamePhase.MainSetup)
            {
                inputPad_.DrawSetup(device, viewport.Width, viewport.Height,
                    sound_.IsEnabled, saveData_.JumpRight, saveData_.AutoZoom,
                    saveData_.AccelActive, phase_ == GamePhase.MainSetup,
                    saveData_.SelectedGamer, saveData_.EffectsVolume,
                    saveData_.MusicVolume, saveData_.AccelSensitivity, phaseTimeSeconds_,
                    fadeOutPhase_, TerrainReliefWanted(), EffectsLevel(), saveData_.FrameRate,
                    saveData_.TextureScale, saveData_.PlayerName(saveData_.SelectedGamer),
                    nicknameEditing_ || languagePicking_ ? null : focusHighlight_);
                if (nicknameEditing_ && phase_ == GamePhase.MainSetup)
                    DrawNicknameEditing(device, viewport.Width, viewport.Height);
                if (languagePicking_)
                    inputPad_.DrawLanguagePicker(device, viewport.Width, viewport.Height,
                    focusHighlight_);
            }
            else if (phase_ == GamePhase.Resume)
            {
                inputPad_.DrawResume(device, viewport.Width, viewport.Height,
                    phaseTimeSeconds_, fadeOutPhase_);
            }
            else if (phase_ == GamePhase.Wait)
            {
                // Galaxy's own loading screen: over the title scene once it is up, over the logo only
                // when there is no title scene; black while it is still coming (TitleScenePending(),
                // DrawFrame()); never Mobile Eggbert's wait.png.
                if (!TitleScenePending())
                    inputPad_.DrawGalaxyLoading(device, viewport.Width, viewport.Height,
                    phaseTimeSeconds_, titleSceneActive_);
            }
            else if (phase_ == GamePhase.Init)
            {
                var gamers = new InputPad.InitGamerInfo[3];
                for (int g = 0; g < 3; ++g)
                {
                    gamers[(int)g] = new InputPad.InitGamerInfo(
                        saveData_.LivesForGamer(g), saveData_.MainGatesForGamer(g),
                        saveData_.SecondaryGatesForGamer(g));
                    // The player's own galaxy (BD-0119), once it has a main hub or progress, by its name.
                    if (saveData_.GalaxyProgress(g).HasProgress ||
                        File.Exists(CustomWorldStorage.GalaxyWorldPath(g, 1)))
                        gamers[(int)g].GalaxyGates = saveData_.GalaxyGatesForGamer(g);
                    if (galaxyNamesStale_)
                        galaxyNames_[(int)g] = CustomWorldStorage.GalaxyName(g);
                    gamers[(int)g].GalaxyName = galaxyNames_[(int)g];
                    gamers[(int)g].Nickname = saveData_.Nickname(g);
                }
                galaxyNamesStale_ = false;
                if (goodbyeShown_)
                {
                    inputPad_.DrawGoodbye(device, viewport.Width, viewport.Height,
                        goodbyeSeconds_, titleSceneActive_);
                }
                else
                {
                    inputPad_.DrawInit(device, viewport.Width, viewport.Height,
                        phaseTimeSeconds_, saveData_.SelectedGamer, gamers, fadeOutPhase_,
                        /*overTitleScene=*/titleSceneActive_,
                        graphics_.IsFullScreen,
                        TrFormat("Version {0}", VersionString()),
                        BuildStampText());
                }
                if (languagePicking_ && !goodbyeShown_)
                {
                    inputPad_.DrawLanguagePicker(device, viewport.Width, viewport.Height,
                        focusHighlight_);
                }
                else if (demoSlotsShown_)
                {
                    // Over the pause screen's own picture, as from Pause (the menu's buttons hidden).
                    inputPad_.DrawPause(device, viewport.Width, viewport.Height, false, false,
                        phaseTimeSeconds_, GamePhase.None, false, false);
                    DrawDemoSlotsScreen(device, viewport.Width, viewport.Height);
                }
                else if (NetScreenShown())
                {
                    // The network game's screens, over the same picture.
                    inputPad_.DrawPause(device, viewport.Width, viewport.Height, false, false,
                        phaseTimeSeconds_, GamePhase.None, false, false);
                    DrawNetScreen(device, viewport.Width, viewport.Height);
                }
            }
            else if (phase_ == GamePhase.Play && !photo)
            {
                if (tickInput_.TouchControlsEnabled)
                    inputPad_.DrawPlay(device, viewport.Width, viewport.Height);
                if (demoActive_)
                {
                    // Speedy Blupi shows TX_DEMOPLAY ("Demo") top left while a demo plays.
                    List<string> names = [Tr("Demo")];
                    var cheats = ActiveCheatNames();
                    names.AddRange(cheats);
                    inputPad_.DrawActiveCheats(device, viewport.Width, viewport.Height, names);
                }
                else
                {
                    // Speedy Blupi's TX_DEMOREC ("REC") while the player records a demo (BD-0116), and
                    // what the last recording became.
                    // The network game's notices (the original's NotifPush) and another player's pause.
                    List<string> names = NetNotices();
                    if (demoRecording_ && demoRecordByPlayer_) names.Add(Tr("REC"));
                    // The `replay` cheat playing the last seconds again (a cheat's word, untranslated).
                    if (instantReplay_.Visible) names.Insert(0, "REPLAY");
                    bool noticeApart = demoNoticeSeconds_ > 0.0f && trainingHintShown;
                    if (demoNoticeSeconds_ > 0.0f && !noticeApart) names.Add(demoNotice_);
                    var cheats = ActiveCheatNames();
                    names.AddRange(cheats);
                    inputPad_.DrawActiveCheats(device, viewport.Width, viewport.Height, names);
                    DrawNetNames(device, viewport.Width, viewport.Height);
                    if (activeCheats_.Contains("position"))
                    {
                        var list = InputPad.ActiveCheatsRect(names, viewport.Height);
                        DrawPositionAxes(device, viewport.Width, viewport.Height, list.X0, list.Y1);
                    }
                    if (noticeApart)
                    {
                        // Under the hint's banner (40 reference pixels) and under the list beside it.
                        float listBottom = names.Count == 0 ? 0.0f : 5.0f + 18.0f * (float)names.Count;
                        inputPad_.DrawActiveCheats(device, viewport.Width, viewport.Height,
                        [demoNotice_], Std.Max(40.0f, listBottom));
                    }
                }
                if (cheatDebug_ && kCheatsEnabled)
                {
                    DebugOverlayInfo info = new();
                    info.Ticks = worldRuntime_.GetAnimPhase();
                    info.Mission = worldRuntime_.GetMissionNumber();
                    info.Region = worldRuntime_.GetSkyRegion();
                    info.Lives = interaction_.Lives();
                    info.Position = new(blupi_.GetX() + WorldRuntime.kWorldCenterX, blupi_.GetY(),
                        blupi_.GetZ() + WorldRuntime.kWorldCenterZ);
                    info.Velocity = debugVelocity_;
                    info.YawDegrees = blupi_.GetYaw() * 180.0f / 3.14159265f;
                    info.Animation = (int)(blupi_.GetAnimState());
                    info.Icon = blupi_.GetRawAnimIcon();
                    info.Speed = GameSpeedFactor(gameSpeed_);
                    info.Keys = (int)tickInput_.Keys.Count;
                    info.Touches = tickInput_.Touches.Count(t => t.State is (int)TouchLocationState.Pressed or (int)TouchLocationState.Moved);
                    info.Gamepad = !SuppressLiveInput() && ReadGamepadFrame().Connected;
                    info.Accelerometer = tickInput_.AccelValid;
                    info.Mode = blupi_.IsOnGround() ? "ground" : "air";
                    switch (blupi_.GetVehicleMode())
                    {
                        case BlupiController.VehicleMode.Helicopter: info.Mode += " heli"; break;
                        case BlupiController.VehicleMode.Jeep: info.Mode += " jeep"; break;
                        case BlupiController.VehicleMode.Tank: info.Mode += " tank"; break;
                        case BlupiController.VehicleMode.Overcraft: info.Mode += " overcraft"; break;
                        case BlupiController.VehicleMode.Skateboard: info.Mode += " skate"; break;
                        case BlupiController.VehicleMode.None: break;
                    }
                    if (blupi_.IsNage()) info.Mode += " swim";
                    if (blupi_.IsSurf()) info.Mode += " surf";
                    if (blupi_.IsGhost()) info.Mode += " ghost";
                    if (blupi_.IsBallooned()) info.Mode += " balloon";
                    if (blupi_.IsEcrased()) info.Mode += " squashed";
                    if (blupi_.IsSuspended()) info.Mode += " hanging";
                    if (blupi_.IsInverted()) info.Mode += " inverted";
                    if (blupi_.IsDeathLocked()) info.Mode += " dead";
                    inputPad_.DrawDebug(device, viewport.Width, viewport.Height,
                        info.Lines(), tickInput_.TouchControlsEnabled);
                }
            }
            else if (phase_ == GamePhase.Editor)
            {
                if (worldEditor_.IsBrowsing())
                {
                    worldEditor_.DrawBrowsing(device, viewport.Width, viewport.Height);
                }
                else
                {
                    worldEditor_.Draw(device, camera_,
                        viewport.Width, viewport.Height,worldRuntime_.GetWorld());
                }
            }

            if (phase_ == GamePhase.Editor || phase_ == GamePhase.Init)
                editorDevices_.Draw(device, viewport.Width, viewport.Height);

            // Hidden cheat menu overlay (2026-07-13, plan.md
            // CHEAT-001..009) -- real source renders it as a transparent
            // overlay layered on top of whatever's already on screen, no
            // background swap and no phase change, so this draws LAST,
            // on top of the just-drawn Play controls above (only ever
            // shown during Play, see Update()'s own gating).
            if (cheatMenuShown_ && phase_ == GamePhase.Play && !photo)
            {
                inputPad_.DrawCheatMenu(device, viewport.Width, viewport.Height);
            }
            if (phase_ == GamePhase.Play && !controlsHelp_.Shown && !cheatMenuShown_ &&
                !warpPanel_.IsOpen())
                inputPad_.DrawCheatKeyboard(device,viewport.Width,viewport.Height);
            if (controlsHelp_.Shown)
            {
                inputPad_.DrawControlsHelp(device, viewport.Width, viewport.Height,
                    controlsHelp_.Cheats, controlsHelp_.Page,
                    tickInput_.TouchControlsEnabled); // large text in more pages
            }
            else if (warpPanel_.IsOpen() && phase_ == GamePhase.Play)
            {
                DrawWarpPanel(device, viewport.Width, viewport.Height);
            }
        }
        // The "Save the recording" panel over whatever screen the recording ended on.
        if (recordingSaveOpen_) DrawRecordingSave(device);
        // A rewind about to replay (ArmRewind): this picture stays up while it runs, "Loading.." over it.
        if (rewindPending_ != null)
        {
            var viewport = device.Viewport;
            inputPad_.DrawRewindLoading(device, viewport.Width, viewport.Height);
            rewindLabelDrawn_ = true;
        }
    }

    private void DrawFrameCaptures(GraphicsDevice device)
    {
        // One-shot full-frame screenshot, taken here (2026-07-11) rather
        // than reusing the terrain-only screenshot.png above (captured
        // right after the opaque terrain pass, before billboards/HUD) --
        // that one is a deliberately earlier terrain-geometry diagnostic,
        // not meant to also cover the 2D HUD added above. This one runs
        // after every draw call in the frame, including the new HUD, so it
        // can be inspected for visual HUD verification the same way
        // screenshot.png already is for terrain.
        //
        // Gated on drawFrameIndex_ > terrainPixelPrintedFrame_ (NEXT.md §5,
        // 2026-07-13): the terrain diagnostic's own mid-frame
        // GetBackBufferData call corrupts the rest of THAT frame's
        // rendering on Vulkan (see Draw()'s own opening comment) -- waiting
        // for a later frame guarantees this screenshot captures a frame
        // that never had a mid-draw readback.
        if (!hudScreenshotWritten_ && goldenCaptureMode_ && drawFrameIndex_ > terrainPixelPrintedFrame_)
        {
            hudScreenshotWritten_ = true;
            var (w, h, pixels) = ReadPicture(device);
            SaveDevelopmentPicture("screenshot_hud.png", w, h, pixels);
        }
        if (snapPending_ && drawFrameIndex_ > terrainPixelPrintedFrame_ && !ReplayRunning() && !demoActive_)
        {
            snapPending_ = false;
            try
            {
                string folder = UserPath("screenshots");
                Directory.CreateDirectory(folder);
                string path = SnapshotPath(folder, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
                var (w, h, pixels) = ReadPicture(device);
                SavePng(path, w, h, pixels);
                ShowDemoNotice("snap: " + Path.GetFileName(path));
                Log($"snap wrote {path}");
            }
            catch (Exception failure) { ShowDemoNotice("snap: "+failure.Message); }
        }

        // A save's thumbnail (ED-0013), from the frame just drawn; the dice's play-test waits for it.
        if (phase_ == GamePhase.Editor && !worldEditor_.IsBrowsing())
        {
            var thumbnail = worldEditor_.ConsumeThumbnailRequest();
            if ((thumbnail.Length != 0))
            {
                SaveEditorThumbnail(device, thumbnail);
            }
        }

        // AUTOPLAY_SHOTS (EnableAutoplay()): this frame, HUD and all, as the player would see it.
        if (autoplayShotPending_ && drawFrameIndex_ > terrainPixelPrintedFrame_)
        {
            autoplayShotPending_ = false;
            var (w, h, pixels) = ReadPicture(device);
            // `shots N` without AUTOPLAY_SHOTS: the directory may not exist yet
            Directory.CreateDirectory("autoplay_shots");
            SavePng($"autoplay_shots/{autoplayTick_:D7}.png", w, h, pixels);
        }

        // INFRA-001 (plan.md §7) -- see EnableGoldenCaptureMode()'s own
        // comment. Fixed tick indices chosen to let the world settle
        // (terrain/camera/spawn) and cover a couple of seconds of
        // deterministic simulation at the default 60Hz fixed timestep.
        // Gated the same way as the HUD screenshot above (avoids the
        // Vulkan mid-draw-readback corruption).
        if (goldenCaptureMode_ && drawFrameIndex_ > terrainPixelPrintedFrame_)
        {
            if (goldenCaptureAwaitingDraw_ &&
                goldenCaptureNextIndex_ < kGoldenCaptureTicks.Length)
            {
                var (w, h, pixels) = ReadPicture(device);
                string filename = $"golden_frame_{kGoldenCaptureTicks[goldenCaptureNextIndex_]:D4}.png";
                SavePng(filename, w, h, pixels);
                Log($"wrote {filename} ({w}x{h}).");
                ++goldenCaptureNextIndex_;
                goldenCaptureAwaitingDraw_ = false;
                if (goldenCaptureNextIndex_ >= kGoldenCaptureTicks.Length)
                {
                    Log("golden capture complete, exiting.");
                    Exit();
                }
            }
        }
    }
    private void DrawNicknameEditing(GraphicsDevice device, int viewportW, int viewportH)
    {
        // As the network game's lines typed: the keyboard above, the name and a hint under it.
        float s = (float)viewportH / 480.0f;
        float left = (float)viewportW * 0.5f - 290.0f * s;
        int gamer = saveData_.SelectedGamer;
        string player = TrFormat("Player {0}", ((char)('A' + gamer)).ToString());
        List<PanelLine> lines = [];
        lines.Add(Line(TrFormat("Nickname:  {0}", nicknameDraft_ + "_"), left, 268.0f * s, 0.5f, false, false));
        lines.Add(Line(TrFormat("Shown in the menu and in the network game. Empty: {0}.", player), left, 300.0f * s,
                0.42f, false, true));
        lines.Add(Line(Tr("OK or Enter keeps it, Cancel or Escape leaves it as it was."), left, 322.0f * s,
            0.42f, false, true));
        inputPad_.DrawPanel(device, viewportW, viewportH, TrFormat("{0}'s nickname", player), new(), lines,
            nicknameKeyboard_, focusHighlight_);
    }
}
