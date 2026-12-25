namespace GalaxyEggbert.Def;

// Bitmask of logical game buttons active this frame. Powers of two — combinable with OR.
[System.Flags]
public enum KeyPressFlags : byte
{
    None  = 0,
    Jump  = 1,
    Fire  = 2,
    Down  = 4,
}
