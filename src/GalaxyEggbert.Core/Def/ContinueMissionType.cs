namespace GalaxyEggbert.Def;

// State of a "continue from checkpoint" request in the game session.
public enum ContinueMissionType : byte
{
    None    = 0,
    Pending = 1,
    Active  = 2,
}
