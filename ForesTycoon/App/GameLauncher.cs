using System;
using System.Linq;

namespace ForesTycoon
{
    // The game's start path, shared by the game exe and the diagnostics exe (which attaches probes).
    internal static class GameLauncher
    {
        internal static void Main(string[] args, OakHaulCycleProbe haulCycle = null, ProcessorPickupProbe pickup = null, PaperFreightProbe paper = null, bool oakTour = false)
        {
            // Background workers fill every core at high speeds; the frame thread must not wait behind them.
            System.Threading.Thread.CurrentThread.Priority = System.Threading.ThreadPriority.AboveNormal;
            try { Run(args, haulCycle, pickup, paper, oakTour); }
            catch (DisplayUnavailableException error) { Console.Error.WriteLine(error.Message); Environment.ExitCode = 1; }
        }

        private static void Run(string[] args, OakHaulCycleProbe haulCycle, ProcessorPickupProbe pickup, PaperFreightProbe paper, bool oakTour)
        {
            if (args.Length > 0 && args[0] == "--oak-haul")
                args = new[] { "--scene-project", OakHaulScenario.ScenePath }.Concat(args.Skip(1)).ToArray();
            if (GraphRuntimeHost.RunHeadless(args)) return;
            // The package script asks which purchased files a complete package needs; no window opens.
            if (Array.IndexOf(args, "--list-content") >= 0) {
                foreach (string file in ContentManifest.Shipped()) Console.WriteLine(file);
                return;
            }
            // The menu's own smoke test: a plain launch that draws every menu page and exits.
            bool menuSmoke = Array.IndexOf(args, "--menu-smoke-test") >= 0;
            if (menuSmoke) args = args.Where(argument => argument != "--menu-smoke-test").ToArray();
            string profileScene = Environment.GetEnvironmentVariable("FORESTYCOON_SCENE_PROJECT");
            if (string.IsNullOrWhiteSpace(profileScene)) profileScene = null;
            RenderBackendSelection.UseOpenGl();
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
                Console.Error.WriteLine(args.ExceptionObject?.ToString() ?? "Unknown fatal error");
            bool plain = StartMenu.ShowsAtStart(args, haulCycle != null || pickup != null || paper != null || oakTour || profileScene != null);
            bool menu = plain;
            bool smokeTest = menuSmoke || Array.Exists(args, argument =>
                string.Equals(argument, "--smoke-test", StringComparison.OrdinalIgnoreCase));
            int captureFrame = Array.FindIndex(args, argument => argument == "--capture-frame");
            if (captureFrame >= 0 && captureFrame + 1 >= args.Length) throw new ArgumentException("--capture-frame requires an output directory.");
            int captureSeasons = Array.FindIndex(args, argument => argument == "--capture-seasons");
            int profileFrames = Array.IndexOf(args, "--profile-frames");
            bool network = Array.IndexOf(args, "--profile-network") >= 0;
            if (network && profileFrames < 0) throw new ArgumentException("--profile-network requires --profile-frames.");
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
                if (profileFrames < 0 || speedOption + 1 >= args.Length || !int.TryParse(args[speedOption + 1], out int speed) || speed < 0 || speed > ForestCalendar.MaximumSpeed)
                    throw new ArgumentException("--profile-speed requires --profile-frames and a speed from 0 (paused) to 300.");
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
            int savedWorld = Array.IndexOf(args, "--world");
            int sceneProject = Array.IndexOf(args, "--scene-project");
            if (savedWorld >= 0 && (savedWorld + 1 >= args.Length || args[savedWorld + 1].StartsWith("--") || sceneProject >= 0))
                throw new ArgumentException("--world mentés.json önálló kezdővilágot ad meg.");
            if (sceneProject >= 0 && sceneProject + 1 >= args.Length)
                throw new ArgumentException("--scene-project jelenetprojekt.json szükséges.");
            if (captureSeasons >= 0 && captureSeasons + 1 >= args.Length) throw new ArgumentException("--capture-seasons requires an output directory.");
            string requestedScene = sceneProject >= 0 ? args[sceneProject + 1] : profileScene;
            string scenePath = savedWorld >= 0 ? null : WorldLoader.ResolveSceneProjectPath(requestedScene);
            do
            {
                using var game = new Viewport(profileFrames >= 0 ? profileFrameCount : smokeTest ? 120UL : null,
                    captureSeasons >= 0 ? args[captureSeasons + 1] : captureFrame >= 0 ? args[captureFrame + 1] : null,
                    visible: !network && captureSeasons < 0, captureSeasons: captureSeasons >= 0, resumeWorld: savedWorld >= 0 ? args[savedWorld + 1] : null,
                    sceneProject: scenePath,
                    profile: profileFrames < 0 ? null : new(args[profileFrames + 1], Array.IndexOf(args, "--profile-pan") >= 0, haulPan,
                        Array.IndexOf(args, "--profile-frame-only") >= 0, profileSpeed,
                        Array.IndexOf(args, "--profile-pipelined") >= 0, Array.IndexOf(args, "--profile-cpu-passes") >= 0, network),
                    forestDetailMode: forestDetail, captureOakTour: oakTour);
                if (plain) game.StartPlain(scenePath, menu, menuSmoke);
                menu = false;   // a scenario started from the menu goes straight into play
                int focus = Array.IndexOf(args, "--focus-tile");
                if (focus >= 0 && focus + 1 < args.Length && int.TryParse(args[focus + 1], out int tile)) game.StartupFocusTile = tile;
                game.HaulCycle = haulCycle;
                game.PickupProbe = pickup;
                game.PaperProbe = paper;
                game.Run();
                scenePath = game.NextSceneProject;
                savedWorld = -1;
            } while (scenePath != null);
        }
    }
}
