using System;
using System.Collections.Generic;
using System.Numerics;
using Pathflow.Core;

namespace Pathflow;

public enum PointPart { Point, HandleIn, HandleOut }

/// <summary>What playback follows: the selected camera's whole path, or the shot list.</summary>
public enum PlayMode { Camera, Shots }

/// <summary>The project being edited, what is selected, and playback. Shared by the window and the overlay.</summary>
public sealed class PathEditor
{
    private readonly Configuration configuration;
    private readonly Playback cameraPlayback = new() { Loop = true };
    private readonly Playback shotPlayback = new();

    public Project Project { get; private set; } = new();

    /// <summary>The camera being edited.</summary>
    public PathCamera Camera { get; private set; }
    public CameraPath Path => Camera.Path;
    public ICompiledPath? Compiled => Camera.Compiled;

    /// <summary>The same, but only for a path made of points.</summary>
    public CompiledPath? CompiledPoints => Compiled as CompiledPath;

    /// <summary>Goes up with every change to the project.</summary>
    public int Revision { get; private set; }

    /// <summary>Index of the selected point, or -1.</summary>
    public int Selected { get; private set; } = -1;
    public PointPart SelectedPart { get; private set; }
    public PathPoint? SelectedPoint => Selected >= 0 && Selected < Path.Points.Count ? Path.Points[Selected] : null;

    public PlayMode Mode { get; private set; }
    public Playback Playback => PlaybackFor(Mode);
    public float Duration => DurationOf(Mode);

    /// <summary>Look through the path camera. When off, the normal camera is left alone.</summary>
    public bool Riding { get; set; }
    public bool ShowOverlay { get; set; } = true;
    public bool RotateGizmo { get; set; }

    public PathEditor(Configuration configuration)
    {
        this.configuration = configuration;
        Camera = Project.Cameras[0];
    }

    public Playback PlaybackFor(PlayMode mode) => mode == PlayMode.Shots ? shotPlayback : cameraPlayback;

    public float DurationOf(PlayMode mode) => mode == PlayMode.Shots ? Project.ShotsDuration : Compiled?.Duration ?? 0f;

    /// <summary>The camera on screen at the current time, and where it is. Null if there is nothing to show.</summary>
    public (PathCamera Camera, CameraPose Pose)? Live()
    {
        if (Mode == PlayMode.Camera)
            return Compiled is { } path ? (Camera, path.Evaluate(Playback.Time)) : null;

        var (index, seconds) = Project.ShotAt(Playback.Time);
        return index >= 0 && Project.Shots[index].Evaluate(seconds) is { } pose ? (Project.Shots[index].Camera, pose) : null;
    }

    /// <summary>Call after any edit to the project.</summary>
    public void Changed()
    {
        foreach (var camera in Project.Cameras)
            camera.Changed();
        Revision++;
    }

    /// <summary>Swaps in a different project, stopping playback of the old one.</summary>
    public void Replace(Project project)
    {
        Stop();
        Project = project;
        SelectCamera(project.Cameras[0]);
        Changed();
    }

    public void SelectCamera(PathCamera camera)
    {
        Camera = camera;
        Select(-1);
    }

    /// <summary>Switches the camera between points and an orbit. Whichever it leaves is kept.</summary>
    public void SetKind(PathKind kind)
    {
        Path.Kind = kind;
        Select(-1);
        Changed();
    }

    public void SetOrbit(Orbit orbit)
    {
        Path.Orbit = orbit;
        Changed();
    }

    public void AddCamera()
    {
        SelectCamera(Project.AddCamera());
        Changed();
    }

    public void RemoveCamera(PathCamera camera)
    {
        Project.RemoveCamera(camera);
        if (Camera == camera)
            SelectCamera(Project.Cameras[0]);
        Changed();
    }

    public void Select(int index, PointPart part = PointPart.Point)
    {
        Selected = index;
        SelectedPart = part;
    }

    /// <summary>Adds a point after the selected one, or at the end.</summary>
    public void Add(CameraPose pose)
    {
        var index = SelectedPoint == null ? Path.Points.Count : Selected + 1;
        Path.Points.Insert(index, new PathPoint { Position = pose.Position, Rotation = pose.Rotation, Fov = pose.Fov });
        Select(index);
        Changed();
    }

    public void Remove(int index)
    {
        Path.Points.RemoveAt(index);
        if (Selected >= index)
            Select(Math.Max(Selected - 1, Path.Points.Count > 0 ? 0 : -1));
        Changed();
    }

    public void Move(int index, int step)
    {
        if (!Swap(Path.Points, index, index + step))
            return;
        if (Selected == index) Select(index + step);
        else if (Selected == index + step) Select(index);
        Changed();
    }

    public void MoveShot(int index, int step)
    {
        if (Swap(Project.Shots, index, index + step))
            Changed();
    }

    /// <summary>Chooses what playback follows, pausing the other.</summary>
    public void SetMode(PlayMode mode)
    {
        if (mode == Mode)
            return;
        Playback.Pause();
        Mode = mode;
    }

    public void Play(PlayMode mode)
    {
        SetMode(mode);
        if (Duration > 0)
            Playback.Play(Duration);
    }

    /// <summary>What the Play button does: plays, and looks through the path camera unless the user has turned that off.</summary>
    public void PlayAsUser(PlayMode mode)
    {
        Play(mode);
        if (Playback.Playing)
            Riding = !configuration.KeepOwnCamera;
    }

    /// <summary>What the hotkey does: stops if anything is going on, otherwise plays whatever was used last.</summary>
    public void Toggle()
    {
        if (Playback.Playing || Riding)
        {
            Stop();
            return;
        }

        var other = Mode == PlayMode.Camera ? PlayMode.Shots : PlayMode.Camera;
        PlayAsUser(DurationOf(Mode) > 0 ? Mode : other);
    }

    public void Stop()
    {
        cameraPlayback.Stop();
        shotPlayback.Stop();
        Riding = false;
    }

    public Vector3 PartPosition(int index, PointPart part)
    {
        var position = Path.Points[index].Position;
        if (part == PointPart.Point)
            return position;

        var handles = Path.GetHandles(index);
        return position + (part == PointPart.HandleIn ? handles.In : handles.Out);
    }

    public void MovePart(int index, PointPart part, Vector3 position)
    {
        var point = Path.Points[index];
        if (part == PointPart.Point)
            point.Position = position;
        else
            Path.SetHandle(index, part == PointPart.HandleIn ? HandleSide.In : HandleSide.Out, position - point.Position);
        Changed();
    }

    private static bool Swap<T>(List<T> list, int a, int b)
    {
        if (b < 0 || b >= list.Count)
            return false;
        (list[a], list[b]) = (list[b], list[a]);
        return true;
    }
}
