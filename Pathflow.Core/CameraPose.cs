using System;
using System.Numerics;

namespace Pathflow.Core;

/// <summary>A camera placement in world space. The camera looks down its local -Z axis, with +Y up.</summary>
/// <param name="Fov">Vertical field of view in radians.</param>
public sealed record CameraPose(Vector3 Position, Quaternion Rotation, float Fov)
{
    public Vector3 Forward => Vector3.Transform(-Vector3.UnitZ, Rotation);
    public Vector3 Up => Vector3.Transform(Vector3.UnitY, Rotation);

    /// <summary>Works out the pose behind a view matrix, or null if the matrix is unusable.</summary>
    public static CameraPose? FromViewMatrix(Matrix4x4 view, float fov)
    {
        ClearFourthColumn(ref view);
        if (!Matrix4x4.Invert(view, out var world) || !float.IsFinite(world.M41 + world.M42 + world.M43))
            return null;

        return new(world.Translation, Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(world)), fov);
    }

    /// <summary>The game leaves the fourth column of its view matrices unset, so fill it in before using one.</summary>
    public static void ClearFourthColumn(ref Matrix4x4 view)
    {
        view.M14 = view.M24 = view.M34 = 0;
        view.M44 = 1;
    }

    /// <summary>The view matrix the game should end up with for this pose.</summary>
    public Matrix4x4 ToViewMatrix() => Matrix4x4.CreateLookAt(Position, Position + Forward, Up);

    /// <summary>Whether a view matrix read from the game matches this pose, ignoring the unset fourth column.</summary>
    public bool Matches(in Matrix4x4 view, float tolerance = 0.01f)
    {
        var expected = ToViewMatrix();
        for (var row = 0; row < 4; row++)
        for (var column = 0; column < 3; column++)
        {
            // Written this way round so that NaN counts as a mismatch.
            if (!(MathF.Abs(expected[row, column] - view[row, column]) <= tolerance))
                return false;
        }

        return true;
    }
}
