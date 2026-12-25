namespace GalaxyEggbert.Def;

// Active special power-up. Only one can be active at a time. Values match SEC_* constants.
public enum SecretPower : byte
{
    None   = 0,
    Shield = 1,
    Power  = 2,
    Cloud  = 3,
    Hide   = 4,
}
