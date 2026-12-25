namespace GalaxyEggbert.Def;

// Bitmask of keys currently held by Blupi. Collected via ObjectType49/50/51.
// Serialised to/from save files — do not renumber.
[System.Flags]
public enum DoorKeyFlags : byte
{
    None = 0,
    Key1 = 1 << 0, // ObjectType49
    Key2 = 1 << 1, // ObjectType50
    Key3 = 1 << 2, // ObjectType51
    All  = Key1 | Key2 | Key3,
}
