using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    partial class Terrain
    {
        internal void VisitGroundTimber(ForestSystem forest, Action<Tile, ForestTreeStore.Patch> draw)
        {
            foreach (var tile in visibleTiles)
                if (forest.TryGetPresentedPatch(tile.Id, out var patch) && (patch.Logs?.Count > 0 || patch.UnattributedTimber > 0)) draw(tile, patch);
        }

        // Keep only the cut base, never the whole tree or its crown, across forest chunk rebuilds.
        private readonly Dictionary<ulong, (uint Seed, Vertex[] Base)> stumpBases = new();
        private readonly Queue<ulong> stumpOrder = new();

        internal HarvestedTree HarvestTree(Tile tile, ForestTree tree, double year)
        {
            var (spec, lod) = HarvestModel(tile, tree, year);
            var held = new HarvestedTree(spec, lod);
            StoreStump(tree, held.Stump(tree, year));
            return held;
        }

        private void StoreStump(ForestTree tree, Vertex[] wood)
        {
            if (!stumpBases.ContainsKey(tree.Id)) {
                if (stumpOrder.Count >= 1024) stumpBases.Remove(stumpOrder.Dequeue());
                stumpOrder.Enqueue(tree.Id);
            }
            stumpBases[tree.Id] = (tree.Seed, wood);
        }

        private Vertex[] StumpGeometry(Tile tile, ForestTreeStump stump)
        {
            var tree = stump.Felled;
            // A save or an off-screen felling has no resident processor mesh.
            if (!stumpBases.TryGetValue(tree.Id, out var cached) || cached.Seed != tree.Seed) {
                var stem = ForestIndividualGenerator.IndividualStem(tile, tree, stump.FelledYear);
                var spec = TreeShapeSpec.From(tree, stump.FelledYear, TreeSite.Open, stem.Yaw);
                var trunk = DendroTreeGenerator.TrunkForCut(spec, ForestLod.Near);
                cached = (tree.Seed, HarvestedTree.SliceStump(trunk, Vector3.One, spec.Size.Height));
                StoreStump(tree, cached.Base);
            }
            ContactPoint(tile, tree.U, tree.V, out float x, out float y, out float z);
            float decay = Math.Clamp((float)stump.DecayProgress, 0, 1);
            var origin = new Vector3(x, y, z - WorldScale.SawHeight * .45f * decay);
            var wood = new Vertex[cached.Base.Length];
            for (int i = 0; i < wood.Length; i++) {
                var v = cached.Base[i];
                v.Position += origin;
                if (decay > 0) v.Color = DecayedWood(v.Color, decay);
                wood[i] = v;
            }
            return wood;
        }

        private static uint DecayedWood(uint color, float decay)
        {
            bool cut = color >> 24 == CutWoodCode;
            uint Channel(int shift, int bark, int grain, int moss)
            {
                int value = (byte)(color >> shift);
                if (!cut) return (uint)Mix(value, bark, decay * .6f);
                return (uint)Mix(Mix(value, grain, decay), moss, Math.Max(0, decay - .45f));
            }
            return (color & 0xff000000u) | Channel(0, 64, 112, 84) | (Channel(8, 70, 104, 112) << 8)
                | (Channel(16, 42, 78, 52) << 16);
        }
    }
}
