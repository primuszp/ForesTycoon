using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>Real editor felling followed by a normal processor order in a saved oak stand.</summary>
internal sealed class ProcessorPickupProbe(string directory) : IViewProbe
{
    private readonly Stopwatch timer = Stopwatch.StartNew();
    private Dictionary<ulong, float> before;
    private ulong expected;
    private Vector3 butt;
    private double initialDistance;
    private float cargoBefore;
    private int tile;
    private ulong? requestedAt;

    internal static void SetInspectionAngle(IsometricCamera camera)
    {
        camera.Yaw = camera.TargetYaw = 0;
        while (camera.Tilt < -30) camera.StepTilt(-1);
    }

    internal static string CreateScene(string directory)
    {
        using var world = WorldLoader.CreateStart(WorldLoader.ResolveSceneProjectPath(OakHaulScenario.ScenePath), enableRendering: false);
        Prepare(world);
        var project = world.RuleProjectDocument;
        project.World = WorldLoader.CaptureScenario(world);
        project.World.Name = "Tölgyes – egyedi rönkfelvétel";
        Directory.CreateDirectory(directory);
        string path = Path.GetFullPath(Path.Combine(directory, "ronkfelvetel.project.json"));
        File.WriteAllText(path, project.ToJson());
        return path;
    }

    internal static void Prepare(GameWorld world)
    {
        var site = world.Logistics.Sites.Single();
        int tile = site.Tiles.First(id => world.Forest.IndividualTrees.TryGet(id, out var p) && p.Count >= 3);
        // Open the adjoining canopy with the normal editor operation so the camera sees the stems.
        int rows = world.Map.Settings.TileRows;
        var clearing = world.Map.Tiles.Where(t => Math.Abs(t.Id / rows - tile / rows) <= 1 &&
            Math.Abs(t.Id % rows - tile % rows) <= 1).Select(t => t.Id);
        SimulationWork.Complete(world.Forest.FellForEditorWork(clearing));
        world.Forest.IndividualTrees.TryGet(tile, out var patch);
        var mapTile = world.Map.Tiles[tile];
        var machine = world.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        // Start just out of reach of a log other than the oldest, facing it from inside the cell.
        for (int u = 1; u < 20; u++)
            for (int v = 1; v < 20; v++) {
                TerrainMap.SurfacePoint(mapTile, u / 20f, v / 20f, out float x, out float y, out _);
                Vector2 at = new(x, y);
                var nearest = patch.Logs.MinBy(log => (world.Map.GroundLogPlacement(mapTile, log).Butt.Xy - at).LengthSquared);
                var offset = world.Map.GroundLogPlacement(mapTile, nearest).Butt.Xy - at;
                double distance = offset.Length / WorldScale.MetresToWorld;
                if (nearest.Tree.Id == patch.Logs[0].Tree.Id || distance < ForestryLogistics.ProcessorReach + 1 ||
                    distance > ForestryLogistics.ProcessorReach + 3) continue;
                machine.Site = site;
                machine.Path = [tile];
                machine.PathPosition = machine.PreviousPathPosition = 0;
                machine.State = machine.Goal = ForestMachineState.Felling;
                machine.SteeringDriver = new(new VehicleKinematics(VehicleGeometryProfiles.Machine(machine.Tuning, machine.Kind),
                    new(x / WorldScale.MetresToWorld, y / WorldScale.MetresToWorld), Math.Atan2(offset.Y, offset.X)));
                machine.Target = world.Logistics.Stacks[0];
                return;
            }
        throw new InvalidDataException("No distinct processor approach in the test stand.");
    }

    public float FocusScale => 75;
    public void SetCamera(IsometricCamera camera) => SetInspectionAngle(camera);

    public bool Check(GameWorld world, WorldPresentationFrame frame, int width, int height, FixedStepClock clock, Action<Vector3> focus)
    {
        if (timer.Elapsed.TotalMinutes > 2) throw new TimeoutException("Processor did not reach the selected stem.");
        clock.IsPaused = true;
        var machine = world.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        var pose = machine.Presentation.Current.State;
        var work = machine.WorkPresentation.Current.Value;
        var axle = pose.Units[0].Axle;
        if (before == null) {
            tile = machine.Tile;
            world.Forest.TryGetPresentedPatch(tile, out var initial);
            before = initial.Logs.ToDictionary(l => l.Tree.Id, l => l.Volume);
            var nearest = initial.Logs.MinBy(log => Distance(world.Map.GroundLogPlacement(world.Map.Tiles[tile], log).Butt));
            expected = nearest.Tree.Id;
            butt = world.Map.GroundLogPlacement(world.Map.Tiles[tile], nearest).Butt;
            initialDistance = Distance(butt);
            cargoBefore = work.Cargo;
            if (before.Count < 2 || expected == initial.Logs[0].Tree.Id || initialDistance <= ForestryLogistics.ProcessorReach)
                throw new InvalidDataException("Ambiguous starting position.");
            focus(butt);
            Console.WriteLine(FormattableString.Invariant($"tile={tile} nearest={expected} distance={initialDistance:F3}m"));
            return false;
        }
        world.Forest.TryGetPresentedPatch(tile, out var patch);
        var after = patch.Logs.ToDictionary(l => l.Tree.Id, l => l.Volume);
        foreach (var (id, volume) in before)
            if (id != expected && after.GetValueOrDefault(id) != volume)
                throw new InvalidDataException($"Picked up neighbouring log {id} instead of {expected}.");
        double distanceNow = Distance(butt);
        if (distanceNow > ForestryLogistics.ProcessorReach && (work.Cargo != cargoBefore || after[expected] != before[expected]))
            throw new InvalidDataException("Remote pickup.");
        float taken = before[expected] - after.GetValueOrDefault(expected);
        if (taken < before[expected] * .5f) {
            if (requestedAt == null) Save("01-kozelites");
            if (requestedAt != clock.Tick) { clock.RequestTime(clock.StepSeconds); requestedAt = clock.Tick; }
            return false;
        }
        if (distanceNow >= initialDistance || distanceNow > ForestryLogistics.ProcessorReach || work.ProcessorStem?.Id != expected ||
            Math.Abs(work.Cargo - cargoBefore - taken) > .0001)
            throw new InvalidDataException($"Processor mismatch: tick={clock.Tick} distance={distanceNow:R} target={work.ProcessorStem?.Id} cargo={work.Cargo:R} taken={taken:R}.");
        Save("02-felvetel");
        foreach (var (id, volume) in before)
            Console.WriteLine(FormattableString.Invariant($"tree={id} before={volume:F6} after={after.GetValueOrDefault(id):F6}"));
        Console.WriteLine(FormattableString.Invariant($"tick={frame.View.SimulationTick} pickup={expected} distance={distanceNow:F3}m cargoGain={work.Cargo - cargoBefore:F6}"));
        return true;

        double Distance(Vector3 p) => (new PlanPoint(p.X / WorldScale.MetresToWorld, p.Y / WorldScale.MetresToWorld) - axle).Length;
        void Save(string name) => FramebufferCapture.SavePng(Path.Combine(directory, name + ".png"), width, height);
    }
}
