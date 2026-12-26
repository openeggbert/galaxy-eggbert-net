using System;
using GalaxyEggbert.Game;
using static GalaxyEggbert.Game.Localization;

namespace GalaxyEggbert.Net;

/// <summary>What the network game says (Speedy Eggbert 2, games/sb2/res/sb2-eggbert-en.rc 125, 243-262, 286-287).</summary>
public static class NetTexts
{
    // The colours, as the editor's player starts (PlayerStart) and SB2's teams 0-3. Marked for
    // translation: shown through Tr where a screen names a team.
    public static readonly string[] kTeamNames = [TrMark("Yellow"), TrMark("Orange"), TrMark("Blue"), TrMark("Green")];

    public static readonly string kTextMultiplayer = TrMark("Multiplayer");              // 243
    public static readonly string kTextAvailableGames = TrMark("Available games on the network :"); // 244
    public static readonly string kTextJoin = TrMark("Join selected game");              // 247
    public static readonly string kTextNewGame = TrMark("New game");                     // 248
    public static readonly string kTextUpdateList = TrMark("Update list");               // 249
    public static readonly string kTextPlayerList = TrMark("Player list :");             // 254
    public static readonly string kTextChatZone = TrMark("Chat zone :");                 // 256
    public static readonly string kTextSendMessage = TrMark("Send message");             // 262
    public static readonly string kTextReady = TrMark("Ready ?");                        // 286
    public static readonly string kTextWon = TrMark("Congratulations, you won, you're the only survivor!"); // 287
    public static readonly string kTextPause = TrMark("<<<<    P A U S E    >>>>");      // 125
    // Galaxy's (Q-022, not the original's): the match's time limit.
    public static readonly string kTextTimeUp = TrMark("Time is up !");
    public static readonly string kTextTimeUpWon = TrMark("Time is up ! You won: the most lives left.");
    public static readonly string kTextTimeUpShared = TrMark("Time is up ! You share the first place.");

    /// <summary>The lobby's time-limit button. "none" is a sentence of its own in each case, not a shared word:
    /// French's "aucun" agrees with its noun (une durée, une adresse: "aucune").</summary>
    public static string TimeLimitText(int minutes) =>
        minutes <= 0 ? Tr("Time limit: none") : TrFormat("Time limit: {0} min", Std.ToString(minutes));

    public static string ClockText(float seconds)
    {
        int s = seconds <= 0.0f ? 0 : (int)(seconds + 0.999f);
        return Std.ToString(s / 60) + ":" + (s % 60 < 10 ? "0" : "") + Std.ToString(s % 60);
    }

    public static string MissionTitle(int world) => TrFormat("Mission #{0}", Std.ToString(world)); // 255
    public static string LeftNotice(string name) => TrFormat("{0} has left the game ...", name);   // 257
    public static string LostNotice(string name) => TrFormat("{0} has been just knocked out ...", name); // 258

    /// <summary>PK_DIE (decmove.cpp:218-232): the lives a player has left after a death (259-261).</summary>
    public static string DieNotice(string name, int lives) =>
        lives == 0 ? TrFormat("{0} has no life left !", name)
            : TrCount("{0} has only one more life left !", "{0} has {1} lives left !", lives, name, Std.ToString(lives));

    /// <summary>Galaxy's (Q-022, not the original's): who got whom, beside PK_DIE's notice.</summary>
    public static string KillNotice(string killer, string victim) => TrFormat("{0} got {1} !", killer, victim);
}
