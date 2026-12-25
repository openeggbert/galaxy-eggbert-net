using System;
using System.Collections.Generic;
using System.IO;
using GalaxyEggbert.Def;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

/// <summary>What the overlay shows in a frame.</summary>
public struct HudFrame()
{
    public int Lives = 0;
    public bool Key1 = false, Key2 = false, Key3 = false;
    public int Treasures = 0, TotalTreasures = 0;
    public bool ShowTreasureCounter = false;
    public int Bullets = 0, Dynamite = 0, Perso = 0;
    /// <summary>The gauges' levels in percent, null when they are not shown.</summary>
    public int? WaterGauge = null, PowerGauge = null;
    public string TrainingHint = "";
    /// <summary>One text over everything instead of the rest.</summary>
    public string OverlayMessage = "";
    /// <summary>The original's picture of what Blupi does, -1 for none.</summary>
    public int AnimIcon = -1;
    public bool AnimIconUsesElementSheet = false;
    public bool VoyageActive = false;
    public int VoyageIconId = 0;
    public bool VoyageIsButtonChannel = false, VoyageIsBlupiChannel = false;
    public float VoyageX = 0, VoyageY = 0;
    public GameSpeed GameSpeed = GameSpeed.Normal;
    public float AnimOpacity = 1.0f;
    public ObjectiveHint? Objective = null;
    public bool RightTouchControls = false;
    public float BlupiYaw = 0;
}

/// <summary>The overlay over the played world, in the original's 640 x 480.</summary>
public sealed class Hud : IDisposable
{
    private const float kRefW = 640.0f, kRefH = 480.0f;
    private const int kPanelIcon = 15;
    private const float kPanelOpacity = 0.6f;
    private const int kJaugeRowEmpty = 0, kJaugeRowRed = 1, kJaugeRowBlue = 2, kJaugeRowYellow = 3;

    private int persoIcon_ = 108;
    private Sheet? blupi_, element_, text_, pad_, jauge_, button_;
    private readonly BasicEffect? underwaterEffect_;
    private GpuMesh? underwater_;
    private static readonly BlendState kMultiply = new()
    {
        ColorSourceBlend = Blend.DestinationColor, ColorDestinationBlend = Blend.Zero, AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One,
    };

    public Hud(GraphicsDevice device)
    {
        foreach (string name in (string[])["blupi", "element", "text", "pad", "jauge", "button"])
        {
            if (File.Exists($"Content/icons/{name}.png")) continue;
            Console.WriteLine($"Hud: Content/icons/{name}.png not found -- HUD disabled.");
            return;
        }
        blupi_ = new Sheet(device, "Content/icons/blupi.png");
        element_ = new Sheet(device, "Content/icons/element.png");
        text_ = new Sheet(device, "Content/icons/text.png");
        pad_ = new Sheet(device, "Content/icons/pad.png");
        jauge_ = new Sheet(device, "Content/icons/jauge.png");
        button_ = new Sheet(device, "Content/icons/button.png");
        underwaterEffect_ = new BasicEffect(device);
    }

    public void SetPersoTeam(int team) => persoIcon_ = 108 + (team is >= 0 and < 4 ? team : 0);

    /// <summary>The blue over the picture while the camera is under water.</summary>
    public void DrawUnderwaterTint(GraphicsDevice device, int viewportW, int viewportH, float immersion)
    {
        if (underwaterEffect_ is not { } effect || !float.IsFinite(immersion) || immersion <= 0 || viewportW <= 0 || viewportH <= 0) return;
        immersion = Std.Clamp(immersion, 0.0f, 1.0f);
        List<Quad> whole = [new Quad(0, 0, viewportW, viewportH, 0, 0, 1, 1)];
        effect.DiffuseColor = new Vector3(1.0f - 0.30f * immersion, 1.0f - 0.10f * immersion, 1.0f);
        device.BlendState = kMultiply;
        FlushQuads(device, effect, ref underwater_, whole, viewportW, viewportH, 1.0f);
        effect.DiffuseColor = new Vector3(0.02f, 0.34f, 0.95f);
        effect.Alpha = 0.32f * immersion;
        device.BlendState = BlendState.AlphaBlend;
        underwater_!.Draw(device, effect);
        effect.Alpha = 1.0f;
        device.BlendState = BlendState.Opaque;
    }

    /// <summary>A place of the world on the overlay, false when it is behind the camera.</summary>
    public static bool ProjectWorldToHudSpace(Vector3 worldPos, Matrix view, Matrix projection, int viewportW, int viewportH, out float x, out float y)
    {
        x = y = 0;
        var clip = Vector4.Transform(worldPos, Matrix.Multiply(view, projection));
        if (clip.W <= 0.0001f) return false;
        float viewportX = (clip.X / clip.W * 0.5f + 0.5f) * viewportW;
        float viewportY = (1.0f - (clip.Y / clip.W * 0.5f + 0.5f)) * viewportH;
        float scale = viewportH / kRefH;
        float offsetX = (viewportW - kRefW * scale) * 0.5f;
        x = Std.Clamp((viewportX - offsetX) / scale, 0.0f, kRefW);
        y = Std.Clamp(viewportY / scale, 0.0f, kRefH);
        return true;
    }

    private static string SpeedText(GameSpeed speed) => speed switch
    {
        GameSpeed.Slow => "0.5x",
        GameSpeed.SuperSlow => "0.25x",
        GameSpeed.UltraSlow => "0.125x",
        GameSpeed.OneAndHalf => "1.5x",
        _ => Std.ToString((int)speed) + "x",
    };

    /// <summary>Like every quad of the overlay: BasicEffect's own Alpha, the colour not divided by it (the panels are darker
    /// for it, as the original's are).</summary>
    private static void Flush(GraphicsDevice device, Sheet sheet, List<Quad> quads, int w, int h, float alpha)
    {
        // Sheet.Flush divides the colour by the alpha; multiplied by it first, the two cancel out.
        var diffuse = sheet.Effect.DiffuseColor;
        if (alpha is > 0.0f and < 1.0f) sheet.Effect.DiffuseColor = diffuse * alpha;
        sheet.Flush(device, quads, w, h, alpha);
        sheet.Effect.DiffuseColor = diffuse;
    }

    public void Draw(GraphicsDevice device, int viewportW, int viewportH, in HudFrame f)
    {
        if (blupi_ == null || element_ == null || text_ == null || pad_ == null || jauge_ == null || button_ == null) return;
        float scale = viewportH / kRefH;
        float offsetX = (viewportW - kRefW * scale) * 0.5f;
        float X(float x) => offsetX + x * scale;
        float Y(float y) => y * scale;

        if (f.OverlayMessage.Length != 0)
        {
            const float kMessageScale = 1.5f;
            List<Quad> message = [];
            text_.AppendText(message, f.OverlayMessage, X(kRefW * 0.5f - TextMetrics.Width(f.OverlayMessage) * kMessageScale * 0.5f),
                Y(kRefH * 0.5f - 32.0f * kMessageScale * 0.5f), kMessageScale * scale);
            device.BlendState = BlendState.NonPremultiplied;
            text_.Flush(device, message, viewportW, viewportH, 1.0f);
            device.BlendState = BlendState.Opaque;
            return;
        }

        List<Quad> anim = [], blupi = [], element = [], text = [], pad = [], jauge = [], button = [], hint = [];
        Quad Tile(Sheet sheet, float x, float y, int icon, float size = 60.0f, int columns = 10) =>
            sheet.Tile(X(x), Y(y), X(x) + size * scale, Y(y) + size * scale, icon, size, columns);
        Quad Panel(float x0, float y0, float x1, float y1) => pad_.Cell(X(x0), Y(y0), X(x1), Y(y1), kPanelIcon, 140.0f, 8);
        void Gauge(float x, float y, int level, int row)
        {
            const float kW = 124.0f, kH = 22.0f, kFillX = 6.0f, kFillMax = 114.0f;
            Quad Part(float from, float width, int which) => new(X(x + from), Y(y), X(x + from) + width * scale, Y(y) + kH * scale,
                from / jauge_.Width, which * kH / jauge_.Height, (from + width) / jauge_.Width, (which + 1) * kH / jauge_.Height);
            jauge.Add(Part(0.0f, kW, kJaugeRowEmpty));
            if (level > 0) jauge.Add(Part(kFillX, kFillMax * level / 100.0f, row));
        }

        for (int i = 0; i < f.Lives; ++i) blupi.Add(Tile(blupi_, 210.0f + i * 16.0f, 417.0f, 48));
        if (f.AnimIcon >= 0)
        {
            const float kSize = 77.0f, kMargin = 6.0f;
            float x1 = viewportW - kMargin * scale, y1 = viewportH - kMargin * scale;
            var quad = (f.AnimIconUsesElementSheet ? element_ : blupi_).Tile(x1 - kSize * scale, y1 - kSize * scale, x1, y1, f.AnimIcon, 60.0f, 10);
            (f.AnimOpacity < 1.0f ? anim : f.AnimIconUsesElementSheet ? element : blupi).Add(quad);
        }
        if (f.Key1) element.Add(Tile(element_, 520.0f, 418.0f, 215));
        if (f.Key2) element.Add(Tile(element_, 530.0f, 418.0f, 222));
        if (f.Key3) element.Add(Tile(element_, 540.0f, 418.0f, 229));
        for (int i = 0; i < f.Bullets; ++i) element.Add(Tile(element_, 570.0f + i * 4.0f, 442.0f, 176));
        if (f.Dynamite > 0) element.Add(Tile(element_, 505.0f, 414.0f, 252));
        if (f.Perso > 0)
        {
            button.Add(Tile(button_, 0.0f, 438.0f, persoIcon_, 40.0f, 6));
            text_.AppendText(text, "= " + Std.ToString(f.Perso), X(32.0f), Y(452.0f), 0.7f * scale);
        }
        if (f.VoyageActive)
        {
            if (f.VoyageIsButtonChannel) button.Add(Tile(button_, f.VoyageX, f.VoyageY, f.VoyageIconId, 40.0f, 6));
            else if (f.VoyageIsBlupiChannel) blupi.Add(Tile(blupi_, f.VoyageX, f.VoyageY, f.VoyageIconId));
            else element.Add(Tile(element_, f.VoyageX, f.VoyageY, f.VoyageIconId));
        }
        if (f.TotalTreasures > 0 && f.ShowTreasureCounter)
        {
            pad.Add(Panel(410.0f, 445.0f, 510.0f, 480.0f));
            string count = Std.ToString(f.Treasures) + "/" + Std.ToString(f.TotalTreasures);
            text_.AppendText(text, count, X(460.0f - TextMetrics.Width(count) * 0.5f), Y(450.0f), scale);
        }
        if (f.GameSpeed != GameSpeed.Normal)
        {
            const float kTextScale = 0.55f, kPadding = 3.0f, kTextH = 14.0f, kBaseY = kRefH - 22.0f;
            string speed = SpeedText(f.GameSpeed);
            pad.Add(Panel(5.0f - kPadding, kBaseY - kPadding, 5.0f + TextMetrics.Width(speed) * kTextScale + kPadding, kBaseY + kTextH + kPadding));
            text_.AppendText(text, speed, X(5.0f), Y(kBaseY), kTextScale * scale);
        }
        if (f.WaterGauge is { } water) Gauge(90.0f, 450.0f, water, water <= 25 ? kJaugeRowRed : kJaugeRowBlue);
        if (f.PowerGauge is { } power) Gauge(90.0f, 428.0f, power, kJaugeRowYellow);
        if (f.TrainingHint.Length != 0)
        {
            hint.Add(Panel(0.0f, 0.0f, 640.0f, 40.0f));
            float width = TextMetrics.Width(f.TrainingHint);
            float textScale = width > 0.0f ? Std.Min(640.0f / width, 1.0f) : 1.0f;
            text_.AppendText(text, f.TrainingHint, X(320.0f - width * textScale * 0.5f), Y(5.0f + (1.0f - textScale) * (35.0f * 0.6f)), textScale * scale);
        }
        if (f.Objective is { } objective && float.IsFinite(objective.Distance) && objective.Distance >= 0)
        {
            var arrows = ObjectiveCompassArrows(objective, f.BlupiYaw);
            string[] lines =
            [
                Std.ToString(Std.Lround(objective.Distance)),
                arrows.Turn != 0 ? arrows.Turn.ToString() : "",
                arrows.Height != 0 ? arrows.Height.ToString() : "",
            ];
            const float kTextScale = .6f, kTop = 338, kRowHeight = 19;
            float width = 0;
            foreach (string line in lines) width = Std.Max(width, TextMetrics.Width(line) * kTextScale);
            float right = (viewportW - offsetX) / scale - (f.RightTouchControls ? 250.0f : 18.0f);
            float left = right - width;
            pad.Add(Panel(left - 6, kTop - 3, right + 6, kTop + kRowHeight * 2 + 23));
            for (int i = 0; i < lines.Length; ++i)
                text_.AppendText(text, lines[i], X(left + (width - TextMetrics.Width(lines[i]) * kTextScale) * .5f), Y(kTop + kRowHeight * i), kTextScale * scale);
        }

        device.BlendState = BlendState.NonPremultiplied;
        Flush(device, pad_, pad, viewportW, viewportH, kPanelOpacity);
        Flush(device, pad_, hint, viewportW, viewportH, 1.0f);
        Flush(device, text_, text, viewportW, viewportH, 1.0f);
        Flush(device, blupi_, blupi, viewportW, viewportH, 1.0f);
        Flush(device, element_, element, viewportW, viewportH, 1.0f);
        Flush(device, jauge_, jauge, viewportW, viewportH, 1.0f);
        Flush(device, button_, button, viewportW, viewportH, 1.0f);
        if (anim.Count != 0)
        {
            device.BlendState = BlendState.AlphaBlend;
            Flush(device, f.AnimIconUsesElementSheet ? element_ : blupi_, anim, viewportW, viewportH, f.AnimOpacity);
        }
        device.BlendState = BlendState.Opaque;
    }

    public void Dispose()
    {
        foreach (var sheet in (Sheet?[])[blupi_, element_, text_, pad_, jauge_, button_]) sheet?.Dispose();
        blupi_ = element_ = text_ = pad_ = jauge_ = button_ = null;
        underwater_?.Dispose();
        underwaterEffect_?.Dispose();
    }
}
