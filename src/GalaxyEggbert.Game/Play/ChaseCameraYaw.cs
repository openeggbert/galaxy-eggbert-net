using System;

namespace GalaxyEggbert.Game;

public enum ChaseCameraSide
{
    Behind,
    Right,
    Left,
}

public struct ChaseCameraInput()
{
    public float BlupiYaw;
    public bool Idle;
    public bool FacesViewer;
    public bool RightOpen = true;
    public bool LeftOpen = true;
}

/// <summary>Where the camera is round Blupi: behind him, and beside him when he idles or faces the viewer.</summary>
public sealed class ChaseCameraYaw
{
    public const float kIdleDelaySeconds = 3.0f;
    public const float kFollowPerSecond = 2.5f;
    public const float kOrbitPerSecond = 1.5f;
    private const float kPi = 3.14159265358979f;

    private float m_idleSeconds;

    public float Yaw { get; private set; }
    public ChaseCameraSide Side { get; private set; }

    private static float SideYaw(ChaseCameraSide side, float blupiYaw) => side switch
    {
        ChaseCameraSide.Right => blupiYaw - kPi / 2.0f,
        ChaseCameraSide.Left => blupiYaw + kPi / 2.0f,
        _ => blupiYaw,
    };

    public static float Wrap(float angle)
    {
        angle = MathF.IEEERemainder(angle, 2.0f * kPi);
        return angle <= -kPi ? angle + 2.0f * kPi : angle;
    }

    public void Reset(float blupiYaw)
    {
        Yaw = Wrap(blupiYaw);
        m_idleSeconds = 0.0f;
        Side = ChaseCameraSide.Behind;
    }

    public void Update(in ChaseCameraInput input, float dt)
    {
        m_idleSeconds = input.Idle ? m_idleSeconds + dt : 0.0f;
        if (input.FacesViewer) Side = ChaseCameraSide.Right;
        else if (m_idleSeconds >= kIdleDelaySeconds)
        {
            bool keep = (Side == ChaseCameraSide.Right && input.RightOpen) || (Side == ChaseCameraSide.Left && input.LeftOpen);
            if (!keep)
            {
                const float kTie = 1e-3f;
                float toRight = MathF.Abs(Wrap(SideYaw(ChaseCameraSide.Right, input.BlupiYaw) - Yaw));
                float toLeft = MathF.Abs(Wrap(SideYaw(ChaseCameraSide.Left, input.BlupiYaw) - Yaw));
                if (input.RightOpen && (toRight <= toLeft + kTie || !input.LeftOpen)) Side = ChaseCameraSide.Right;
                else if (input.LeftOpen) Side = ChaseCameraSide.Left;
                else Side = ChaseCameraSide.Behind;
            }
        }
        else Side = ChaseCameraSide.Behind;
        float rate = Side == ChaseCameraSide.Behind ? kFollowPerSecond : kOrbitPerSecond;
        float remaining = Wrap(SideYaw(Side, input.BlupiYaw) - Yaw);
        Yaw = Wrap(Yaw + remaining * (1.0f - MathF.Exp(-rate * dt)));
    }

    /// <summary>The nearest elevation with enough room between Blupi and the camera; `room` measures it.</summary>
    public static float Elevation(float elevation, float distance, Func<float, float> room)
    {
        const float kStep = 0.15f;
        const float kMaxElevation = 1.3f;
        const float kMinElevation = -0.35f;
        const float kEnough = 0.85f;
        const float kGain = 0.5f;
        float baseRoom = room(elevation);
        if (baseRoom >= distance * kEnough) return elevation;
        float best = elevation;
        float bestRoom = baseRoom;
        for (int k = 1; ; ++k)
        {
            float up = elevation + k * kStep;
            float down = elevation - k * kStep;
            bool canUp = up <= kMaxElevation + 1e-4f;
            bool canDown = down >= kMinElevation - 1e-4f;
            if (!canUp && !canDown) break;
            for (int i = 0; i < 2; ++i)
            {
                if (i == 0 ? !canUp : !canDown) continue;
                float e = i == 0 ? up : down;
                float r = room(e);
                if (r >= distance * kEnough) return e;
                if (r > bestRoom)
                {
                    best = e;
                    bestRoom = r;
                }
            }
        }
        return bestRoom > baseRoom + kGain ? best : elevation;
    }

    /// <summary>How high above Blupi's middle a camera at a distance looks: lower from near.</summary>
    public static float LookHeight(float cameraDistance)
    {
        const float kUsualDistance = 4.0f;
        const float kFarLookHeight = 1.0f;
        const float kNearLookHeight = 0.45f;
        float closeness = cameraDistance <= 0.0f ? 0.0f : cameraDistance >= kUsualDistance ? 1.0f : cameraDistance / kUsualDistance;
        return kNearLookHeight + (kFarLookHeight - kNearLookHeight) * closeness;
    }
}
