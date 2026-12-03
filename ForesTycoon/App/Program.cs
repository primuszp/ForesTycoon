using System;
using System.Linq;

namespace ForesTycoon
{
    static class Program
    {
        static void Main(string[] args)
        {
            // Background workers fill every core at high speeds; the frame thread must not wait behind them.
            System.Threading.Thread.CurrentThread.Priority = System.Threading.ThreadPriority.AboveNormal;
            try { Run(args); }
            catch (DisplayUnavailableException error) { Console.Error.WriteLine(error.Message); Environment.ExitCode = 1; }
        }

        private static void Run(string[] args)
        {
            if (args.Length is 2 or 3 && args[0] == "--memory-performance-probe") { MemoryPerformanceProbe.Run(args[1], args.Length == 3 ? int.Parse(args[2]) : 40); return; }
            if (args.Length == 2 && args[0] == "--background-wait-stress") { BackgroundWaitStress.Run(int.Parse(args[1])); return; }
            if (args.Length == 3 && args[0] == "--stand-management-cycle") {
                StandManagementCycle.Run(args[1], args[2]); return;
            }
            if (args.Length == 3 && args[0] == "--compare-stand-treatments") {
                StandTreatmentComparison.Run(args[1], args[2]); return;
            }
            if (args.Length == 3 && args[0] == "--thinning-trial") {
                ThinningTrial.Run(int.Parse(args[1]), int.Parse(args[2]), Console.Out); return;
            }
            if (args.Length == 4 && args[0] == "--forest-followup") {
                ForestFollowup.Run(int.Parse(args[1]), int.Parse(args[2]), args[3]); return;
            }
            if (args.Length == 1 && args[0] == "--soil-recovery") { ForestFollowup.SoilRecovery(Console.Out); return; }
            if (args.Length is 3 or 4 && args[0] == "--forest-demography") {
                ForestDemography.Run(int.Parse(args[1]), int.Parse(args[2]), args.Length == 4 ? args[3] : "control"); return;
            }
            if (args.Length == 5 && args[0] == "--simulation-soak") {
                SimulationSoak.Run(int.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]), args[4]); return;
            }
            if (args.Length == 1 && args[0] == "--skirt-smoke-test") { SkirtRenderSmokeTest.Run(); return; }
            if ((args.Length == 2 || args.Length == 3 && args[2] is ("--fenced" or "--maintained")) && args[0] == "--verify-wildlife-browsing") { CompartmentRotationProbe.SaveBrowsedEstate(args[1], args.Length == 3, args.Length == 3 && args[2] == "--maintained"); return; }
            if (args.Length == 2 && args[0] == "--export-oak-planting") { OakHaulScenario.Export(args[1], planting: true); return; }
            if (args.Length == 3 && args[0] == "--oak-trail-choice") { OakTrailChoice.Run(args[1], args[2]); return; }
            if (args.Length == 3 && args[0] == "--oak-trail-ruts") {
                OakRoadMaintenance.CompareRuts(args[1], args[2]); return;
            }
            if (args.Length == 4 && args[0] == "--oak-road-traffic-density") {
                OakRoadMaintenance.CompareDensity(args[1], args[2], args[3]);
                return;
            }
            if ((args.Length == 4 || args.Length == 5 && args[4] == "--current-road-rules") && args[0] == "--oak-road-maintenance") {
                OakRoadMaintenance.Run(args[1], args[2], args[3], args.Length == 5);
                return;
            }
            if (args.Length is 3 or 4 && args[0] == "--compare-oak-area") {
                System.IO.Directory.CreateDirectory(args[1]);
                string project = System.IO.Path.GetFullPath(System.IO.Path.Combine(args[1], "plot.project.json"));
                OakHaulScenario.Export(project, planting: true, plotWidth: int.Parse(args[2]), plotDepth: args.Length == 4 ? int.Parse(args[3]) : 0);
                OakFinalHarvest.Compare(args[1], 80, project, areaTrial: true);
                return;
            }
            if (args.Length is 3 or 4 && args[0] == "--compare-oak-rotation") {
                OakFinalHarvest.Compare(args[1], int.Parse(args[2]), args.Length == 4 ? args[3] : OakHaulScenario.PlantingScenePath);
                return;
            }
            if (args.Length is 2 or 3 && args[0] == "--play-oak-rotation") { OakPlayerRotation.Run(args[1], args.Length == 3 ? args[2] : OakHaulScenario.PlantingScenePath); return; }
            if (args.Length == 2 && args[0] == "--export-oak-haul") { OakHaulScenario.Export(args[1]); return; }
            if (args.Length == 2 && args[0] == "--export-large-haul") { OakHaulScenario.Export(args[1], largeHaul: true); return; }
            if ((args.Length == 2 || args.Length == 3 && args[2] is "--control" or "--snapshots" or "--fertile-thinned" or "--fertile-control") && args[0] == "--verify-compartment-rotation") {
                CompartmentRotationProbe.Run(args[1], Array.IndexOf(args, "--control") >= 0, Array.IndexOf(args, "--snapshots") >= 0, args.Contains("--fertile-thinned") || args.Contains("--fertile-control"), args.Contains("--fertile-thinned")); return;
            }
            var haulCycle = args.Length == 2 && args[0] is ("--verify-oak-cycle" or "--inspect-oak-stand") ? new OakHaulCycleProbe(args[1], args[0] == "--inspect-oak-stand") : null;
            if (haulCycle != null) args = new[] { "--oak-haul" };
            var paper = args.Length == 2 && args[0] == "--verify-paper-freight" ? new PaperFreightProbe(args[1]) : null;
            if (paper != null) args = new[] { "--scene-project", PaperFreightProbe.CreateScene(args[1]) };
            var pickup = args.Length == 2 && args[0] == "--verify-stem-pickup" ? new ProcessorPickupProbe(args[1]) : null;
            if (pickup != null) args = new[] { "--scene-project", ProcessorPickupProbe.CreateScene(args[1]) };
            bool oakTour = args.Length == 2 && args[0] == "--capture-oak-tour";
            if (oakTour) args = new[] { "--oak-haul", "--capture-frame", args[1] };
            if (args.Length > 0 && args[0] == "--oak-haul")
                args = new[] { "--scene-project", OakHaulScenario.ScenePath }.Concat(args.Skip(1)).ToArray();
            if (args.Length == 1 && args[0] == "--audio-smoke-test") { AudioSmokeTest.Run(); return; }
            if (args.Length == 1 && args[0] == "--startup-smoke-test") { StartupSmokeTest.Run(); return; }
            if (args.Length == 1 && args[0] == "--orders-rule-benchmark") { OrderRuleBenchmark.Run(); return; }
            if (args.Length == 1 && args[0] == "--depot-rule-benchmark") { DepotRuleBenchmark.Run(); return; }
            if (args.Length == 1 && args[0] == "--logistics-rule-benchmark") { LogisticsRuleBenchmark.Run(); return; }
            if (args.Length == 1 && args[0] == "--vehicle-response-benchmark") { VehicleResponseBenchmark.Run(); return; }
            if (args.Length == 1 && args[0] == "--regeneration-benchmark") { RuleStepBenchmark.Run(64, 256); return; }
            if (args.Length == 1 && args[0] == "--competition-benchmark") { RuleStepBenchmark.Run(64, 256); return; }
            if (args.Length == 1 && args[0] == "--site-response-benchmark") { RuleStepBenchmark.Run(64, 256); return; }
            if (args.Length == 1 && args[0] == "--tree-generation-benchmark") { VegetationBenchmark.RunGeneration(); return; }
            if (args.Length == 1 && args[0] == "--tree-vitality-benchmark") { TreeVitalityBenchmark.Run(); return; }
            if (args.Length == 1 && args[0] == "--traffic-benchmark") { TrafficRuleBenchmark.Run(); return; }
            if (args.Length == 1 && args[0] == "--rain-haulage-scenario") { RainHaulageScenario.Run(Console.Out); return; }
            if (args.Length == 2 && args[0] == "--record-opening-reference") {
                using var reference = new GameWorld(TerrainSettings.Default, enableRendering: false);
                System.IO.Directory.CreateDirectory(args[1]);
                System.IO.File.WriteAllText(System.IO.Path.Combine(args[1], "fingerprints.json"),
                    System.Text.Json.JsonSerializer.Serialize(OpeningSceneReference.Fingerprints(reference), new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                System.IO.File.WriteAllText(System.IO.Path.Combine(args[1], "catalog.json"), CurrentGameRules.Build().ToJson());
                var project = reference.RuleProjectDocument; project.World = WorldLoader.CaptureScenario(reference);
                System.IO.File.WriteAllText(System.IO.Path.Combine(args[1], "opening.project.json"), project.ToJson());
                using var save = System.IO.File.Create(System.IO.Path.Combine(args[1], "opening.world.json.gz"));
                using var compressed = new System.IO.Compression.GZipStream(save, System.IO.Compression.CompressionLevel.Optimal);
                reference.Save(compressed);
                return;
            }
            if (GraphRuntimeHost.RunHeadless(args)) return;
            string profileScene = Environment.GetEnvironmentVariable("FORESTYCOON_SCENE_PROJECT");
            if (string.IsNullOrWhiteSpace(profileScene)) profileScene = null;
            if (args.Length == 0 && profileScene == null && GraphRuntimeHost.DispatchProjectRuntime(args)) return;
            RenderBackendSelection.UseOpenGl();
            if (args.Length == 4 && args[0] == "--observe-fence-exit" && args[2] is "prepare" or "open" or "repair") {
                using var observation = new Viewport(resumeWorld: args[1]) {
                    WildlifeProbe = args[2] == "prepare" ? new FreeWildlifeProbe(args[3], true) : new FenceExitProbe(args[3], args[2] == "repair")
                };
                observation.Run();
                return;
            }
            if (args.Length == 3 && args[0] == "--observe-free-wildlife") {
                using var observation = new Viewport(resumeWorld: args[1]) { WildlifeProbe = new FreeWildlifeProbe(args[2]) };
                observation.Run();
                return;
            }
            if (args.Length == 4 && args[0] == "--verify-fence-passage" && args[2] is "open" or "closed") {
                using var window = new Viewport(resumeWorld: args[1]) { FenceProbe = new(args[3], args[2] == "open") };
                window.Run();
                return;
            }
            if (args.Length == 2 && args[0] == "--render-throughput-benchmark") { RenderThroughputBenchmark.Run(args[1]); return; }
            if (args.Length == 1 && args[0] == "--stroke-smoke-test") { ForestRenderSmokeTest.Run(strokesOnly: true); return; }
            if (args.Length == 4 && args[0] == "--capture-pan-surface") {
                PanSurfaceCapture.Run(args[1], args[2], int.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture));
                return;
            }
            int forwarderExport = Array.IndexOf(args, "--export-forwarder-animation");
            if (forwarderExport >= 0) { ForwarderAnimationExport.Run(args.Length > forwarderExport + 1 ? args[forwarderExport + 1] : "artifacts/forwarder-ik.glb"); return; }
            int loadingPreview = Array.IndexOf(args, "--forwarder-loading-preview");
            if (loadingPreview >= 0) { ForestMachineSmokeTest.LoadingPreview(args.Length > loadingPreview + 1 ? args[loadingPreview + 1] : "artifacts/forwarder-loading"); return; }
            int largeBenchmark = Array.FindIndex(args, argument => argument == "--large-world-benchmark");
            if (largeBenchmark >= 0) { LargeWorldBenchmark.Run(args, largeBenchmark); return; }
            if (Array.Exists(args, a => a == "--render-environment-smoke-test")) { RenderEnvironmentSmokeTest.Run(); return; }
            if (Array.Exists(args, a => a == "--terrain-study-preview")) { TerrainStudyPreview.Run(); return; }
            if (Array.Exists(args, a => a == "--oak-study-preview")) { OakStudyPreview.Run(Array.Exists(args, a => a == "--before")); return; }
            if (Array.Exists(args, a => a == "--broadleaf-canopy-preview")) { BroadleafCanopyPreview.Run(Array.Exists(args, a => a == "--before")); return; }
            int gallery = Array.FindIndex(args, a => a == "--tree-gallery");
            if (gallery >= 0)
            {
                string name = gallery + 1 < args.Length && !args[gallery + 1].StartsWith("--") ? args[gallery + 1] : "current";
                ForestSpecies? only = gallery + 2 < args.Length && Enum.TryParse<ForestSpecies>(args[gallery + 2], true, out var pick) ? pick : null;
                foreach (var lod in Enum.GetValues<ForestLod>()) TreeGalleryPreview.Run(name, lod, only);
                return;
            }
            int industryGallery = Array.FindIndex(args, a => a == "--industry-gallery");
            if (industryGallery >= 0) { IndustryGalleryPreview.Run(industryGallery + 1 < args.Length && !args[industryGallery + 1].StartsWith("--") ? args[industryGallery + 1] : "current"); return; }
            if (Array.Exists(args, a => a == "--ui-font-smoke-test")) { UiFontSmokeTest.Run(); return; }
            if (Array.Exists(args, a => a == "--ui-render-smoke-test")) { UiRenderSmokeTest.Run(); return; }
            if (Array.Exists(args, a => a == "--forest-icon-smoke-test")) { ForestIconSmokeTest.Run(); return; }
            if (Array.Exists(args, a => a == "--tycoon-icon-preview")) { TycoonIconPreview.Run(); return; }
            if (Array.Exists(args, a => a == "--vegetation-preview")) { VegetationPreview.Run(); return; }
            if (Array.Exists(args, a => a == "--vegetation-benchmark")) { VegetationBenchmark.Run(Array.Exists(args, a => a == "--before") ? "before" : "after"); return; }
            if (Array.Exists(args, argument => argument == "--forest-tempo-benchmark")) { ForestTempoBenchmark.Run(); return; }
            if (Array.Exists(args, argument => argument == "--road-build-benchmark")) { RoadBuildBenchmark.Run(); return; }
            if (Array.Exists(args, argument => argument == "--world-benchmark")) { WorldFrameBenchmark.Run(); return; }
            if (Array.Exists(args, argument => argument == "--map-benchmark")) { TerrainMapBenchmark.Run(); return; }
            if (Array.Exists(args, argument => argument == "--foreground-render-benchmark")) { ForegroundWorkBenchmark.Run(true); return; }
            if (Array.Exists(args, argument => argument == "--foreground-benchmark")) { ForegroundWorkBenchmark.Run(); return; }
            if (Array.Exists(args, argument => argument == "--rule-benchmark")) { RuleStepBenchmark.Run(); return; }
            if (args.Length >= 1 && args[0] == "--rule-host-benchmark") { RuleStepBenchmark.RunHosts(Array.ConvertAll(args[1..], int.Parse)); return; }
            if (Array.Exists(args, argument => argument == "--month-work-benchmark")) { RuleStepBenchmark.RunMonthProfile(Array.Exists(args, a => a == "--tree-history")); return; }
            if (Array.Exists(args, argument => argument == "--simulation-benchmark")) { ForestSimulationBenchmark.Run(); return; }
            if (Array.Exists(args, argument => argument == "--plantation-smoke-test"))
            {
                try { PlantationSmokeTest.Run(); }
                catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
                return;
            }
            if (Array.Exists(args, argument => argument == "--procedural-tree-preview")) { ProceduralTreePreview.Run(); return; }
            if (Array.Exists(args, argument => argument == "--dendro-tree-preview")) { ProceduralTreePreview.Run(true, true); return; }
            if (Array.Exists(args, argument => argument == "--dendro-tree-smoke-test")) { DendroTreeSmokeTest.Run(); return; }
            if (Array.Exists(args, argument => argument == "--tree-life-stage-preview")) { ProceduralTreePreview.Run(true); return; }
            int treePreview = Array.FindIndex(args, argument => argument == "--tree-asset-preview");
            if (treePreview >= 0) {
                if (treePreview + 1 >= args.Length) throw new ArgumentException("--tree-asset-preview requires a GLB path.");
                TreeAssetPreview.Run(args[treePreview + 1]); return;
            }
            if (Array.Exists(args, argument => argument == "--material-alpha-smoke-test")) { MaterialAlphaSmokeTest.Run(); return; }
            if (Array.Exists(args, argument => argument == "--spruce-preview")) { SprucePreview.Run(); return; }
            if (Array.Exists(args, argument => argument == "--tree-growth-smoke-test")) { ForestIndividualSmokeTest.Run(); return; }
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
                Console.Error.WriteLine(args.ExceptionObject?.ToString() ?? "Unknown fatal error");

            if (args.Length == 1 && args[0] == "--plant-construction-smoke-test") { ForestMachineSmokeTest.Run(investment: true); return; }
            if (Array.Exists(args, argument => argument == "--logistics-smoke-test")) { ForestMachineSmokeTest.Run(); return; }
            if (Array.Exists(args, argument => argument == "--environment-smoke-test")) { EnvironmentSmokeTest.Run(); return; }
            if (Array.Exists(args, argument => argument == "--flood-render-smoke-test")) { FloodRenderSmokeTest.Run(); return; }
            if (Array.Exists(args, argument => argument == "--soil-raster-smoke-test")) { SoilRasterSmokeTest.Run(); return; }
            if (Array.Exists(args, argument => argument == "--management-smoke-test")) { ManagementViewSmokeTest.Run(); return; }
            if (Array.Exists(args, argument => argument == "--checkpoint-smoke-test")) { WorldCheckpointSmokeTest.Run(); return; }
            if (Array.Exists(args, argument => argument == "--wildlife-smoke-test")) { WildlifeSmokeTest.Run(); return; }
            if (Array.Exists(args, argument => argument == "--graphics-smoke-test")) { GraphicsWeatherSmokeTest.Run(); return; }
            if (Array.Exists(args, argument => argument == "--seasonal-weather-smoke-test")) { SeasonalWeatherSmokeTest.Run(); return; }
            if (Array.Exists(args, argument => argument == "--road-network-smoke-test")) { RoadNetworkSmokeTest.Run(); return; }

            if (Array.Exists(args, argument => argument == "--truck-smoke-test")) { TruckRenderSmokeTest.Run(); return; }
            if (Array.Exists(args, argument => argument == "--daylight-preview")) { DaylightPreview.Run(); return; }
            if (Array.Exists(args, argument => argument == "--forest-machine-smoke-test")) { ForestMachineSmokeTest.Run(); return; }
            if (Array.Exists(args, argument => argument == "--camera-benchmark")) { ForestBenchmark.Run(true); return; }
            if (Array.Exists(args, argument => argument == "--engine-stress-benchmark")) { EngineStressBenchmark.Run(); return; }
            if (Array.Exists(args, argument => argument == "--engine-benchmark")) { ForestBenchmark.Run(false, true); return; }
            if (Array.Exists(args, argument => argument == "--forest-benchmark")) { ForestBenchmark.Run(); return; }
            if (Array.Exists(args, argument => string.Equals(argument, "--forest-preview", StringComparison.OrdinalIgnoreCase)))
            {
                int capture = Array.FindIndex(args, argument => argument == "--capture");
                if (capture >= 0 && capture + 1 >= args.Length) throw new ArgumentException("--capture requires an output directory.");
                using var preview = new ForestPreviewWindow(capture >= 0 ? args[capture + 1] : null);
                preview.Run();
                return;
            }
            bool forestLodSmoke = Array.Exists(args, argument => string.Equals(argument, "--forest-lod-smoke-test", StringComparison.OrdinalIgnoreCase));
            if (forestLodSmoke || Array.Exists(args, argument => string.Equals(argument, "--forest-smoke-test", StringComparison.OrdinalIgnoreCase)))
            {
                ForestRenderSmokeTest.Run(forestLodSmoke);
                return;
            }
            bool smokeTest = Array.Exists(args, argument =>
                string.Equals(argument, "--smoke-test", StringComparison.OrdinalIgnoreCase));
            int captureFrame = Array.FindIndex(args, argument => argument == "--capture-frame");
            if (captureFrame >= 0 && captureFrame + 1 >= args.Length) throw new ArgumentException("--capture-frame requires an output directory.");
            int captureSeasons = Array.FindIndex(args, argument => argument == "--capture-seasons");
            int profileFrames = Array.IndexOf(args, "--profile-frames");
            if (profileFrames >= 0 && (profileFrames + 1 >= args.Length || args[profileFrames + 1].StartsWith("--", StringComparison.Ordinal)))
                throw new ArgumentException("--profile-frames requires an output JSON file.");
            ulong profileFrameCount = 120;
            bool haulPan = Array.IndexOf(args, "--profile-haul-pan") >= 0;
            if (haulPan && profileFrames < 0) throw new ArgumentException("--profile-haul-pan requires --profile-frames.");
            int frameCountOption = Array.IndexOf(args, "--profile-frame-count");
            if (frameCountOption >= 0 && (profileFrames < 0 || frameCountOption + 1 >= args.Length ||
                !ulong.TryParse(args[frameCountOption + 1], out profileFrameCount) || profileFrameCount == 0))
                throw new ArgumentException("--profile-frame-count requires --profile-frames and a positive frame count.");
            int detailOption = Array.IndexOf(args, "--forest-detail");
            int? profileSpeed = null;
            int speedOption = Array.IndexOf(args, "--profile-speed");
            if (speedOption >= 0) {
                if (profileFrames < 0 || speedOption + 1 >= args.Length || !int.TryParse(args[speedOption + 1], out int speed) || speed < 0 || speed > 256)
                    throw new ArgumentException("--profile-speed requires --profile-frames and a speed from 0 (paused) to 256.");
                profileSpeed = speed;
            }
            ForestDetailMode? forestDetail = detailOption < 0 ? null :
                detailOption + 1 < args.Length ? args[detailOption + 1] switch {
                    "adaptive" => ForestDetailMode.Adaptive,
                    "medium" => ForestDetailMode.FixedMedium,
                    "high" => ForestDetailMode.FixedHigh,
                    "zoom" => ForestDetailMode.Camera,
                    _ => throw new ArgumentException("--forest-detail requires adaptive, medium, high or zoom.")
                } : throw new ArgumentException("--forest-detail requires a mode.");
            int handoff = Array.IndexOf(args, "--algorithm-handoff");
            int savedWorld = Array.IndexOf(args, "--world");
            int sceneProject = Array.IndexOf(args, "--scene-project");
            if (savedWorld >= 0 && (savedWorld + 1 >= args.Length || args[savedWorld + 1].StartsWith("--") || handoff >= 0 || sceneProject >= 0))
                throw new ArgumentException("--world mentés.json önálló kezdővilágot ad meg.");
            if (sceneProject >= 0 && (sceneProject + 1 >= args.Length || handoff >= 0))
                throw new ArgumentException("--scene-project jelenetprojekt.json szükséges; algoritmusátadással együtt nem használható.");
            if (handoff >= 0 && handoff + 3 >= args.Length) throw new ArgumentException("Az algoritmusátadás mentést, nyugtázási útvonalat és rögzített projektet kér.");
            if (captureSeasons >= 0 && captureSeasons + 1 >= args.Length) throw new ArgumentException("--capture-seasons requires an output directory.");
            string requestedScene = sceneProject >= 0 ? args[sceneProject + 1] : profileScene;
            string scenePath = handoff >= 0 || savedWorld >= 0 ? null : WorldLoader.ResolveSceneProjectPath(requestedScene);
            do
            {
                using var game = new Viewport(profileFrames >= 0 ? profileFrameCount : smokeTest ? 120UL : null,
                    captureSeasons >= 0 ? args[captureSeasons + 1] : captureFrame >= 0 ? args[captureFrame + 1] : null,
                    captureSeasons: captureSeasons >= 0, resumeWorld: handoff >= 0 ? args[handoff + 1] : savedWorld >= 0 ? args[savedWorld + 1] : null,
                    runtimeAcknowledgement: handoff >= 0 ? args[handoff + 2] : null,
                    sceneProject: scenePath,
                    handoffProjectPath: handoff >= 0 ? args[handoff + 3] : null,
                    frameProfilePath: profileFrames >= 0 ? args[profileFrames + 1] : null,
                    forestDetailMode: forestDetail, profilePan: Array.IndexOf(args, "--profile-pan") >= 0, profileHaulPan: haulPan, captureOakTour: oakTour,
                    profileFrameOnly: Array.IndexOf(args, "--profile-frame-only") >= 0, profileSpeed: profileSpeed,
                    profilePipelined: Array.IndexOf(args, "--profile-pipelined") >= 0,
                    profileCpuPasses: Array.IndexOf(args, "--profile-cpu-passes") >= 0);
                game.HaulCycle = haulCycle;
                game.PickupProbe = pickup;
                game.PaperProbe = paper;
                game.Run();
                scenePath = game.NextSceneProject;
                handoff = savedWorld = -1;
            } while (scenePath != null);
        }
    }
}
