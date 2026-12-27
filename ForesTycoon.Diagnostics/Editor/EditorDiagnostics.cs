using System;

namespace ForesTycoon.Editor;

/// <summary>The editor's smoke tests, probes and benchmarks: ForesTycoon.Diagnostics --editor &lt;switch&gt; [arguments].</summary>
internal static class EditorDiagnostics
{
    internal static void Run(string[] args)
    {
        string mode = args.Length > 0 ? args[0] : "";
        if (args.Length == 1 && mode == "--presentation-bindings-smoke-test") { PresentationBindingsSmokeTest.Run(); return; }
        if (args.Length >= 4 && mode == "--motion-trial") { MotionTrialPreview.Run(args[1..]); return; }
        if (args.Length == 2 && mode == "--motion-bindings") { MotionBindings.Run(args[1]); return; }
        if (args.Length is 1 or 2 && mode == "--editor-maintenance-benchmark") {
            EditorMaintenanceBenchmark.Run(args.Length == 2 ? args[1] : "artifacts/editor-next/maintenance-benchmark.json"); return;
        }
        RenderBackendSelection.UseOpenGl();
        if (args.Length == 4 && mode == "--observe-fence-exit" && args[2] is "prepare" or "open" or "repair") {
            Observe(args[1], args[2] == "prepare" ? new FreeWildlifeProbe(args[3], true) : new FenceExitProbe(args[3], args[2] == "repair")); return;
        }
        if (args.Length == 3 && mode == "--observe-free-wildlife") { Observe(args[1], new FreeWildlifeProbe(args[2])); return; }
        if (args.Length == 4 && mode == "--verify-fence-passage" && args[2] is "open" or "closed") {
            var fence = new FencePassageProbe(args[3], args[2] == "open");
            Open(null, new EditorObservation(f => fence.Check(f.World, f.Size.X, f.Size.Y, p => f.Preview.FocusOnPickup(p, FencePassageProbe.PixelsPerWorldUnit))),
                worldFile: args[1], visible: true); return;
        }
        if (args.Length == 1 && mode == "--window-lifecycle-smoke-test") { WindowLifecycleSmokeTest.Run(); return; }
        if (args.Length == 2 && mode == "--verify-stem-pickup") {
            var pickup = new ProcessorPickupProbe(args[1]);
            Open(ProcessorPickupProbe.CreateScene(args[1]), new EditorWindowSmokeTest(preview: f => pickup.Check(f.World, f.Preview.Frame, f.Size.X, f.Size.Y,
                f.Editor.Simulation.Clock, p => f.Preview.FocusOnPickup(p, 75 * f.PixelScale)))); return;
        }
        if (args.Length == 2 && mode == "--verify-paper-freight") {
            var paper = new PaperFreightProbe(args[1]);
            Open(PaperFreightProbe.CreateScene(args[1]), new EditorWindowSmokeTest(preview: f => paper.Check(f.World, f.Preview.Frame, f.Size.X, f.Size.Y,
                f.Editor.Simulation.Clock))); return;
        }
        if (args.Length == 2 && mode is "--verify-oak-cycle" or "--inspect-oak-stand") {
            var cycle = new OakHaulCycleProbe(args[1], mode == "--inspect-oak-stand");
            Open(WorldLoader.ResolveSceneProjectPath(OakHaulScenario.ScenePath), new EditorWindowSmokeTest(preview: f => cycle.Check(f.World, f.Preview.Frame,
                f.Size.X, f.Size.Y, f.Editor.Simulation.Clock, p => f.Preview.FocusOnPickup(p, OakHaulCycleProbe.InspectionScale)))); return;
        }
        if (args.Length == 2 && mode == "--world-smoke-test") {
            Open(null, new EditorWindowSmokeTest(args[1], keepsSound: true, preview: LivePreview(false)), worldFile: args[1]); return;
        }
        if (args.Length is 2 or 3 && mode == "--project-smoke-test") {
            string then = args.Length == 3 ? args[2] : null;
            if (then is not (null or "--fast-forward" or "--live-preview" or "--forest-year"))
                throw new ArgumentException("--project-smoke-test project.json [--fast-forward|--live-preview|--forest-year]");
            bool year = then == "--forest-year", live = year || then == "--live-preview";
            Open(args[1], new EditorWindowSmokeTest(accelerate: then == "--fast-forward", forestYear: year, keepsSound: live, preview: live ? LivePreview(year) : null)); return;
        }
        if (args.Length == 1 && mode == "--smoke-test") {
            RuleEditorSmokeTest.Run();
            using var window = new EditorWindow(null, visible: false) { Probe = new EditorWindowSmokeTest() };
            window.Run(); return;
        }
        throw new ArgumentException("Ismeretlen szerkesztőpróba: " + string.Join(' ', args));
    }

    private static Func<EditorProbeFrame, bool> LivePreview(bool forestYear)
    {
        var probe = new EditorWorldPreviewProbe();
        return f => probe.Check(f.Preview, f.World, f.Editor.Simulation, f.Size, forestYear);
    }

    private static void Observe(string worldFile, IWildlifeObservation wildlife) =>
        Open(null, new EditorObservation(f => wildlife.Check(f.World, f.Editor.Simulation.Clock, f.Size.X, f.Size.Y, p => f.Preview.FocusOnPickup(p, 60))),
            worldFile, visible: true);

    private static void Open(string project, IEditorProbe probe, string worldFile = null, bool visible = false)
    {
        using var window = new EditorWindow(project, visible, worldFile, explicitProject: project != null) { Probe = probe };
        window.Run();
    }
}
