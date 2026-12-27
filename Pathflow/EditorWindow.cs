using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Pathflow.Core;

namespace Pathflow;

public enum Tab { Edit, Shots, Paths, Settings }

/// <summary>The plugin's window, and its Edit tab.</summary>
public sealed class EditorWindow(PathEditor editor, PathStore store, SavedPathsPanel savedPaths, ShotsPanel shots,
    SettingsPanel settings)
{
    private readonly TransportBar transport = new(editor);
    private bool open;
    private string? moveProblem;
    private string? orbitProblem;
    private string newName = string.Empty;

    public bool IsOpen => open;
    public Tab Tab { get; set; }

    public void Toggle() => open = !open;

    public void OpenSettings()
    {
        open = true;
        Tab = Tab.Settings;
    }

    public void Draw(bool inGPose, bool overridden, string? error)
    {
        using var theme = Ui.Theme();
        ImGui.SetNextWindowSize(new Vector2(460, 720) * Ui.Scale, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(420, 380) * Ui.Scale, new Vector2(900, 2000) * Ui.Scale);
        if (ImGui.Begin("Pathflow", ref open, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            Tab = (Tab)Ui.Segments("tabs", (int)Tab, -1, ("Edit", FontAwesomeIcon.BezierCurve), ("Shots", FontAwesomeIcon.Film),
                ("My paths", FontAwesomeIcon.FolderOpen), ("Settings", FontAwesomeIcon.Cog));

            if (error != null)
                Ui.Banner(error, Ui.Danger, FontAwesomeIcon.ExclamationTriangle);
            if (overridden)
                Ui.Banner("Another plugin is moving the camera. In Brio, select the default camera and stop any cutscene.", Ui.Warning,
                    FontAwesomeIcon.ExclamationTriangle);

            var usable = inGPose || Tab == Tab.Settings;
            var hasTransport = usable && (Tab == Tab.Edit && editor.Compiled is { Duration: > 0 } || Tab == Tab.Shots && editor.Project.Shots.Count > 0);
            var footer = hasTransport ? TransportBar.Height + ImGui.GetStyle().ItemSpacing.Y : 0;

            // Each tab gets its own scrolling area, so it remembers its place.
            if (ImGui.BeginChild($"body{Tab}", new Vector2(0, -footer)))
            {
                if (usable)
                    DrawTab();
                else
                    Ui.Banner("Pathflow works in Group Pose. Type /gpose to enter it, then come back here.", Ui.Accent, FontAwesomeIcon.Camera);
            }
            ImGui.EndChild();

            if (hasTransport)
                transport.Draw(Tab == Tab.Shots ? PlayMode.Shots : PlayMode.Camera);
        }
        ImGui.End();
    }

    private void DrawTab()
    {
        switch (Tab)
        {
            case Tab.Shots: shots.Draw(); break;
            case Tab.Paths: savedPaths.Draw(); break;
            case Tab.Settings: settings.Draw(); break;
            default: DrawEditor(); break;
        }
    }

    private void DrawEditor()
    {
        if (store.IsFromAnotherZone)
            Ui.Banner("This path was made in another zone, so it may be far away. \"Move to character\" below brings it here.", Ui.Warning,
                FontAwesomeIcon.MapMarkerAlt);

        // One camera is all a beginner needs, so the choice only appears once there is a path.
        if (editor.Path.Points.Count > 1 || editor.Path.Orbit != null || editor.Project.Cameras.Count > 1)
            DrawCameras();

        var kind = (PathKind)Ui.Segments("kind", (int)editor.Path.Kind, -1, ("Points", FontAwesomeIcon.BezierCurve),
            ("Orbit a character", FontAwesomeIcon.CircleNotch));
        if (kind != editor.Path.Kind)
        {
            orbitProblem = null;
            editor.SetKind(kind);
        }

        if (kind == PathKind.Orbit)
            DrawOrbit();
        else
            DrawPointEditor();

        if (editor.Project.HasContent)
            DrawPlacement();
    }

    private void DrawPointEditor()
    {
        DrawAddPoint();
        if (editor.Path.Points.Count > 0)
            DrawPoints();
        if (editor.SelectedPoint is { } point)
            DrawSelected(point);
        if (editor.Compiled is { Duration: > 0 })
            DrawTiming();
    }

    private void DrawOrbit()
    {
        if (editor.Path.Orbit is not { } orbit)
        {
            using (Ui.Card("Circle around a character"))
            {
                Ui.Note("1.  Target the character you want in the middle.");
                Ui.Note("2.  Move your camera to where the shot should start.");
                Ui.Note("3.  Click the button below, then set how far away to be.");
            }
            DrawCentreOrbit($"Orbit {store.CharacterLabel}", ButtonKind.Primary, "The camera circles them, always looking at them.");
            return;
        }

        DrawCentreOrbit($"Centre on {store.CharacterLabel}", ButtonKind.Normal,
            "Moves the circle to them, keeping its size. Use it to pick someone else, or after they have moved.");

        var next = orbit;
        using (Ui.Card("Orbit"))
        {
            var radius = orbit.Radius;
            Ui.Field("Radius", "How far the camera stays from the character.");
            if (ImGui.DragFloat("##radius", ref radius, 0.02f, Orbit.MinRadius, Orbit.MaxRadius, "%.2f", ImGuiSliderFlags.AlwaysClamp))
                next = next with { Radius = radius };

            var cameraHeight = orbit.CameraHeight;
            Ui.Field("Camera height", "How high the camera is above the character's feet.");
            if (ImGui.DragFloat("##height", ref cameraHeight, 0.01f, Orbit.MinHeight, Orbit.MaxHeight, "%.2f", ImGuiSliderFlags.AlwaysClamp))
                next = next with { CameraHeight = cameraHeight };

            var lookAt = orbit.LookAtHeight;
            Ui.Field("Look at height", "How far above the character's feet the camera looks. Raise it for the face, lower it for the whole body.");
            if (ImGui.DragFloat("##lookat", ref lookAt, 0.01f, Orbit.MinHeight, Orbit.MaxHeight, "%.2f", ImGuiSliderFlags.AlwaysClamp))
                next = next with { LookAtHeight = lookAt };

            var fov = float.RadiansToDegrees(orbit.Fov);
            Ui.Field("Field of view", "Lower zooms in, higher takes in more of the scene.");
            if (ImGui.SliderFloat("##fov", ref fov, 5f, 120f, "%.0f\u00b0", ImGuiSliderFlags.AlwaysClamp))
                next = next with { Fov = float.DegreesToRadians(fov) };

            var start = float.RadiansToDegrees(MathF.IEEERemainder(orbit.StartAngle, MathF.Tau));
            Ui.Field("Start angle", "Where on the circle the camera starts.");
            if (ImGui.SliderFloat("##start", ref start, -180f, 180f, "%.0f\u00b0", ImGuiSliderFlags.AlwaysClamp))
                next = next with { StartAngle = float.DegreesToRadians(start) };

            if (Ui.Button("Start from my view", FontAwesomeIcon.Camera, width: -1, enabled: !editor.Riding,
                    tip: "Sets everything above from where your camera is now.")
                && CameraDriver.ReadPose() is { } pose)
                next = orbit.StartingFrom(pose);
        }

        using (Ui.Card("Movement"))
        {
            var left = orbit.Sweep < 0;
            Ui.Field("Direction", "Which way the camera moves, as seen through it.");
            var goLeft = Ui.Segments("direction", left ? 0 : 1, -1, ("Left", FontAwesomeIcon.ArrowLeft), ("Right", FontAwesomeIcon.ArrowRight)) == 0;
            if (goLeft != left)
                next = next with { Sweep = -next.Sweep };

            var sweep = float.RadiansToDegrees(MathF.Abs(orbit.Sweep));
            Ui.Field("How far round", "360\u00b0 is a full circle, which repeats without a jump.");
            if (ImGui.SliderFloat("##sweep", ref sweep, float.RadiansToDegrees(Orbit.MinSweep), 360f, "%.0f\u00b0", ImGuiSliderFlags.AlwaysClamp))
                next = next with { Sweep = MathF.CopySign(float.DegreesToRadians(sweep), next.Sweep) };

            DrawTravelTime("How long the camera takes to go round.");
        }

        if (next != orbit)
            editor.SetOrbit(next);
    }

    private void DrawCentreOrbit(string label, ButtonKind kind, string tip)
    {
        if (Ui.Button(label, FontAwesomeIcon.Crosshairs, kind, -1, "centre", tip, height: 36 * Ui.Scale))
        {
            try
            {
                // While looking through a path camera, the view isn't the user's own, so don't start from it.
                store.CentreOrbit(editor.Riding ? null : CameraDriver.ReadPose());
                orbitProblem = null;
            }
            catch (PathDataException exception)
            {
                orbitProblem = exception.Message;
            }
        }
        if (orbitProblem != null)
            ImGui.TextColored(Ui.Warning, orbitProblem);
    }

    private void DrawCameras()
    {
        var cameras = editor.Project.Cameras;
        PathCamera? choose = null;
        for (var i = 0; i < cameras.Count; i++)
        {
            if (Ui.CameraChip(cameras[i], i, cameras[i] == editor.Camera, i == 0))
                choose = cameras[i];
        }

        if (choose != null)
            editor.SelectCamera(choose);

        Ui.Flow(Ui.ButtonWidth("Add camera", true));
        if (Ui.Button("Add camera", FontAwesomeIcon.Plus, ButtonKind.Quiet, enabled: cameras.Count < Project.MaxCameras,
            tip: "Adds another camera with its own path. Cut between cameras in the Shots tab."))
            editor.AddCamera();

        Ui.Flow(Ui.RowHeight * 2.3f);
        if (Ui.IconButton(FontAwesomeIcon.Pen, "rename", $"Rename {editor.Camera.Name}"))
        {
            newName = editor.Camera.Name;
            ImGui.OpenPopup("rename camera");
        }
        ImGui.SameLine(0, 0);
        if (Ui.IconButton(FontAwesomeIcon.TrashAlt, "delete", $"Delete {editor.Camera.Name}", cameras.Count > 1))
            ImGui.OpenPopup("delete camera");

        if (ImGui.BeginPopup("rename camera"))
        {
            ImGui.SetNextItemWidth(200 * Ui.Scale);
            ImGui.InputText("##name", ref newName, PathLibrary.MaxNameLength);
            var problem = PathLibrary.NameProblem(newName.Trim());
            ImGui.SameLine();
            if (Ui.Button("Rename", kind: ButtonKind.Primary, enabled: problem == null))
            {
                editor.Camera.Name = newName.Trim();
                editor.Changed();
                ImGui.CloseCurrentPopup();
            }
            if (problem != null)
                ImGui.TextColored(Ui.Warning, problem);
            ImGui.EndPopup();
        }

        if (ImGui.BeginPopup("delete camera"))
        {
            ImGui.TextUnformatted($"Delete \"{editor.Camera.Name}\", its path and any shots that use it?");
            if (Ui.Button("Delete it", FontAwesomeIcon.TrashAlt, ButtonKind.Danger))
            {
                editor.RemoveCamera(editor.Camera);
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (Ui.Button("Cancel"))
                ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
    }

    private void DrawAddPoint()
    {
        var count = editor.Path.Points.Count;
        if (count == 0)
        {
            using (Ui.Card("Make a camera path"))
            {
                Ui.Note("1.  Move your camera to where the shot should start.");
                Ui.Note("2.  Click the button below to drop a point there.");
                Ui.Note("3.  Move your camera somewhere else and click it again.");
            }
        }

        if (editor.Riding)
        {
            using (Ui.Card())
            {
                Ui.Note("You're looking through a path camera. To add points, go back to your own.");
                if (Ui.Button("Back to my camera", FontAwesomeIcon.Undo))
                    editor.Stop();
            }
            return;
        }

        var label = count == 0 ? "Drop first point here"
            : editor.SelectedPoint == null || editor.Selected == count - 1 ? $"Drop point {count + 1} here"
            : $"Insert point here, after point {editor.Selected + 1}";

        if (Ui.Button(label, FontAwesomeIcon.Plus, count < 2 ? ButtonKind.Primary : ButtonKind.Normal, -1, "add",
                "Adds a point where your camera is now, facing the same way.", height: 36 * Ui.Scale)
            && CameraDriver.ReadPose() is { } pose)
            store.AddPoint(pose);

        if (count == 1)
            Ui.Note("Now move your camera and drop a second point to make a path.");
        else if (count == 2)
            Ui.Note("That's a path! Press Play to see it. Click a numbered dot in the world to move that point, or drag its green dots to bend the curve.");
    }

    private void DrawPoints()
    {
        // Applied after the loop so the list does not change while it is being drawn.
        Action? edit = null;
        using (Ui.Card("Points"))
        {
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 2) * Ui.Scale);
            var count = editor.Path.Points.Count;
            for (var i = 0; i < count; i++)
            {
                var index = i;
                var hover = editor.Path.Points[i].HoverSeconds;
                var (clicked, move, delete) = Ui.ListRow(i, count, $"{i + 1}", Ui.ColorOf(editor.Camera), $"{editor.CompiledPoints!.TimeAt(i):F1} s",
                    hover > 0 ? $"hovers {hover:F1} s" : "", editor.Selected == i);
                if (clicked) edit = () => editor.Select(editor.Selected == index ? -1 : index);
                if (move != 0) edit = () => editor.Move(index, move);
                if (delete) edit = () => editor.Remove(index);
            }
            ImGui.PopStyleVar();

            if (editor.SelectedPoint == null)
                Ui.Note("Click a point to edit it.");
        }

        edit?.Invoke();
    }

    private void DrawSelected(PathPoint point)
    {
        using var card = Ui.Card();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted($"Point {editor.Selected + 1}");
        ImGui.SameLine();
        var width = 190 * Ui.Scale;
        Ui.AlignRight(width);
        var rotate = Ui.Segments("gizmo", editor.RotateGizmo ? 1 : 0, width, ("Move", FontAwesomeIcon.ArrowsAlt), ("Rotate", FontAwesomeIcon.SyncAlt)) == 1;
        if (rotate && !editor.RotateGizmo)
            editor.Select(editor.Selected); // a handle can't be rotated, so go back to the point itself
        editor.RotateGizmo = rotate;

        var half = (Ui.Available - ImGui.GetStyle().ItemSpacing.X) / 2;
        if (Ui.Button("Go to", FontAwesomeIcon.Crosshairs, width: half, tip: "Jumps the timeline to this point."))
        {
            editor.SetMode(PlayMode.Camera);
            editor.Playback.Time = editor.CompiledPoints!.TimeAt(editor.Selected);
        }
        ImGui.SameLine();
        if (Ui.Button("Use my view", FontAwesomeIcon.Camera, width: half, tip: "Moves this point to where your camera is now, facing the same way.",
                enabled: !editor.Riding)
            && CameraDriver.ReadPose() is { } pose)
        {
            (point.Position, point.Rotation, point.Fov) = pose;
            editor.Changed();
        }

        Ui.Field("Hover", "The camera eases to a stop at this point, waits this long, then moves on. 0 passes straight through.");
        var hover = point.HoverSeconds;
        if (ImGui.DragFloat("##hover", ref hover, 0.05f, 0f, 120f, hover > 0 ? "%.1f s" : "Doesn't stop here", ImGuiSliderFlags.AlwaysClamp))
        {
            point.HoverSeconds = hover;
            editor.Changed();
        }

        Ui.Field("Field of view", "Lower zooms in, higher takes in more of the scene.");
        var fov = float.RadiansToDegrees(point.Fov);
        if (ImGui.SliderFloat("##fov", ref fov, 5f, 120f, "%.0f\u00b0", ImGuiSliderFlags.AlwaysClamp))
        {
            point.Fov = float.DegreesToRadians(fov);
            editor.Changed();
        }

        Ui.Field("Position");
        var position = point.Position;
        if (ImGui.DragFloat3("##position", ref position, 0.01f, 0f, 0f, "%.2f"))
        {
            point.Position = position;
            editor.Changed();
        }

        Ui.Field("Angle", "Turn, tilt and roll, in degrees.");
        var angles = YawPitchRoll.From(point.Rotation);
        var degrees = new Vector3(float.RadiansToDegrees(angles.Yaw), float.RadiansToDegrees(angles.Pitch), float.RadiansToDegrees(angles.Roll));
        if (ImGui.DragFloat3("##angles", ref degrees, 0.25f, 0f, 0f, "%.1f\u00b0"))
        {
            // Stops just short of vertical, where yaw and roll become the same thing.
            var pitch = Math.Clamp(degrees.Y, -89f, 89f);
            point.Rotation = new YawPitchRoll(float.DegreesToRadians(degrees.X), float.DegreesToRadians(pitch),
                float.DegreesToRadians(degrees.Z)).ToQuaternion();
            editor.Changed();
        }

        var auto = point.AutoHandles;
        if (Ui.Toggle("Smooth the curve for me", ref auto, "Turns off when you drag this point's green dots. Turn it back on to undo that."))
        {
            // Start manual editing from the shape already on screen.
            (point.HandleIn, point.HandleOut) = editor.Path.GetHandles(editor.Selected);
            point.AutoHandles = auto;
            editor.Changed();
        }
    }

    private void DrawTiming()
    {
        using var card = Ui.Card("Timing");
        var path = editor.Path;
        if (path.ConstantSpeed)
            DrawTravelTime("How long the camera spends moving along the whole path. Time spent hovering at points is added on top.");

        var constantSpeed = path.ConstantSpeed;
        if (Ui.Toggle("Constant speed", ref constantSpeed, "Turn this off to set the time between each point yourself."))
        {
            path.ConstantSpeed = constantSpeed;
            editor.Changed();
        }
        if (!path.ConstantSpeed)
            DrawTimeToNext();

        var closed = path.Closed;
        if (Ui.Toggle("Join the ends", ref closed, "Links the last point back to the first. Needs at least three points.", enabled: path.Points.Count > 2))
        {
            path.Closed = closed;
            editor.Changed();
        }
    }

    private void DrawTravelTime(string tip)
    {
        Ui.Field("Travel time", tip);
        var duration = editor.Path.Duration;
        if (ImGui.DragFloat("##duration", ref duration, 0.1f, 0.5f, 600f, "%.1f s", ImGuiSliderFlags.AlwaysClamp))
        {
            editor.Path.Duration = duration;
            editor.Changed();
        }
    }

    /// <summary>Sits right under the constant speed switch, and always says what to do if there is no time to set.</summary>
    private void DrawTimeToNext()
    {
        var count = editor.Path.Points.Count;
        if (editor.SelectedPoint is not { } point)
        {
            Ui.Note("Click a point to set how long the camera takes to reach the next one.");
            return;
        }

        // Asks the compiled path, because joining the ends does nothing with fewer than three points.
        if (editor.Selected == count - 1 && !editor.Compiled!.Closed)
        {
            Ui.Note($"Point {count} is the last one, so there's no next point to time. Click an earlier point.");
            return;
        }

        Ui.Field($"Point {editor.Selected + 1} to {((editor.Selected + 1) % count) + 1}",
            "How long the camera takes to get from the selected point to the next. Longer is slower.");
        var seconds = point.SecondsToNext;
        if (ImGui.DragFloat("##next", ref seconds, 0.05f, 0.1f, 120f, "%.1f s", ImGuiSliderFlags.AlwaysClamp))
        {
            point.SecondsToNext = seconds;
            editor.Changed();
        }
    }

    private void DrawPlacement()
    {
        using var card = Ui.Card("In the world");
        var show = editor.ShowOverlay;
        if (Ui.Toggle("Show paths", ref show, "Draws your paths over the game. They're always hidden while you look through a path camera."))
            editor.ShowOverlay = show;

        if (Ui.Button("Move to character", FontAwesomeIcon.MapMarkerAlt, width: -1,
            tip: $"Moves and turns all your cameras so they frame {store.CharacterLabel} the way they framed the original character."))
        {
            try
            {
                store.MoveToCharacter();
                moveProblem = null;
            }
            catch (PathDataException exception)
            {
                moveProblem = exception.Message;
            }
        }
        if (moveProblem != null)
            ImGui.TextColored(Ui.Warning, moveProblem);
    }
}
