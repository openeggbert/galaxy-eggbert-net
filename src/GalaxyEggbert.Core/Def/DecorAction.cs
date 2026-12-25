namespace GalaxyEggbert.Def;

// Camera-shake animation type. Values 3 and 4 are unassigned in the original game.
public enum DecorAction : byte
{
    None          = 0,
    SmallShake    = 1, // minor impacts: crate landing, small explosion, bonus collected
    BigShake      = 2, // major impacts: fan blade hit, large explosion
    ElectricShake = 5, // Blupi contacts electric field (ObjectType90)
}
