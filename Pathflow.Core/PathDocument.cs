using System;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace Pathflow.Core;

/// <summary>Where a character stood and which way they faced, so a path can be moved to another one.</summary>
/// <param name="Facing">Turn around the vertical axis, in radians.</param>
public sealed record Anchor(Vector3 Position, float Facing);

/// <summary>Thrown when path data can't be used. The message is written for the user.</summary>
public sealed class PathDataException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A project with the details needed to save it, share it and place it again.</summary>
/// <param name="Territory">Zone the path was made in, or 0 if unknown.</param>
/// <param name="Name">What the user called it, or empty.</param>
public sealed record PathDocument(Project Project, Anchor? Anchor = null, uint Territory = 0, string Name = "")
{
    public const int MaxJsonLength = 2_000_000;
    private const int MaxPoints = 1000;
    private const float MaxSeconds = 100_000f;
    private const float MaxCoordinate = 100_000f;
    private const string FormatName = "pathflow";

    // Orbits came with version 2. Anything else is still written as version 1, so older copies of Pathflow can read it,
    // while an orbit gets their "made with a newer version" message.
    private const int PointsVersion = 1;
    private const int OrbitVersion = 2;

    private static readonly JsonSerializerOptions Compact = new(JsonSerializerDefaults.Web);
    private static readonly JsonSerializerOptions Indented = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    // Older files have one unnamed camera and no shots or hover times, so all of those are optional.
    // The same goes for orbits.
    private sealed record FileData(string? Format, int Version, string? Name, uint Territory, AnchorData? Anchor, CameraData[]? Cameras,
        ShotData[]? Shots);
    private sealed record AnchorData(float[]? Position, float Facing);
    private sealed record CameraData(string? Name, int Color, bool Closed, bool ConstantSpeed, float Duration, PointData[]? Points,
        bool Orbiting, OrbitData? Orbit);
    private sealed record OrbitData(float[]? Centre, float Radius, float CameraHeight, float LookAtHeight, float StartAngle, float Sweep, float Fov);
    private sealed record PointData(float[]? Position, float[]? Rotation, float Fov, bool AutoHandles, float[]? HandleIn,
        float[]? HandleOut, float SecondsToNext, float HoverSeconds);
    private sealed record ShotData(int Camera, float StartAt, float Seconds, bool PlayToEnd);

    public string ToJson(bool indented = false)
    {
        var cameras = Project.Cameras.Select(c => new CameraData(c.Name, c.Color, c.Path.Closed, c.Path.ConstantSpeed, c.Path.Duration,
            c.Path.Points.Select(p => new PointData(Pack(p.Position),
                [p.Rotation.X, p.Rotation.Y, p.Rotation.Z, p.Rotation.W], p.Fov, p.AutoHandles,
                Pack(p.HandleIn), Pack(p.HandleOut), p.SecondsToNext, p.HoverSeconds)).ToArray(),
            c.Path is { Kind: PathKind.Orbit, Orbit: not null }, Pack(c.Path.Orbit))).ToArray();
        var shots = Project.Shots.Select(s => new ShotData(Project.Cameras.IndexOf(s.Camera), s.StartAt, s.Seconds, s.PlayToEnd)).ToArray();

        var version = cameras.Any(c => c.Orbiting) ? OrbitVersion : PointsVersion;
        var data = new FileData(FormatName, version, Name, Territory,
            Anchor == null ? null : new(Pack(Anchor.Position), Anchor.Facing), cameras, shots);
        return JsonSerializer.Serialize(data, indented ? Indented : Compact);
    }

    /// <summary>Reads a document from text that may have come from anyone, so everything is checked.</summary>
    public static PathDocument FromJson(string json)
    {
        if (json.Length > MaxJsonLength)
            throw new PathDataException("That is too large to be a path.");

        FileData? data;
        try
        {
            data = JsonSerializer.Deserialize<FileData>(json, Compact);
        }
        catch (JsonException exception)
        {
            throw new PathDataException("That isn't a Pathflow path.", exception);
        }

        if (data?.Format != FormatName)
            throw new PathDataException("That isn't a Pathflow path.");
        if (data.Version is not (PointsVersion or OrbitVersion))
            throw new PathDataException("That path was made with a newer version of Pathflow.");
        if (data.Cameras is not { Length: > 0 } cameras || !cameras.Any(c => c?.Points is { Length: > 0 } || c?.Orbit != null))
            throw new PathDataException("That path is empty.");
        if (cameras.Length > Project.MaxCameras)
            throw new PathDataException($"That path has more than {Project.MaxCameras} cameras.");
        if (cameras.Sum(c => (long)(c?.Points?.Length ?? 0)) > MaxPoints)
            throw new PathDataException($"That path has more than {MaxPoints} points.");
        if (data.Shots is { Length: > Project.MaxShots })
            throw new PathDataException($"That path has more than {Project.MaxShots} shots.");

        var project = new Project { Cameras = cameras.Select(ReadCamera).ToList() };
        project.Shots.AddRange((data.Shots ?? []).Select(shot => ReadShot(shot, project)));

        if (data.Anchor is { } saved && !(MathF.Abs(saved.Facing) <= MaxCoordinate))
            throw Damaged();
        var anchor = data.Anchor == null ? null : new Anchor(ReadVector(data.Anchor.Position), data.Anchor.Facing);

        // A name we couldn't save under isn't worth refusing the whole path for.
        var name = data.Name != null && PathLibrary.NameProblem(data.Name) == null ? data.Name : string.Empty;
        return new(project, anchor, data.Territory, name);
    }

    /// <summary>A copy moved and turned so that it sits around <paramref name="target"/> as it did around the original.</summary>
    public PathDocument PlacedAt(Anchor target, uint territory)
    {
        if (Anchor == null)
            throw new PathDataException("That path wasn't made around a character, so it can only load where it was made.");

        var angle = target.Facing - Anchor.Facing;
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle);
        var cameras = Project.Cameras.ToDictionary(c => c, c =>
        {
            var path = new CameraPath
            {
                Kind = c.Path.Kind,
                Orbit = c.Path.Orbit?.Moved(Anchor.Position, angle, target.Position),
                Closed = c.Path.Closed,
                ConstantSpeed = c.Path.ConstantSpeed,
                Duration = c.Path.Duration,
            };
            path.Points.AddRange(c.Path.Points.Select(p => p.Moved(Anchor.Position, turn, target.Position)));
            return new PathCamera(c.Name, c.Color) { Path = path };
        });

        var moved = new Project
        {
            Cameras = Project.Cameras.Select(c => cameras[c]).ToList(),
            Shots = Project.Shots.Select(s => new Shot(cameras[s.Camera]) { StartAt = s.StartAt, Seconds = s.Seconds, PlayToEnd = s.PlayToEnd }).ToList(),
        };
        return this with { Project = moved, Anchor = target, Territory = territory };
    }

    private static PathCamera ReadCamera(CameraData? camera, int index)
    {
        if (camera == null)
            throw Damaged();

        var path = new CameraPath
        {
            Kind = camera is { Orbiting: true, Orbit: not null } ? PathKind.Orbit : PathKind.Points,
            Orbit = ReadOrbit(camera.Orbit),
            Closed = camera.Closed,
            ConstantSpeed = camera.ConstantSpeed,
            Duration = Math.Clamp(camera.Duration, 0.5f, 600f),
        };
        path.Points.AddRange((camera.Points ?? []).Select(ReadPoint));

        var name = camera.Name != null && PathLibrary.NameProblem(camera.Name) == null ? camera.Name : $"Camera {index + 1}";
        return new(name, Math.Clamp(camera.Color, 0, Project.MaxCameras - 1)) { Path = path };
    }

    private static Shot ReadShot(ShotData? shot, Project project)
    {
        if (shot == null || shot.Camera < 0 || shot.Camera >= project.Cameras.Count)
            throw Damaged();

        return new(project.Cameras[shot.Camera])
        {
            StartAt = Math.Clamp(shot.StartAt, 0f, MaxSeconds),
            Seconds = Math.Clamp(shot.Seconds, Project.MinShotSeconds, Project.MaxShotSeconds),
            PlayToEnd = shot.PlayToEnd, // after Seconds, which switches it off
        };
    }

    private static PathPoint ReadPoint(PointData? point)
    {
        if (point?.Rotation is not { Length: 4 } r)
            throw Damaged();

        var rotation = new Quaternion(r[0], r[1], r[2], r[3]);
        var length = rotation.Length();
        if (!float.IsFinite(length) || length < 1e-3f)
            throw Damaged();

        return new PathPoint
        {
            Position = ReadVector(point.Position),
            // Left exactly as it was if already sound, so saving and loading changes nothing.
            Rotation = MathF.Abs(length - 1f) < 1e-4f ? rotation : Quaternion.Normalize(rotation),
            Fov = ClampFov(point.Fov),
            AutoHandles = point.AutoHandles,
            HandleIn = ReadVector(point.HandleIn),
            HandleOut = ReadVector(point.HandleOut),
            SecondsToNext = Math.Clamp(point.SecondsToNext, 0.1f, 120f),
            HoverSeconds = Math.Clamp(point.HoverSeconds, 0f, 120f),
        };
    }

    private static Orbit? ReadOrbit(OrbitData? orbit)
    {
        if (orbit == null)
            return null;
        if (!(MathF.Abs(orbit.StartAngle) <= MaxCoordinate))
            throw Damaged();

        var sweep = Math.Clamp(MathF.Abs(orbit.Sweep), Orbit.MinSweep, Orbit.MaxSweep);
        return new Orbit
        {
            Centre = ReadVector(orbit.Centre),
            Radius = Math.Clamp(orbit.Radius, Orbit.MinRadius, Orbit.MaxRadius),
            CameraHeight = Math.Clamp(orbit.CameraHeight, Orbit.MinHeight, Orbit.MaxHeight),
            LookAtHeight = Math.Clamp(orbit.LookAtHeight, Orbit.MinHeight, Orbit.MaxHeight),
            StartAngle = orbit.StartAngle,
            Sweep = orbit.Sweep < 0 ? -sweep : sweep,
            Fov = ClampFov(orbit.Fov),
        };
    }

    private static float ClampFov(float fov) => Math.Clamp(fov, float.DegreesToRadians(1), float.DegreesToRadians(170));

    private static OrbitData? Pack(Orbit? o) => o == null ? null
        : new(Pack(o.Centre), o.Radius, o.CameraHeight, o.LookAtHeight, o.StartAngle, o.Sweep, o.Fov);

    private static float[] Pack(Vector3 value) => [value.X, value.Y, value.Z];

    private static Vector3 ReadVector(float[]? values)
    {
        if (values is not { Length: 3 } || values.Any(v => !(MathF.Abs(v) <= MaxCoordinate)))
            throw Damaged();
        return new(values[0], values[1], values[2]);
    }

    private static PathDataException Damaged() => new("That path is damaged and can't be loaded.");
}
