using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Pathflow.Core;

namespace Pathflow;

public enum ButtonKind { Normal, Primary, Quiet, Danger }

/// <summary>The look of the plugin: its colours, and the controls every tab is built from.</summary>
public static class Ui
{
    public static readonly Vector4 Background = Rgb(0x15181E);
    public static readonly Vector4 Surface = Rgb(0x1E222A);
    public static readonly Vector4 Control = Rgb(0x2A2F3A);
    public static readonly Vector4 ControlHover = Rgb(0x363D4B);
    public static readonly Vector4 Text = Rgb(0xE9ECF1);
    public static readonly Vector4 Muted = Rgb(0x98A1B2);
    public static readonly Vector4 Accent = Rgb(0x5CC8F5);
    public static readonly Vector4 AccentHover = Rgb(0x86D8FA);
    public static readonly Vector4 OnAccent = Rgb(0x0C1A22);
    public static readonly Vector4 Danger = Rgb(0xF0716A);
    public static readonly Vector4 Warning = Rgb(0xF2BE5C);

    private static readonly Vector4[] CameraColors =
    [
        new(0.35f, 0.80f, 1.00f, 1), new(1.00f, 0.62f, 0.25f, 1), new(0.55f, 0.90f, 0.45f, 1), new(0.95f, 0.50f, 0.80f, 1),
        new(0.98f, 0.88f, 0.35f, 1), new(0.68f, 0.58f, 1.00f, 1), new(0.35f, 0.90f, 0.78f, 1), new(1.00f, 0.55f, 0.52f, 1),
    ];

    private static Func<IDisposable?> pushIconFont = () => null;
    private static float cardLeft;
    private static float? cardRight;

    /// <summary>Gives the interface the font its icons come from. Call once at startup.</summary>
    public static void Initialize(Func<IDisposable?> pushIcons) => pushIconFont = pushIcons;

    /// <summary>Everything is sized from the font, so it follows the user's Dalamud scale.</summary>
    public static float Scale => ImGui.GetFontSize() / 16f;
    public static float RowHeight => 30f * Scale;

    /// <summary>Space left on this line, inside the current card if there is one.</summary>
    public static float Available => cardRight is { } right ? right - ImGui.GetCursorScreenPos().X : ImGui.GetContentRegionAvail().X;

    public static Vector4 ColorOf(PathCamera camera) => CameraColors[camera.Color % CameraColors.Length];

    public static uint Pack(Vector4 c)
        => (uint)(c.X * 255) | ((uint)(c.Y * 255) << 8) | ((uint)(c.Z * 255) << 16) | ((uint)(c.W * 255) << 24);

    // ---- Theme ----

    public static IDisposable Theme()
    {
        var s = Scale;
        (ImGuiCol, Vector4)[] colors =
        [
            (ImGuiCol.WindowBg, Background), (ImGuiCol.ChildBg, default), (ImGuiCol.PopupBg, Surface), (ImGuiCol.Border, Control),
            (ImGuiCol.TitleBg, Background), (ImGuiCol.TitleBgActive, Background), (ImGuiCol.TitleBgCollapsed, Background),
            (ImGuiCol.Text, Text), (ImGuiCol.TextDisabled, Muted), (ImGuiCol.FrameBg, Control), (ImGuiCol.FrameBgHovered, ControlHover),
            (ImGuiCol.FrameBgActive, ControlHover), (ImGuiCol.SliderGrab, Accent), (ImGuiCol.SliderGrabActive, AccentHover),
            (ImGuiCol.Button, Control), (ImGuiCol.ButtonHovered, ControlHover), (ImGuiCol.ButtonActive, ControlHover),
            (ImGuiCol.Header, Control), (ImGuiCol.HeaderHovered, ControlHover), (ImGuiCol.HeaderActive, ControlHover),
            (ImGuiCol.ScrollbarBg, default), (ImGuiCol.ScrollbarGrab, Control), (ImGuiCol.ScrollbarGrabHovered, ControlHover),
            (ImGuiCol.ScrollbarGrabActive, ControlHover), (ImGuiCol.ResizeGrip, Control), (ImGuiCol.ResizeGripHovered, ControlHover),
            (ImGuiCol.ResizeGripActive, Accent), (ImGuiCol.TextSelectedBg, Accent with { W = 0.35f }),
        ];
        foreach (var (target, color) in colors)
            ImGui.PushStyleColor(target, color);

        (ImGuiStyleVar, float)[] sizes =
        [
            (ImGuiStyleVar.WindowRounding, 10 * s), (ImGuiStyleVar.ChildRounding, 8 * s), (ImGuiStyleVar.PopupRounding, 8 * s),
            (ImGuiStyleVar.FrameRounding, 6 * s), (ImGuiStyleVar.GrabRounding, 5 * s), (ImGuiStyleVar.ScrollbarRounding, 6 * s),
            (ImGuiStyleVar.ScrollbarSize, 10 * s), (ImGuiStyleVar.WindowBorderSize, 1), (ImGuiStyleVar.FrameBorderSize, 0),
            (ImGuiStyleVar.PopupBorderSize, 1), (ImGuiStyleVar.GrabMinSize, 12 * s),
        ];
        (ImGuiStyleVar, Vector2)[] spacings =
        [
            (ImGuiStyleVar.WindowPadding, new Vector2(12, 12) * s), (ImGuiStyleVar.FramePadding, new Vector2(8, 6) * s),
            (ImGuiStyleVar.ItemSpacing, new Vector2(8, 8) * s), (ImGuiStyleVar.ItemInnerSpacing, new Vector2(6, 4) * s),
        ];
        foreach (var (target, value) in sizes)
            ImGui.PushStyleVar(target, value);
        foreach (var (target, value) in spacings)
            ImGui.PushStyleVar(target, value);

        return new OnDispose(() =>
        {
            ImGui.PopStyleVar(sizes.Length + spacings.Length);
            ImGui.PopStyleColor(colors.Length);
        });
    }

    // ---- Layout ----

    /// <summary>A panel grouping related controls. Cards can't be nested.</summary>
    public static IDisposable Card(string? title = null)
    {
        var draw = ImGui.GetWindowDrawList();
        var padding = 12 * Scale;
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;

        // The background goes behind the contents, but its height isn't known until they have been drawn.
        draw.ChannelsSplit(2);
        draw.ChannelsSetCurrent(1);
        ImGui.SetCursorScreenPos(start + new Vector2(padding, padding));
        ImGui.BeginGroup();
        cardLeft = start.X + padding;
        cardRight = start.X + width - padding;
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - (padding * 2));
        if (title != null)
            ImGui.TextUnformatted(title);

        return new OnDispose(() =>
        {
            ImGui.PopTextWrapPos();
            ImGui.EndGroup();
            cardRight = null;
            var end = new Vector2(start.X + width, ImGui.GetItemRectMax().Y + padding);
            draw.ChannelsSetCurrent(0);
            draw.AddRectFilled(start, end, Color(Surface), 8 * Scale);
            draw.ChannelsMerge();
            ImGui.SetCursorScreenPos(start);
            ImGui.Dummy(end - start);
        });
    }

    /// <summary>Puts a label on the left and leaves the cursor ready for a control filling the rest of the line.</summary>
    public static void Field(string label, string? tip = null)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Muted, label);
        if (tip != null)
            Tip(tip);
        ImGui.SameLine();
        ImGui.SetCursorScreenPos(new Vector2(cardLeft + (112 * Scale), ImGui.GetCursorScreenPos().Y));
        ImGui.SetNextItemWidth(Available);
    }

    /// <summary>Moves along the line so that something this wide ends at the right-hand edge.</summary>
    public static void AlignRight(float width)
    {
        var position = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(position with { X = position.X + MathF.Max(Available - width, 0) });
    }

    /// <summary>Secondary text.</summary>
    public static void Note(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Muted);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    /// <summary>A message that needs noticing.</summary>
    public static void Banner(string text, Vector4 color, FontAwesomeIcon icon)
    {
        using (Card())
        {
            var position = ImGui.GetCursorScreenPos();
            Icon(icon, position + new Vector2(8 * Scale, ImGui.GetTextLineHeight() / 2), color);
            ImGui.SetCursorScreenPos(position + new Vector2(26 * Scale, 0));
            ImGui.TextWrapped(text);
        }
    }

    public static void Tip(string text)
    {
        if (!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            return;
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(280 * Scale);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    // ---- Controls ----

    public static float ButtonWidth(string label, bool icon = false)
        => ImGui.CalcTextSize(label).X + ((icon ? 44 : 24) * Scale);

    /// <summary>A button with a label and an optional icon. A width of 0 fits the label; -1 fills the line.</summary>
    public static bool Button(string label, FontAwesomeIcon icon = FontAwesomeIcon.None, ButtonKind kind = ButtonKind.Normal,
        float width = 0, string? id = null, string? tip = null, bool enabled = true, float height = 0)
    {
        var hasIcon = icon != FontAwesomeIcon.None;
        var size = new Vector2(width < 0 ? Available : width > 0 ? width : ButtonWidth(label, hasIcon), height > 0 ? height : RowHeight);

        ImGui.BeginDisabled(!enabled);
        var clicked = ImGui.InvisibleButton(id ?? label, size);
        var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();

        var (fill, text) = kind switch
        {
            ButtonKind.Primary => (hovered ? AccentHover : Accent, OnAccent),
            ButtonKind.Quiet => (hovered ? Control : default, hovered ? Text : Muted),
            ButtonKind.Danger => (hovered ? Danger with { W = 0.28f } : Danger with { W = 0.16f }, Danger),
            _ => (hovered ? ControlHover : Control, Text),
        };
        draw.AddRectFilled(min, max, Color(fill), 6 * Scale);

        var labelSize = ImGui.CalcTextSize(label);
        var iconSpace = hasIcon ? 22 * Scale : 0;
        var left = min.X + ((size.X - labelSize.X - iconSpace) / 2);
        if (hasIcon)
            Icon(icon, new Vector2(left + (7 * Scale), (min.Y + max.Y) / 2), text);
        draw.AddText(new Vector2(left + iconSpace, min.Y + ((size.Y - labelSize.Y) / 2)), Color(text), label);
        ImGui.EndDisabled();

        if (tip != null)
            Tip(tip);
        return clicked && enabled;
    }

    /// <summary>A small button with only an icon, so it always needs a tip saying what it does.</summary>
    public static bool IconButton(FontAwesomeIcon icon, string id, string tip, bool enabled = true, bool on = false, float size = 0)
    {
        var side = size > 0 ? size : RowHeight;
        ImGui.BeginDisabled(!enabled);
        var clicked = ImGui.InvisibleButton(id, new Vector2(side, side));
        var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var hovered = ImGui.IsItemHovered();
        if (hovered || on)
            ImGui.GetWindowDrawList().AddRectFilled(min, max, Color(on ? Accent with { W = hovered ? 0.30f : 0.20f } : ControlHover), 6 * Scale);
        Icon(icon, (min + max) / 2, on ? Accent : hovered ? Text : Muted);
        ImGui.EndDisabled();
        Tip(tip);
        return clicked && enabled;
    }

    /// <summary>An on/off switch with its label on the left. A width of 0 fits the label; -1 fills the line.</summary>
    public static bool Toggle(string label, ref bool value, string? tip = null, float width = -1, bool enabled = true)
    {
        var track = new Vector2(34, 18) * Scale;
        var labelSize = ImGui.CalcTextSize(label);
        var size = new Vector2(width < 0 ? Available : labelSize.X + track.X + (10 * Scale), RowHeight);

        ImGui.BeginDisabled(!enabled);
        var clicked = ImGui.InvisibleButton(label, size) && enabled;
        if (clicked)
            value = !value;

        var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var middle = (min.Y + max.Y) / 2;
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        draw.AddText(new Vector2(min.X, middle - (labelSize.Y / 2)), Color(Text), label);

        var trackMin = new Vector2(max.X - track.X, middle - (track.Y / 2));
        var fill = value ? hovered ? AccentHover : Accent : hovered ? ControlHover : Control;
        draw.AddRectFilled(trackMin, trackMin + track, Color(fill), track.Y / 2);
        var knob = trackMin.X + (value ? track.X - (track.Y / 2) : track.Y / 2);
        draw.AddCircleFilled(new Vector2(knob, middle), (track.Y / 2) - (3 * Scale), Color(value ? OnAccent : Muted));
        ImGui.EndDisabled();

        if (tip != null)
            Tip(tip);
        return clicked;
    }

    /// <summary>A row of choices where one is always picked. Returns the picked one. A width of -1 fills the line.</summary>
    public static int Segments(string id, int selected, float width, params (string Label, FontAwesomeIcon Icon)[] options)
    {
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(width < 0 ? Available : width, RowHeight + (4 * Scale));
        draw.AddRectFilled(start, start + size, Color(cardRight == null ? Surface : Background), 8 * Scale);

        var each = size.X / options.Length;
        ImGui.PushID(id);
        for (var i = 0; i < options.Length; i++)
        {
            var (label, icon) = options[i];
            var min = start + new Vector2(each * i, 0);
            ImGui.SetCursorScreenPos(min);
            if (ImGui.InvisibleButton(label, new Vector2(each, size.Y)))
                selected = i;

            var hovered = ImGui.IsItemHovered();
            var inset = new Vector2(3, 3) * Scale;
            if (i == selected)
                draw.AddRectFilled(min + inset, min + new Vector2(each, size.Y) - inset, Color(ControlHover), 6 * Scale);

            var color = i == selected ? Text : hovered ? Text : Muted;
            var labelSize = ImGui.CalcTextSize(label);
            var iconSpace = icon == FontAwesomeIcon.None ? 0 : 22 * Scale;
            var left = min.X + ((each - labelSize.X - iconSpace) / 2);
            var middle = min.Y + (size.Y / 2);
            if (iconSpace > 0)
                Icon(icon, new Vector2(left + (7 * Scale), middle), i == selected ? Accent : color);
            draw.AddText(new Vector2(left + iconSpace, middle - (labelSize.Y / 2)), Color(color), label);
        }
        ImGui.PopID();

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(size);
        return selected;
    }

    /// <summary>A camera's name and colour as a pill. Moves to a new line when it won't fit on this one.</summary>
    public static bool CameraChip(PathCamera camera, int index, bool selected, bool first, string? tip = null, FontAwesomeIcon icon = FontAwesomeIcon.None)
    {
        var label = camera.Name;
        var labelSize = ImGui.CalcTextSize(label);
        var size = new Vector2(labelSize.X + (38 * Scale), RowHeight);
        Flow(size.X, first);

        ImGui.PushID(index);
        var clicked = ImGui.InvisibleButton("chip", size);
        ImGui.PopID();
        var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var hovered = ImGui.IsItemHovered();
        var color = ColorOf(camera);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, max, Color(selected ? color with { W = 0.20f } : hovered ? ControlHover : Control), size.Y / 2);
        if (selected)
            draw.AddRect(min, max, Color(color), size.Y / 2, ImDrawFlags.None, 1.5f * Scale);

        var middle = (min.Y + max.Y) / 2;
        var mark = new Vector2(min.X + (15 * Scale), middle);
        if (icon == FontAwesomeIcon.None)
            draw.AddCircleFilled(mark, 5 * Scale, Color(color));
        else
            Icon(icon, mark, color);
        draw.AddText(new Vector2(min.X + (26 * Scale), middle - (labelSize.Y / 2)), Color(Text), label);
        if (tip != null)
            Tip(tip);
        return clicked;
    }

    /// <summary>Stays on the line if there is room for something this wide, otherwise starts a new one.</summary>
    public static void Flow(float width, bool first = false)
    {
        if (first)
            return;
        var right = cardRight ?? (ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X);
        if (ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + width <= right)
            ImGui.SameLine();
    }

    /// <summary>
    /// A clickable line in a list, with a coloured badge. Shows buttons for moving and deleting while the mouse is over
    /// it or it is selected.
    /// </summary>
    public static (bool Clicked, int Move, bool Delete) ListRow(int index, int count, string badge, Vector4 badgeColor, string title,
        string note, bool selected)
    {
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(Available, 34 * Scale);
        var draw = ImGui.GetWindowDrawList();
        ImGui.PushID(index);

        // The row's own click area stops where its buttons start, or it would take their clicks.
        var side = 26 * Scale;
        var buttons = (side * 3) + (6 * Scale);
        var clicked = ImGui.InvisibleButton("row", size with { X = size.X - buttons });
        // Still counts as hovered while the mouse is held, otherwise the buttons would vanish in the middle of a click.
        var hovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) && ImGui.IsMouseHoveringRect(start, start + size);
        if (selected || hovered)
            draw.AddRectFilled(start, start + size, Color(selected ? ControlHover : Control), 6 * Scale);

        var middle = start.Y + (size.Y / 2);
        var badgeSize = ImGui.CalcTextSize(badge);
        var center = new Vector2(start.X + (20 * Scale), middle);
        draw.AddCircleFilled(center, 11 * Scale, Color(selected ? badgeColor : badgeColor with { W = 0.22f }));
        draw.AddText(center - (badgeSize / 2), Color(selected ? OnAccent : badgeColor), badge);

        var titleSize = ImGui.CalcTextSize(title);
        draw.AddText(new Vector2(start.X + (42 * Scale), middle - (titleSize.Y / 2)), Color(Text), title);
        draw.AddText(new Vector2(start.X + (54 * Scale) + titleSize.X, middle - (titleSize.Y / 2)), Color(Muted), note);

        var (move, delete) = (0, false);
        if (selected || hovered)
        {
            ImGui.SetCursorScreenPos(new Vector2(start.X + size.X - buttons, middle - (side / 2)));
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
            if (IconButton(FontAwesomeIcon.ChevronUp, "up", "Move earlier", index > 0, size: side)) move = -1;
            ImGui.SameLine();
            if (IconButton(FontAwesomeIcon.ChevronDown, "down", "Move later", index < count - 1, size: side)) move = 1;
            ImGui.SameLine();
            delete = IconButton(FontAwesomeIcon.TrashAlt, "delete", "Delete", size: side);
            ImGui.PopStyleVar();
        }

        ImGui.PopID();
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(size);
        return (clicked, move, delete);
    }

    /// <summary>Draws an icon centred on a point.</summary>
    public static void Icon(FontAwesomeIcon icon, Vector2 center, Vector4 color)
    {
        using (pushIconFont())
        {
            var text = icon.ToIconString();
            var size = ImGui.CalcTextSize(text);
            ImGui.GetWindowDrawList().AddText(center - (size / 2), Color(color), text);
        }
    }

    /// <summary>Packs a colour, faded if the control being drawn is disabled.</summary>
    public static uint Color(Vector4 color) => ImGui.GetColorU32(color);

    private static Vector4 Rgb(uint hex) => new(((hex >> 16) & 255) / 255f, ((hex >> 8) & 255) / 255f, (hex & 255) / 255f, 1);

    private sealed class OnDispose(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}
