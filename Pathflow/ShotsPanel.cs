using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Pathflow.Core;

namespace Pathflow;

/// <summary>The "Shots" tab: a list of cuts between cameras.</summary>
public sealed class ShotsPanel(PathEditor editor)
{
    private Shot? selected;

    public void Draw()
    {
        DrawAdd();
        if (editor.Project.Shots.Count == 0)
            return;

        DrawList();
        if (selected != null && editor.Project.Shots.Contains(selected))
            DrawSelected(selected);
    }

    private void DrawAdd()
    {
        using var card = Ui.Card("Add a shot");
        if (editor.Project.Shots.Count == 0)
            Ui.Note("Cut between your cameras, like editing a video. Each shot shows one camera, then cuts to the next.");

        var full = editor.Project.Shots.Count >= Project.MaxShots;
        var usable = 0;
        PathCamera? add = null;
        ImGui.BeginDisabled(full);
        for (var i = 0; i < editor.Project.Cameras.Count; i++)
        {
            var camera = editor.Project.Cameras[i];
            if (camera.Compiled == null)
                continue;
            if (Ui.CameraChip(camera, i, false, usable++ == 0,
                "Adds this camera to the end. If it's already used, the new shot carries on from where it stopped, or starts over if it had finished.",
                FontAwesomeIcon.Plus))
                add = camera;
        }
        ImGui.EndDisabled();

        if (usable == 0)
            Ui.Note("No cameras yet. Drop some points in the Edit tab first.");
        else if (usable == 1)
            Ui.Note("Add another camera in the Edit tab to get more to cut between.");

        if (add != null)
        {
            selected = editor.Project.AddShot(add);
            editor.Changed();
        }
    }

    private void DrawList()
    {
        var shots = editor.Project.Shots;
        var start = 0f;

        // Applied after the loop so the list does not change while it is being drawn.
        Action? edit = null;
        using (Ui.Card("Shot list"))
        {
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 2) * Ui.Scale);
            for (var i = 0; i < shots.Count; i++)
            {
                var (index, shot) = (i, shots[i]);
                var (clicked, move, delete) = Ui.ListRow(i, shots.Count, $"{i + 1}", Ui.ColorOf(shot.Camera), shot.Camera.Name,
                    $"{start:F1} to {start + shot.Seconds:F1} s", shot == selected);
                if (clicked) edit = () => selected = shot == selected ? null : shot;
                if (move != 0) edit = () => editor.MoveShot(index, move);
                if (delete)
                    edit = () =>
                    {
                        editor.Project.Shots.RemoveAt(index);
                        editor.Changed();
                    };
                start += shot.Seconds;
            }
            ImGui.PopStyleVar();

            if (selected == null || !shots.Contains(selected))
                Ui.Note("Click a shot to change its camera or length.");
        }

        edit?.Invoke();
    }

    private void DrawSelected(Shot shot)
    {
        using var card = Ui.Card();
        var index = editor.Project.Shots.IndexOf(shot);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted($"Shot {index + 1}");
        ImGui.SameLine();
        Ui.AlignRight(Ui.ButtonWidth("Go to", true));
        if (Ui.Button("Go to", FontAwesomeIcon.Crosshairs, tip: "Jumps the timeline to this shot."))
        {
            editor.SetMode(PlayMode.Shots);
            editor.Playback.Time = editor.Project.ShotStart(index);
        }

        Ui.Field("Camera");
        if (ImGui.BeginCombo("##camera", shot.Camera.Name))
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
            Ui.Field("Start from", "Where on the camera's path this shot begins.");
            var startAt = MathF.Min(shot.StartAt, pathLength);
            if (ImGui.SliderFloat("##start", ref startAt, 0f, pathLength, "%.1f s along its path", ImGuiSliderFlags.AlwaysClamp))
            {
                shot.StartAt = startAt;
                editor.Changed();
            }

            var toEnd = shot.PlayToEnd;
            if (Ui.Toggle("Cut when the path finishes", ref toEnd,
                "Waits for every point, including hovering, and keeps up if you change the timing. Turn it off to cut sooner or later."))
            {
                shot.Seconds = seconds; // turning it off starts from the length it has now
                shot.PlayToEnd = toEnd;
                editor.Changed();
            }
        }

        if (pathLength > 0 && shot.PlayToEnd)
            return;

        Ui.Field("Show for", "How long this shot stays on screen before the next one.");
        if (ImGui.DragFloat("##seconds", ref seconds, 0.05f, Project.MinShotSeconds, Project.MaxShotSeconds, "%.1f s", ImGuiSliderFlags.AlwaysClamp))
        {
            shot.Seconds = seconds;
            editor.Changed();
        }
        if (pathLength > 0 && shot.Camera.Compiled is { Closed: false } && shot.StartAt + shot.Seconds > pathLength + 0.05f)
            Ui.Note($"The camera reaches the end of its path after {MathF.Max(pathLength - shot.StartAt, 0):F1} s, then stays still.");
    }
}
