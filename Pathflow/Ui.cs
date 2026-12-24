using System.Numerics;
using Dalamud.Bindings.ImGui;
using Pathflow.Core;

namespace Pathflow;

/// <summary>Bits of interface shared between tabs.</summary>
public static class Ui
{
    private static readonly Vector4[] CameraColors =
    [
        new(0.35f, 0.80f, 1.00f, 1), new(1.00f, 0.62f, 0.25f, 1), new(0.55f, 0.90f, 0.45f, 1), new(0.95f, 0.50f, 0.80f, 1),
        new(0.98f, 0.88f, 0.35f, 1), new(0.68f, 0.58f, 1.00f, 1), new(0.35f, 0.90f, 0.78f, 1), new(1.00f, 0.55f, 0.52f, 1),
    ];

    public static Vector4 ColorOf(PathCamera camera) => CameraColors[camera.Color % CameraColors.Length];

    public static uint Pack(Vector4 c)
        => (uint)(c.X * 255) | ((uint)(c.Y * 255) << 8) | ((uint)(c.Z * 255) << 16) | ((uint)(c.W * 255) << 24);

    public static void Tip(string text)
    {
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(text);
    }

    /// <summary>A small square in the camera's colour, matching its path in the world.</summary>
    public static void ColorSquare(PathCamera camera)
    {
        var size = ImGui.GetTextLineHeight();
        ImGui.ColorButton($"##color{camera.Color}", ColorOf(camera), ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoDragDrop,
            new Vector2(size, size));
    }

    /// <summary>Play, stop, loop, the time slider and the look-through box.</summary>
    public static void PlaybackControls(PathEditor editor, PlayMode mode, bool overridden)
    {
        var playback = editor.PlaybackFor(mode);
        var duration = editor.DurationOf(mode);
        var active = editor.Mode == mode;

        ImGui.BeginDisabled(duration <= 0);
        if (ImGui.Button(playback.Playing ? "Pause###play" : "Play###play", new Vector2(70, 0)))
        {
            if (playback.Playing) playback.Pause(); else editor.Play(mode);
        }

        ImGui.SameLine();
        if (ImGui.Button("Stop", new Vector2(70, 0)))
            editor.Stop();
        ImGui.EndDisabled();

        ImGui.SameLine();
        var loop = playback.Loop;
        if (ImGui.Checkbox("Loop", ref loop))
            playback.Loop = loop;

        ImGui.BeginDisabled(duration <= 0);
        var time = playback.Time;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.SliderFloat("##time", ref time, 0f, System.MathF.Max(duration, 0.01f), "%.2f s", ImGuiSliderFlags.AlwaysClamp))
        {
            editor.SetMode(mode);
            playback.Time = time;
        }

        var riding = editor.Riding && active;
        if (ImGui.Checkbox(mode == PlayMode.Shots ? "Look through the shots" : "Look through path camera", ref riding))
        {
            editor.SetMode(mode);
            editor.Riding = riding;
        }
        ImGui.EndDisabled();

        if (overridden)
            ImGui.TextWrapped("Another plugin is moving the camera. In Brio, select the default camera and stop any cutscene.");
    }
}
