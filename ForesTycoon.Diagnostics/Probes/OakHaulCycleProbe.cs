using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>Trace the shipped prescription using only the inventory and tree patches available to the renderer.</summary>
internal sealed class OakHaulCycleProbe(string directory, bool inspectStand = false, bool inspectHandling = false) : IViewProbe
{
    private readonly HashSet<string> seen = new();
    private readonly Stopwatch timer = Stopwatch.StartNew();
    private readonly HashSet<ulong> retained = new();
    private bool initialized;
    private const double Epsilon = .0001;

    private ulong? requestedAt;
    internal const float InspectionScale = 36;
    public bool HidesTileHighlight => inspectStand;
    public float FocusScale => inspectHandling ? 92 : InspectionScale;
    public void SetCamera(IsometricCamera camera)
    {
        if (!inspectHandling) { ProcessorPickupProbe.SetInspectionAngle(camera); return; }
        camera.Yaw = camera.TargetYaw = contactStage < 2 ? -34 : -42;
        while (camera.Tilt > -60) camera.StepTilt(1);
    }
    private int inspectionFrames;
    private int contactStage;

    public bool Check(GameWorld world, WorldPresentationFrame frame, int width, int height, FixedStepClock clock = null, Action<Vector3> focus = null)
    {
        if (inspectStand) return CaptureStand(world, frame, width, height, clock, focus);
        var logistics = world.Logistics;
        var site = logistics.Sites.Single();
        var inventory = frame.Timber;
        var harvester = logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        var hauler = logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        var processor = harvester.WorkPresentation.Current.GetValueOrDefault();
        var forwarder = hauler.WorkPresentation.Current.GetValueOrDefault();
        var mill = inventory.Mills[logistics.Mills.Single().TileId];
        double onTruck = inventory.Trucks.Values.Sum(t => t.Volume);
        foreach (var vehicle in world.VehicleState.Vehicles)
            if (vehicle.LocalCargo && inventory.Trucks.TryGetValue(vehicle.Id, out var load) &&
                Math.Abs(load.Fill * vehicle.CargoCapacity - load.Volume) > Epsilon)
                throw new InvalidDataException("Truck load geometry disagrees with its published volume.");
        double ground = 0, felled = 0;
        var living = new HashSet<ulong>();
        int cut = 0;
        int groundTile = -1;
        foreach (int tile in site.Tiles) {
            if (!world.Forest.TryGetPresentedPatch(tile, out var patch)) throw new InvalidDataException("Lost oak patch.");
            ground += patch.Depot;
            if (patch.Depot > 0) groundTile = tile;
            for (int i = 0; i < patch.Count; i++) living.Add(patch.Trees[i].Id);
            if (patch.Stumps == null) continue;
            foreach (var stump in patch.Stumps) {
                if (!site.MarkedTrees.Contains(stump.Felled.Id)) continue;
                cut++;
                felled += ForestTree.Volume(stump.Felled.Dimensions);
            }
        }
        if (!initialized) {
            retained.UnionWith(living.Except(site.MarkedTrees));
            initialized = true;
        }
        if (!retained.IsSubsetOf(living) || site.MarkedTrees.Count(id => living.Contains(id)) + cut != site.MarkedTrees.Count)
            throw new InvalidDataException("Thinning changed a retained tree or lost a marked stem.");
        double source = inventory.Stacks[logistics.Stacks[0].Tile], road = inventory.Stacks[logistics.Stacks[1].Tile];
        double inTransit = ground + processor.Cargo + source + forwarder.HeldVolume + forwarder.Cargo + road + onTruck;
        if (Math.Abs(felled - inTransit - mill.Received) > Epsilon || Math.Abs(mill.Received - mill.Processed - mill.Stock) > Epsilon)
            throw new InvalidDataException($"Unbalanced timber at tick {world.SimulationTick}: cut={felled:R}, in transit={inTransit:R}, mill={mill.Received:R}.");
        bool done = cut == site.MarkedTrees.Count && inTransit < Epsilon && mill.Received > 0;
        if (inspectHandling && directory != null && focus != null) {
            if (timer.Elapsed.TotalMinutes > 4) throw new TimeoutException("Timber handling did not finish.");
            string shot = contactStage switch {
                0 when processor.ProcessorStem is { Standing: true, GripTime: >= 1.7 } => "01-grip",
                1 when processor.ProcessorStem is { FallRemaining: > 0 and < .75 } => "02-cut",
                2 when processor.Cargo > .5 && processor.State == ForestMachineState.Driving => "03-carry",
                3 when processor.Held && processor.Phase(processor.Time) >= .5 => "04-landing",
                4 when forwarder.HeldVolume > .6f && forwarder.Phase(forwarder.Time) >= .46 => "05-lift",
                5 when forwarder.Held && forwarder.Phase(forwarder.Time) >= .71 => "06-bunk",
                6 when forwarder.State == ForestMachineState.Driving && forwarder.Cargo > 0 => "07-loaded",
                7 when forwarder.State == ForestMachineState.Unloading && forwarder.HeldVolume > .6f && forwarder.Phase(forwarder.Time) >= .5 => "08-unload",
                _ => null
            };
            if (shot != null) {
                if (inspectionFrames++ == 0) {
                    var m = contactStage < 4 ? harvester : hauler;
                    var point = frame.Emitters.First(e => e.Id == m.Id).Position;
                    if (contactStage < 2 && processor.ProcessorStem is { } stem) point = (point + stem.Point) * .5f;
                    if (contactStage >= 4 && m.Presentation.Current?.State.Units[0] is { } axle)
                        point -= new Vector3((float)Math.Cos(axle.Yaw), (float)Math.Sin(axle.Yaw), 0) * 1.1f;
                    focus(point + Vector3.UnitZ * .7f);
                    return false;
                }
                if (inspectionFrames < 3) return false;
                Directory.CreateDirectory(directory);
                FramebufferCapture.SavePng(Path.Combine(directory, shot + ".png"), width, height);
                Console.WriteLine(FormattableString.Invariant($"{shot} tick={world.SimulationTick} cut={cut} processor={processor.Cargo:F5} landing={source:F5} held={forwarder.HeldVolume:F5} forwarder={forwarder.Cargo:F5}"));
                inspectionFrames = 0;
                contactStage++;
            }
            if (done && contactStage != 8) throw new InvalidDataException($"Missing timber handling stage {contactStage + 1}.");
            if (done) Console.WriteLine(FormattableString.Invariant($"Delivered tick={world.SimulationTick} cut={cut} felled={felled:F5} mill={mill.Received:F5} inTransit={inTransit:F5}"));
        }
        else if (directory != null) {
            Stage("01-standing", cut == 0);
            Stage("02-stump-and-ground", cut > 0 && ground > 0, tile: groundTile);
            Stage("03-processor", processor.Cargo > 0, actor: harvester.Id);
            Stage("04-forest-stack", source > 0, tile: logistics.Stacks[0].Tile);
            Stage("05-grapple", forwarder.Held, actor: hauler.Id);
            Stage("06-forwarder", forwarder.Cargo > 0 && !forwarder.Held, actor: hauler.Id);
            Stage("07-road-stack", road > 0, tile: logistics.Stacks[1].Tile);
            if (logistics.Trucks[0].Vehicle is { } truck)
                Stage("08-truck", seen.Contains("07-road-stack") && onTruck >= 1, actor: ActorPresentationEvents.TruckId(truck));
            Stage("09-mill", done, tile: logistics.Mills[0].TileId);
            if (timer.Elapsed.TotalMinutes > 4) throw new TimeoutException("Oak haul did not finish within four minutes.");
            if (done && seen.Count != 9) throw new InvalidDataException("Incomplete visual trace: " + string.Join(", ", seen));
        }
        if (!done && clock != null && requestedAt != clock.Tick) {
            // Sample each published tick once in both windows, including brief crane and truck transfers.
            // Manual ticks drive the probe while unpaused presentation keeps the machine audio active.
            clock.Speed = 0;
            clock.IsPaused = false;
            requestedAt = clock.Tick;
            clock.RequestTick();
        }
        return done;

        void Stage(string name, bool reached, int tile = -1, long? actor = null)
        {
            if (!reached || seen.Contains(name)) return;
            Vector3 point = default;
            if (actor is long id) {
                var source = frame.Emitters.FirstOrDefault(e => e.Id == id);
                if (source.Event == null) return;
                point = source.Position;
            }
            else if (tile >= 0) world.Map.TryGetTileCenter(tile, out point);
            seen.Add(name);
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, name + ".png");
            if (tile < 0 && actor == null) FramebufferCapture.SavePng(path, width, height);
            else {
                // Crop the pixels just presented by this host, retaining the camera, lens and detail.
                var view = frame.View;
                var p = Vector3.TransformPosition(point, frame.Orientation);
                int w = Math.Min(width, 600), h = Math.Min(height, 400);
                int x = (int)((p.X - view.ViewMinX) * width / (view.ViewMaxX - view.ViewMinX));
                int y = (int)((p.Y - view.ViewMinY) * height / (view.ViewMaxY - view.ViewMinY));
                FramebufferCapture.SavePng(path, w, h, Math.Clamp(x - w / 2, 0, width - w), Math.Clamp(y - h / 2, 0, height - h));
            }
            Console.WriteLine(FormattableString.Invariant($"{name} tick={frame.View.SimulationTick} cut={cut} volume={felled:F5} ground={ground:F5} processor={processor.Cargo:F5} forestStack={source:F5} grapple={forwarder.HeldVolume:F5} forwarder={forwarder.Cargo:F5} roadStack={road:F5} truck={onTruck:F5} mill={mill.Received:F5} millStock={mill.Stock:F5} processed={mill.Processed:F5}"));
        }
    }

    private bool CaptureStand(GameWorld world, WorldPresentationFrame frame, int width, int height, FixedStepClock clock, Action<Vector3> focus)
    {
        if (timer.Elapsed.TotalMinutes > 2) throw new TimeoutException("Oak inspection did not settle.");
        clock.IsPaused = true;
        world.Map.TryGetTileCenter(world.Logistics.Sites.Single().Tiles[0], out var center);
        center.Z += 2;
        if (inspectionFrames++ == 0) {
            world.Graphics.ForestQuality.Mode = ForestDetailMode.FixedMedium;
            focus(center);
            return false;
        }
        if (inspectionFrames < 3 || world.CurrentForestLod != ForestLod.Medium || !world.GetForestFrameWorkload().Ready) return false;
        var view = frame.View;
        var target = Vector3.TransformPosition(center, frame.Orientation);
        double dx = (view.ViewMinX + view.ViewMaxX) * .5 - target.X;
        double dy = (view.ViewMinY + view.ViewMaxY) * .5 - target.Y;
        if (Math.Abs(dx) + Math.Abs(dy) > .01 || Math.Abs(view.PixelsPerWorldUnit - InspectionScale) > .01
            || view.CameraYaw != 0 || view.CameraTilt != -30)
            throw new InvalidDataException($"Incorrect oak inspection camera: offset=({dx}, {dy}), zoom={view.PixelsPerWorldUnit}, angles=({view.CameraYaw}, {view.CameraTilt}).");
        const int w = 960, h = 640;
        if (width < w || height < h) throw new InvalidDataException("The oak inspection requires a 960 × 640 framebuffer.");
        Directory.CreateDirectory(directory);
        FramebufferCapture.SavePng(Path.Combine(directory, "oak-inspection.png"), w, h, (width - w) / 2, (height - h) / 2);
        Console.WriteLine($"Oak inspection tick={view.SimulationTick} center={center} yaw={view.CameraYaw} tilt={view.CameraTilt} px/unit={view.PixelsPerWorldUnit}.");
        return true;
    }
}
