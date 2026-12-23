using System;
using System.IO;
using System.Linq;

namespace ForesTycoon.Engine;

/// <summary>
/// Where content files are. A private library outside the repository (<see cref="Variable"/>) comes first, then the files beside
/// the game. "Library/…" names a file of the library itself; "Assets/…" stays valid in saved projects and is looked up in both.
/// </summary>
internal static class ContentFiles
{
    internal const string Variable = "FORESTYCOON_CONTENT_DIR", Library = "Library/";
    internal const string BoughtModels = "models/glb/Separate_assets_glb", DerivedModels = "derived", OwnModels = "own/models",
        OwnTextures = "own/textures", Sounds = "sound_fx";

    /// <summary>The library's folder; null when none is set.</summary>
    internal static string Root => Environment.GetEnvironmentVariable(Variable) is { } set && !string.IsNullOrWhiteSpace(set) ? Path.GetFullPath(set) : null;

    internal static string Find(string file) => Find(file, Root);

    /// <summary>The full path of a content file. It may not exist: callers decide whether the file is optional.</summary>
    internal static string Find(string file, string root)
    {
        // A drive letter is only a rooted path on Windows; refuse it everywhere.
        if (Path.IsPathRooted(file) || file.Contains(':') || file.Split('/', '\\').Contains("..")) throw new InvalidDataException("Relatív tartalomútvonal szükséges: " + file);
        string shipped = Path.Combine(AppContext.BaseDirectory, file);
        if (root == null) return shipped;
        if (file.StartsWith(Library, StringComparison.Ordinal)) return Path.Combine(root, file[Library.Length..]);
        string[] folders = Path.GetDirectoryName(file)?.Replace('\\', '/') switch {
            "Assets/Models" => new[] { OwnModels },
            "Assets/Licensed" => new[] { DerivedModels, BoughtModels },
            _ => Array.Empty<string>() };
        return folders.Select(folder => Path.Combine(root, folder, Path.GetFileName(file))).FirstOrDefault(File.Exists) ?? shipped;
    }
}
