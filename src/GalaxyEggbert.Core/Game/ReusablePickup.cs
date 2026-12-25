using GalaxyEggbert.Def;

namespace GalaxyEggbert.Game;

/// <summary>
/// A reusable pickup is hidden during its action, not consumed permanently. It returns on completion or
/// interruption; a death must not grant the unfinished power.
/// </summary>
public sealed class ReusablePickup
{
    public float X, Y, Z;
    public ObjectType Type = ObjectType.ObjectType0;

    public void RestoreIfReady(WorldRuntime world, InteractionSystem interaction, bool actionBusy)
    {
        if (actionBusy || Type == ObjectType.ObjectType0) return;
        var returnedType = Type;
        Type = ObjectType.ObjectType0;
        interaction.RespawnPickupItem(world, X, Y, Z, returnedType);
    }
}
