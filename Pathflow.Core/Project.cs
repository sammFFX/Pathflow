using System;
using System.Collections.Generic;
using System.Linq;

namespace Pathflow.Core;

/// <summary>A named camera with its own path.</summary>
public sealed class PathCamera(string name, int color)
{
    private CompiledPath? compiled;

    public string Name { get; set; } = name;

    /// <summary>Which of the display colours to use.</summary>
    public int Color { get; } = color;
    public CameraPath Path { get; init; } = new();

    /// <summary>The measured path, rebuilt after an edit. Null while there are no points.</summary>
    public CompiledPath? Compiled => Path.Points.Count == 0 ? null : compiled ??= new CompiledPath(Path);

    /// <summary>Call after any edit to <see cref="Path"/>.</summary>
    public void Changed() => compiled = null;
}

/// <summary>A stretch of one camera's path, shown before cutting to the next shot.</summary>
public sealed class Shot(PathCamera camera)
{
    private float fixedSeconds = 3f;

    public PathCamera Camera { get; set; } = camera;

    /// <summary>Where on the camera's path to start, in seconds.</summary>
    public float StartAt { get; set; }

    /// <summary>Lasts until the camera's path finishes, following any later change to its timing.</summary>
    public bool PlayToEnd { get; set; } = true;

    /// <summary>How long the shot lasts. Setting it switches off <see cref="PlayToEnd"/>.</summary>
    public float Seconds
    {
        // A camera with no movement or hovering has no end to wait for, so it uses the set length.
        get => PlayToEnd && Camera.Compiled is { Duration: > 0 } path
            ? Math.Clamp(path.Duration - StartAt, Project.MinShotSeconds, Project.MaxShotSeconds)
            : fixedSeconds;
        set
        {
            fixedSeconds = value;
            PlayToEnd = false;
        }
    }

    /// <summary>What the camera shows this far into the shot. Past the end of its path it waits there, or goes round again if joined up.</summary>
    public CameraPose? Evaluate(float seconds)
    {
        if (Camera.Compiled is not { } path)
            return null;

        var time = StartAt + seconds;
        if (path.Closed && path.Duration > 0)
            time %= path.Duration;
        return path.Evaluate(time);
    }
}

/// <summary>Everything the user is working on: at least one camera, and the shots that cut between them.</summary>
public sealed class Project
{
    public const int MaxCameras = 32;
    public const int MaxShots = 500;
    public const float MinShotSeconds = 0.1f;
    public const float MaxShotSeconds = 600f;

    public List<PathCamera> Cameras { get; init; } = [new("Camera 1", 0)];
    public List<Shot> Shots { get; init; } = [];

    public bool HasPoints => Cameras.Any(c => c.Path.Points.Count > 0);
    public float ShotsDuration => Shots.Sum(s => s.Seconds);

    public PathCamera AddCamera()
    {
        var number = Cameras.Count + 1;
        while (Cameras.Any(c => c.Name == $"Camera {number}"))
            number++;

        // The first colour not in use, so neighbours are easy to tell apart.
        var color = Enumerable.Range(0, MaxCameras).First(i => Cameras.All(c => c.Color != i));
        var camera = new PathCamera($"Camera {number}", color);
        Cameras.Add(camera);
        return camera;
    }

    /// <summary>Removes a camera and any shots that use it. There is always at least one camera left.</summary>
    public void RemoveCamera(PathCamera camera)
    {
        Cameras.Remove(camera);
        Shots.RemoveAll(s => s.Camera == camera);
        if (Cameras.Count == 0)
            Cameras.Add(new("Camera 1", 0));
    }

    /// <summary>Adds a shot that carries on from where the camera's last one stopped, or starts over if that reached the end.</summary>
    public Shot AddShot(PathCamera camera)
    {
        var duration = camera.Compiled?.Duration ?? 0f;
        var start = Shots.LastOrDefault(s => s.Camera == camera) is { } last ? last.StartAt + last.Seconds : 0f;
        if (duration - start < MinShotSeconds)
            start = 0f;

        var shot = new Shot(camera) { StartAt = start };
        Shots.Add(shot);
        return shot;
    }

    /// <summary>When a shot starts, in seconds from the beginning of the list.</summary>
    public float ShotStart(int index) => Shots.Take(index).Sum(s => s.Seconds);

    /// <summary>The shot showing at a time, and how far into it that is. Index is -1 if there are none.</summary>
    public (int Index, float Seconds) ShotAt(float time)
    {
        for (var i = 0; i < Shots.Count; i++)
        {
            if (time < Shots[i].Seconds || i == Shots.Count - 1)
                return (i, Math.Clamp(time, 0f, Shots[i].Seconds));
            time -= Shots[i].Seconds;
        }

        return (-1, 0f);
    }
}
