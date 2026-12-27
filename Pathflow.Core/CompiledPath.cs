using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Pathflow.Core;

/// <summary>A path that can be sampled by time.</summary>
public interface ICompiledPath
{
    /// <summary>Whether the end joins up with the start.</summary>
    bool Closed { get; }
    float Duration { get; }
    CameraPose Evaluate(float time);

    /// <summary>Points along the route, for drawing it.</summary>
    IEnumerable<Vector3> Outline();
}

/// <summary>
/// A snapshot of the points of a <see cref="CameraPath"/>, measured so it can be sampled by time. Cheap enough to rebuild
/// on every edit.
/// </summary>
public sealed class CompiledPath : ICompiledPath
{
    private const int SamplesPerSegment = 64;
    private const float MinimumSeconds = 0.05f;

    private readonly Segment[] segments;
    private readonly CameraPose[] keys;  // one per knot; a closed path repeats the first at the end
    private readonly float[] arrive;     // when the camera reaches each knot
    private readonly float[] leave;      // when it moves on; later than arrive if it hovers there
    private readonly bool[] stops;       // knots it comes to rest at
    private readonly float[] speeds;     // distance per second at each knot
    private readonly bool constantSpeed;

    public CompiledPath(CameraPath path)
    {
        if (path.Points.Count == 0)
            throw new ArgumentException("A path needs at least one point.", nameof(path));

        Closed = path.Closed && path.Points.Count > 2;
        constantSpeed = path.ConstantSpeed;

        var count = path.Points.Count;
        var segmentCount = Closed ? count : count - 1;
        keys = Enumerable.Range(0, segmentCount + 1)
            .Select(i => path.Points[i % count])
            .Select(p => new CameraPose(p.Position, Quaternion.Normalize(p.Rotation), p.Fov))
            .ToArray();
        segments = Enumerable.Range(0, segmentCount).Select(i => new Segment(
            keys[i].Position,
            keys[i].Position + path.GetHandles(i).Out,
            keys[i + 1].Position + path.GetHandles((i + 1) % count).In,
            keys[i + 1].Position)).ToArray();

        stops = Enumerable.Range(0, keys.Length).Select(i => path.Points[i % count].HoverSeconds > 0).ToArray();
        (arrive, leave) = BuildTimes(path);
        Length = segments.Sum(s => s.Length);

        speeds = new float[keys.Length];
        for (var i = 0; i < speeds.Length; i++)
            speeds[i] = RateAt(i, s => segments[s].Length);
    }

    /// <summary>Whether the path really is joined up, which takes at least three points.</summary>
    public bool Closed { get; }
    public float Duration => leave[^1];
    public float Length { get; }

    /// <summary>When the camera reaches a point.</summary>
    public float TimeAt(int pointIndex) => arrive[pointIndex];

    /// <summary>Points along the curve, for drawing it.</summary>
    public IEnumerable<Vector3> Outline() => segments.SelectMany(s => s.Samples);

    public CameraPose Evaluate(float time)
    {
        if (segments.Length == 0)
            return keys[0];

        time = Math.Clamp(time, 0f, Duration);
        var i = 0;
        while (i < segments.Length - 1 && time >= arrive[i + 1])
            i++;

        // Hovering at the start of this segment, or at the very end, just pins t to 0 or 1.
        var span = Span(i);
        var t = span > 0 ? Math.Clamp((time - leave[i]) / span, 0f, 1f) : time < leave[i] ? 0f : 1f;

        var length = segments[i].Length;
        var distance = constantSpeed && !stops[i] && !stops[i + 1] ? t * length : Hermite(0, length, speeds[i], speeds[i + 1], t, span);

        var fov = Hermite(keys[i].Fov, keys[i + 1].Fov,
            RateAt(i, FovChange), RateAt(i + 1, FovChange), t, span);

        return new(segments[i].AtDistance(distance), RotationAt(i, t, span), fov);
    }

    private float FovChange(int segment) => keys[segment + 1].Fov - keys[segment].Fov;

    private float Span(int segment) => arrive[segment + 1] - leave[segment];

    private (float[] Arrive, float[] Leave) BuildTimes(CameraPath path)
    {
        var arrivals = new float[keys.Length];
        var departures = new float[keys.Length];
        var total = segments.Sum(s => s.Length);
        var duration = MathF.Max(path.Duration, MinimumSeconds);

        for (var i = 0; i < keys.Length; i++)
        {
            // A joined path ends back at its first point, which has already had its wait.
            var hover = i < path.Points.Count ? MathF.Max(path.Points[i].HoverSeconds, 0f) : 0f;
            departures[i] = arrivals[i] + hover;
            if (i == segments.Length)
                break;

            var seconds = !path.ConstantSpeed ? MathF.Max(path.Points[i].SecondsToNext, MinimumSeconds)
                : total > 1e-4f ? duration * segments[i].Length / total
                : duration / segments.Length; // every point is in the same place: just turn at an even rate
            arrivals[i + 1] = departures[i] + seconds;
        }

        return (arrivals, departures);
    }

    /// <summary>Segment before (or after) a knot, wrapping if the path is closed. Null past an open end.</summary>
    private int? SegmentBeside(int knot, bool before)
    {
        var segment = before ? knot - 1 : knot;
        if (Closed)
            return (segment + segments.Length) % segments.Length;
        return segment >= 0 && segment < segments.Length ? segment : null;
    }

    /// <summary>Rate of change at a knot, chosen so a value never swings past the points either side of it.</summary>
    private float RateAt(int knot, Func<int, float> change)
    {
        if (stops[knot])
            return 0f;

        float? Rate(bool before)
        {
            if (SegmentBeside(knot, before) is not { } segment)
                return null;
            var span = Span(segment);
            return span > 0 ? change(segment) / span : null;
        }

        var a = Rate(before: true);
        var b = Rate(before: false);
        if (a == null || b == null)
            return a ?? b ?? 0f;
        return a.Value * b.Value <= 0 ? 0f : 2f * a.Value * b.Value / (a.Value + b.Value);
    }

    /// <summary>Smooth rotation through every key, so turning speed does not jump at the points.</summary>
    private Quaternion RotationAt(int i, float t, float span)
    {
        var from = keys[i].Rotation;
        var to = Align(keys[i + 1].Rotation, from);

        var fromTangent = (to - from) * Inverse(span);
        var toTangent = fromTangent;

        if (stops[i])
            fromTangent = default;
        else if (SegmentBeside(i, before: true) is { } previous)
            fromTangent = (to - Align(keys[previous].Rotation, from)) * Inverse(Span(previous) + span);

        if (stops[i + 1])
            toTangent = default;
        else if (SegmentBeside(i + 1, before: false) is { } next)
            toTangent = (Align(keys[next + 1].Rotation, to) - from) * Inverse(Span(next) + span);

        var (h00, h10, h01, h11) = HermiteWeights(t);
        var result = (from * h00) + (fromTangent * (h10 * span)) + (to * h01) + (toTangent * (h11 * span));
        return result.LengthSquared() > 1e-6f ? Quaternion.Normalize(result) : Quaternion.Slerp(from, to, t);
    }

    private static float Inverse(float value) => value > 0 ? 1f / value : 0f;

    /// <summary>q and -q are the same rotation; pick whichever is nearer, to turn the short way.</summary>
    private static Quaternion Align(Quaternion value, Quaternion reference)
        => Quaternion.Dot(value, reference) < 0 ? -value : value;

    private static float Hermite(float from, float to, float fromRate, float toRate, float t, float span)
    {
        var (h00, h10, h01, h11) = HermiteWeights(t);
        return (h00 * from) + (h10 * span * fromRate) + (h01 * to) + (h11 * span * toRate);
    }

    private static (float, float, float, float) HermiteWeights(float t)
    {
        var t2 = t * t;
        var t3 = t2 * t;
        return ((2 * t3) - (3 * t2) + 1, t3 - (2 * t2) + t, (-2 * t3) + (3 * t2), t3 - t2);
    }

    private sealed class Segment
    {
        private readonly Vector3 p0, p1, p2, p3;
        private readonly float[] distances = new float[SamplesPerSegment + 1];

        public Segment(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
        {
            (this.p0, this.p1, this.p2, this.p3) = (p0, p1, p2, p3);
            for (var i = 0; i <= SamplesPerSegment; i++)
            {
                Samples[i] = At(i / (float)SamplesPerSegment);
                if (i > 0)
                    distances[i] = distances[i - 1] + Vector3.Distance(Samples[i - 1], Samples[i]);
            }
        }

        public Vector3[] Samples { get; } = new Vector3[SamplesPerSegment + 1];
        public float Length => distances[^1];

        public Vector3 AtDistance(float distance)
        {
            var index = Array.BinarySearch(distances, distance);
            if (index >= 0)
                return Samples[index];

            index = ~index;
            if (index == 0) return p0;
            if (index > SamplesPerSegment) return p3;

            var fraction = (distance - distances[index - 1]) / (distances[index] - distances[index - 1]);
            return At((index - 1 + fraction) / SamplesPerSegment);
        }

        private Vector3 At(float t)
        {
            var u = 1f - t;
            return (u * u * u * p0) + (3f * u * u * t * p1) + (3f * u * t * t * p2) + (t * t * t * p3);
        }
    }
}
