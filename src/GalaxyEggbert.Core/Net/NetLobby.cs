using System;
using static GalaxyEggbert.Net.NetProtocol;

namespace GalaxyEggbert.Net;

/// <summary>The host's lobby (the original's CEvent multiplayer screens): four places, each a player's name,
/// colour and ready flag. Colours need not differ, as in the original; the host may start when at least two
/// are present and every present one is ready.</summary>
public sealed class NetLobby
{
    public LobbyState State = new();

    /// <summary>The place of a player who arrived (the first free one, his colour that place's), -1 full.</summary>
    public int Add(byte gamerId, string name)
    {
        int existing = SlotOf(gamerId);
        if (existing >= 0) return existing;
        for (int i = 0; i < kMaxPlayers; ++i)
        {
            if (State.Slots[i].Present) continue;
            var slot = new LobbySlot { Present = true, GamerId = gamerId, Team = (byte)i, Name = CleanText(name, kMaxName) };
            if (slot.Name.Length == 0) slot.Name = "Player";
            State.Slots[i] = slot;
            return i;
        }
        return -1;
    }

    public void Remove(byte gamerId)
    {
        int slot = SlotOf(gamerId);
        if (slot >= 0) State.Slots[slot] = new LobbySlot();
    }

    public void SetTeam(byte gamerId, byte team)
    {
        int slot = SlotOf(gamerId);
        if (slot >= 0 && team < kTeams) State.Slots[slot].Team = team;
    }

    public void SetReady(byte gamerId, bool ready)
    {
        int slot = SlotOf(gamerId);
        if (slot >= 0) State.Slots[slot].Ready = ready;
    }

    /// <summary>After a match: nobody is ready any more.</summary>
    public void ClearReady()
    {
        foreach (var slot in State.Slots) slot.Ready = false;
    }

    /// <summary>A match begins: every player present plays it, nobody ready for the next one.</summary>
    public void MatchStarted()
    {
        foreach (var slot in State.Slots)
        {
            slot.Ready = false;
            slot.Playing = slot.Present;
        }
    }

    /// <summary>A player back in the lobby from the match (a rematch, Galaxy's: Q-021).</summary>
    public void Back(byte gamerId)
    {
        int slot = SlotOf(gamerId);
        if (slot >= 0) State.Slots[slot].Playing = false;
    }

    public int SlotOf(byte gamerId) => Array.FindIndex(State.Slots, s => s.Present && s.GamerId == gamerId);

    public int Present() => State.Slots.Count(s => s.Present);

    public bool CanStart() => Present() >= 2 && State.Slots.All(s => !s.Present || (s.Ready && !s.Playing));
}
