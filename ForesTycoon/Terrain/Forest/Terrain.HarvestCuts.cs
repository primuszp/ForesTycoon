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

    // A processor takes over the living span before the saw moves. Exclude only
    // this tree from the static canopy, including its fog-of-foliage thinning.
    private readonly HashSet<ulong> seized = new(), nextSeized = new();
    internal void TrackProcessorTrees(ForestryLogistics logistics)
    {
        nextSeized.Clear();
        if (logistics != null) foreach (var m in logistics.Machines) {
            if (m.Kind != ForestMachineKind.Harvester) continue;
            var work = m.WorkPresentation.Current ?? WorkAnimationSample.Capture(m, logistics);
            if (work is { State: ForestMachineState.Felling, ProcessorStem: { Standing: true, Id: > 0 } stem })
                nextSeized.Add(stem.Id);
        }
        if (seized.SetEquals(nextSeized)) return;
        seized.Clear();
        seized.UnionWith(nextSeized);
        foreach (var chunk in individualForestChunks.Values) chunk.CutRevision = ulong.MaxValue;
    }

    // Recover the exact input of the visible GPU span before the patch loses this tree.
    // The chunk owns the frozen neighbours, age and light used to shape its crown.
    private (TreeShapeSpec Spec, ForestLod Lod) HarvestModel(Tile tile, ForestTree tree, double year)
    {
        foreach (var draw in drawnForestChunks) {
            var chunk = draw.Geometry;
            if (chunk.Snapshot == null || !chunk.Snapshot.TryGetValue(tile.Id, out var patch)) continue;
            foreach (var slot in chunk.Trees) {
                if (slot.Id != tree.Id) continue;
                var original = patch.Trees[slot.Index];
                var stem = ForestIndividualGenerator.IndividualStem(tile, original, chunk.AnchorYear);
                // The shadow pass comes first and holds coarser chunks than the picture.
                return (TreeShapeSpec.From(original, chunk.AnchorYear, slot.Site, stem.Yaw), chunk.Detail > CurrentForestLod ? chunk.Detail : CurrentForestLod);
            }
        }
        // Reloaded in mid-fall or previously outside the camera, with no resident living span.
        var saved = ForestIndividualGenerator.IndividualStem(tile, tree, year);
        return (TreeShapeSpec.From(tree, year, TreeSite.Open, saved.Yaw), ForestLod.Near);
    }

    // Keep the surviving individuals at their current detail while a replacement mesh is being built.
    // Cached draw spans are in buffer order, including each of the two resident instance streams.
    private readonly Dictionary<ulong, ForestTreeStump> harvestedStumps = new();
    internal bool HasSeizedSpan(ulong id) => seized.Contains(id) && HasMaskedSpan(id);
    internal bool IsFelledTreeMasked(ulong id) => !seized.Contains(id) && HasMaskedSpan(id);
    private bool HasMaskedSpan(ulong id)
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
        if (geometry.EditRevision == geometry.CutRevision && seized.Count == 0) return;
        harvestedStumps.Clear();
        if (geometry.EditRevision != geometry.CutRevision) foreach (var tile in geometry.TileRanges)
            if (forest.TryGetPresentedPatch(tile.TileId, out var patch) && patch.Stumps != null)
                foreach (var stump in patch.Stumps) harvestedStumps[stump.Felled.Id] = stump;
        if (harvestedStumps.Count == 0 && seized.Count == 0) return;
        foreach (var span in geometry.LivingSpans)
            if (harvestedStumps.TryGetValue(span.Id, out var stump)) geometry.Cuts.Add((span, StumpGeometry(tiles[span.Tile], stump)));
            else if (seized.Contains(span.Id)) geometry.Cuts.Add((span, default));
        harvestedStumps.Clear();
    }
}
