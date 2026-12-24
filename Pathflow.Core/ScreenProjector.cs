using System;
using System.Numerics;

namespace Pathflow.Core;

/// <summary>Maps world positions to the screen, for drawing over the game.</summary>
public readonly struct ScreenProjector
{
    private const float Near = 0.05f;
    private const float Far = 1000f;

    private readonly Matrix4x4 viewProjection;
    private readonly Vector2 origin;
    private readonly Vector2 size;

    public ScreenProjector(Matrix4x4 view, Matrix4x4 projection, Vector2 origin, Vector2 size)
    {
        CameraPose.ClearFourthColumn(ref view);

        // The game uses reversed depth with no far plane. Gizmos want an ordinary depth range.
        projection.M33 = -(Far + Near) / (Far - Near);
        projection.M43 = -2f * Far * Near / (Far - Near);

        View = view;
        Projection = projection;
        viewProjection = view * projection;
        this.origin = origin;
        this.size = size;
    }

    public Matrix4x4 View { get; }
    public Matrix4x4 Projection { get; }

    public bool TryProject(Vector3 world, out Vector2 screen)
    {
        var clip = Vector4.Transform(world, viewProjection);
        screen = clip.W >= Near ? ToScreen(clip) : default;
        return clip.W >= Near;
    }

    /// <summary>Projects a line, trimming any part behind the camera. False if all of it is.</summary>
    public bool TryProjectLine(Vector3 from, Vector3 to, out Vector2 screenFrom, out Vector2 screenTo)
    {
        var a = Vector4.Transform(from, viewProjection);
        var b = Vector4.Transform(to, viewProjection);
        screenFrom = screenTo = default;
        if (a.W < Near && b.W < Near)
            return false;

        if (a.W < Near) a = Vector4.Lerp(a, b, (Near - a.W) / (b.W - a.W));
        else if (b.W < Near) b = Vector4.Lerp(b, a, (Near - b.W) / (a.W - b.W));

        screenFrom = ToScreen(a);
        screenTo = ToScreen(b);
        return true;
    }

    /// <summary>Vertical field of view of a projection matrix, in radians.</summary>
    public static float FovOf(in Matrix4x4 projection) => 2f * MathF.Atan(1f / projection.M22);

    private Vector2 ToScreen(Vector4 clip)
        => origin + (new Vector2(0.5f + (clip.X / clip.W * 0.5f), 0.5f - (clip.Y / clip.W * 0.5f)) * size);
}
