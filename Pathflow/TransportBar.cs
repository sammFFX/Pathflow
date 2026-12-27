using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Pathflow.Core;

namespace Pathflow;

/// <summary>The timeline and playback buttons that stay at the bottom of the Edit and Shots tabs.</summary>
public sealed class TransportBar(PathEditor editor)
{
    public static float Height => 104 * Ui.Scale;

    public void Draw(PlayMode mode)
    {
        var playback = editor.PlaybackFor(mode);
        var duration = editor.DurationOf(mode);

        using (Ui.Card())
        {
            ImGui.PushID((int)mode);
            ImGui.BeginDisabled(duration <= 0);
            DrawTimeline(mode, playback, duration);
            ImGui.EndDisabled();
            DrawButtons(mode, playback, duration);
            ImGui.PopID();
        }
    }

    private void DrawTimeline(PlayMode mode, Playback playback, float duration)
    {
        var s = Ui.Scale;
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(Ui.Available, 30 * s);
        ImGui.InvisibleButton("timeline", size);
        var hovered = ImGui.IsItemHovered();
        if (ImGui.IsItemActive() && duration > 0)
        {
            editor.SetMode(mode);
            playback.Time = Math.Clamp((ImGui.GetIO().MousePos.X - start.X) / size.X, 0f, 1f) * duration;
        }

        var draw = ImGui.GetWindowDrawList();
        var length = MathF.Max(duration, 0.001f);
        float X(float time) => start.X + (Math.Clamp(time / length, 0f, 1f) * size.X);

        if (mode == PlayMode.Shots)
            DrawShots(draw, start, size, X);
        else
            DrawPath(draw, start, size, X, playback.Time);

        if (duration > 0)
        {
            var x = X(playback.Time);
            draw.AddLine(new Vector2(x, start.Y - (2 * s)), new Vector2(x, start.Y + size.Y + (2 * s)), Ui.Color(Ui.Text), 2 * s);
            draw.AddCircleFilled(new Vector2(x, start.Y - (1 * s)), (hovered ? 5.5f : 4.5f) * s, Ui.Color(Ui.Text));
        }
    }

    private void DrawPath(ImDrawListPtr draw, Vector2 start, Vector2 size, Func<float, float> x, float time)
    {
        var s = Ui.Scale;
        var color = Ui.ColorOf(editor.Camera);
        var middle = start.Y + (size.Y / 2);
        var half = 4 * s;
        draw.AddRectFilled(new Vector2(start.X, middle - half), new Vector2(start.X + size.X, middle + half), Ui.Color(Ui.Control), half);
        if (editor.Compiled is not { Duration: > 0 } path)
            return;

        if (x(time) - start.X > half)
            draw.AddRectFilled(new Vector2(start.X, middle - half), new Vector2(x(time), middle + half), Ui.Color(color with { W = 0.55f }), half);

        if (path is not CompiledPath points)
            return;

        for (var i = 0; i < editor.Path.Points.Count; i++)
        {
            var arrive = points.TimeAt(i);
            var hover = editor.Path.Points[i].HoverSeconds;
            if (hover > 0)
                draw.AddRectFilled(new Vector2(x(arrive), middle - half), new Vector2(x(arrive + hover), middle + half), Ui.Color(Ui.Warning with { W = 0.75f }), half);
            var center = new Vector2(Math.Clamp(x(arrive), start.X + (6 * s), start.X + size.X - (6 * s)), middle);
            draw.AddCircleFilled(center, 7 * s, Ui.Color(Ui.Surface));
            draw.AddCircleFilled(center, 5 * s, Ui.Color(i == editor.Selected ? Ui.Text : color));
        }
    }

    private void DrawShots(ImDrawListPtr draw, Vector2 start, Vector2 size, Func<float, float> x)
    {
        var s = Ui.Scale;
        var time = 0f;
        for (var i = 0; i < editor.Project.Shots.Count; i++)
        {
            var shot = editor.Project.Shots[i];
            var min = new Vector2(x(time) + (1 * s), start.Y);
            var max = new Vector2(MathF.Max(x(time + shot.Seconds) - (1 * s), min.X + 1), start.Y + size.Y);
            var color = Ui.ColorOf(shot.Camera);
            draw.AddRectFilled(min, max, Ui.Color(color with { W = 0.32f }), 5 * s);
            draw.AddRectFilled(min, new Vector2(max.X, min.Y + (3 * s)), Ui.Color(color), 2 * s);

            draw.PushClipRect(min, max, true);
            var label = $"{i + 1}  {shot.Camera.Name}";
            draw.AddText(new Vector2(min.X + (7 * s), start.Y + ((size.Y - ImGui.GetTextLineHeight()) / 2) + (1 * s)), Ui.Color(Ui.Text), label);
            draw.PopClipRect();
            time += shot.Seconds;
        }
    }

    private void DrawButtons(PlayMode mode, Playback playback, float duration)
    {
        var s = Ui.Scale;
        var ready = duration > 0;
        ImGui.SetCursorScreenPos(ImGui.GetCursorScreenPos() + new Vector2(0, 2 * s));

        if (Ui.Button(playback.Playing ? "Pause" : "Play", playback.Playing ? FontAwesomeIcon.Pause : FontAwesomeIcon.Play, ButtonKind.Primary,
            88 * s, "play", enabled: ready))
        {
            if (playback.Playing) playback.Pause(); else editor.PlayAsUser(mode);
        }

        ImGui.SameLine();
        if (Ui.IconButton(FontAwesomeIcon.Stop, "stop", "Stop, and go back to your own camera", ready))
            editor.Stop();
        ImGui.SameLine();
        if (Ui.IconButton(FontAwesomeIcon.Redo, "loop", playback.Loop ? "Repeating. Click to play once." : "Playing once. Click to repeat.", on: playback.Loop))
            playback.Loop = !playback.Loop;

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted($"{playback.Time:F1}");
        ImGui.SameLine(0, 4 * s);
        ImGui.TextColored(Ui.Muted, $"/ {duration:F1} s");

        const string label = "Look through";
        var riding = editor.Riding && editor.Mode == mode;
        ImGui.SameLine();
        Ui.AlignRight(ImGui.CalcTextSize(label).X + (44 * s));
        if (Ui.Toggle(label, ref riding, "On: you see what the path camera sees. Off: you keep your own camera and watch from outside.", 0, ready))
        {
            editor.SetMode(mode);
            editor.Riding = riding;
        }
    }
}
