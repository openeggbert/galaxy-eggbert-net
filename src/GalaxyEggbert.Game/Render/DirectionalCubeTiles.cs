using System;
using System.Collections.Generic;
using GalaxyEggbert.Def;
using GalaxyEggbert.Worlds;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

public static class DirectionalCubeTiles
{
    // Every icon below answered "krychle, textura na (všech/4) bočních
    // stranách" -- all 4 side faces always show the tile's real texture;
    // only top/bottom vary, and only between "flat fallback color"
    // (TopColor/BottomColor = true, approximated via SwatchUv) and
    // "open" (false -- a real hole, like icon 200's). Source: direct
    // user Q&A in mobile-eggbert-reference/
    // questionnaire-all-remaining-tiles.md (round 2) and
    // questionnaire-unused-tiles.md (round 3), confirmed 2026-07-08 --
    // see those files for each icon's exact original wording.
    public struct SymmetricEntry
    {
        public int Icon;
        public bool TopColor;    // false = open
        public bool BottomColor; // false = open

        public SymmetricEntry(int icon = default, bool topColor = default, bool bottomColor = default)
        {
            Icon = icon;
            TopColor = topColor;
            BottomColor = bottomColor;
        }
    }

    public static readonly SymmetricEntry[] kSymmetricEntries = [
    // shora + zdola both flat color
        new(2, true, true), new(22, true, true), new(23, true, true), new(24, true, true),
        new(50, true, true), new(52, true, true), new(86, true, true),
    // Start/end markers: four textured sides and clear top/bottom. The registry's
    // doubleSidedCutout draws their inner faces too; painted texels write depth,
    // while the holes show the back (owner 2026-11-08).
        new(30, true, true), new(31, true, true),
        new(193, true, true), new(194, true, true), new(195, true, true), new(196, true, true), new(197, true, true),
        new(224, true, true), new(225, true, true), new(226, true, true), new(227, true, true), new(228, true, true),
        new(232, true, true), new(283, true, true),
    // shora flat color, zdola open
        new(25, true, false), new(26, true, false), new(27, true, false), new(29, true, false),
        new(44, true, false), new(45, true, false), new(46, true, false), new(47, true, false),
        new(51, true, false), new(87, true, false), new(88, true, false), new(89, true, false), new(90, true, false),
        new(154, true, false), new(155, true, false),
        new(250, true, false), new(251, true, false), new(252, true, false), new(253, true, false),
        new(254, true, false), new(255, true, false), new(256, true, false), new(257, true, false),
        new(258, true, false), new(259, true, false), new(260, true, false),
        new(364, true, false), new(365, true, false), new(366, true, false),
    // icon 107: shora open (false) here on PURPOSE, not a real hole --
    // its confirmed answer is "shora samostatná textura trávy"
    // (top = a SEPARATE grass texture), rendered by
    // TerrainRenderer's dedicated grass-top pass
    // (BlockDefinition::grassTop/m_grassRenderer, 2026-07-08, §8 task 3), not
    // by this table at all. Setting TopColor=false here just stops
    // this table from drawing a competing/z-fighting top face over
    // the grass plate. zdola (bottom) = hnědá plná barva, and
    // SwatchUv's bottom sample correctly picks up brown here since
    // icon 107's own texture is genuinely grass-on-top-of-dirt
    // (confirmed by looking at its crop).
        new(107, false, true),
    // Teleporter pillars (330-333, plan.md E3D-MIG-147, revised
    // 2026-07-11 per direct user Q&A live in this session --
    // supersedes the older questionnaire's "Billboard" answer, see
    // 02-tiles.md's own updated note): 4 sides always show the
    // real texture (confirmed: "modré pozadí by měla být stále
    // renderována na stranu krychle" -- blue background on the
    // cube's side), top/bottom flat fallback color (a "solid
    // pillar" per every prior questionnaire pass, no open-face cue
    // anywhere). The lower ~2/3 of this same texture (the dark
    // post graphic) is ALSO used for a separate, genuinely 3D "tip"
    // attachment hanging below the block -- TerrainRenderer's own
    // IsTeleporterTipIcon()/TeleporterTipUv(), an extra
    // AppendPyramidTipMesh call (a genuine tapering pyramid --
    // went through a non-tapering box in between, but the box's 4
    // flat faces didn't share a common vertex the way a real
    // pyramid's do, so adjacent faces' triangle-shaped alpha
    // cutouts visibly failed to connect at the block's 4 vertical
    // edges; reverted to a pyramid, now combined with the
    // alpha-blend fix from the box round, which independently
    // fixed the original "black background" issue regardless of
    // shape) inlined into AppendSpecialGeometry right after this
    // table's own cube append, not this table -- so the side faces
    // showing that same post graphic squished onto their own flat
    // surface (from using the whole-tile UV here, the same
    // convention every other entry in this table uses) is accepted
    // as a minor first-pass cosmetic overlap, not fixed with a
    // custom sub-rect UV here.
        new(BlockTypes.Teleport1, true, true),
        new(BlockTypes.Teleport2, true, true),
        new(BlockTypes.Teleport3, true, true),
        new(BlockTypes.Teleport4, true, true),
    ];

    // The 4 ventilator/fan tiles: 4 of the 6 faces always textured; the
    // remaining opposite pair is one "základna větráku" (fan base, flat
    // fallback color) and one genuinely open face (where the air exits).
    // The axis of that pair follows the fan's real blow direction, not
    // always top/bottom: FanUp (132) blows up (base at bottom, open at
    // top) and FanDown (135) blows down (base at top, open at bottom),
    // both confirmed 2026-07-08 from the actual crops (pedestal
    // touching the bottom of 132's image; mount hanging from the top of
    // 135's, mirrored). FanLeft (126)/FanRight (129) blow horizontally,
    // so their base/open pair is the X axis, not Y (axis fixed
    // 2026-07-09; NegX/PosX = left/right matches the same left/right
    // convention documented below for kDirectionalEntries). Which of
    // NegX/PosX is base vs. open was reported backwards live after that
    // first fix and corrected here the same day: base (blue) is now the
    // face AWAY from the blow direction, open (transparent) is the face
    // the fan blows toward. Putting a real texture on PosY/NegY for the
    // first time (previously those 2 faces were only ever used for
    // SwatchUv flat colors, never a directional texture) also exposed
    // that face's UV corner order doesn't read upright there -- reported
    // live as the top face needing a 180 degree turn; RotateTop180
    // below flips PosY's UV rect (U0<->U1, V0<->V1: a true 180 degree
    // turn of the sampled texture, not a mirror) for the 2 fans where
    // PosY is one of the always-textured faces. The base face's
    // flat-color swatch uses kTopSwatchV/kBottomSwatchV when the base is
    // Y-aligned (matching its "shora"/"zdola" wording) and kMidSwatchV
    // for the X-aligned 126/129 base, which has no such wording to
    // anchor to -- confirmed by direct pixel sampling of object-m.png to
    // be fully opaque at that sample point either way, ruling out a
    // swatch-alpha cause for any transparency complaint.
    //
    // 2026-10-26 (reported by the world authoring: from the side 126 blows to, its flat
    // base showed): 126/129 had base and open face the wrong way round, the base on the
    // side the fan blows toward. Their crops settle it: 126's base (the panel with the red
    // and green lights) is on the right, its propeller on the left, so it blows -X with the
    // base at +X; 129 is its mirror. On +Z, +Y and -Y the texture's u runs along +X
    // (MeshBuilder::AddBox's corner table), so the crop's right is +X there with no turn;
    // the -Z face, whose u runs along -X, is mirrored (MirrorBackZ) to keep the base on the
    // same side seen from behind. The earlier RotateTop180 had put the base at -X on top.
    public struct FanEntry
    {
        public int Icon;
        public BoxFace BaseFace;
        public BoxFace OpenFace;
        public float BaseSwatchV;
        public bool RotateTop180 = false;
        public bool MirrorBackZ = false;

        public FanEntry() { }

        public FanEntry(int icon, BoxFace baseFace, BoxFace openFace, float baseSwatchV, bool rotateTop180 = false, bool mirrorBackZ = false)
        {
            Icon = icon;
            BaseFace = baseFace;
            OpenFace = openFace;
            BaseSwatchV = baseSwatchV;
            RotateTop180 = rotateTop180;
            MirrorBackZ = mirrorBackZ;
        }
    }

    public static readonly FanEntry[] kFanEntries = [
        new(126, BoxFace.PositiveX, BoxFace.NegativeX, kMidSwatchV, false, true),  // FanLeft: blows toward -X
        new(129, BoxFace.NegativeX, BoxFace.PositiveX, kMidSwatchV, false, true),  // FanRight: blows toward +X
        new(132, BoxFace.NegativeY, BoxFace.PositiveY, kBottomSwatchV, false), // FanUp: blows up
        new(135, BoxFace.PositiveY, BoxFace.NegativeY, kTopSwatchV, false),    // FanDown: blows down
        ];

    // Icons needing exactly ONE of the 4 side faces textured (the rest
    // some mix of flat color / open), where mobile-eggbert has NO
    // per-placement rotation to read the facing from (confirmed
    // 2026-07-08: mobile-eggbert's Decor cell is just `{ icon; }`, no
    // orientation field -- see NEXT.md §3). Facing was instead
    // determined, icon by icon, from the actual crop image: an image
    // with a genuine asymmetric feature offset toward one edge uses that
    // edge (2D top/bottom -> BoxFace::PositiveZ/NegZ, 2D left/right ->
    // BoxFace::NegativeX/PosX -- same convention as the FanLeft/Right/Up/Down
    // icons already confirm mobile-eggbert uses). An image with NO
    // reliable directional cue (the large majority -- most of these are
    // small symmetric decorative icons, not oriented objects) defaults
    // to PosZ; a symmetric icon looks identical on any one face, so this
    // is a harmless tie-break, not a guess about unknown content.
    public enum Pattern : int
    {
        SingleFaceRestColor,             // 1 side tex; other 5 = flat color
            SingleFaceTopColorRestOpen,      // 1 side tex; top = color; other 4 = open
            SingleFaceTopBottomColorRestOpen,// 1 side tex; top+bottom = color; other 3 sides = open
        SingleFaceRestOpen,              // 1 side tex; other 5 = open (fully passable)
            AxisRestColor,                   // 2 opposite sides tex; other 4 = color
            AxisPlusTopBottomOtherSidesColor,// 2 opposite sides + top + bottom tex; other 2 sides = color
        AxisTopColorBottomOpenSideColorSideOpen, // 2 opposite sides tex (axis); top = color;
        // bottom = open; of the other axis' 2 sides, one =
        // color, one = open (icons 15-18).
        }

    public struct DirectionalEntry
    {
        public int Icon;
        public Pattern EntryPattern;
        public BoxFace Primary; // single-face patterns: the textured face.
        // Axis patterns: one face of the textured pair
        // (its opposite is inferred).
        // Where the flat-colour faces sample the tile (u, v); v < 0: by face (top, bottom,
        // middle). The facade tiles (a window or a door on a wall) take their wall's colour
        // from a bottom corner, where their middle is the window and their top the cornice.
        public float SwatchU = 0.5f;
        public float SwatchV = -1.0f;

        public DirectionalEntry() { }

        public DirectionalEntry(int icon, Pattern entryPattern, BoxFace primary, float swatchU = 0.5f, float swatchV = -1.0f)
        {
            Icon = icon;
            EntryPattern = entryPattern;
            Primary = primary;
            SwatchU = swatchU;
            SwatchV = swatchV;
        }
    }

    public static BoxFace Opposite(BoxFace f)
    {
        switch (f)
        {
            case BoxFace.PositiveZ: return BoxFace.NegativeZ;
            case BoxFace.NegativeZ: return BoxFace.PositiveZ;
            case BoxFace.PositiveX: return BoxFace.NegativeX;
            case BoxFace.NegativeX: return BoxFace.PositiveX;
            case BoxFace.PositiveY: return BoxFace.NegativeY;
            default:             return BoxFace.PositiveY;
        }
    }

    // The machine panels' base colour, uniform 3 texels round in each of them.
    public const float kPanelBaseU = 0.0625f;
    public const float kPanelBaseV = 0.047f;

    public static readonly DirectionalEntry[] kDirectionalEntries = [
    // Group A: single face + 5 sides flat color. Confident facing:
    // icon 392 has a light trim strip on the LEFT edge of the crop,
    // icon 393 the matching dark trim on the RIGHT edge (a real
    // matched pair from the "architectural-kit" stone set) -- every
    // other icon in this group is a small symmetric/abstract
    // decoration with no reliable edge cue, so defaults to PosZ.
    // The machine panels (3-14, 48: "a piece of machine, the other sides a plain blue") take
    // their plain blue from the panel's own base at its top-left corner, uniform in every one
    // of them: sampled by face (top, middle, bottom) the swatch caught a bolt or a green
    // lamp, stretched over the face as a stripe or a green wedge (play pass 2026-11-03).
        new(3, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, kPanelBaseU, kPanelBaseV),
        new(4, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, kPanelBaseU, kPanelBaseV),
        new(5, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, kPanelBaseU, kPanelBaseV),
        new(6, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, kPanelBaseU, kPanelBaseV),
        new(8, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, kPanelBaseU, kPanelBaseV),
        new(9, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, kPanelBaseU, kPanelBaseV),
        new(10, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, kPanelBaseU, kPanelBaseV),
        new(11, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, kPanelBaseU, kPanelBaseV),
        new(12, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, kPanelBaseU, kPanelBaseV),
        new(13, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, kPanelBaseU, kPanelBaseV),
        new(14, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, kPanelBaseU, kPanelBaseV),
        new(48, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, kPanelBaseU, kPanelBaseV),
        new(186, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, 0.06f, 0.94f),
        new(187, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, 0.06f, 0.94f),
        new(188, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, 0.06f, 0.94f),
        new(189, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, 0.06f, 0.94f),
        new(190, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, 0.06f, 0.94f),
        new(191, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, 0.06f, 0.94f),
        new(192, Pattern.SingleFaceRestColor, BoxFace.PositiveZ, 0.06f, 0.94f),
        new(390, Pattern.SingleFaceRestColor, BoxFace.PositiveZ),
        new(391, Pattern.SingleFaceRestColor, BoxFace.PositiveZ),
        new(392, Pattern.SingleFaceRestColor, BoxFace.NegativeX), // light trim on the crop's left edge
        new(393, Pattern.SingleFaceRestColor, BoxFace.PositiveX), // dark trim on the crop's right edge
        new(394, Pattern.SingleFaceRestColor, BoxFace.PositiveZ),
        new(395, Pattern.SingleFaceRestColor, BoxFace.PositiveZ),
        new(396, Pattern.SingleFaceRestColor, BoxFace.PositiveZ),
        new(397, Pattern.SingleFaceRestColor, BoxFace.PositiveZ),

    // Group B: single face + top color + other 4 (3 sides + bottom)
    // open. Icons 74/75's own wording only states the textured side
    // + top color + bottom open, leaving the other 2 sides
    // unstated; treated as open here to match this fully-specified
    // pattern (the closest confirmed analog) rather than left
    // undefined -- flag for re-confirmation if that turns out wrong.
        new(19, Pattern.SingleFaceTopColorRestOpen, BoxFace.PositiveZ),
        new(20, Pattern.SingleFaceTopColorRestOpen, BoxFace.PositiveZ),
        new(21, Pattern.SingleFaceTopColorRestOpen, BoxFace.PositiveZ),
        new(28, Pattern.SingleFaceTopColorRestOpen, BoxFace.PositiveZ),
        new(74, Pattern.SingleFaceTopColorRestOpen, BoxFace.PositiveZ),
        new(75, Pattern.SingleFaceTopColorRestOpen, BoxFace.PositiveZ),

    // Group C: single face + top AND bottom color + other 3 sides open.
        new(245, Pattern.SingleFaceTopBottomColorRestOpen, BoxFace.PositiveZ),

    // Group E: single face + all other 5 faces open (fully passable
    // except through the one textured face).
        new(66, Pattern.SingleFaceRestOpen, BoxFace.PositiveZ),

    // Group G: 2 opposite side faces textured (an axis, not a single
    // face) + all other 4 faces (top/bottom + the other 2 sides)
    // flat color. Icon 400's crop is a symmetric archway with no
    // left/right vs. front/back cue -- defaults to the Z axis.
        new(400, Pattern.AxisRestColor, BoxFace.PositiveZ),

    // Group H: 2 opposite sides + top + bottom all textured, other 2
    // sides flat color. Icon 49's crop shows a clear horizontal
    // axle/dumbbell shape spanning left-right -> X axis.
        new(49, Pattern.AxisPlusTopBottomOtherSidesColor, BoxFace.PositiveX),

    // Group I: icons 15/16/17/18 ("2 protilehlé strany + shora barva
    // + zdola průhledné + z zbylých 2 bočních stran jedna průhledná
    // a druhá barva"). Their crops (diagonal wedge cuts with a
    // small machine-piece detail) didn't give a confident axis or
    // side-asymmetry read even after direct user review on
    // 2026-07-09 (confirmed only that icons 15/17 are a horizontal
    // mirror pair of each other, which doesn't resolve either
    // question for a SINGLE block's own 6 faces) -- defaults to the
    // Z axis (matching this table's other axis defaults, e.g. icon
    // 400) with NegX = open, PosX = color, per the user's explicit
    // go-ahead to use the same tie-break approach as every other
    // ambiguous icon in this table.
        new(15, Pattern.AxisTopColorBottomOpenSideColorSideOpen, BoxFace.PositiveZ),
        new(16, Pattern.AxisTopColorBottomOpenSideColorSideOpen, BoxFace.PositiveZ),
        new(17, Pattern.AxisTopColorBottomOpenSideColorSideOpen, BoxFace.PositiveZ),
        new(18, Pattern.AxisTopColorBottomOpenSideColorSideOpen, BoxFace.PositiveZ),
    ];

    public static bool IsClosedDirectionalCube(int icon)
    {
        BoxFaces faces = new();
        ConfigureDirectionalCubeFaces(icon, new UvRect(), new UvRect(), ref faces);
        for (int face = 0; face < 6; ++face)
        {
            if (!faces[face].Visible)
            {
                return false;
            }
        }
        return true;
    }

    public static bool DirectionalCubeFaceClosed(int icon, int face)
    {
        if (face < 0 || face >= 6) return false;
        BoxFaces faces = new();
        ConfigureDirectionalCubeFaces(icon, new UvRect(), new UvRect(), ref faces);
        return faces[(int)face].Visible;
    }

    public static int SingleTexturedSide(int icon, byte hiddenFaces, ReadOnlySpan<int> room)
    {
        foreach (var entry in kDirectionalEntries)
        {
            if (entry.Icon != icon || entry.EntryPattern != Pattern.SingleFaceRestColor)
            {
                continue;
            }
            int primary = (int)entry.Primary;
            if (primary < 4 && (hiddenFaces & (1u << primary)) == 0)
            {
                return primary;
            }
            int best = -1;
            for (int side = 0; side < 4; ++side)
            {
                if ((hiddenFaces & (1u << side)) == 0 && (best < 0 || room[side] > room[best]))
                {
                    best = side;
                }
            }
            return best >= 0 ? best : primary;
        }
        return -1;
    }

    private static readonly int[] turned_ = [2, 3, 1, 0];

    /// <summary>A side after quarter turns about +Y, as the models turn (+Z becomes +X).</summary>
    public static int TurnTexturedSide(int side, int turns)
    {
        if (side < 0 || side > 3) return side;
        for (int n = (turns % 4 + 4) % 4; n > 0; --n) side = turned_[side];
        return side;
    }

    private static void SetAll(ref BoxFaces faces, bool visible, UvRect uv)
    {
        for (int i = 0; i < 6; ++i) faces[i] = new BoxFaceStyle(visible, uv);
    }

    private static void SetTile(ref BoxFaces faces, BoxFace f, UvRect tileUv) => faces[(int)f] = new BoxFaceStyle(true, tileUv);

    private static void SetColor(ref BoxFaces faces, BoxFace f, DirectionalEntry entry, UvRect tileUv, float vFrac) =>
        faces[(int)f] = new BoxFaceStyle(true, entry.SwatchV >= 0.0f ? SwatchUv(tileUv, entry.SwatchV, entry.SwatchU) : SwatchUv(tileUv, vFrac));

    private static float SwatchRow(BoxFace f) =>
        f == BoxFace.PositiveY ? kTopSwatchV : f == BoxFace.NegativeY ? kBottomSwatchV : kMidSwatchV;

    public static void ConfigureDirectionalCubeFaces(int icon, UvRect tileUv, UvRect icon107Uv, ref BoxFaces outFaces, int texturedSide = -1)
    {

        if (icon == BlockTypes.Platform)
        {
            // Icon 200 ("Platform"): confirmed by round-1 Q&A
            // (questionnaire-unidentified-tiles.md) and re-confirmed in
            // 02-tiles.md's icon 200 entry -- a passable grate/grid, textured
            // on all 4 side faces, top and bottom genuinely open (a real
            // hole, not a fallback color -- see BlockTypes.hpp's Platform
            // comment).
            SetAll(ref outFaces, true, tileUv);
            outFaces[(int)BoxFace.PositiveY].Visible = false;
            outFaces[(int)BoxFace.NegativeY].Visible = false;
            return;
        }

        foreach (var entry in kSymmetricEntries)
        {
            if (entry.Icon != icon)
            {
                continue;
            }

            SetAll(ref outFaces, true, tileUv);

            ref var top = ref outFaces[(int)BoxFace.PositiveY];
            top.Visible = entry.TopColor;
            top.Uv = entry.TopColor ? SwatchUv(tileUv, kTopSwatchV) : top.Uv;

            ref var bottom = ref outFaces[(int)BoxFace.NegativeY];
            bottom.Visible = entry.BottomColor;
            bottom.Uv = entry.BottomColor ? SwatchUv(tileUv, kBottomSwatchV) : bottom.Uv;

            return;
        }

        foreach (var fan in kFanEntries)
        {
            if (fan.Icon != icon)
            {
                continue;
            }

            for (int i = 0; i < 6; ++i)
            {
                var face = (BoxFace)(i);
                if (face == fan.BaseFace || face == fan.OpenFace)
                {
                    continue;
                }
                outFaces[i].Visible = true;
                outFaces[i].Uv = tileUv;
            }

            outFaces[(int)fan.BaseFace].Visible = true;
            outFaces[(int)fan.BaseFace].Uv = SwatchUv(tileUv, fan.BaseSwatchV);
            outFaces[(int)fan.OpenFace].Visible = false;

            if (fan.RotateTop180)
            {
                ref var top = ref outFaces[(int)BoxFace.PositiveY];
                top.Uv = new UvRect(top.Uv.U1, top.Uv.V1, top.Uv.U0, top.Uv.V0);
            }
            if (fan.MirrorBackZ)
            {
                ref var back = ref outFaces[(int)BoxFace.NegativeZ];
                back.Uv = new UvRect(back.Uv.U1, back.Uv.V0, back.Uv.U0, back.Uv.V1);
            }
            return;
        }

        foreach (var entry in kDirectionalEntries)
        {
            if (entry.Icon != icon)
            {
                continue;
            }

            // Start from "all open" and turn faces on as the pattern needs --
            // simpler than tracking 6 independent flags per pattern.
            SetAll(ref outFaces, false, tileUv);

            switch (entry.EntryPattern)
            {
                case Pattern.SingleFaceRestColor:
                {
                    // Turned to its block's side (SingleTexturedSide()), else its own default.
                    BoxFace primary =
                        texturedSide >= 0 && texturedSide < 4 ? (BoxFace)(texturedSide) : entry.Primary;
                    SetTile(ref outFaces, primary, tileUv);
                    for (int i = 0; i < 6; ++i)
                    {
                        var f = (BoxFace)(i);
                        if (f != primary)
                        {
                            SetColor(ref outFaces, f, entry, tileUv, SwatchRow(f));
                        }
                    }
                    break;
                }
                case Pattern.SingleFaceTopColorRestOpen:
                SetTile(ref outFaces, entry.Primary, tileUv);
                SetColor(ref outFaces, BoxFace.PositiveY, entry, tileUv, kTopSwatchV);
                break;
                case Pattern.SingleFaceTopBottomColorRestOpen:
                SetTile(ref outFaces, entry.Primary, tileUv);
                SetColor(ref outFaces, BoxFace.PositiveY, entry, tileUv, kTopSwatchV);
                SetColor(ref outFaces, BoxFace.NegativeY, entry, tileUv, kBottomSwatchV);
                break;
                case Pattern.SingleFaceRestOpen:
                SetTile(ref outFaces, entry.Primary, tileUv);
                break;
                case Pattern.AxisRestColor:
                SetTile(ref outFaces, entry.Primary, tileUv);
                SetTile(ref outFaces, Opposite(entry.Primary), tileUv);
                for (int i = 0; i < 6; ++i)
                {
                    var f = (BoxFace)(i);
                    if (f != entry.Primary && f != Opposite(entry.Primary))
                    {
                        SetColor(ref outFaces, f, entry, tileUv, SwatchRow(f));
                    }
                }
                break;
                case Pattern.AxisPlusTopBottomOtherSidesColor:
                SetTile(ref outFaces, entry.Primary, tileUv);
                SetTile(ref outFaces, Opposite(entry.Primary), tileUv);
                SetTile(ref outFaces, BoxFace.PositiveY, tileUv);
                SetTile(ref outFaces, BoxFace.NegativeY, tileUv);
                for (int i = 0; i < 6; ++i)
                {
                    var f = (BoxFace)(i);
                    if (f != entry.Primary && f != Opposite(entry.Primary) &&
                        f != BoxFace.PositiveY && f != BoxFace.NegativeY)
                    {
                        SetColor(ref outFaces, f, entry, tileUv, kMidSwatchV);
                    }
                }
                break;
                case Pattern.AxisTopColorBottomOpenSideColorSideOpen:
                {
                    SetTile(ref outFaces, entry.Primary, tileUv);
                    SetTile(ref outFaces, Opposite(entry.Primary), tileUv);
                    SetColor(ref outFaces, BoxFace.PositiveY, entry, tileUv, kTopSwatchV);
                    // Bottom (NegY) stays open -- already false from the
                    // "start all open" init above.
                    bool primaryIsZAxis =
                        (entry.Primary == BoxFace.PositiveZ || entry.Primary == BoxFace.NegativeZ);
                    BoxFace colorSide = primaryIsZAxis ? BoxFace.PositiveX : BoxFace.PositiveZ;
                    // The other axis' remaining face (NegX if primary is Z,
                    // NegZ if primary is X) stays open -- already false.
                    SetColor(ref outFaces, colorSide, entry, tileUv, kMidSwatchV);
                    break;
                }
            }

            return;
        }

        // Icons 108/109: "krychle, 2 boční strany vlastní textura, 1 boční
        // strana textura ikony 107, 1 boční strana průhledná, zdola hnědá
        // plná barva, shora samostatná textura trávy". Top is intentionally
        // left OPEN here (Visible=false), same reasoning as icon 107 itself
        // -- the real top surface is TerrainRenderer's separate grass-top
        // overlay plate (BlockDefinition::grassTop/m_grassRenderer), not this table.
        // Facing (which 2 adjacent sides get the icon's own texture, which 1
        // gets icon 107's, which 1 is open) has no confirmed cue in the
        // questionnaire text and the crops didn't resolve it even after
        // direct user review on mobile (2026-07-09) -- defaults to a fixed,
        // consistent assignment (PosZ+NegZ = own texture, PosX = icon 107's
        // texture, NegX = open), the same tie-break approach as every other
        // ambiguous icon in this table, per the user's explicit go-ahead.
        // Handled outside kDirectionalEntries/Pattern since it's the only
        // entry needing a SECOND icon's texture (icon107Uv) -- not worth a
        // new Pattern case for 2 icons.
        if (icon == 108 || icon == 109)
        {
            SetAll(ref outFaces, false, tileUv);

            outFaces[(int)BoxFace.PositiveZ].Visible = true;
            outFaces[(int)BoxFace.NegativeZ].Visible = true;

            ref var icon107Face = ref outFaces[(int)BoxFace.PositiveX];
            icon107Face.Visible = true;
            icon107Face.Uv = icon107Uv;

            // NegX stays open (already false from the loop above).

            ref var bottom = ref outFaces[(int)BoxFace.NegativeY];
            bottom.Visible = true;
            bottom.Uv = SwatchUv(tileUv, kBottomSwatchV);

            // Top (PosY) stays open -- the real grass top is drawn
            // separately, see this block's comment above.
            return;
        }

        // BlockDefinitionRegistry is the sole mode classifier. Reaching
        // this point means its DirectionalCube definition lacks parameters.
        throw new System.Diagnostics.UnreachableException($"directional cube {icon}");
    }
}
