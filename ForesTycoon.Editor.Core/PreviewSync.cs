#nullable enable
using System;

namespace ForesTycoon.Editor.Core;

internal enum PreviewNeed { None, Apply, Building, Rebuild, Failed }

/// <summary>What the editor's test world still needs from the edited document: one record for every way an edit reaches it.</summary>
internal sealed class PreviewSync
{
    private long appliedVersion = -1, rejectedVersion = -1, checkedVersion = -1;
    private string? applied, rejected, checkedRevision;
    internal string? Error { get; private set; }

    internal void Applied(long version, string revision) { appliedVersion = version; applied = revision; rejected = null; Error = null; }
    internal void Rejected(long version, string revision, string error)
    {
        rejected = revision; rejectedVersion = version; Error = error;
        if (revision == applied) { applied = null; appliedVersion = -1; }   // the newer outcome wins
    }
    internal void Reset() { appliedVersion = rejectedVersion = checkedVersion = -1; applied = rejected = checkedRevision = Error = null; }

    // The revision is a hash of the whole document: read it once per version, never while an edit is in progress.
    private bool Current(long version, Func<string> revision)
    {
        if (version == appliedVersion) return true;
        if (Revision(version, revision) != applied) return false;
        appliedVersion = version; return true;
    }
    private string Revision(long version, Func<string> revision)
    {
        if (checkedVersion != version) { checkedRevision = revision(); checkedVersion = version; }
        return checkedRevision!;
    }

    internal bool Due(long version, Func<string> revision) => !Current(version, revision) && Revision(version, revision) != rejected;

    internal PreviewNeed Need(bool building, bool mapCurrent, bool idle, long version, Func<string> revision)
    {
        if (building) return PreviewNeed.Building;
        // A rejected edit is named even when the map also needs a rebuild: the rebuild would not fix it.
        // While the mouse is down the hash is not read, but an unchanged rejected version still counts: its banner must stay clickable.
        if (idle ? !Current(version, revision) && Revision(version, revision) == rejected : version == rejectedVersion && version >= 0) return PreviewNeed.Failed;
        if (!mapCurrent) return PreviewNeed.Rebuild;
        if (!idle) return version == appliedVersion ? PreviewNeed.None : PreviewNeed.Apply;
        return Current(version, revision) ? PreviewNeed.None : PreviewNeed.Apply;
    }

    internal static (string Text, string? Action)? Banner(PreviewNeed need, string? error) => need switch
    {
        PreviewNeed.Building => ("A tesztvilág épül…", null),
        PreviewNeed.Rebuild => ("A tesztvilág régebbi a pályánál. A festéshez és a pálya módosításainak kipróbálásához építsd újra.", "Újraépítés"),
        PreviewNeed.Failed => ("A tesztvilág nem vette át a módosítást: " + error, "Ugrás oda"),
        _ => null
    };
}
