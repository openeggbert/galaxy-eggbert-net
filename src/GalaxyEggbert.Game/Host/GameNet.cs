using System.Collections.Generic;
using GalaxyEggbert.Def;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace GalaxyEggbert.Game;

/// <summary>The network game's place in the host. It is not ported yet: every question is answered as when no match runs.</summary>
public sealed partial class GalaxyEggbertGame
{
    /// <summary>A player's shield, power or cloud, seen by the others.</summary>
    private readonly record struct NetAura(Vector3 Centre, SecretPower Power, int Rank);

    private static bool NetAvailable() => false;
    private bool NetMatchActive() => false;
    private bool NetScreenShown() => false;
    private bool NetRemotePaused() => false;
    private int NetOthersPresent() => 0;
    private bool NetWantsText() => false;
    private bool NetTypingInMatch() => false;
    private int NetTeam() => 0;
    private bool NetSpectating() => false;
    private bool NetHostHoldsClock() => false;
    private List<string> NetNotices() => [];
    private List<NetAura> NetPeerAuras() => [];
    private List<Rect> NetFocusTargets(int viewportW, int viewportH) => [];

    private void OpenMultiplayer() { }
    private void UpdateNet() { }
    private void UpdateNetScreen(MouseState mouse, int viewportW, int viewportH, bool escapePressed) { }
    private void DrawNetScreen(GraphicsDevice device, int viewportW, int viewportH) { }
    private void DrawNetMatchKeyboard(GraphicsDevice device, int viewportW, int viewportH) { }
    private void NetUpdateMatchKeyboard(MouseState mouse, int viewportW, int viewportH) { }
    private void NetStartMatchTyping() { }
    private void NetStartPauseTyping(int viewportW, int viewportH) { }
    private void NetTypedKey(Keys key, bool shift) { }
    private void NetSay(string text) { }
    private void NetWatch(int step) { }
    private void NetStopWatching() { }
    private void NetSpectatorStep(float dt) { }
    private void NetReturnToLobby() { }
    private void NetAgePeers(float dt) { }
    private void NetBeforeStep() { }
    private void NetAfterStep() { }
    private void NetSendLost() { }
    private void NetSendDie(int livesLeft) { }
    private void NetLogWorldHash() { }
    private void NetPhaseChanged(GamePhase previous, GamePhase next) { }
}
