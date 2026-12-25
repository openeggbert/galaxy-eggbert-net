namespace GalaxyEggbert.Game;

public static class DisplayAids
{
    /// <summary>What the x-ray cheat shows through the walls: exits and things to take.</summary>
    public static bool IsXrayTarget(MobileObjSpec obj)
    {
        if (!obj.Active) return false;
        var definition = GetObjectDefinition(obj.Type);
        return definition.LevelExit || definition.SemanticKind is ObjectSemanticKind.Collectible or ObjectSemanticKind.Pickup;
    }
}
