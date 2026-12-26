using System;

namespace GalaxyEggbert.Net;

/// <summary>Speedy Blupi 2's network game rules (../blupi_recon/games/sb2/src, the owner's choice of 2026-11-10),
/// as Galaxy plays them.</summary>
public static class NetRules
{
    // SB2's multiplayer worlds are its missions 201-212 (event.cpp:2584, m_multi + 200); Galaxy's
    // are worlds3d/world201.vwr ... with their identity (hand-authored in 3D, as every world), then
    // 213-217 of Galaxy's own design (the owner's Q-022).
    public const int kFirstWorld = 201;
    public const int kLastWorld = 217;

    /// <summary>PlayPrepare (decblock.cpp:1430-1438): in a network game the crates (12), the goal (7), the secret
    /// goal (21, TYPE_CLE) and the enemy Blupis with their helicopter (32) and tank (33) are taken out of the
    /// world as it starts.</summary>
    public static bool RemovedInMultiplayer(int type) => type is 7 or 12 or 21 or 32 or 33;

    // What a player makes that the others must have too (ObjectStart(..., TRUE), sent reliably): a
    // personal bomb laid (200-203, its team's, decblupi.cpp:2395), a vehicle left where he got out
    // of it (helicopter 13, jeep 19, skateboard 24, tank 28, overcraft 46: taking one is an
    // ObjectDelete, leaving it an ObjectStart, decblupi.cpp:3285-3300), a lit dynamite (56), whose
    // blast each machine then plays on its own (killing whoever is near on that machine), and his
    // tank's or helicopter's shot (23, TYPE_BALLE, decblupi.cpp:715, 1885), which kills the Blupi
    // it meets there (decblupi.cpp:3514). The bombs' and vehicles' end (taken, blown up) is sent
    // too; a fuse and a shot run to their end everywhere.
    public static bool IsVehicle(int type) => type is 13 or 19 or 24 or 28 or 46;
    public static bool IsReplicatedSpawn(int type) => type is 23 or 56 or (>= 200 and <= 203) || IsVehicle(type);
    public static bool IsPersistentSpawn(int type) => type is >= 200 and <= 203 || IsVehicle(type);

    /// <summary>decblupi.cpp:4097-4110: once fewer than two players are present (the others left or lost), the one
    /// still playing wins.</summary>
    public static bool LastSurvivor(int playersPresent) => playersPresent < 2;

    /// <summary>The time limits the host offers (minutes; 0 none).</summary>
    public static readonly int[] kTimeLimits = [0, 3, 5, 10, 15, 20, 30];

    /// <summary>FNV-1a over bytes: the content both machines must share (the multiplayer worlds, the Blupi model's
    /// clips), compared before a game is listed or joined.</summary>
    public static ulong HashBytes(ReadOnlySpan<byte> bytes, ulong hash = 14695981039346656037UL)
    {
        foreach (byte c in bytes)
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }
        return hash;
    }
}
