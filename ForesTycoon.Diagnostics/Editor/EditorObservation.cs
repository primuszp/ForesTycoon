using System;

namespace ForesTycoon.Editor;

/// <summary>Opens the editor straight on the paused live preview and lets one check watch it.</summary>
internal sealed class EditorObservation(Func<EditorProbeFrame, bool> check) : IEditorProbe
{
    public void Opened(EditorProbeFrame frame) { frame.Editor.ShowWorldPreview = true; frame.Editor.Simulation.Clock.IsPaused = true; }
    public bool Preview(EditorProbeFrame frame) => check(frame);
    public bool Frame(EditorProbeFrame frame) => false;
}
