namespace GalaxyEggbert.Game;

public static class ObjectVerticalPlacement
{
    public const float kGroundObjectCenterY = 1.0f;

    public static float ObjectVisualCenterY(float objectCenterY) => objectCenterY;

    public static float LiftRiderCenterY(float liftCenterY) => liftCenterY + 1.0f;
}
