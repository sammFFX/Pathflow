using System;
using System.Linq;
using System.Numerics;
using Pathflow.Core;
using Xunit;

namespace Pathflow.Tests;

public class CoreTests
{
    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-3f)
        => Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");

    private static void SameRotation(Quaternion expected, Quaternion actual)
        => Assert.True(MathF.Abs(Quaternion.Dot(expected, actual)) > 0.99999f, $"expected {expected}, got {actual}");

    private static CameraPath Path(params PathPoint[] points)
    {
        var path = new CameraPath();
        path.Points.AddRange(points);
        return path;
    }

    private static PathPoint Point(float x, float y, float z, float yaw = 0, float fov = 0.78f, float seconds = 3)
        => new() { Position = new(x, y, z), Rotation = new YawPitchRoll(yaw, 0, 0).ToQuaternion(), Fov = fov, SecondsToNext = seconds };

    private static CameraPath Uneven() => Path(
        Point(0, 0, 0, 0f, 0.5f, 1), Point(1, 0, 0, 1f, 0.5f, 4), Point(9, 3, 2, 2f, 1.2f, 2), Point(10, 0, 8, 4f, 0.9f, 3));

    [Fact]
    public void Pose_survives_a_round_trip_through_a_view_matrix()
    {
        var pose = new CameraPose(new(100, 20, -300), new YawPitchRoll(2.5f, -0.6f, 0.3f).ToQuaternion(), 0.7f);
        var view = pose.ToViewMatrix();
        view.M44 = 0; // as the game leaves it

        var result = CameraPose.FromViewMatrix(view, 0.7f);
        Assert.NotNull(result);
        Near(pose.Position, result.Position, 0.01f);
        SameRotation(pose.Rotation, result.Rotation);
        Assert.True(pose.Matches(view));
    }

    [Fact]
    public void Matches_rejects_movement_and_nan()
    {
        var pose = new CameraPose(new(1, 2, 3), Quaternion.Identity, 0.7f);
        var moved = pose.ToViewMatrix();
        moved.M41 += 0.5f;
        Assert.False(pose.Matches(moved));

        var broken = pose.ToViewMatrix();
        broken.M11 = float.NaN;
        Assert.False(pose.Matches(broken));
        Assert.Null(CameraPose.FromViewMatrix(default, 0.7f));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(2.8f, 1.2f, -2f)]
    [InlineData(-1.5f, -1.4f, 3f)]
    public void Angles_round_trip(float yaw, float pitch, float roll)
    {
        var angles = YawPitchRoll.From(new YawPitchRoll(yaw, pitch, roll).ToQuaternion());
        Assert.Equal(yaw, angles.Yaw, 3);
        Assert.Equal(pitch, angles.Pitch, 3);
        Assert.Equal(roll, angles.Roll, 3);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Path_passes_through_every_point_at_its_time(bool constantSpeed, bool closed)
    {
        var path = Uneven();
        path.ConstantSpeed = constantSpeed;
        path.Closed = closed;
        var compiled = new CompiledPath(path);

        for (var i = 0; i < path.Points.Count; i++)
        {
            var pose = compiled.Evaluate(compiled.TimeAt(i));
            Near(path.Points[i].Position, pose.Position, 0.01f);
            SameRotation(path.Points[i].Rotation, pose.Rotation);
            Assert.Equal(path.Points[i].Fov, pose.Fov, 0.001f);
        }

        if (closed)
            Near(path.Points[0].Position, compiled.Evaluate(compiled.Duration).Position, 0.01f);
    }

    [Fact]
    public void Constant_speed_is_constant_and_lasts_the_chosen_time()
    {
        var path = Uneven();
        path.Duration = 10;
        var compiled = new CompiledPath(path);
        Assert.Equal(10f, compiled.Duration, 3);

        const int steps = 200;
        var expected = compiled.Length / steps;
        for (var i = 0; i < steps; i++)
        {
            var step = Vector3.Distance(compiled.Evaluate(10f * i / steps).Position, compiled.Evaluate(10f * (i + 1) / steps).Position);
            Assert.InRange(step, expected * 0.97f, expected * 1.01f);
        }
    }

    [Fact]
    public void Changing_one_points_time_only_changes_the_trip_to_the_next()
    {
        var path = Uneven();
        path.ConstantSpeed = false;
        path.Points[1].SecondsToNext = 12;
        var compiled = new CompiledPath(path);

        Assert.Equal(1f, compiled.TimeAt(1), 3);
        Assert.Equal(13f, compiled.TimeAt(2), 3);
        Assert.Equal(15f, compiled.TimeAt(3), 3);
        Assert.Equal(15f, compiled.Duration, 3);
        Near(path.Points[2].Position, compiled.Evaluate(13f).Position, 0.01f);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nothing_jumps_between_frames(bool closed)
    {
        var path = Uneven();
        path.ConstantSpeed = false;
        path.Closed = closed;
        var compiled = new CompiledPath(path);

        var previous = compiled.Evaluate(0);
        Vector3? velocity = null;
        const float frame = 1 / 240f;
        for (var time = frame; time < compiled.Duration; time += frame)
        {
            var pose = compiled.Evaluate(time);
            var step = pose.Position - previous.Position;
            if (velocity is { } last)
                Assert.True(Vector3.Distance(step, last) < 0.01f, $"speed jumped at {time}");
            Assert.True(MathF.Abs(Quaternion.Dot(pose.Rotation, previous.Rotation)) > 0.999f, $"rotation jumped at {time}");
            Assert.InRange(pose.Fov, 0.499f, 1.201f);
            (previous, velocity) = (pose, step);
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Hovering_waits_at_the_point_and_eases_in_and_out(bool constantSpeed, bool closed)
    {
        var path = Uneven();
        path.ConstantSpeed = constantSpeed;
        path.Closed = closed;
        var moving = new CompiledPath(path).Duration;
        path.Points[0].HoverSeconds = 1;
        path.Points[2].HoverSeconds = 2;
        path.Points[3].HoverSeconds = 0.5f;
        var compiled = new CompiledPath(path);
        Assert.Equal(moving + 3.5f, compiled.Duration, 0.001f);

        foreach (var i in new[] { 0, 2, 3 })
        foreach (var wait in new[] { 0f, 0.5f, 1f })
        {
            var pose = compiled.Evaluate(compiled.TimeAt(i) + (path.Points[i].HoverSeconds * wait));
            Near(path.Points[i].Position, pose.Position, 0.01f);
            SameRotation(path.Points[i].Rotation, pose.Rotation);
        }

        // No sudden stops: speed changes by only a little from one frame to the next.
        const float frame = 1 / 240f;
        Vector3? last = null;
        for (var time = 0f; time + frame < compiled.Duration; time += frame)
        {
            var step = compiled.Evaluate(time + frame).Position - compiled.Evaluate(time).Position;
            if (last is { } previous)
                Assert.True(Vector3.Distance(step, previous) < 0.012f, $"speed jumped at {time}");
            last = step;
        }
    }

    [Fact]
    public void One_point_can_hover()
    {
        var path = Path(Point(1, 2, 3));
        path.Points[0].HoverSeconds = 4;
        Assert.Equal(4f, new CompiledPath(path).Duration);
    }

    [Fact]
    public void Shots_cut_between_cameras()
    {
        var project = new Project();
        var a = project.Cameras[0];
        a.Path.Points.AddRange([Point(0, 0, 0), Point(10, 0, 0)]); // ten seconds, one unit a second
        var b = project.AddCamera();
        b.Path.Points.Add(Point(0, 50, 0));

        project.AddShot(a).Seconds = 4;
        project.AddShot(b).Seconds = 2;
        var third = project.AddShot(a);
        Assert.Equal((4f, 6f), (third.StartAt, third.Seconds)); // carries on where the first left off
        Assert.Equal(12f, project.ShotsDuration);
        Assert.Equal(6f, project.ShotStart(2));

        Vector3 At(float time)
        {
            var (index, seconds) = project.ShotAt(time);
            return project.Shots[index].Evaluate(seconds)!.Position;
        }

        Near(new(3.9f, 0, 0), At(3.9f), 0.02f);
        Near(new(0, 50, 0), At(4));
        Near(new(4, 0, 0), At(6), 0.02f);
        Near(new(10, 0, 0), At(99), 0.02f);

        third.Seconds = 60; // longer than the path, so it waits at the end
        Near(new(10, 0, 0), At(50), 0.02f);

        project.RemoveCamera(a);
        Assert.Equal(b, Assert.Single(project.Shots).Camera);
        project.RemoveCamera(b);
        Assert.Single(project.Cameras);
        Assert.Equal((-1, 0f), project.ShotAt(1));
    }

    [Fact]
    public void Shots_wait_for_the_path_to_finish_even_after_its_timing_changes()
    {
        var project = new Project();
        var camera = project.Cameras[0];
        camera.Path.Points.AddRange([Point(0, 0, 0), Point(10, 0, 0)]);
        var shot = project.AddShot(camera);
        Assert.Equal(10f, shot.Seconds);

        camera.Path.Points[1].HoverSeconds = 2;
        camera.Path.Duration = 20;
        camera.Changed();
        Assert.Equal(22f, shot.Seconds);
        Assert.Equal(22f, project.ShotsDuration);

        Assert.Equal(0f, project.AddShot(camera).StartAt); // the first ran to the end, so start over

        shot.Seconds = 4;
        camera.Path.Duration = 30;
        camera.Changed();
        Assert.Equal(4f, shot.Seconds);
    }

    [Fact]
    public void Joined_paths_go_round_again_within_a_shot()
    {
        var project = new Project();
        var camera = project.Cameras[0];
        camera.Path.Points.AddRange([Point(0, 0, 0), Point(5, 0, 0), Point(5, 0, 5)]);
        camera.Path.Closed = true;
        var shot = project.AddShot(camera);
        Near(shot.Evaluate(2)!.Position, shot.Evaluate(12)!.Position, 0.01f);
    }

    [Fact]
    public void Cameras_get_their_own_name_and_colour()
    {
        var project = new Project();
        var second = project.AddCamera();
        project.AddCamera();
        project.RemoveCamera(second);
        project.AddCamera();
        Assert.Equal(3, project.Cameras.Select(c => c.Name).Distinct().Count());
        Assert.Equal(3, project.Cameras.Select(c => c.Color).Distinct().Count());
    }

    [Fact]
    public void Rotation_takes_the_short_way_round()
    {
        var path = Path(Point(0, 0, 0, 3f), Point(1, 0, 0, -3f));
        var middle = new CompiledPath(path).Evaluate(5);
        SameRotation(new YawPitchRoll(MathF.PI, 0, 0).ToQuaternion(), middle.Rotation);
    }

    [Fact]
    public void Degenerate_paths_stay_finite()
    {
        var single = new CompiledPath(Path(Point(1, 2, 3)));
        Assert.Equal(0f, single.Duration);
        Near(new(1, 2, 3), single.Evaluate(5).Position);

        foreach (var constantSpeed in new[] { true, false })
        foreach (var closed in new[] { true, false })
        {
            var path = Path(Point(1, 1, 1), Point(1, 1, 1, 1f), Point(1, 1, 1, 2f), Point(4, 1, 1), Point(4, 1, 1));
            path.ConstantSpeed = constantSpeed;
            path.Closed = closed;
            var compiled = new CompiledPath(path);
            for (var i = 0; i <= 100; i++)
            {
                var pose = compiled.Evaluate(compiled.Duration * i / 100f);
                Assert.True(float.IsFinite(pose.Position.Length() + pose.Fov));
                Assert.Equal(1f, pose.Rotation.Length(), 3);
            }
        }

        Assert.Throws<ArgumentException>(() => new CompiledPath(new CameraPath()));
    }

    [Fact]
    public void Turning_on_the_spot_uses_the_whole_duration()
    {
        var compiled = new CompiledPath(Path(Point(1, 1, 1), Point(1, 1, 1, 1f), Point(1, 1, 1, 2f)));
        Assert.Equal(10f, compiled.Duration, 3);
        SameRotation(new YawPitchRoll(1, 0, 0).ToQuaternion(), compiled.Evaluate(5).Rotation);
    }

    [Fact]
    public void Dragging_a_handle_keeps_the_other_in_line()
    {
        var path = Uneven();
        var before = path.GetHandles(1).In.Length();
        path.SetHandle(1, HandleSide.Out, new(0, 2, 0));

        var (handleIn, handleOut) = path.GetHandles(1);
        Assert.False(path.Points[1].AutoHandles);
        Near(new(0, 2, 0), handleOut);
        Near(new(0, -before, 0), handleIn);
    }

    [Fact]
    public void Playback_loops_stops_and_restarts()
    {
        var playback = new Playback { Loop = true };
        playback.Play(10);
        playback.Advance(12, 10);
        Assert.True(playback.Playing);
        Assert.Equal(2f, playback.Time, 3);

        playback.Loop = false;
        playback.Advance(20, 10);
        Assert.False(playback.Playing);
        Assert.Equal(10f, playback.Time);

        playback.Play(10);
        Assert.Equal(0f, playback.Time);

        playback.Pause();
        playback.Time = 9;
        playback.Advance(1, 4); // the path got shorter while paused
        Assert.Equal(4f, playback.Time);
    }

    [Fact]
    public void Projector_places_points_and_trims_lines_behind_the_camera()
    {
        var view = new CameraPose(Vector3.Zero, Quaternion.Identity, 1f).ToViewMatrix();
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(1f, 16 / 9f, 0.1f, 100f);
        var projector = new ScreenProjector(view, projection, new(10, 20), new(1600, 900));

        Assert.Equal(1f, ScreenProjector.FovOf(projection), 3);
        Assert.True(projector.TryProject(new(0, 0, -5), out var centre));
        Assert.Equal(new Vector2(810, 470), centre);
        Assert.True(projector.TryProject(new(1, 1, -5), out var upRight));
        Assert.True(upRight.X > centre.X && upRight.Y < centre.Y);
        Assert.False(projector.TryProject(new(0, 0, 5), out _));

        Assert.True(projector.TryProjectLine(new(0, 0, -5), new(1, 0, 5), out _, out var trimmed));
        Assert.True(float.IsFinite(trimmed.X) && trimmed.X > centre.X);
        Assert.False(projector.TryProjectLine(new(0, 0, 1), new(0, 0, 5), out _, out _));
    }

    [Theory]
    [InlineData(MathF.Tau, true)]
    [InlineData(-MathF.PI / 2, false)]
    public void Orbit_circles_the_character_and_always_looks_at_them(float sweep, bool closed)
    {
        var camera = new Project().Cameras[0];
        camera.Path.Kind = PathKind.Orbit;
        Assert.Null(camera.Compiled);

        var orbit = new Orbit { Centre = new(10, 2, -5), Radius = 4, CameraHeight = 3, LookAtHeight = 1, StartAngle = 0.7f, Sweep = sweep };
        camera.Path.Orbit = orbit;
        camera.Path.Duration = 8;
        camera.Changed();
        var compiled = camera.Compiled!;
        Assert.Equal((closed, 8f), (compiled.Closed, compiled.Duration));

        for (var time = 0f; time <= 8f; time += 0.25f)
        {
            var pose = compiled.Evaluate(time);
            Near(new(10, 5, -5), pose.Position with { X = 10, Z = -5 });
            Assert.Equal(4f, Vector2.Distance(new(10, -5), new(pose.Position.X, pose.Position.Z)), 3);
            Near(Vector3.Normalize(orbit.LookAt - pose.Position), pose.Forward);
            Assert.Equal(0f, Vector3.Transform(Vector3.UnitX, pose.Rotation).Y, 3); // level
        }

        Assert.Equal(closed, Vector3.Distance(compiled.Evaluate(0).Position, compiled.Evaluate(8).Position) < 0.01f);

        // A positive sweep moves to the camera's own right.
        var start = compiled.Evaluate(0);
        var step = compiled.Evaluate(0.1f).Position - start.Position;
        Assert.Equal(sweep > 0, Vector3.Dot(step, Vector3.Transform(Vector3.UnitX, start.Rotation)) > 0);
    }

    [Fact]
    public void Orbit_starts_from_the_users_view()
    {
        var wanted = new Orbit { Centre = new(1, 2, 3), Radius = 5, CameraHeight = 2.5f, LookAtHeight = 1.6f, StartAngle = -2, Fov = 0.5f };
        var pose = wanted.At(0);
        var result = new Orbit { Centre = wanted.Centre }.StartingFrom(pose).At(0);
        Near(pose.Position, result.Position);
        SameRotation(pose.Rotation, result.Rotation);
        Assert.Equal(pose.Fov, result.Fov);

        // Looking away from the character, or standing on top of them, still gives something usable.
        var away = new Orbit().StartingFrom(new(new(0, 1, 5), new YawPitchRoll(MathF.PI, 0, 0).ToQuaternion(), 0.7f));
        Near(new(0, 1.2f, 0), away.LookAt);
        Assert.Equal(Orbit.MinRadius, new Orbit().StartingFrom(new(Vector3.Zero, Quaternion.Identity, 0.7f)).Radius);
    }

    [Fact]
    public void Outline_follows_the_path()
    {
        var path = Uneven();
        var outline = new CompiledPath(path).Outline().ToArray();
        Near(path.Points[0].Position, outline[0]);
        Near(path.Points[^1].Position, outline[^1]);
    }
}
