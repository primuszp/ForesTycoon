using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon;

internal sealed partial class ForestryLogistics
{
    /// <summary>High seats, feeders and salt licks by tile. Each keeps its tile clear of trees and of everything else.</summary>
    internal readonly Dictionary<int, GameFixtureSite> GameFixtures = new();
    internal int GameFixtureVersion { get; private set; }

    /// <summary>Why nothing for the game fits on a tile, or null.</summary>
    internal string GameFixtureProblem(int tile) =>
        !terrain.IsValidTileId(tile) || terrain.IsNetworkTile(tile) || !terrain.CanCarrySkidTrail(tile) ? "Ide nem fér: út, nyom, épület, rakodó vagy víz van a csempén."
        : forest.IndividualTrees.TryGet(tile, out var patch) && (patch.Count > 0 || patch.Depot > 0) ? "Fátlan csempe kell hozzá: tisztás, vágásterület vagy erdőszél." : null;

    internal void PlaceGameFixture(int tile, GameFixtureSite site) { GameFixtures[tile] = site; GameFixtureVersion++; InvalidateOrderPreviews(); }

    internal void RemoveGameFixtures(IEnumerable<int> tiles)
    {
        foreach (int tile in tiles) if (GameFixtures.Remove(tile)) GameFixtureVersion++;
    }

    /// <summary>Beside a feeder or a salt lick the grazing never runs out.</summary>
    internal bool FeedsGame(int tile)
    {
        if (GameFixtures.Count == 0) return false;
        Span<int> beside = stackalloc int[4];
        foreach (int id in beside[..terrain.GetTileNeighbours(tile, beside)])
            if (GameFixtures.TryGetValue(id, out var site) && site.Kind.Feeds()) return true;
        return false;
    }

    private void RestoreGameFixtures(Dictionary<int, GameFixtureSite> saved)
    {
        GameFixtures.Clear();
        foreach (var (tile, site) in saved ?? new()) {
            CheckpointGuard.Require(terrain.IsValidTileId(tile) && site is { Valid: true } && !terrain.IsNetworkTile(tile) && !terrain.IsBuildingTile(tile) && StackAt(tile) == null, "game fixture");
            GameFixtures.Add(tile, site);
        }
        GameFixtureVersion++;
    }
}
