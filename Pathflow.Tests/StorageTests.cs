using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Pathflow.Core;
using Xunit;

namespace Pathflow.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "pathflow-tests-" + Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    private static PathDocument Sample()
    {
        var path = new CameraPath { Closed = true, ConstantSpeed = false, Duration = 7 };
        for (var i = 0; i < 3; i++)
            path.Points.Add(new PathPoint
            {
                Position = new(100 + i, 5, -20 + (i * i)), Rotation = new YawPitchRoll(i, 0.2f, 0.1f).ToQuaternion(),
                Fov = 0.5f + (i * 0.1f), SecondsToNext = i + 1,
            });
        path.SetHandle(1, HandleSide.Out, new(0, 1, 2));
        path.Points[2].HoverSeconds = 1.5f;

        var project = new Project { Cameras = [new("Wide", 0) { Path = path }] };
        project.AddCamera().Path.Points.Add(new PathPoint { Position = new(90, 6, -10) });
        project.AddShot(project.Cameras[1]);
        project.AddShot(project.Cameras[0]).StartAt = 1;
        project.AddShot(project.Cameras[0]).Seconds = 2.5f;
        return new(project, new Anchor(new(99, 5, -21), 0.5f), 132, "Slow orbit");
    }

    private static void Same(PathDocument expected, PathDocument actual)
    {
        Assert.Equal(expected.Anchor, actual.Anchor);
        Assert.Equal(expected.Territory, actual.Territory);
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Project.Shots.Select(s => (expected.Project.Cameras.IndexOf(s.Camera), s.StartAt, s.Seconds, s.PlayToEnd)),
            actual.Project.Shots.Select(s => (actual.Project.Cameras.IndexOf(s.Camera), s.StartAt, s.Seconds, s.PlayToEnd)));
        Assert.Equal(expected.Project.Cameras.Select(Details), actual.Project.Cameras.Select(Details));
        foreach (var (e, a) in expected.Project.Cameras.SelectMany(c => c.Path.Points).Zip(actual.Project.Cameras.SelectMany(c => c.Path.Points)))
        {
            Assert.Equal((e.Position, e.Fov, e.AutoHandles, e.HandleIn, e.HandleOut, e.SecondsToNext, e.HoverSeconds),
                (a.Position, a.Fov, a.AutoHandles, a.HandleIn, a.HandleOut, a.SecondsToNext, a.HoverSeconds));
            Assert.Equal(1f, MathF.Abs(Quaternion.Dot(e.Rotation, a.Rotation)), 4);
        }
    }

    private static object Details(PathCamera c)
        => (c.Name, c.Color, c.Path.Closed, c.Path.ConstantSpeed, c.Path.Duration, c.Path.Points.Count);

    [Fact]
    public void Files_from_before_multiple_cameras_still_load()
    {
        const string old = """
            {"format":"pathflow","version":1,"territory":132,"anchor":null,"cameras":[{"closed":false,"constantSpeed":true,"duration":8,
            "points":[{"position":[1,2,3],"rotation":[0,0,0,1],"fov":0.7,"autoHandles":true,"handleIn":[0,0,0],"handleOut":[0,0,0],"secondsToNext":3}]}]}
            """;
        var project = PathDocument.FromJson(old).Project;
        Assert.Equal("Camera 1", Assert.Single(project.Cameras).Name);
        Assert.Equal(0f, project.Cameras[0].Path.Points[0].HoverSeconds);
        Assert.Empty(project.Shots);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Document_round_trips(bool indented) => Same(Sample(), PathDocument.FromJson(Sample().ToJson(indented)));

    [Fact]
    public void Loading_and_saving_again_changes_nothing()
    {
        var once = PathDocument.FromJson(Sample().ToJson()).ToJson();
        Assert.Equal(Sample().ToJson(), once);
    }

    [Fact]
    public void Missing_or_unusable_names_are_dropped()
    {
        Assert.Equal("", PathDocument.FromJson((Sample() with { Name = "../evil" }).ToJson()).Name);
        Assert.Equal("", PathDocument.FromJson(Sample().ToJson().Replace("\"name\":\"Slow orbit\",", "", StringComparison.Ordinal)).Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"format":"pathflow","version":3,"cameras":[]}""")]
    [InlineData("""{"format":"pathflow","version":2,"cameras":[{"orbiting":true,"orbit":{"radius":3}}]}""")]
    [InlineData("""{"format":"pathflow","version":1}""")]
    [InlineData("""{"format":"pathflow","version":1,"cameras":[null]}""")]
    [InlineData("""{"format":"pathflow","version":1,"cameras":[{"points":[]}]}""")]
    [InlineData("""{"format":"pathflow","version":1,"cameras":[{"points":[null]}]}""")]
    [InlineData("""{"format":"pathflow","version":1,"cameras":[{"points":[{"position":[1,2],"rotation":[0,0,0,1],"handleIn":[0,0,0],"handleOut":[0,0,0]}]}]}""")]
    [InlineData("""{"format":"pathflow","version":1,"cameras":[{"points":[{"position":[1,2,1e30],"rotation":[0,0,0,1],"handleIn":[0,0,0],"handleOut":[0,0,0]}]}]}""")]
    [InlineData("""{"format":"pathflow","version":1,"cameras":[{"points":[{"position":[1,2,3],"rotation":[0,0,0,0],"handleIn":[0,0,0],"handleOut":[0,0,0]}]}]}""")]
    [InlineData("""{"format":"pathflow","version":1,"shots":[{"camera":5}],"cameras":[{"points":[{"position":[1,2,3],"rotation":[0,0,0,1],"handleIn":[0,0,0],"handleOut":[0,0,0]}]}]}""")]
    public void Bad_data_is_refused_with_a_message(string json)
        => Assert.NotEmpty(Assert.Throws<PathDataException>(() => PathDocument.FromJson(json)).Message);

    [Fact]
    public void Placing_keeps_the_path_the_same_relative_to_the_character()
    {
        var original = Sample();
        var target = new Anchor(new(-40, 12, 300), 2.2f);
        var placed = original.PlacedAt(target, 200);
        Assert.Equal(target, placed.Anchor);

        static Vector3 Local(Anchor anchor, Vector3 world)
            => Vector3.Transform(world - anchor.Position, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -anchor.Facing));

        var before = original.Project.Cameras[0].Compiled!;
        var after = placed.Project.Cameras[0].Compiled!;
        Assert.All(placed.Project.Shots, s => Assert.Contains(s.Camera, placed.Project.Cameras));
        for (var t = 0f; t < before.Duration; t += 0.25f)
        {
            var (a, b) = (before.Evaluate(t), after.Evaluate(t));
            Assert.True(Vector3.Distance(Local(original.Anchor!, a.Position), Local(target, b.Position)) < 0.01f);
            Assert.True(Vector3.Distance(Local(original.Anchor!, original.Anchor!.Position + a.Forward),
                Local(target, target.Position + b.Forward)) < 0.01f);
        }

        Assert.Throws<PathDataException>(() => (original with { Anchor = null }).PlacedAt(target, 0));
    }

    [Fact]
    public void Orbits_round_trip_and_keep_the_points_they_replaced()
    {
        var document = Sample();
        var path = document.Project.Cameras[0].Path;
        path.Orbit = new Orbit { Centre = new(99, 5, -21), Radius = 4, CameraHeight = 2, LookAtHeight = 1.5f, StartAngle = 1, Sweep = -2, Fov = 0.6f };
        Assert.Contains("\"version\":1", document.ToJson(), StringComparison.Ordinal); // not in use, so older versions can still read it

        path.Kind = PathKind.Orbit;
        document.Project.Cameras[0].Changed();
        Assert.Contains("\"version\":2", document.ToJson(), StringComparison.Ordinal);
        var loaded = PathDocument.FromJson(document.ToJson());
        Same(document, loaded);
        Assert.Equal((PathKind.Orbit, path.Orbit), (loaded.Project.Cameras[0].Path.Kind, loaded.Project.Cameras[0].Path.Orbit));

        path.Points.Clear();
        document.Project.Cameras[1].Path.Points.Clear();
        Assert.True(PathDocument.FromJson(document.ToJson()).Project.HasContent);
    }

    [Fact]
    public void Placing_an_orbit_moves_it_to_the_new_character()
    {
        var document = Sample();
        var path = document.Project.Cameras[0].Path;
        path.Kind = PathKind.Orbit;
        path.Orbit = new Orbit { Centre = document.Anchor!.Position, StartAngle = document.Anchor.Facing };

        var target = new Anchor(new(-40, 12, 300), 2.2f);
        var orbit = document.PlacedAt(target, 200).Project.Cameras[0].Path.Orbit!;
        Assert.True(Vector3.Distance(target.Position, orbit.Centre) < 0.01f);
        Assert.Equal(target.Facing, orbit.StartAngle, 3); // still starts in front of them
    }

    [Fact]
    public void Library_saves_lists_renames_and_deletes()
    {
        var library = new PathLibrary(folder);
        Assert.Empty(library.List());

        library.Save("Zoom in", Sample());
        library.Save("arc", Sample());
        library.Save("arc", Sample()); // overwriting is allowed
        Assert.Equal(["arc", "Zoom in"], library.List());
        Same(Sample(), library.Load("Zoom in"));

        Assert.Throws<PathDataException>(() => library.Rename("arc", "zoom IN"));
        library.Rename("arc", "Arc");
        library.Rename("Zoom in", "Push");
        Assert.Equal(["Arc", "Push"], library.List());

        library.Delete("Arc");
        Assert.False(library.Exists("Arc"));
        Assert.Throws<PathDataException>(() => library.Load("Arc"));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("..")]
    [InlineData("../evil")]
    [InlineData("a\\b")]
    [InlineData("C:evil")]
    [InlineData("nul")]
    [InlineData("COM1.path")]
    [InlineData("trailing.")]
    [InlineData("50%s")]
    [InlineData("line\nbreak")]
    public void Unsafe_names_are_refused(string name)
    {
        var library = new PathLibrary(folder);
        Assert.Throws<PathDataException>(() => library.Save(name, Sample()));
        Assert.Throws<PathDataException>(() => library.Load(name));
        Assert.Throws<PathDataException>(() => library.Delete(name));
        Assert.False(library.Exists(name));
    }
}
