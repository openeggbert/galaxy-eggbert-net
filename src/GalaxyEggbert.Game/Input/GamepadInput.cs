using System;

namespace GalaxyEggbert.Game;

/// <summary>A gamepad's state in one tick.</summary>
public struct GamepadFrame
{
    public bool Connected;
    public float LeftX, LeftY, RightX, RightY, LeftTrigger, RightTrigger;
    public bool DpadUp, DpadDown, DpadLeft, DpadRight, A, B, X, Y, LeftShoulder, RightShoulder, Start, Back;
}

[Flags]
public enum GamepadKey : uint
{
    None = 0,
    Up = 1u << 0,
    Down = 1u << 1,
    Left = 1u << 2,
    Right = 1u << 3,
    Jump = 1u << 4,
    Action = 1u << 5,
    BackUp = 1u << 6,
    Crouch = 1u << 7,
    LookUp = 1u << 8,
    Pause = 1u << 9,
    Confirm = 1u << 10,
    Fire = 1u << 11,
    CheatKeyboard = 1u << 12,
}

public static class GamepadInput
{
    public const float kGamepadAxisThreshold = 0.5f;

    public static GamepadKey Keys(in GamepadFrame now)
    {
        if (!now.Connected) return GamepadKey.None;
        const float t = kGamepadAxisThreshold;
        var keys = GamepadKey.None;
        if (now.DpadUp || now.LeftY > t) keys |= GamepadKey.Up;
        if (now.DpadDown || now.LeftY < -t) keys |= GamepadKey.Down;
        if (now.DpadLeft || now.LeftX < -t) keys |= GamepadKey.Left;
        if (now.DpadRight || now.LeftX > t) keys |= GamepadKey.Right;
        if (now.A) keys |= GamepadKey.Jump | GamepadKey.Confirm;
        if (now.B || now.X) keys |= GamepadKey.Action;
        if (now.LeftTrigger > t) keys |= GamepadKey.CheatKeyboard;
        if (now.RightTrigger > t) keys |= GamepadKey.Fire;
        if (now.RightShoulder) keys |= GamepadKey.BackUp;
        if (now.LeftShoulder) keys |= GamepadKey.Crouch;
        if (now.Y) keys |= GamepadKey.LookUp;
        if (now.Start || now.Back) keys |= GamepadKey.Pause;
        return keys;
    }
}
