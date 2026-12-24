using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ForesTycoon;

internal enum SaveKind { Quick, Auto, Slot1, Slot2, Slot3 }

internal sealed record SaveEntry(SaveKind Kind, string File, EstateSession Session, DateTime WrittenUtc);

/// <summary>The save files of one folder: the quick save, the autosave and three named slots.</summary>
internal static class SaveSlots
{
    internal static string File(string directory, SaveKind kind) => Path.Combine(directory, kind switch {
        SaveKind.Quick => "quicksave.json", SaveKind.Auto => "autosave.json", _ => $"save-{kind - SaveKind.Slot1 + 1}.json"
    });

    /// <summary>False for the slot whose file is about to be loaded: saving first must not replace it.</summary>
    internal static bool MayOverwrite(string directory, SaveKind kind, string aboutToLoad) => aboutToLoad == null
        || !string.Equals(Path.GetFullPath(File(directory, kind)), Path.GetFullPath(aboutToLoad), StringComparison.OrdinalIgnoreCase);

    internal static string Title(SaveKind kind) => kind switch {
        SaveKind.Quick => "Gyorsmentés", SaveKind.Auto => "Automatikus mentés", _ => $"{kind - SaveKind.Slot1 + 1}. mentési hely"
    };

    /// <summary>Existing saves, newest first.</summary>
    internal static IReadOnlyList<SaveEntry> List(string directory) => Enum.GetValues<SaveKind>()
        .Select(kind => (Kind: kind, File: File(directory, kind))).Where(save => System.IO.File.Exists(save.File))
        .Select(save => new SaveEntry(save.Kind, save.File, EstateSession.Read(save.File), System.IO.File.GetLastWriteTimeUtc(save.File)))
        .OrderByDescending(entry => entry.WrittenUtc).ToArray();

    internal static SaveEntry Latest(string directory) => List(directory).FirstOrDefault();
}
