using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Pathflow.Core;

/// <summary>A circle, or part of one, around a character. The camera looks at them the whole way.</summary>
public sealed record Orbit
{
    public const float MinRadius = 0.5f;
    public const float MaxRadius = 50f;
    public const float MinHeight = -10f;
    public const float MaxHeight = 30f;
    public const float MinSweep = MathF.PI / 18f;
    public const float MaxSweep = MathF.Tau;
    private const float ChestHeight = 1.2f;

    /// <summary>Where the character stands. The heights are measured up from here.</summary>
    public Vector3 Centre { get; init; }

    /// <summary>Distance from the character, along the ground.</summary>
    public float Radius { get; init; } = 3f;
    public float CameraHeight { get; init; } = ChestHeight;
    public float LookAtHeight { get; init; } = ChestHeight;

    /// <summary>Which side of the character to start on, in radians, measured like <see cref="Anchor.Facing"/>.</summary>
    public float StartAngle { get; init; }

    /// <summary>How far round to go, in radians. Positive moves to the camera's right, negative to its left.</summary>
    public float Sweep { get; init; } = MaxSweep;
    public float Fov { get; init; } = 0.78f;

    public Vector3 LookAt => Centre + new Vector3(0, LookAtHeight, 0);

    /// <summary>This orbit, changed to start from where a camera is now, keeping its framing if it faces the character.</summary>
    public Orbit StartingFrom(CameraPose pose)
    {
        var offset = pose.Position - Centre;
        var distance = MathF.Sqrt((offset.X * offset.X) + (offset.Z * offset.Z));
        var start = distance > 1e-3f ? MathF.Atan2(offset.X, offset.Z) : StartAngle;

        // The height at which the middle of the view passes the character, if it passes near them at all.
        var lookAt = LookAtHeight;
        var forward = pose.Forward;
        var flat = MathF.Sqrt((forward.X * forward.X) + (forward.Z * forward.Z));
        var facing = -((forward.X * MathF.Sin(start)) + (forward.Z * MathF.Cos(start)));
        if (flat > 1e-3f && facing / flat > 0.9f)
        {
            var seen = offset.Y + (forward.Y / flat * distance);
            if (seen is >= 0f and <= 3f)
                lookAt = seen;
        }

        return this with
        {
            Radius = Math.Clamp(distance, MinRadius, MaxRadius),
            CameraHeight = Math.Clamp(offset.Y, MinHeight, MaxHeight),
            LookAtHeight = lookAt,
            StartAngle = start,
            Fov = pose.Fov,
        };
    }

    /// <summary>A copy turned around <paramref name="from"/>, then moved on to <paramref name="to"/>.</summary>
    public Orbit Moved(Vector3 from, float turn, Vector3 to) => this with
    {
        Centre = to + Vector3.Transform(Centre - from, Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn)),
        StartAngle = MathF.IEEERemainder(StartAngle + turn, MathF.Tau),
    };

    /// <summary>The camera part of the way round, from 0 to 1.</summary>
    public CameraPose At(float fraction)
    {
        var angle = StartAngle + (Sweep * fraction);
        var position = Centre + new Vector3(MathF.Sin(angle) * Radius, CameraHeight, MathF.Cos(angle) * Radius);
        var pitch = MathF.Atan2(LookAtHeight - CameraHeight, Radius);
        return new(position, new YawPitchRoll(angle, pitch, 0).ToQuaternion(), Fov);
    }
}

/// <summary>An <see cref="Orbit"/> with a duration, ready to play or draw. Moves at an even speed.</summary>
public sealed class CompiledOrbit(Orbit orbit, float duration) : ICompiledPath
{
    private const int OutlineSamples = 128;

    /// <summary>A full circle ends where it began.</summary>
    public bool Closed { get; } = MathF.Abs(orbit.Sweep) >= Orbit.MaxSweep - 1e-3f;
    public float Duration { get; } = duration;

    public CameraPose Evaluate(float time) => orbit.At(Duration > 0 ? Math.Clamp(time / Duration, 0f, 1f) : 0f);

    public IEnumerable<Vector3> Outline()
        => Enumerable.Range(0, OutlineSamples + 1).Select(i => orbit.At(i / (float)OutlineSamples).Position);
}
