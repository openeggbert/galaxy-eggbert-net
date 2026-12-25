using Microsoft.Xna.Framework;

namespace GalaxyEggbert.Engine;

/// <summary>A look-at camera with a perspective projection (cna-engine's Camera, the part the game uses).</summary>
public sealed class Camera
{
    private Matrix view_ = Matrix.Identity;
    private Matrix projection_ = Matrix.Identity;
    private Vector3 up_ = Vector3.Up;

    public Vector3 Position { get; private set; }
    public Vector3 Forward { get; private set; } = Vector3.Forward;
    public Vector3 Right { get; private set; } = Vector3.Right;
    public Vector3 Up => up_;
    public float FieldOfView { get; private set; } = MathHelper.PiOver4;
    public float AspectRatio { get; private set; } = 16.0f / 9.0f;
    public float NearPlane { get; private set; } = 0.1f;
    public float FarPlane { get; private set; } = 1000.0f;

    public Matrix View => view_;
    public Matrix Projection => projection_;
    public Matrix ViewProjection => view_ * projection_;

    public Camera() => SetPerspective(FieldOfView, AspectRatio, NearPlane, FarPlane);

    public void SetLookAt(Vector3 position, Vector3 target, Vector3 up)
    {
        view_ = Matrix.CreateLookAt(position, target, up);
        Position = position;
        Forward = Vector3.Normalize(target - position);
        Right = Vector3.Normalize(Vector3.Cross(Forward, up));
        up_ = Vector3.Cross(Right, Forward);
    }

    public void SetLookAt(Vector3 position, Vector3 target) => SetLookAt(position, target, Vector3.Up);

    public void SetPerspective(float fieldOfView, float aspectRatio, float nearPlane, float farPlane)
    {
        FieldOfView = fieldOfView;
        AspectRatio = aspectRatio;
        NearPlane = nearPlane;
        FarPlane = farPlane;
        projection_ = Matrix.CreatePerspectiveFieldOfView(fieldOfView, aspectRatio, nearPlane, farPlane);
    }
}
