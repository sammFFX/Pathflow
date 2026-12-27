using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using Pathflow.Core;

namespace Pathflow;

/// <summary>The "My paths" tab: save the current path, open a saved one, or share.</summary>
public sealed class SavedPathsPanel(PathEditor editor, PathStore store, IPluginLog log)
{
    private string message = string.Empty;
    private string newName = string.Empty;
    private string? selected;
    private string[] saved = [];
    private DateTime nextRefresh;

    public void Draw()
    {
        // Checked now and then, so files dropped into the folder show up by themselves.
        if (DateTime.UtcNow >= nextRefresh)
            Refresh();

        if (message.Length > 0)
            Ui.Banner(message, Ui.Accent, FontAwesomeIcon.InfoCircle);
        if (store.CanRestoreReplaced && Ui.Button("Undo: bring back my unsaved path", FontAwesomeIcon.Undo, width: -1,
            tip: "The path you had open before wasn't saved. This swaps back to it."))
            Try(store.RestoreReplaced, "Your unsaved path is back.");

        DrawCurrent();
        DrawSaved();
        DrawShare();
    }

    private void DrawCurrent()
    {
        using var card = Ui.Card("The path you're editing");
        if (!editor.Project.HasContent)
        {
            Ui.Note("Nothing yet. Make a path in the Edit tab, or open a saved one below.");
            return;
        }

        var name = store.Name;
        ImGui.SetNextItemWidth(Ui.Available);
        if (ImGui.InputTextWithHint("##name", "Type a name, e.g. Slow orbit", ref name, PathLibrary.MaxNameLength))
            store.Name = name;

        var wanted = store.Name.Trim();
        var isSameSave = store.SavedName.Length > 0 && string.Equals(wanted, store.SavedName, StringComparison.OrdinalIgnoreCase);
        var upToDate = isSameSave && !store.HasUnsavedEdits;
        var tip = wanted.Length == 0 ? "Type a name above first."
            : upToDate ? "Everything is saved."
            : isSameSave ? $"Updates your saved path \"{wanted}\"."
            : $"Adds \"{wanted}\" to your saved paths, with all its cameras and shots.";

        if (Ui.Button(upToDate ? "Saved" : isSameSave ? "Save changes" : "Save", upToDate ? FontAwesomeIcon.Check : FontAwesomeIcon.Save,
            ButtonKind.Primary, id: "save", tip: tip, enabled: wanted.Length > 0 && !upToDate))
        {
            if (!isSameSave && store.Library.Exists(wanted))
                ImGui.OpenPopup("overwrite");
            else
                Save(wanted);
        }
        DrawOverwritePopup(wanted);

        ImGui.SameLine();
        if (Ui.Button("Start a new path", FontAwesomeIcon.Plus, ButtonKind.Quiet, tip: "Clears the editor. Your saved paths aren't touched."))
            Try(store.New, "Started a new path. Go to the Edit tab to add points.");
    }

    private void DrawOverwritePopup(string wanted)
    {
        if (!ImGui.BeginPopup("overwrite"))
            return;

        ImGui.TextUnformatted($"You already have a path called \"{wanted}\".");
        if (Ui.Button("Replace it", kind: ButtonKind.Danger))
        {
            Save(wanted);
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (Ui.Button("Cancel"))
            ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    private void DrawSaved()
    {
        using var card = Ui.Card("Saved paths");
        if (saved.Length == 0)
        {
            Ui.Note("Paths you save will be listed here.");
            return;
        }

        var rows = Math.Clamp(saved.Length, 1, 7);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 2) * Ui.Scale);
        if (ImGui.BeginChild("saved", new Vector2(Ui.Available, rows * (Ui.RowHeight + (2 * Ui.Scale)))))
        {
            ImGui.PushStyleVar(ImGuiStyleVar.SelectableTextAlign, new Vector2(0, 0.5f));
            foreach (var name in saved)
            {
                if (ImGui.Selectable($"  {name}", name == selected, ImGuiSelectableFlags.None, new Vector2(0, Ui.RowHeight)))
                    selected = name;
            }
            ImGui.PopStyleVar();
        }
        ImGui.EndChild();
        ImGui.PopStyleVar();

        if (selected is not { } path)
        {
            Ui.Note("Click a path to open, rename or delete it.");
            return;
        }

        var character = store.CharacterLabel;
        ImGui.TextUnformatted($"Open \"{path}\"");
        if (Ui.Button($"Around {character}", FontAwesomeIcon.User, ButtonKind.Primary, -1, "around",
            "Use this to reuse a shot anywhere. The path moves and turns so it frames the character the same way."))
            Try(() => store.LoadSaved(path, atCharacter: true), $"Opened \"{path}\" around {character}.");
        if (Ui.Button("In its original spot", FontAwesomeIcon.MapMarkerAlt, width: -1,
            tip: "Use this to carry on with a shot in the same place you made it."))
            Try(() => store.LoadSaved(path, atCharacter: false), $"Opened \"{path}\" in its original spot.");

        if (Ui.Button("Rename", FontAwesomeIcon.Pen, ButtonKind.Quiet))
        {
            newName = path;
            ImGui.OpenPopup("rename");
        }
        ImGui.SameLine();
        if (Ui.Button("Delete", FontAwesomeIcon.TrashAlt, ButtonKind.Quiet))
            ImGui.OpenPopup("delete");

        if (ImGui.BeginPopup("rename"))
        {
            ImGui.SetNextItemWidth(220 * Ui.Scale);
            ImGui.InputText("##rename", ref newName, PathLibrary.MaxNameLength);
            ImGui.SameLine();
            if (Ui.Button("Rename", kind: ButtonKind.Primary))
            {
                var wanted = newName.Trim();
                Try(() =>
                {
                    store.Rename(path, wanted);
                    selected = wanted;
                }, $"Renamed to \"{wanted}\".");
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }

        if (ImGui.BeginPopup("delete"))
        {
            ImGui.TextUnformatted($"Delete \"{path}\" for good?");
            if (Ui.Button("Delete it", FontAwesomeIcon.TrashAlt, ButtonKind.Danger))
            {
                Try(() => store.Delete(path), $"Deleted \"{path}\".");
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (Ui.Button("Cancel"))
                ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
    }

    private void DrawShare()
    {
        using var card = Ui.Card("Share with friends");
        if (Ui.Button("Copy my path", FontAwesomeIcon.Copy, tip: "Copies the path you're editing as text, ready to paste into a message.",
                enabled: editor.Project.HasContent)
            && store.ToJson() is { } json)
        {
            ImGui.SetClipboardText(json);
            message = "Copied. Paste it into a message to your friend.";
        }

        Ui.Flow(Ui.ButtonWidth("Open a copied path", true));
        if (Ui.Button("Open a copied path", FontAwesomeIcon.Paste, tip: "Copy the text a friend sent you, then click this to open their path."))
            Try(() => store.LoadJson(ImGui.GetClipboardText() ?? string.Empty, atCharacter: false),
                "Opened the copied path. If you can't see it, use \"Move to character\" in the Edit tab.");

        Ui.Flow(Ui.ButtonWidth("Show files", true));
        if (Ui.Button("Show files", FontAwesomeIcon.Folder, ButtonKind.Quiet,
            tip: "Opens the folder with your saved paths. You can send these files, or drop a friend's in to add it to your list."))
            Try(() =>
            {
                Directory.CreateDirectory(store.Library.Folder);
                Util.OpenLink(store.Library.Folder);
            }, string.Empty);
    }

    private void Save(string name) => Try(() =>
    {
        store.Save(name);
        selected = name;
    }, $"Saved \"{name}\".");

    private void Try(Action action, string success)
    {
        try
        {
            action();
            message = success;
        }
        catch (PathDataException exception)
        {
            message = exception.Message;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log.Error(exception, "A saved path file could not be used");
            message = "Windows wouldn't let Pathflow use that file. See /xllog for details.";
        }

        Refresh();
    }

    private void Refresh()
    {
        nextRefresh = DateTime.UtcNow.AddSeconds(3);
        try
        {
            saved = [.. store.Library.List()];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log.Error(exception, "Could not list saved paths");
            saved = [];
        }

        // Matched loosely because a rename may only change upper and lower case.
        selected = saved.FirstOrDefault(name => string.Equals(name, selected, StringComparison.OrdinalIgnoreCase));
    }
}
