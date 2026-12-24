using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Pathflow.Core;

namespace Pathflow;

/// <summary>The "Shots" tab: a list of cuts between cameras.</summary>
public sealed class ShotsPanel(PathEditor editor)
{
    private Shot? selected;

    public void Draw(bool overridden)
    {
        var shots = editor.Project.Shots;
        if (shots.Count == 0)
            ImGui.TextWrapped("Cut between your cameras, like editing a video. Each shot shows one camera for a while, then cuts to the next.");

        DrawAdd();
        if (shots.Count == 0)
            return;

        ImGui.Separator();
        Ui.PlaybackControls(editor, PlayMode.Shots, overridden);
        ImGui.Separator();
        DrawList();

        if (selected != null && shots.Contains(selected))
        {
            ImGui.Separator();
            DrawSelected(selected);
        }
        else
        {
            ImGui.TextDisabled("Click a shot to change its camera or length.");
        }
    }

    private void DrawAdd()
    {
        ImGui.TextUnformatted("Add a shot from:");
        var full = editor.Project.Shots.Count >= Project.MaxShots;
        var usable = 0;
        PathCamera? add = null;

        for (var i = 0; i < editor.Project.Cameras.Count; i++)
        {
            var camera = editor.Project.Cameras[i];
            if (camera.Compiled == null)
                continue;

            usable++;
            ImGui.PushID(i);
            Ui.ColorSquare(camera);
            ImGui.SameLine();
            ImGui.BeginDisabled(full);
            if (ImGui.Button(camera.Name))
                add = camera;
            ImGui.EndDisabled();
            Ui.Tip("Adds this camera to the end of the list. If it's already used, the new shot carries on from where it stopped, or starts over if it had finished.");
            ImGui.PopID();
        }

        if (usable == 0)
            ImGui.TextWrapped("No cameras yet. Drop some points in the Edit tab first.");
        else if (usable == 1)
            ImGui.TextDisabled("Use \"Add camera\" in the Edit tab to get more to cut between.");

        if (add != null)
        {
            selected = editor.Project.AddShot(add);
            editor.Changed();
        }
    }

    private void DrawList()
    {
        var shots = editor.Project.Shots;
        var live = editor.Mode == PlayMode.Shots ? editor.Project.ShotAt(editor.Playback.Time).Index : -1;
        var start = 0f;

        // Applied after the loop so the list does not change while it is being drawn.
        Action? edit = null;
        for (var i = 0; i < shots.Count; i++)
        {
            var (index, shot) = (i, shots[i]);
            ImGui.PushID(i);
            Ui.ColorSquare(shot.Camera);
            ImGui.SameLine();
            if (ImGui.Selectable($"{(i == live ? "> " : "")}{i + 1}. {shot.Camera.Name}   {start:F1} to {start + shot.Seconds:F1} s###shot",
                shot == selected, ImGuiSelectableFlags.AllowItemOverlap, new Vector2(ImGui.GetContentRegionAvail().X - 170, 0)))
                selected = shot == selected ? null : shot;

            ImGui.SameLine();
            ImGui.BeginDisabled(i == 0);
            if (ImGui.SmallButton("Up")) edit = () => editor.MoveShot(index, -1);
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(i == shots.Count - 1);
            if (ImGui.SmallButton("Down")) edit = () => editor.MoveShot(index, 1);
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.SmallButton("Delete"))
                edit = () =>
                {
                    editor.Project.Shots.RemoveAt(index);
                    editor.Changed();
                };
            ImGui.PopID();
            start += shot.Seconds;
        }

        edit?.Invoke();
    }

    private void DrawSelected(Shot shot)
    {
        var index = editor.Project.Shots.IndexOf(shot);
        ImGui.TextUnformatted($"Shot {index + 1}");
        ImGui.SameLine();
        if (ImGui.SmallButton("Go to"))
        {
            editor.SetMode(PlayMode.Shots);
            editor.Playback.Time = editor.Project.ShotStart(index);
        }

        if (ImGui.BeginCombo("Camera", shot.Camera.Name))
        {
            foreach (var camera in editor.Project.Cameras.Where(c => c.Compiled != null))
            {
                ImGui.PushID(camera.Color);
                if (ImGui.Selectable(camera.Name, camera == shot.Camera))
                {
                    shot.Camera = camera;
                    editor.Changed();
                }
                ImGui.PopID();
            }
            ImGui.EndCombo();
        }

        var pathLength = shot.Camera.Compiled?.Duration ?? 0f;
        var seconds = shot.Seconds;
        if (pathLength > 0)
        {
            var toEnd = shot.PlayToEnd;
            if (ImGui.Checkbox("Cut when the camera finishes its path", ref toEnd))
            {
                shot.Seconds = seconds; // unticking starts from the length it has now
                shot.PlayToEnd = toEnd;
                editor.Changed();
            }
            Ui.Tip("Waits for every point, including hovering, and keeps up if you change the timing. Untick to cut sooner or later.");
        }

        if (pathLength > 0 && shot.PlayToEnd)
        {
            ImGui.TextDisabled($"Shows for {seconds:F1} s");
        }
        else
        {
            if (ImGui.DragFloat("Show for", ref seconds, 0.05f, Project.MinShotSeconds, Project.MaxShotSeconds, "%.1f s", ImGuiSliderFlags.AlwaysClamp))
            {
                shot.Seconds = seconds;
                editor.Changed();
            }
            Ui.Tip("How long this shot stays on screen before the next one.");
        }

        if (pathLength <= 0)
            return;

        var startAt = MathF.Min(shot.StartAt, pathLength);
        if (ImGui.SliderFloat("Start from", ref startAt, 0f, pathLength, "%.1f s along its path", ImGuiSliderFlags.AlwaysClamp))
        {
            shot.StartAt = startAt;
            editor.Changed();
        }
        Ui.Tip("Where on the camera's path this shot begins.");

        if (shot.Camera.Compiled is { Closed: false } && shot.StartAt + shot.Seconds > pathLength + 0.05f)
            ImGui.TextWrapped($"The camera reaches the end of its path after {MathF.Max(pathLength - shot.StartAt, 0):F1} s, then stays still.");
    }
}
