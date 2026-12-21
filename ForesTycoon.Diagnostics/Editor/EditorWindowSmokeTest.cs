using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ForesTycoon.Rules;
using OpenTK.Graphics.OpenGL;

namespace ForesTycoon.Editor;

/// <summary>The real window opens its scene unchanged; then it closes, runs fast-forward, reopens a save, or hands the live preview to a check.</summary>
internal sealed class EditorWindowSmokeTest(string worldFile = null, bool accelerate = false, bool forestYear = false,
    bool keepsSound = false, Func<EditorProbeFrame, bool> preview = null) : IEditorProbe
{
    private readonly System.Diagnostics.Stopwatch timer = new();
    private SortedDictionary<string, string> opening;
    private TerrainMap savedMap;
    private double? targetYear;
    private int frames;
    public bool KeepsSound => keepsSound;

    public void Opened(EditorProbeFrame frame)
    {
        if (forestYear) frame.Editor.Show(EditorPage.Map, MapLayer.Tracks);
        opening = OpeningSceneReference.Fingerprints(frame.World);
    }

    public bool Preview(EditorProbeFrame frame) => preview?.Invoke(frame) == true;

    public bool Frame(EditorProbeFrame frame)
    {
        var (sandbox, editor) = (frame.World, frame.Editor);
        if (!sandbox.BoundaryPending && ++frames == 3) {
            CheckOpening(frame);
            if (accelerate) {
                targetYear = sandbox.Forest.ForestYear + 2;
                timer.Start();
                editor.RunSandboxAt(256);
            } else if (worldFile != null) {
                savedMap = sandbox.Map;
                editor.OpenSavedPreview(sandbox, worldFile);
            } else if (forestYear && sandbox.Missions.Any(m => MissionGoal.IsEstate(m.Metric)))
                editor.ShowMissions(sandbox.Missions.ToList().FindIndex(m => MissionGoal.IsEstate(m.Metric)));
            else if (preview != null) editor.ShowWorldPreview = true;
            else return true;
        }
        if (forestYear && frames == 7 && !editor.ShowWorldPreview) {
            Console.WriteLine("Annual estate goals: " + Capture(frame, "estate-goals.png", "Estate goals OpenGL error."));
            editor.ShowWorldPreview = true;
        }
        if (savedMap != null && !sandbox.GenerationPending) {
            if (savedMap == sandbox.Map || sandbox.GenerationError != null)
                throw new InvalidOperationException(sandbox.GenerationError ?? "A szerkesztő nem váltott a mentett világra.");
            var restored = OpeningSceneReference.Fingerprints(sandbox);
            foreach (var field in opening)
                if (field.Value != restored[field.Key]) throw new InvalidOperationException("A mentés újranyitásakor eltért: " + field.Key);
            savedMap = null;
            editor.ShowWorldPreview = true;
            Console.WriteLine($"Saved estate reopened in the editor at tick {sandbox.SimulationTick}.");
        }
        if (targetYear is not double target) return false;
        if (timer.Elapsed.TotalMinutes > 4) throw new InvalidOperationException("Editor fast-forward timed out.");
        if (sandbox.Forest.ForestYear < target) return false;
        Console.WriteLine($"Editor at 256× advanced two forest years to tick {sandbox.SimulationTick}.");
        return true;
    }

    private void CheckOpening(EditorProbeFrame frame)
    {
        var sandbox = frame.World; string scene = frame.ScenePath;
        var actual = OpeningSceneReference.Fingerprints(sandbox);
        foreach (string field in new[] { "Terrain", "Ecology", "Graphics" })
            if (opening[field] != actual[field]) throw new InvalidOperationException("Editor changed opening scene: " + field);
        if (worldFile == null && sandbox.RuleProjectDocument.World?.InitialState == null)
            throw new InvalidOperationException("Editor did not retain the opening scene snapshot.");
        if (scene != null) {
            var authored = RuleProject.FromJson(File.ReadAllText(scene));
            if (authored.World.Name != sandbox.RuleProjectDocument.World.Name
                || authored.World.InitialState != sandbox.RuleProjectDocument.World.InitialState)
                throw new InvalidOperationException("Editor sandbox differs from the requested scene.");
            Console.WriteLine($"Editor sandbox opened {authored.World.Name}.");
        }
        Console.WriteLine("Standalone editor window smoke passed: " + Capture(frame, "standalone.png", "Standalone editor OpenGL error."));
    }

    private static string Capture(EditorProbeFrame frame, string name, string error)
    {
        GL.Finish();
        if (GL.GetError() != ErrorCode.NoError) throw new InvalidOperationException(error);
        string path = Path.GetFullPath("artifacts/rule-editor/" + name);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        FramebufferCapture.SavePng(path, frame.Size.X, frame.Size.Y);
        return path;
    }
}
