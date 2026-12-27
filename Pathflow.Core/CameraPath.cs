using System;
using System.Collections.Generic;
using System.Numerics;

namespace Pathflow.Core;

public enum HandleSide { In, Out }

/// <summary>How a path is made: from points placed by hand, or as a circle around a character.</summary>
public enum PathKind { Points, Orbit }

/// <summary>One point on a path. Handles are offsets from <see cref="Position"/>.</summary>
public sealed class PathPoint
{
    public Vector3 Position { get; set; }
    public Quaternion Rotation { get; set; } = Quaternion.Identity;
    public float Fov { get; set; } = 0.78f;

    /// <summary>When set, the handles are worked out from the neighbouring points.</summary>
    public bool AutoHandles { get; set; } = true;
    public Vector3 HandleIn { get; set; }
    public Vector3 HandleOut { get; set; }

    /// <summary>Time to the next point. Only used when the path is not at constant speed.</summary>
    public float SecondsToNext { get; set; } = 3f;

    /// <summary>How long the camera waits here before moving on.</summary>
    public float HoverSeconds { get; set; }

    /// <summary>A copy moved by <paramref name="turn"/> around <paramref name="from"/>, then on to <paramref name="to"/>.</summary>
    public PathPoint Moved(Vector3 from, Quaternion turn, Vector3 to) => new()
    {
        Position = to + Vector3.Transform(Position - from, turn),
        Rotation = Quaternion.Normalize(turn * Rotation),
        Fov = Fov,
        AutoHandles = AutoHandles,
        HandleIn = Vector3.Transform(HandleIn, turn),
        HandleOut = Vector3.Transform(HandleOut, turn),
        SecondsToNext = SecondsToNext,
        HoverSeconds = HoverSeconds,
    };
}

/// <summary>The editable path. Use <see cref="Compile"/> to play or draw it.</summary>
public sealed class CameraPath
{
    /// <summary>Which of <see cref="Points"/> and <see cref="Orbit"/> is in use. The other is kept, so switching loses nothing.</summary>
    public PathKind Kind { get; set; }
    public List<PathPoint> Points { get; } = [];

    /// <summary>Null until the user has chosen a character to orbit.</summary>
    public Orbit? Orbit { get; set; }

    /// <summary>Whether there is anything here worth keeping, in use or not.</summary>
    public bool HasContent => Points.Count > 0 || Orbit != null;

    /// <summary>Measures whichever kind is in use. Null if there is nothing to play.</summary>
    public ICompiledPath? Compile()
        => Kind == PathKind.Orbit ? Orbit == null ? null : new CompiledOrbit(Orbit, Duration)
            : Points.Count == 0 ? null : new CompiledPath(this);

    /// <summary>Joins the last point back to the first.</summary>
    public bool Closed { get; set; }
    public bool ConstantSpeed { get; set; } = true;

    /// <summary>Seconds spent moving, not counting any hovering. Only used at constant speed.</summary>
    public float Duration { get; set; } = 10f;

    public (Vector3 In, Vector3 Out) GetHandles(int index)
    {
        var point = Points[index];
        if (!point.AutoHandles)
            return (point.HandleIn, point.HandleOut);

        var previous = Neighbour(index, -1);
        var next = Neighbour(index, 1);
        if (previous == null && next == null)
            return default;
        if (previous == null)
            return (Vector3.Zero, (next!.Position - point.Position) / 3f);
        if (next == null)
            return ((previous.Position - point.Position) / 3f, Vector3.Zero);

        // Run parallel to the line between the neighbours, sized to each side so close points don't overshoot.
        var along = next.Position - previous.Position;
        if (along.LengthSquared() < 1e-8f)
            return default;

        along = Vector3.Normalize(along);
        return (-along * Vector3.Distance(previous.Position, point.Position) / 3f,
                along * Vector3.Distance(next.Position, point.Position) / 3f);
    }

    /// <summary>Moves one handle and turns the other to stay in line, so the path has no corner at the point.</summary>
    public void SetHandle(int index, HandleSide side, Vector3 offset)
    {
        var (handleIn, handleOut) = GetHandles(index);
        var opposite = side == HandleSide.In ? handleOut : handleIn;
        if (offset.LengthSquared() > 1e-8f)
            opposite = -Vector3.Normalize(offset) * opposite.Length();

        var point = Points[index];
        point.AutoHandles = false;
        (point.HandleIn, point.HandleOut) = side == HandleSide.In ? (offset, opposite) : (opposite, offset);
    }

    private PathPoint? Neighbour(int index, int step)
    {
        var other = index + step;
        if (Closed && Points.Count > 2)
            other = (other + Points.Count) % Points.Count;
        return other >= 0 && other < Points.Count ? Points[other] : null;
    }
}
