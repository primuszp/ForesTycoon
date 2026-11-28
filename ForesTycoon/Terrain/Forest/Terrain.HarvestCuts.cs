using System.Collections.Generic;

namespace ForesTycoon;

partial class Terrain
{
    private readonly record struct TreeDrawSpan(ulong Id, int Tile, int Wood, int WoodCount, int Crown,
        int CrownCount, int Floor, int FloorCount, int Instance, bool Whorled)
    {
        internal (int First, int Count) Range(int part, bool coverage, bool whorled)
        {
            if (coverage) return (Instance, Instance >= 0 && Whorled == whorled ? 1 : 0);
            return part switch { 0 => (Wood, WoodCount), 1 => (Crown, CrownCount), _ => (Floor, FloorCount) };
        }
    }

    // Keep the surviving individuals at their current detail while a replacement mesh is being built.
    // Cached draw spans are in buffer order, including each of the two resident instance streams.
    private readonly Dictionary<ulong, ForestTreeStump> harvestedStumps = new();
    internal bool IsFelledTreeMasked(ulong id)
    {
        foreach (var draw in drawnForestChunks)
            foreach (var cut in draw.Geometry.Cuts)
                if (cut.Span.Id == id) return true;
        return false;
    }
    private void RefreshHarvestCuts(IndividualForestChunk geometry, ForestSystem forest)
    {
        if (geometry.CutRevision == forest.PresentedEditRevision) return;
        geometry.CutRevision = forest.PresentedEditRevision;
        geometry.Cuts.Clear();
        if (geometry.EditRevision == geometry.CutRevision) return;
        harvestedStumps.Clear();
        foreach (var tile in geometry.TileRanges)
            if (forest.TryGetPresentedPatch(tile.TileId, out var patch) && patch.Stumps != null)
                foreach (var stump in patch.Stumps) harvestedStumps[stump.Felled.Id] = stump;
        if (harvestedStumps.Count == 0) return;
        foreach (var span in geometry.LivingSpans)
            if (harvestedStumps.TryGetValue(span.Id, out var stump)) geometry.Cuts.Add((span, stump));
        harvestedStumps.Clear();
    }
}
