#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;
using ForesTycoon.Rules;
namespace ForesTycoon.Editor.Core;

internal sealed partial class EditorSceneCommands
{
    internal void Resize(int size) => EditWorld(world => {
        if (size is < WorldScenario.MinimumSize or > WorldScenario.MaximumSize) throw new ArgumentOutOfRangeException(nameof(size));
        if (world.Size == size) return;
        if (world.InitialState != null) throw new InvalidOperationException("A rögzített jelenet mérete nem változtatható.");
        world.Size = size; world.SoilPaint.Clear(); world.HeightPaint.Clear(); world.ForestPaint.Clear(); world.ForestFelling.Clear(); world.Springs.Clear();
        world.StandTreatments?.Clear(); world.Compartments.Clear(); world.Roads.Clear(); world.PassingPlaces.Clear(); world.Railways.Clear();
        world.Sawmills.Clear(); world.IndustryKinds.Clear(); world.Depots.Clear(); world.BuildingFronts = null; world.Sidings = null; world.GameFixtures = null;
    });
    internal void SetRelief(int relief) => EditWorld(world => {
        if (JsonSerializer.Serialize(world.ElevationZones) == JsonSerializer.Serialize(ElevationZoneDefinition.Defaults(world.MaxHeight)))
            world.ElevationZones = ElevationZoneDefinition.Defaults(relief);
        world.MaxHeight = relief;
    });
    internal void SetRollingRelief(bool rolling) => EditWorld(world => world.RollingRelief = rolling);
    internal void PaintSoil(IEnumerable<int> tiles, string soil) => EditWorld(world => {
        foreach (int tile in tiles) world.SoilPaint[tile] = soil;
    });
    internal void PaintForest(IEnumerable<int> eligibleTiles, string species) => EditWorld(world => {
        foreach (int tile in eligibleTiles) {
            world.ForestFelling.Remove(tile);
            world.ForestPaint[tile] = species;
        }
    });
    internal void FellForest(IEnumerable<int> tiles) => EditWorld(world => {
        foreach (int tile in tiles)
            if (!world.ForestFelling.Contains(tile)) world.ForestFelling.Add(tile);
    });
    internal void PaintHeights(IEnumerable<KeyValuePair<int, int>> heights) => EditWorld(world => {
        foreach (var (node, height) in heights) world.HeightPaint[node] = height;
    });
    internal void PaintSprings(IEnumerable<int> tiles, double? rate) => EditWorld(world => {
        foreach (int tile in tiles) {
            if (rate.HasValue) world.Springs[tile] = Math.Round(rate.Value);
            else world.Springs.Remove(tile);
        }
    });
}
