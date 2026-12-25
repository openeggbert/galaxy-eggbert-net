namespace GalaxyEggbert.Game;

public enum CameraShakeType
{
    None,
    Small,
    Big,
    Electric,
}

/// <summary>The picture's shaking after a blow.</summary>
public sealed partial class CameraShake
{
    public const float kTickSeconds = 1.0f / 20.0f;

    private CameraShakeType m_active = CameraShakeType.None;
    private int m_phase;
    private float m_tickTimer;

    public float OffsetX { get; private set; }
    public float OffsetY { get; private set; }
    public CameraShakeType ActiveType => m_active;
    public int Phase => m_phase;

    private static int RawActionId(CameraShakeType type) => type switch
    {
        CameraShakeType.Small => 1,
        CameraShakeType.Big => 2,
        CameraShakeType.Electric => 5,
        _ => 0,
    };

    public void Trigger(CameraShakeType type)
    {
        m_active = type;
        m_phase = 0;
        m_tickTimer = 0.0f;
        OffsetX = OffsetY = 0.0f;
    }

    public void Update(float dt)
    {
        if (m_active == CameraShakeType.None)
        {
            OffsetX = OffsetY = 0.0f;
            return;
        }
        m_tickTimer += dt;
        while (m_tickTimer >= kTickSeconds && m_active != CameraShakeType.None)
        {
            m_tickTimer -= kTickSeconds;
            int wantedId = RawActionId(m_active);
            for (int i = 0; kTableDecorAction[i] != 0; i += 2 + kTableDecorAction[i + 1] * 2)
            {
                if (kTableDecorAction[i] != wantedId) continue;
                if (m_phase < kTableDecorAction[i + 1])
                {
                    OffsetX = 3.0f * kTableDecorAction[i + 2 + m_phase * 2];
                    OffsetY = 3.0f * kTableDecorAction[i + 2 + m_phase * 2 + 1];
                    ++m_phase;
                }
                else
                {
                    m_active = CameraShakeType.None;
                    OffsetX = OffsetY = 0.0f;
                }
                break;
            }
        }
    }
}
