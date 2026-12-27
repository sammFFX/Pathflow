using System;
using System.IO;
using System.Numerics;
using Dalamud.Plugin.Services;
using Pathflow.Core;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace Pathflow;

/// <summary>Moves paths between the editor, saved files, the clipboard and the autosave. Framework thread only.</summary>
public sealed class PathStore
{
    private const int GPosePlayerIndex = 201;
    private static readonly TimeSpan AutosaveDelay = TimeSpan.FromSeconds(2);

    private readonly PathEditor editor;
    private readonly IClientState clientState;
    private readonly ITargetManager targets;
    private readonly IObjectTable objects;
    private readonly IPluginLog log;
    private readonly string autosaveFile;

    private Anchor? anchor;
    private uint territory;
    private PathDocument? replaced;
    private int autosavedRevision;
    private int seenRevision;
    private DateTime lastEdit;

    public PathStore(PathEditor editor, string configFolder, IClientState clientState, ITargetManager targets,
        IObjectTable objects, IPluginLog log)
    {
        this.editor = editor;
        this.clientState = clientState;
        this.targets = targets;
        this.objects = objects;
        this.log = log;
        Library = new PathLibrary(Path.Combine(configFolder, "Paths"));
        autosaveFile = Path.Combine(configFolder, "autosave.json");
        RestoreAutosave();
    }

    public PathLibrary Library { get; }

    /// <summary>Name of the path being edited. Empty if it has never been saved.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Name the path was last saved or loaded under.</summary>
    public string SavedName { get; private set; } = string.Empty;
    public bool HasUnsavedEdits { get; private set; }
    public bool CanRestoreReplaced => replaced != null;

    /// <summary>True if the path was made in another zone, so it is probably nowhere near here.</summary>
    public bool IsFromAnotherZone => territory != 0 && editor.Project.HasContent && territory != clientState.TerritoryType;

    /// <summary>Who a path would be placed around, in words for a button.</summary>
    public string CharacterLabel => targets.GPoseTarget == null ? "my character" : "my target";

    /// <summary>Adds a point, and remembers the character it was framed around.</summary>
    public void AddPoint(CameraPose pose)
    {
        anchor = CurrentAnchor() ?? anchor;
        territory = clientState.TerritoryType;
        editor.Add(pose);
    }

    /// <summary>Centres the camera's orbit on a character. A new orbit starts from <paramref name="pose"/>, if there is one.</summary>
    public void CentreOrbit(CameraPose? pose)
    {
        var character = CurrentAnchor() ?? throw new PathDataException("Couldn't find a character to orbit.");
        var orbit = editor.Path.Orbit is { } current ? current with { Centre = character.Position }
            : pose == null ? new Orbit { Centre = character.Position, StartAngle = character.Facing }
            : new Orbit { Centre = character.Position }.StartingFrom(pose);

        anchor = character;
        territory = clientState.TerritoryType;
        editor.SetOrbit(orbit);
    }

    public void Save(string name)
    {
        Library.Save(name, Current() with { Name = name });
        Name = SavedName = name;
        HasUnsavedEdits = false;
        autosavedRevision = -1; // the autosave holds the name too, so write it again
    }

    public void LoadSaved(string name, bool atCharacter)
    {
        Replace(Library.Load(name), atCharacter);
        Name = SavedName = name;
    }

    public void LoadJson(string json, bool atCharacter) => Replace(PathDocument.FromJson(json), atCharacter);

    public string? ToJson() => !editor.Project.HasContent ? null : Current().ToJson();

    public void MoveToCharacter()
    {
        Set(Place(Current()));
        HasUnsavedEdits = true;
    }

    public void New()
    {
        KeepReplaced();
        Set(new(new Project()));
        SavedName = string.Empty;
    }

    /// <summary>Swaps back to the unsaved path that a load, paste or New replaced.</summary>
    public void RestoreReplaced()
    {
        if (replaced is not { } previous)
            return;

        replaced = null;
        KeepReplaced();
        Set(previous);
        SavedName = string.Empty;
        HasUnsavedEdits = true;
    }

    public void Rename(string from, string to)
    {
        Library.Rename(from, to);
        if (string.Equals(SavedName, from, StringComparison.OrdinalIgnoreCase))
        {
            Name = SavedName = to;
            autosavedRevision = -1;
        }
    }

    public void Delete(string name)
    {
        Library.Delete(name);
        if (string.Equals(SavedName, name, StringComparison.OrdinalIgnoreCase))
        {
            // It is still open in the editor, but no longer saved anywhere.
            SavedName = string.Empty;
            HasUnsavedEdits = editor.Project.HasContent;
        }
    }

    /// <summary>Notices edits, and autosaves shortly after they stop.</summary>
    public void Update()
    {
        if (editor.Revision != seenRevision)
        {
            seenRevision = editor.Revision;
            lastEdit = DateTime.UtcNow;
            HasUnsavedEdits = true;
        }

        if (autosavedRevision != seenRevision && DateTime.UtcNow - lastEdit > AutosaveDelay)
            Autosave();
    }

    /// <summary>Writes the autosave now if anything has changed since the last one.</summary>
    public void Autosave()
    {
        if (autosavedRevision == editor.Revision)
            return;

        // Marked as done even if it fails, so a full disk doesn't mean an error every frame.
        autosavedRevision = editor.Revision;
        try
        {
            if (!editor.Project.HasContent)
            {
                File.Delete(autosaveFile);
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(autosaveFile)!);
            PathLibrary.WriteSafely(autosaveFile, Current().ToJson());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log.Error(exception, "Could not autosave the path");
        }
    }

    private void RestoreAutosave()
    {
        if (!File.Exists(autosaveFile))
            return;

        try
        {
            Set(PathLibrary.Read(autosaveFile));
            HasUnsavedEdits = true;

            // Pick up where we left off if this was a saved path.
            if (Library.Exists(Name))
            {
                SavedName = Name;
                HasUnsavedEdits = (Library.Load(Name) with { Name = Name }).ToJson() != Current().ToJson();
            }
        }
        catch (Exception exception) when (exception is PathDataException or IOException or UnauthorizedAccessException)
        {
            log.Error(exception, "Could not restore the autosaved path");
        }
    }

    private void Replace(PathDocument document, bool atCharacter)
    {
        // Placed first: if that fails, the current path is left alone.
        var placed = atCharacter ? Place(document) : document;
        KeepReplaced();
        Set(placed);
        SavedName = string.Empty;
    }

    private PathDocument Place(PathDocument document)
        => document.PlacedAt(CurrentAnchor() ?? throw new PathDataException("Couldn't find a character to place the path around."),
            clientState.TerritoryType);

    private void KeepReplaced()
    {
        if (HasUnsavedEdits && editor.Project.HasContent)
            replaced = Current();
    }

    private void Set(PathDocument document)
    {
        editor.Replace(document.Project);
        (anchor, territory, Name) = (document.Anchor, document.Territory, document.Name);
        seenRevision = editor.Revision;
        lastEdit = DateTime.UtcNow;
        HasUnsavedEdits = false;
    }

    private PathDocument Current() => new(editor.Project, anchor, territory, Name.Trim());

    private unsafe Anchor? CurrentAnchor()
    {
        var character = targets.GPoseTarget ?? objects[GPosePlayerIndex] ?? objects.LocalPlayer;
        if (character == null)
            return null;

        // Posing tools move the visible model and leave the character itself behind, so use the model.
        var model = ((GameObject*)character.Address)->DrawObject;
        if (model == null)
            return new(character.Position, character.Rotation);

        var facing = Vector3.Transform(Vector3.UnitZ, (Quaternion)model->Object.Rotation);
        return new(model->Object.Position, MathF.Atan2(facing.X, facing.Z));
    }
}
