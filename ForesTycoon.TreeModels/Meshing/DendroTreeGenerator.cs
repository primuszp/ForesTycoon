using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon.TreeModels
{
    internal enum ShrubForm { Hazel = 1, Hawthorn = 2 }

    // Builds the render meshes of one tree from a TreeShapeSpec: a wood mesh (trunk with root flare
    // and roots, limbs, or the complete leafless branch system) and, while the tree carries leaves,
    // opaque, closed crown surfaces derived from the live leaf positions. Leaves are construction
    // samples only; no leaf cards or alpha cut-outs are ever produced.
    // Species parameters follow docs/tree-generation-literature.md.
    internal static class DendroTreeGenerator
    {
        internal readonly record struct Limb(int First, int Count, Vector3 Collar, Vector3 Tip);
        internal sealed record Mesh(Vertex[] Trunk, Vertex[] Branches, Vertex[] Crown, long StemCount, int LeafCount, Limb[] Limbs = null);

        // One synchronous mesher owns these lists until its output arrays are detached.
        // Parallel tree workers keep independent workspaces. Exceptional large meshes
        // release their backing stores at the end of the build.
        private sealed class WoodWorkspace
        {
            internal readonly List<Vertex> Trunk = new(), Branches = new();
        }
        [ThreadStatic] private static WoodWorkspace idleWood;

        /// <summary>Legacy entry: a healthy, fully leaved tree in an average site at the given light.</summary>
        internal static Mesh Generate(ForestSpecies species, int seed, TreeLifeStage stage,
            float light, ForestTreeDimensions size, float yaw, ForestLod lod, bool includeCrown = true) =>
            Generate(new TreeShapeSpec(species, seed, TreeLifePhases.From(stage), size, includeCrown ? 1 : 0,
                new TreeSite(light), includeCrown ? LeafState.Full : LeafState.Bare, yaw, !includeCrown), lod);

        /// <summary>Legacy entry for the two original shrub forms; shrubs are now ordinary species.</summary>
        internal static Mesh GenerateShrub(int seed, TreeLifeStage stage, float light,
            ForestTreeDimensions size, float yaw, ForestLod lod, ShrubForm form = ShrubForm.Hazel)
        {
            if (!Enum.IsDefined(form)) throw new ArgumentOutOfRangeException(nameof(form));
            return Generate(new TreeShapeSpec(form == ShrubForm.Hazel ? ForestSpecies.Hazel : ForestSpecies.Hawthorn, seed,
                TreeLifePhases.From(stage), size, 1, new TreeSite(light), LeafState.Full, yaw), lod);
        }

        internal static Mesh Generate(in TreeShapeSpec spec, ForestLod lod, TreeSkeleton skeleton = null) => Build(new TreeForm(spec, skeleton), lod);

        // Cached runtime trees keep both their leafy envelope and their winter branch structure.
        // Leaf coverage/colour follows the live GPU calendar, independently of background meshing.
        internal static Mesh GenerateSeasonal(in TreeShapeSpec spec, ForestLod lod, bool processing = false)
        {
            var form = new TreeForm(spec with { Leaves = LeafState.Full });
            return Build(form, lod, winterBranches: processing || !TreePhenology.Evergreen(spec.Species), processing: processing);
        }

        // Recreate a felled stem without building the crown or meshing branches.
        internal static Vertex[] TrunkForCut(in TreeShapeSpec spec, ForestLod lod)
        {
            var form = new TreeForm(spec with { Leaves = LeafState.Full });
            if (spec.Phase is TreeLifePhase.Seedling or TreeLifePhase.Sapling)
                return JuvenileTreeMesh.Build(form, lod).Trunk;
            var trunk = new List<Vertex>();
            TreeWoodMesh.Build(form, lod, false, trunk, new(), new(), trunkOnly: true);
            return trunk.ToArray();
        }

        internal static Mesh Build(TreeForm form, ForestLod lod, bool winterBranches = false, bool processing = false)
        {
            if (form.Spec.Phase is TreeLifePhase.Seedling or TreeLifePhase.Sapling)
                return JuvenileTreeMesh.Build(form, lod);
            var spec = form.Spec; var sk = form.Skeleton;
            bool crowned = form.Foliage > 0 && !spec.Dead;
            var wood = idleWood ?? new WoodWorkspace();
            idleWood = null;
            List<Limb> limbs = processing ? new() : null;
            TreeWoodMesh.Build(form, lod, crowned && !winterBranches, wood.Trunk, wood.Branches, limbs);
            var trunk = wood.Trunk.ToArray();
            var branches = wood.Branches.ToArray();
            wood.Trunk.Clear();
            wood.Branches.Clear();
            if ((long)wood.Trunk.Capacity + wood.Branches.Capacity <= 32768) idleWood = wood;
            Vertex[] crown = Array.Empty<Vertex>();
            if (crowned && LobeCrownMesh.Applies(spec.Species, spec.Phase))
                crown = LobeCrownMesh.Build(form, lod);
            else if (crowned)
            {
                // Only living leaves shape the crown, so dieback opens it up where limbs died.
                var support = new List<Vector3>(sk.Leaves.Length);
                for (int i = 0; i < sk.Leaves.Length; i++)
                    if (!form.Dead[sk.LeafStem[i]]) support.Add(form.ToFrame(sk.Leaves[i]));
                if (support.Count == 0) foreach (var leaf in sk.Leaves) support.Add(form.ToFrame(leaf));
                // The crown applies the site warp itself, so it gets the unwarped support points.
                crown = DendroCrownMesh.Build(DendroCrownMesh.For(spec.Species, spec.Phase), spec.Seed, TreeLifePhases.Coarse(spec.Phase),
                    form.Height, form.CrownRadius, form.CrownFraction, spec.Yaw, support, form.CrownColor, lod,
                    new CrownShaping(form.Foliage, form.Dieback,
                        form.Dieback > 0.45f && spec.Phase >= TreeLifePhase.Old ? Math.Min(0.25f, (form.Dieback - 0.3f) * 0.5f) : 0,
                        form.Warp), senescent: spec.Phase == TreeLifePhase.Senescent);
            }
            return new(trunk, branches, crown, sk.StemCount, sk.LeafTotal, limbs?.ToArray());
        }
    }
}
