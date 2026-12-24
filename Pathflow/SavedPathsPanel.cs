using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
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
            ImGui.TextWrapped(message);
        if (store.CanRestoreReplaced)
        {
            if (ImGui.Button("Undo: bring back my unsaved path"))
                Try(store.RestoreReplaced, "Your unsaved path is back.");
            Ui.Tip("The path you had open before wasn't saved. This swaps back to it.");
        }

        DrawCurrent();
        ImGui.Spacing();
        DrawSaved();
        ImGui.Spacing();
        DrawShare();
    }

    private void DrawCurrent()
    {
        Heading("The path you're editing");
        if (!editor.Project.HasPoints)
        {
            ImGui.TextWrapped("Nothing yet. Make a path in the Edit tab, or open a saved one below.");
            return;
        }

        var name = store.Name;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##name", "Type a name, e.g. Slow orbit", ref name, PathLibrary.MaxNameLength))
            store.Name = name;

        var wanted = store.Name.Trim();
        var isSameSave = store.SavedName.Length > 0 && string.Equals(wanted, store.SavedName, StringComparison.OrdinalIgnoreCase);
        var upToDate = isSameSave && !store.HasUnsavedEdits;

        ImGui.BeginDisabled(wanted.Length == 0 || upToDate);
        if (ImGui.Button(upToDate ? "Saved###save" : isSameSave ? "Save changes###save" : "Save###save"))
        {
            if (!isSameSave && store.Library.Exists(wanted))
                ImGui.OpenPopup("overwrite");
            else
                Save(wanted);
        }
        ImGui.EndDisabled();
        Ui.Tip(wanted.Length == 0 ? "Type a name above first."
            : upToDate ? "Everything is saved."
            : isSameSave ? $"Updates your saved path \"{wanted}\"."
            : $"Adds \"{wanted}\" to your saved paths, with all its cameras and shots.");
        DrawOverwritePopup(wanted);

        ImGui.SameLine();
        if (ImGui.Button("Start a new path"))
            Try(store.New, "Started a new path. Go to the Edit tab to add points.");
        Ui.Tip("Clears the editor. Your saved paths aren't touched.");
    }

    private void DrawOverwritePopup(string wanted)
    {
        if (!ImGui.BeginPopup("overwrite"))
            return;

        ImGui.TextUnformatted($"You already have a path called \"{wanted}\".");
        if (ImGui.Button("Replace it"))
        {
            Save(wanted);
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel"))
            ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    private void DrawSaved()
    {
        Heading("Saved paths");
        if (saved.Length == 0)
        {
            ImGui.TextWrapped("Paths you save will be listed here.");
            return;
        }

        var rows = Math.Clamp(saved.Length, 2, 8);
        if (ImGui.BeginChild("saved", new Vector2(-1, (rows * ImGui.GetTextLineHeightWithSpacing()) + 12), true))
        {
            foreach (var name in saved)
            {
                if (ImGui.Selectable(name, name == selected))
                    selected = name;
            }
        }
        ImGui.EndChild();

        if (selected is not { } path)
        {
            ImGui.TextDisabled("Click a path to open, rename or delete it.");
            return;
        }

        var character = store.CharacterLabel;
        ImGui.TextWrapped($"Open \"{path}\":");
        if (ImGui.Button($"Around {character}###around", new Vector2(-1, 0)))
            Try(() => store.LoadSaved(path, atCharacter: true), $"Opened \"{path}\" around {character}.");
        Ui.Tip("Use this to reuse a shot anywhere. The path moves and turns so it frames the character the same way.");

        if (ImGui.Button("In its original spot", new Vector2(-1, 0)))
            Try(() => store.LoadSaved(path, atCharacter: false), $"Opened \"{path}\" in its original spot.");
        Ui.Tip("Use this to carry on with a shot in the same place you made it.");

        if (ImGui.SmallButton("Rename"))
        {
            newName = path;
            ImGui.OpenPopup("rename");
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Delete"))
            ImGui.OpenPopup("delete");

        if (ImGui.BeginPopup("rename"))
        {
            ImGui.SetNextItemWidth(220);
            ImGui.InputText("##rename", ref newName, PathLibrary.MaxNameLength);
            ImGui.SameLine();
            if (ImGui.Button("Rename"))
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
            if (ImGui.Button("Delete it"))
            {
                Try(() => store.Delete(path), $"Deleted \"{path}\".");
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
                ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
    }

    private void DrawShare()
    {
        Heading("Share with friends");

        ImGui.BeginDisabled(!editor.Project.HasPoints);
        if (ImGui.Button("Copy my path") && store.ToJson() is { } json)
        {
            ImGui.SetClipboardText(json);
            message = "Copied. Paste it into a message to your friend.";
        }
        ImGui.EndDisabled();
        Ui.Tip("Copies the path you're editing as text, ready to paste into a message.");

        ImGui.SameLine();
        if (ImGui.Button("Open a copied path"))
            Try(() => store.LoadJson(ImGui.GetClipboardText() ?? string.Empty, atCharacter: false),
                "Opened the copied path. If you can't see it, use \"Move everything to character\" in the Edit tab.");
        Ui.Tip("Copy the text a friend sent you, then click this to open their path.");

        ImGui.SameLine();
        if (ImGui.Button("Show files"))
            Try(() =>
            {
                Directory.CreateDirectory(store.Library.Folder);
                Util.OpenLink(store.Library.Folder);
            }, string.Empty);
        Ui.Tip("Opens the folder with your saved paths. You can send these files, or drop a friend's in to add it to your list.");
    }

    private static void Heading(string text)
    {
        ImGui.TextUnformatted(text);
        ImGui.Separator();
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
