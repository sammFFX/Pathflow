using System;
using System.Numerics;

namespace Pathflow.Core;

/// <summary>Camera angles in radians, for editing a rotation by hand.</summary>
public readonly record struct YawPitchRoll(float Yaw, float Pitch, float Roll)
{
    public Quaternion ToQuaternion() => Quaternion.CreateFromYawPitchRoll(Yaw, Pitch, Roll);

    public static YawPitchRoll From(Quaternion rotation)
    {
        var forward = Vector3.Transform(-Vector3.UnitZ, rotation);
        var pitch = MathF.Asin(Math.Clamp(forward.Y, -1f, 1f));
        var yaw = MathF.Atan2(-forward.X, -forward.Z);

        // Whatever is left after yaw and pitch is a turn around the view axis.
        var rest = Quaternion.Conjugate(Quaternion.CreateFromYawPitchRoll(yaw, pitch, 0)) * rotation;
        return new(yaw, pitch, MathF.IEEERemainder(2f * MathF.Atan2(rest.Z, rest.W), MathF.Tau));
    }
}
