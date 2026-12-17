using System;
using System.IO;
using System.Linq;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>Inspect the same straight boundary on the two saved five-year oak estates.</summary>
internal sealed class FencePassageProbe(string path, bool expectGap) : IViewProbe
{
    private const int Inside = 136, Outside = 137;
    public float FocusScale => 115;
    public bool PausesOnLoad => true;
    public void SetCamera(IsometricCamera camera) => ProcessorPickupProbe.SetInspectionAngle(camera);
    private int frames;

    public bool Check(GameWorld world, WorldPresentationFrame frame, int width, int height, FixedStepClock clock, Action<Vector3> focus)
    {
        if (frames++ == 0) {
            var parcel = world.Logistics.CompartmentAt(Inside);
            var edge = parcel.Outline.Single(s => s.Tile == Inside && s.V0 == 1 && s.V1 == 1);
            // Cross midway between two posts on this span, at the same ground point in both saves.
            TerrainMap.SurfacePoint(world.Map.Tiles[Inside], edge.U0 + .625f * (edge.U1 - edge.U0), 1, out float x, out float y, out float z);
            Vector3 crossing = new(x, y, z);
            if (!world.Map.TryGetWildlifeDestination(Outside, out var origin) ||
                !world.Map.TryGetWildlifeDestination(Inside, out var target)) throw new InvalidDataException("Unwalkable test edge.");
            var direction = (target - origin).Normalized();
            var animal = new WildlifeSystem.Deer { TileId = Outside, TargetTile = Inside, Position = crossing - direction * .15f,
                Target = crossing + direction, Yaw = MathF.Atan2(direction.Y, direction.X), MovementSpeed = 1, Blend = 1, StepSeconds = .4, Seed = 42 };
            var wildlife = new WildlifeSystem { FenceBlocks = world.Wildlife.FenceBlocks };
            wildlife.Update(0, world.Map, world.Forest, world.Environment);
            wildlife.Advance(animal);
            if (!world.Map.TryGetTileCoordinates(animal.Position.X, animal.Position.Y, out int u, out int v, out _, out _))
                throw new InvalidDataException("Deer left the map.");
            int arrived = world.Map.GetTile(u, v).Id;
            if (arrived != (expectGap ? Inside : Outside)) throw new InvalidDataException($"Unexpected crossing result: {arrived}");
            Console.WriteLine($"tick={world.SimulationTick} edge={Outside}->{Inside} deer={arrived} crossing={crossing}");
            world.Graphics.ShowPlantations = false;
            world.Graphics.ShowGrid = false;
            world.Graphics.InspectGrid = false;
            focus(crossing + Vector3.UnitZ * WorldScale.MetresToWorld);
        }
        if (frames < 30) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
        FramebufferCapture.SavePng(path, width, height);
        return true;
    }
}
