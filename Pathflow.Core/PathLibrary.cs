using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Pathflow.Core;

/// <summary>Saved paths: one file each in a folder, named after the path.</summary>
public sealed class PathLibrary(string folder)
{
    public const int MaxNameLength = 60;
    private const string Extension = ".json";

    private static readonly string[] ReservedNames = ["CON", "PRN", "AUX", "NUL",
        .. Enumerable.Range(0, 10).SelectMany(i => new[] { $"COM{i}", $"LPT{i}" })];

    public string Folder { get; } = folder;

    public IReadOnlyList<string> List() => !Directory.Exists(Folder) ? []
        : Directory.EnumerateFiles(Folder, "*" + Extension)
            .Select(file => Path.GetFileNameWithoutExtension(file)!)
            .Where(name => NameProblem(name) == null)
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();

    public bool Exists(string name) => NameProblem(name) == null && File.Exists(FileFor(name));

    public void Save(string name, PathDocument document)
    {
        var file = FileFor(name);
        Directory.CreateDirectory(Folder);
        WriteSafely(file, document.ToJson(indented: true));
    }

    public PathDocument Load(string name)
    {
        var file = FileFor(name);
        if (!File.Exists(file))
            throw new PathDataException($"There is no saved path called \"{name}\".");
        return Read(file);
    }

    public void Rename(string from, string to)
    {
        var target = FileFor(to);
        // Changing only upper and lower case is the same file on Windows, and is fine.
        if (File.Exists(target) && !string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            throw new PathDataException($"There is already a path called \"{to}\".");
        File.Move(FileFor(from), target);
    }

    public void Delete(string name) => File.Delete(FileFor(name));

    /// <summary>Why a name can't be used, or null if it can.</summary>
    public static string? NameProblem(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "Give the path a name first.";
        if (name.Length > MaxNameLength)
            return $"Keep the name under {MaxNameLength} characters.";
        if (name != name.Trim() || name.StartsWith('.') || name.EndsWith('.'))
            return "Names can't start or end with a space or a dot.";
        if (name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|', '%', '#']) >= 0 || name.Any(char.IsControl))
            return "Names can't use / \\ : * ? \" < > | % #";
        if (ReservedNames.Contains(name.Split('.')[0].Trim(), StringComparer.OrdinalIgnoreCase))
            return "Windows doesn't allow that name.";
        return null;
    }

    public static PathDocument Read(string file)
    {
        if (new FileInfo(file).Length > PathDocument.MaxJsonLength)
            throw new PathDataException("That file is too large to be a path.");
        return PathDocument.FromJson(File.ReadAllText(file));
    }

    /// <summary>Writes beside the file and then swaps it in, so a crash part way can't ruin an existing save.</summary>
    public static void WriteSafely(string file, string text)
    {
        var temporary = file + ".tmp";
        File.WriteAllText(temporary, text);
        File.Move(temporary, file, overwrite: true);
    }

    private string FileFor(string name)
        => NameProblem(name) is { } problem ? throw new PathDataException(problem) : Path.Combine(Folder, name + Extension);
}
