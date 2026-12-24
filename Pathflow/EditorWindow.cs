using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Pathflow.Core;

namespace Pathflow;

public sealed class EditorWindow(PathEditor editor, PathStore store, SavedPathsPanel savedPaths, ShotsPanel shots)
{
    private bool open;
    private string? moveProblem;
    private string newName = string.Empty;

    public bool IsOpen => open;

    public void Toggle() => open = !open;

    public void Draw(bool inGPose, bool overridden, string? error)
    {
        ImGui.SetNextWindowSize(new Vector2(430, 620), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Pathflow", ref open))
        {
            if (error != null)
                ImGui.TextWrapped(error);

            if (inGPose)
                DrawTabs(overridden);
            else
                ImGui.TextWrapped("Enter GPose to edit and play paths.");
        }
        ImGui.End();
    }

    private void DrawTabs(bool overridden)
    {
        if (!ImGui.BeginTabBar("tabs"))
            return;

        if (ImGui.BeginTabItem("Edit"))
        {
            DrawEditor(overridden);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Shots"))
        {
            shots.Draw(overridden);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("My paths"))
        {
            savedPaths.Draw();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private void DrawEditor(bool overridden)
    {
        if (store.IsFromAnotherZone)
            ImGui.TextWrapped("This path was made in another zone, so it may be far away. Use \"Move everything to character\" to bring it here.");

        // One camera is all a beginner needs, so the choice only appears once there is a path.
        if (editor.Path.Points.Count > 1 || editor.Project.Cameras.Count > 1)
        {
            DrawCameras();
            ImGui.Separator();
        }

        DrawAddPoint();

        // Nothing else is useful until there is a path to play.
        if (editor.Compiled is { Duration: > 0 })
        {
            ImGui.Separator();
            Ui.PlaybackControls(editor, PlayMode.Camera, overridden);
            var show = editor.ShowOverlay;
            if (ImGui.Checkbox("Show paths in the world", ref show))
                editor.ShowOverlay = show;
            ImGui.Separator();
            DrawTiming();
        }

        ImGui.Separator();
        DrawPoints();
        if (editor.SelectedPoint is { } point)
        {
            ImGui.Separator();
            DrawSelected(point);
        }

        if (editor.Project.HasPoints)
            DrawMovePath();
    }

    private void DrawCameras()
    {
        var cameras = editor.Project.Cameras;
        PathCamera? choose = null;
        for (var i = 0; i < cameras.Count; i++)
        {
            var camera = cameras[i];
            ImGui.PushID(i);
            Ui.ColorSquare(camera);
            ImGui.SameLine();
            if (ImGui.RadioButton($"{camera.Name}###camera", camera == editor.Camera))
                choose = camera;
            ImGui.PopID();
        }

        if (choose != null)
            editor.SelectCamera(choose);

        ImGui.BeginDisabled(cameras.Count >= Project.MaxCameras);
        if (ImGui.SmallButton("Add camera"))
            editor.AddCamera();
        ImGui.EndDisabled();
        Ui.Tip("Adds another camera with its own path. Cut between cameras in the Shots tab.");

        ImGui.SameLine();
        if (ImGui.SmallButton("Rename"))
        {
            newName = editor.Camera.Name;
            ImGui.OpenPopup("rename camera");
        }
        ImGui.SameLine();
        ImGui.BeginDisabled(cameras.Count == 1);
        if (ImGui.SmallButton("Delete camera"))
            ImGui.OpenPopup("delete camera");
        ImGui.EndDisabled();

        if (ImGui.BeginPopup("rename camera"))
        {
            ImGui.SetNextItemWidth(200);
            ImGui.InputText("##name", ref newName, PathLibrary.MaxNameLength);
            var problem = PathLibrary.NameProblem(newName.Trim());
            ImGui.SameLine();
            ImGui.BeginDisabled(problem != null);
            if (ImGui.Button("Rename"))
            {
                editor.Camera.Name = newName.Trim();
                editor.Changed();
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndDisabled();
            if (problem != null)
                ImGui.TextUnformatted(problem);
            ImGui.EndPopup();
        }

        if (ImGui.BeginPopup("delete camera"))
        {
            ImGui.TextUnformatted($"Delete \"{editor.Camera.Name}\", its path and any shots that use it?");
            if (ImGui.Button("Delete it"))
            {
                editor.RemoveCamera(editor.Camera);
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
                ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
    }

    private void DrawTiming()
    {
        var path = editor.Path;

        var constantSpeed = path.ConstantSpeed;
        if (ImGui.Checkbox("Constant speed", ref constantSpeed))
        {
            path.ConstantSpeed = constantSpeed;
            editor.Changed();
        }

        ImGui.SameLine();
        ImGui.BeginDisabled(path.Points.Count < 3);
        var closed = path.Closed;
        if (ImGui.Checkbox("Join ends", ref closed))
        {
            path.Closed = closed;
            editor.Changed();
        }
        ImGui.EndDisabled();

        if (constantSpeed)
        {
            var duration = path.Duration;
            if (ImGui.DragFloat("Travel time", ref duration, 0.1f, 0.5f, 600f, "%.1f s", ImGuiSliderFlags.AlwaysClamp))
            {
                path.Duration = duration;
                editor.Changed();
            }
            Ui.Tip("How long the camera spends moving along the whole path. Time spent hovering at points is added on top.");
        }
        else
        {
            ImGui.TextDisabled("Set the time to the next point on each point below.");
        }
    }

    private void DrawAddPoint()
    {
        var count = editor.Path.Points.Count;
        if (count == 0)
        {
            ImGui.TextWrapped("A path is a line of camera points. To make one:");
            ImGui.TextWrapped("1. Move your camera to where the shot should start.");
            ImGui.TextWrapped("2. Click the button below to drop a point there.");
            ImGui.TextWrapped("3. Move your camera somewhere else and click it again.");
        }

        var label = count == 0 ? "Drop first point here"
            : editor.SelectedPoint == null || editor.Selected == count - 1 ? $"Drop point {count + 1} here"
            : $"Insert point here, after point {editor.Selected + 1}";

        // "###" keeps the button the same one as its label changes.
        ImGui.BeginDisabled(editor.Riding);
        if (ImGui.Button($"{label}###add", new Vector2(-1, 34)) && CameraDriver.ReadPose() is { } pose)
            store.AddPoint(pose);
        ImGui.EndDisabled();

        if (editor.Riding)
        {
            ImGui.TextWrapped("You're looking through a path camera. To add points, go back to your own.");
            if (ImGui.Button("Back to my camera"))
                editor.Stop();
        }
        else if (count == 1)
            ImGui.TextWrapped("Now move your camera and drop a second point to make a path.");
        else if (count == 2)
            ImGui.TextWrapped("That's a path! Press Play to see it. Click a numbered dot in the world to move that point, or drag its green dots to bend the curve.");
    }

    private void DrawPoints()
    {
        // Applied after the loop so the list does not change while it is being drawn.
        Action? edit = null;
        var count = editor.Path.Points.Count;
        for (var i = 0; i < count; i++)
        {
            var index = i;
            ImGui.PushID(i);
            if (ImGui.Selectable($"Point {i + 1}   {editor.Compiled!.TimeAt(i):F1} s{HoverNote(editor.Path.Points[i])}###point", editor.Selected == i,
                ImGuiSelectableFlags.AllowItemOverlap, new Vector2(ImGui.GetContentRegionAvail().X - 170, 0)))
                editor.Select(editor.Selected == i ? -1 : i);

            ImGui.SameLine();
            ImGui.BeginDisabled(i == 0);
            if (ImGui.SmallButton("Up")) edit = () => editor.Move(index, -1);
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(i == count - 1);
            if (ImGui.SmallButton("Down")) edit = () => editor.Move(index, 1);
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.SmallButton("Delete")) edit = () => editor.Remove(index);
            ImGui.PopID();
        }

        edit?.Invoke();
    }

    private void DrawMovePath()
    {
        ImGui.Separator();
        if (ImGui.Button("Move everything to character"))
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

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"Moves and turns all your cameras so they frame {store.CharacterLabel} the way they framed the original character.");
        if (moveProblem != null)
            ImGui.TextWrapped(moveProblem);
    }

    private static string HoverNote(PathPoint point) => point.HoverSeconds > 0 ? $", hovers {point.HoverSeconds:F1} s" : "";

    private void DrawSelected(PathPoint point)
    {
        ImGui.TextUnformatted($"Point {editor.Selected + 1}");

        if (ImGui.RadioButton("Move", !editor.RotateGizmo)) editor.RotateGizmo = false;
        ImGui.SameLine();
        if (ImGui.RadioButton("Rotate", editor.RotateGizmo))
        {
            editor.RotateGizmo = true;
            editor.Select(editor.Selected);
        }

        ImGui.SameLine();
        if (ImGui.Button("Go to"))
        {
            editor.SetMode(PlayMode.Camera);
            editor.Playback.Time = editor.Compiled!.TimeAt(editor.Selected);
        }

        ImGui.SameLine();
        ImGui.BeginDisabled(editor.Riding);
        if (ImGui.Button("Set from view") && CameraDriver.ReadPose() is { } pose)
        {
            (point.Position, point.Rotation, point.Fov) = pose;
            editor.Changed();
        }
        ImGui.EndDisabled();

        var position = point.Position;
        if (ImGui.DragFloat3("Position", ref position, 0.01f))
        {
            point.Position = position;
            editor.Changed();
        }

        var angles = YawPitchRoll.From(point.Rotation);
        var degrees = new Vector3(float.RadiansToDegrees(angles.Yaw), float.RadiansToDegrees(angles.Pitch), float.RadiansToDegrees(angles.Roll));
        if (ImGui.DragFloat3("Yaw, pitch, roll", ref degrees, 0.25f, 0f, 0f, "%.1f"))
        {
            // Stops just short of vertical, where yaw and roll become the same thing.
            var pitch = Math.Clamp(degrees.Y, -89f, 89f);
            point.Rotation = new YawPitchRoll(float.DegreesToRadians(degrees.X), float.DegreesToRadians(pitch),
                float.DegreesToRadians(degrees.Z)).ToQuaternion();
            editor.Changed();
        }

        var fov = float.RadiansToDegrees(point.Fov);
        if (ImGui.SliderFloat("FoV", ref fov, 5f, 120f, "%.1f", ImGuiSliderFlags.AlwaysClamp))
        {
            point.Fov = float.DegreesToRadians(fov);
            editor.Changed();
        }

        var hover = point.HoverSeconds;
        if (ImGui.DragFloat("Hover here for", ref hover, 0.05f, 0f, 120f, "%.1f s", ImGuiSliderFlags.AlwaysClamp))
        {
            point.HoverSeconds = hover;
            editor.Changed();
        }
        Ui.Tip("The camera eases to a stop at this point, waits this long, then moves on. 0 passes straight through.");

        var auto = point.AutoHandles;
        if (ImGui.Checkbox("Automatic curve", ref auto))
        {
            // Start manual editing from the shape already on screen.
            (point.HandleIn, point.HandleOut) = editor.Path.GetHandles(editor.Selected);
            point.AutoHandles = auto;
            editor.Changed();
        }

        var isLast = editor.Selected == editor.Path.Points.Count - 1 && !editor.Path.Closed;
        if (!editor.Path.ConstantSpeed && !isLast)
        {
            var seconds = point.SecondsToNext;
            if (ImGui.DragFloat("Seconds to next", ref seconds, 0.05f, 0.1f, 120f, "%.2f", ImGuiSliderFlags.AlwaysClamp))
            {
                point.SecondsToNext = seconds;
                editor.Changed();
            }
        }
    }
}
