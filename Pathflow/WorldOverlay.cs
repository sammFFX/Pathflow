using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Bindings.ImGuizmo;
using Pathflow.Core;

namespace Pathflow;

/// <summary>Draws the path over the game and lets the user drag points and handles.</summary>
public sealed class WorldOverlay(PathEditor editor)
{
    private const float PointRadius = 7f;
    private const float HandleRadius = 5f;
    private const float OtherRadius = 4.5f;
    private const float GrabDistance = 12f;
    private const int GizmoId = 0x50464C57; // keeps our gizmo separate from other plugins'

    private static readonly uint PointColor = Color(1f, 1f, 1f);
    private static readonly uint SelectedColor = Color(1f, 0.75f, 0.2f);
    private static readonly uint HandleColor = Color(0.6f, 1f, 0.6f);
    private static readonly uint CameraColor = Color(1f, 0.35f, 0.35f);
    private static readonly uint OutlineColor = Color(0f, 0f, 0f);

    // The overlay covers the screen, so it only takes the mouse while over something it can use.
    private bool wantsMouse;

    public void Draw()
    {
        var viewport = ImGui.GetMainViewport();
        if (!editor.Project.HasContent || CameraDriver.ReadProjector(viewport.Pos, viewport.Size) is not { } projector)
        {
            wantsMouse = false;
            return;
        }

        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoFocusOnAppearing
            | ImGuiWindowFlags.NoBringToFrontOnFocus;
        if (!wantsMouse)
            flags |= ImGuiWindowFlags.NoInputs;

        ImGui.SetNextWindowPos(viewport.Pos);
        ImGui.SetNextWindowSize(viewport.Size);
        if (ImGui.Begin("##PathflowOverlay", flags))
        {
            var draw = ImGui.GetWindowDrawList();
            foreach (var camera in editor.Project.Cameras)
                DrawPath(draw, projector, camera, camera == editor.Camera);
            if (editor.Live() is { } live && editor.Duration > 0)
                Frustum(draw, projector, live.Pose, 0.4f, CameraColor, 2f);
            var gizmoHasMouse = DrawGizmo(viewport.Pos, viewport.Size, projector);
            wantsMouse = DrawPoints(draw, projector, gizmoHasMouse) || gizmoHasMouse;
        }
        ImGui.End();
    }

    private void DrawPath(ImDrawListPtr draw, ScreenProjector projector, PathCamera camera, bool editing)
    {
        if (camera.Compiled is not { } path)
            return;

        // Other cameras are fainter, so it is clear which one is being edited.
        var color = Ui.Pack(Ui.ColorOf(camera) with { W = editing ? 1f : 0.45f });
        var outline = path.Outline().ToArray();
        for (var i = 1; i < outline.Length; i++)
            Line(draw, projector, outline[i - 1], outline[i], color, editing ? 2.5f : 1.5f);

        if (!editing)
            return;

        if (camera.Path is { Kind: PathKind.Orbit, Orbit: { } orbit })
        {
            // Where it starts, and the spot it looks at.
            var start = orbit.At(0);
            Frustum(draw, projector, start, 0.25f, PointColor, 1f);
            Line(draw, projector, orbit.LookAt, start.Position, HandleColor, 1.5f);
            if (projector.TryProject(orbit.LookAt, out var centre))
            {
                draw.AddCircleFilled(centre, HandleRadius + 1.5f, OutlineColor);
                draw.AddCircleFilled(centre, HandleRadius, HandleColor);
            }
            return;
        }

        foreach (var point in camera.Path.Points)
            Frustum(draw, projector, new(point.Position, point.Rotation, point.Fov), 0.25f, PointColor, 1f);

        if (editor.SelectedPoint != null)
        {
            Line(draw, projector, editor.PartPosition(editor.Selected, PointPart.HandleIn),
                editor.PartPosition(editor.Selected, PointPart.Point), HandleColor, 1.5f);
            Line(draw, projector, editor.PartPosition(editor.Selected, PointPart.Point),
                editor.PartPosition(editor.Selected, PointPart.HandleOut), HandleColor, 1.5f);
        }
    }

    /// <summary>Draws the clickable dots. Returns whether the mouse is over one.</summary>
    private bool DrawPoints(ImDrawListPtr draw, ScreenProjector projector, bool gizmoHasMouse)
    {
        var mouse = ImGui.GetIO().MousePos;
        var mouseIsFree = !gizmoHasMouse && (!ImGui.GetIO().WantCaptureMouse || ImGui.IsWindowHovered());
        (PathCamera Camera, int Index, PointPart Part)? hovered = null;
        var nearest = GrabDistance;

        void Dot(PathCamera camera, int index, PointPart part, Vector3 position, float radius, uint color)
        {
            if (!projector.TryProject(position, out var screen))
                return;

            var distance = Vector2.Distance(mouse, screen);
            if (mouseIsFree && distance < nearest)
            {
                nearest = distance;
                hovered = (camera, index, part);
            }

            draw.AddCircleFilled(screen, radius + 1.5f, OutlineColor);
            draw.AddCircleFilled(screen, radius, color);
            if (part == PointPart.Point && camera == editor.Camera)
                draw.AddText(screen + new Vector2(radius + 4, -radius - 8), PointColor, (index + 1).ToString());
        }

        // The camera being edited goes last, so its dots are on top.
        foreach (var camera in editor.Project.Cameras.Where(c => c != editor.Camera && c.Path.Kind == PathKind.Points))
        for (var i = 0; i < camera.Path.Points.Count; i++)
            Dot(camera, i, PointPart.Point, camera.Path.Points[i].Position, OtherRadius, Ui.Pack(Ui.ColorOf(camera)));

        for (var i = 0; editor.Path.Kind == PathKind.Points && i < editor.Path.Points.Count; i++)
            Dot(editor.Camera, i, PointPart.Point, editor.Path.Points[i].Position, PointRadius, i == editor.Selected ? SelectedColor : PointColor);

        if (editor.SelectedPoint != null)
        {
            var (handleIn, handleOut) = editor.Path.GetHandles(editor.Selected);
            if (handleIn != Vector3.Zero) Dot(editor.Camera, editor.Selected, PointPart.HandleIn, editor.PartPosition(editor.Selected, PointPart.HandleIn), HandleRadius, HandleColor);
            if (handleOut != Vector3.Zero) Dot(editor.Camera, editor.Selected, PointPart.HandleOut, editor.PartPosition(editor.Selected, PointPart.HandleOut), HandleRadius, HandleColor);
        }

        if (hovered is { } target && ImGui.IsWindowHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            if (target.Camera != editor.Camera)
                editor.SelectCamera(target.Camera);
            editor.Select(target.Index, target.Part);
        }

        return hovered != null;
    }

    /// <summary>Draws the move or rotate gizmo on the selection. Returns whether it is using the mouse.</summary>
    private bool DrawGizmo(Vector2 origin, Vector2 size, ScreenProjector projector)
    {
        if (editor.SelectedPoint is not { } point)
            return false;

        var part = editor.SelectedPart;
        var position = editor.PartPosition(editor.Selected, part);
        if (!projector.TryProject(position, out _))
            return false;

        var rotate = editor.RotateGizmo && part == PointPart.Point;
        var view = projector.View;
        var projection = projector.Projection;
        var transform = Matrix4x4.CreateFromQuaternion(rotate ? point.Rotation : Quaternion.Identity);
        transform.Translation = position;

        ImGuizmo.BeginFrame();
        ImGuizmo.SetID(GizmoId);
        try
        {
            ImGuizmo.SetDrawlist();
            ImGuizmo.SetRect(origin.X, origin.Y, size.X, size.Y);
            ImGuizmo.SetOrthographic(false);
            ImGuizmo.Enable(true);

            var changed = ImGuizmo.Manipulate(ref view, ref projection,
                rotate ? ImGuizmoOperation.Rotate : ImGuizmoOperation.Translate,
                rotate ? ImGuizmoMode.Local : ImGuizmoMode.World, ref transform);

            if (changed && float.IsFinite(transform.GetDeterminant()))
            {
                if (rotate)
                {
                    point.Rotation = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(transform));
                    editor.Changed();
                }
                else
                {
                    editor.MovePart(editor.Selected, part, transform.Translation);
                }
            }

            return ImGuizmo.IsUsing() || ImGuizmo.IsOver();
        }
        finally
        {
            ImGuizmo.SetID(0);
        }
    }

    private static void Frustum(ImDrawListPtr draw, ScreenProjector projector, CameraPose pose, float length, uint color, float thickness)
    {
        var halfHeight = MathF.Min(MathF.Tan(pose.Fov / 2f), 1.5f) * length;
        var halfWidth = halfHeight * 16f / 9f;
        Vector3 Corner(float x, float y)
            => pose.Position + Vector3.Transform(new Vector3(x * halfWidth, y * halfHeight, -length), pose.Rotation);

        ReadOnlySpan<Vector3> corners = [Corner(-1, -1), Corner(1, -1), Corner(1, 1), Corner(-1, 1)];
        for (var i = 0; i < corners.Length; i++)
        {
            Line(draw, projector, pose.Position, corners[i], color, thickness);
            Line(draw, projector, corners[i], corners[(i + 1) % corners.Length], color, thickness);
        }

        // A tick on the top edge shows which way up the camera is.
        Line(draw, projector, Corner(-0.3f, 1f), Corner(0, 1.4f), color, thickness);
        Line(draw, projector, Corner(0, 1.4f), Corner(0.3f, 1f), color, thickness);
    }

    private static void Line(ImDrawListPtr draw, ScreenProjector projector, Vector3 from, Vector3 to, uint color, float thickness)
    {
        if (projector.TryProjectLine(from, to, out var a, out var b))
            draw.AddLine(a, b, color, thickness);
    }

    private static uint Color(float r, float g, float b)
        => (uint)(r * 255) | ((uint)(g * 255) << 8) | ((uint)(b * 255) << 16) | 0xFF000000;
}
