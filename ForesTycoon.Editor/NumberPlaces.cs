using System;
using System.Linq;
namespace ForesTycoon.Editor;

/// <summary>Where each game number is edited: one page per number, so the list, "Megnyitás" and the search agree.</summary>
internal static class NumberPlaces
{
    /// <summary>The road matrix and every other non-vehicle number on Számok; vehicle and machine numbers on Járművek.</summary>
    internal static EditorPage Page(string rule, string key) =>
        !InRoadMatrix(key) && (rule.StartsWith("vehicle.", StringComparison.Ordinal) || rule.StartsWith("machine.", StringComparison.Ordinal))
            ? EditorPage.Vehicles : EditorPage.Parameters;

    internal static bool InRoadMatrix(string key) => TuningEditorView.SurfaceKeys.Contains(key);
}
