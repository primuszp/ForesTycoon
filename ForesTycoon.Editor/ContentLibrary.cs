using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ForesTycoon.Editor;

internal enum ContentGroup { Bought, Derived, Own, Textures, Sounds }

/// <summary>What the content library holds, as the paths a project stores.</summary>
internal static class ContentLibrary
{
    internal static readonly string[] Labels = { "Megvásárolt modellek", "Átalakított modellek", "Saját modellek", "Saját textúrák", "Hangok" };

    /// <summary>The game's own machine and forest sounds, shipped beside it.</summary>
    internal static string[] OwnSounds()
    {
        string folder = ContentFiles.Find("Assets/Audio/estate", null);
        return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.wav").Select(f => "estate/" + Path.GetFileName(f)).Order(StringComparer.Ordinal).ToArray() : Array.Empty<string>();
    }

    /// <summary>The files of a group in name order. A file the library lacks is listed from beside the game.</summary>
    internal static string[] Files(ContentGroup group, string root)
    {
        var (folder, shipped, extension) = group switch {
            ContentGroup.Bought => (ContentFiles.BoughtModels, null, ".glb"),
            // The installed copies are the same models, so they only count without a library.
            ContentGroup.Derived => (ContentFiles.DerivedModels, root == null ? "Assets/Licensed" : null, ".glb"),
            ContentGroup.Own => (ContentFiles.OwnModels, "Assets/Models", ".glb"),
            ContentGroup.Textures => (ContentFiles.OwnTextures, null, ".png"),
            _ => (ContentFiles.Sounds, (string)null, ".wav") };
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string logical in new[] { root == null ? null : ContentFiles.Library + folder, shipped }) {
            if (logical == null) continue;
            string full = ContentFiles.Find(logical, root);
            if (!Directory.Exists(full)) continue;
            foreach (string file in Directory.EnumerateFiles(full, "*" + extension, SearchOption.AllDirectories)) {
                string name = Path.GetRelativePath(full, file).Replace('\\', '/');
                files.TryAdd(name, logical + "/" + name);
            }
        }
        return files.OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase).Select(f => f.Value).ToArray();
    }
}
