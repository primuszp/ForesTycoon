using OpenTK.Mathematics;

namespace ForesTycoon.Editor;

/// <summary>What the running editor window shows an observer. Preview is null on the editor pages; ScenePath is the scene file the window opened, if any.</summary>
internal readonly record struct EditorProbeFrame(GameWorld World, RuleEditorView Editor, EditorWorldPreview Preview, string ScenePath, Vector2i Size, float PixelScale);

/// <summary>The window's only hook for tests and measurements; they live in ForesTycoon.Diagnostics.</summary>
internal interface IEditorProbe
{
    /// <summary>The world has loaded and no frame has been drawn yet.</summary>
    void Opened(EditorProbeFrame frame);
    /// <summary>After each ready frame of the live preview; true closes the window.</summary>
    bool Preview(EditorProbeFrame frame);
    /// <summary>After every drawn frame, before it is shown; true closes the window.</summary>
    bool Frame(EditorProbeFrame frame);
    /// <summary>The preview keeps its sounds on without window focus.</summary>
    bool KeepsSound => false;
}
