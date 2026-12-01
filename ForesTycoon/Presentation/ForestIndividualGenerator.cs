using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon;

internal readonly record struct ForestMeshInput(TreeShapeSpec Spec, TreeSite Site, TreeInstance Stem, ForestLod Lod) : ITreeMeshRequest;
internal delegate void SampleTreeGround(Tile tile, float u, float v, out float x, out float y, out float z);

/// <summary>Resolves published trees into world placements and model inputs without a graphics context.</summary>
internal sealed class ForestIndividualGenerator(TerrainMap map, SampleTreeGround sampleGround = null)
{
    internal static long ShapeKeyOf(in ForestTree tree, double year, in TreeSite site) =>
        (TreeShapeSpec.From(tree, year, site, 0) with { Leaves = LeafState.Full }).ShapeKey;

    internal static int CollectIndividualStems(ForestSystem forest, Tile tile, Span<TreeInstance> output)
    {
        if (!forest.TryGetPresentedPatch(tile.Id, out var patch)) return 0;
        int count = Math.Min(patch.Count, output.Length);
        for (int i = 0; i < count; i++) output[i] = IndividualStem(tile, patch.Trees[i], forest.ForestYear);
        return count;
    }

    private readonly List<(Vector2, float, float)> crownNeighbours = new();

    /// <summary>
    /// Room for one crown among the crowns on its own and the eight surrounding tiles (frozen chunk
    /// snapshot where available, so every LOD shapes the same way). World units.
    /// </summary>
    private CrownSpace CrownSpaceOf(Tile tile, in ForestTree tree, ForestSystem forest,
        Dictionary<int, ForestTreeStore.Patch> snapshots, double year)
    {
        crownNeighbours.Clear();
        var size = tree.At(year);
        TerrainMap.SurfacePoint(tile, tree.U, tree.V, out float x, out float y, out _);
        int column = Math.Clamp((int)MathF.Floor((x + map.Data.OffsetX) / map.TileWidth), 0, map.Settings.TileColumns - 1);
        int row = Math.Clamp((int)MathF.Floor((y + map.Data.OffsetY) / map.TileHeight), 0, map.Settings.TileRows - 1);
        for (int du = -1; du <= 1; du++)
            for (int dv = -1; dv <= 1; dv++)
            {
                int u = column + du, v = row + dv;
                if (u < 0 || v < 0 || u >= map.Settings.TileColumns || v >= map.Settings.TileRows) continue;
                Tile other = map.GetTile(u, v);
                if (!snapshots.TryGetValue(other.Id, out var patch) && !forest.TryGetPresentedPatch(other.Id, out patch)) continue;
                for (int j = 0; j < patch.Count; j++)
                {
                    var neighbour = patch.Trees[j];
                    if (neighbour.Id == tree.Id) continue;
                    var dimensions = neighbour.At(year);
                    TerrainMap.SurfacePoint(other, neighbour.U, neighbour.V, out float nx, out float ny, out _);
                    crownNeighbours.Add((new(nx, ny), dimensions.CrownRadius * TreeScale.MetresToWorld, dimensions.Height));
                }
            }
        return CrownSpace.Measure(new(x, y), size.CrownRadius * TreeScale.MetresToWorld, size.Height,
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(crownNeighbours));
    }

    internal static TreeInstance IndividualStem(Tile tile, in ForestTree tree, double year, SampleTreeGround ground = null)
    {
        ForestTreeDimensions size = tree.At(year);
        TreeModel model = TreeModel.For(tree.Species);
        float scale = size.Height * TreeScale.MetresToWorld / model.TotalHeight;
        float width = size.CrownRadius * TreeScale.MetresToWorld / (model.CrownRadius * scale);
        float crownFraction = TreeLifeStages.CrownFraction(tree.Species,
            TreeLifeStages.Of(tree.Species, tree.Age(year)));
        float crownHeight = size.Height * crownFraction * TreeScale.MetresToWorld;
        float rise = crownHeight / (model.CrownHeight * scale);
        float boleHeight = size.Height * TreeScale.MetresToWorld - crownHeight * (1 - model.CrownDrop);
        // Diorama trunks remain legible; this mapping never changes physical timber volume.
        float trunkScale = size.Diameter * TreeScale.MetresToWorld * 0.85f / model.TrunkRadius;
        (ground ?? TerrainMap.SurfacePoint)(tile, tree.U, tree.V, out float x, out float y, out float z);
        var stand = new ForestStand(tree.Species, tree.Age(year), ForestTree.Volume(size) / 100, tree.Health);
        return new(stand, unchecked((int)tree.Seed), x, y, z, scale,
            ForestTreeStore.Unit(ForestTreeStore.Random(tree.Seed + 11)) * MathF.Tau,
            ForestTreeStore.Unit(ForestTreeStore.Random(tree.Seed + 17)) - 0.5f,
            width, rise, DetailLevel(size.CrownRadius * TreeScale.MetresToWorld), trunkScale, boleHeight / model.TrunkHeight);
    }

    /// <summary>Detail band from the stem's crown radius in world units, not from its scale.</summary>
    private static byte DetailLevel(float crownRadius) =>
        crownRadius >= 0.85f ? (byte)2 : crownRadius >= 0.45f ? (byte)1 : (byte)0;

    internal void AppendMeshRequests(Tile tile, ForestTreeStore.Patch patch, ForestSystem forest,
        Dictionary<int, ForestTreeStore.Patch> snapshots, double year, ForestLod lod,
        bool includeLiving, List<ForestMeshInput> requests)
    {
        if (includeLiving) {
            for (int i = 0; i < patch.Count; i++) {
                ForestTree tree = patch.Trees[i];
                var stem = IndividualStem(tile, tree with { Health = 1 }, year, sampleGround);
                var site = ForestTreeSites.Gap(patch.Trees, patch.Count, i, map.TileWidth / TreeScale.MetresToWorld,
                    map.TileHeight / TreeScale.MetresToWorld, year, ((IForestHabitat)map).GetNormalizedElevation(tile.Id))
                    with { Space = CrownSpaceOf(tile, tree, forest, snapshots, year) };
                var spec = TreeShapeSpec.From(tree, year, site, stem.Yaw) with { Leaves = LeafState.Full };
                requests.Add(new(spec, site, stem, lod));
            }
        }
        if (patch.DeadTrees != null)
            foreach (var dead in patch.DeadTrees) {
                var stem = IndividualStem(tile, dead.Tree, dead.DeathYear, sampleGround);
                var spec = TreeShapeSpec.From(dead.Tree, dead.DeathYear, TreeSite.Open, stem.Yaw, dead: true);
                requests.Add(new(spec, TreeSite.Open, stem, ForestLod.Near));
            }
    }

    internal static ForestCoverageInstance CoverageOf(Tile tile, in ForestTree tree, double year, TreeLifePhase phase, out bool whorled, SampleTreeGround ground = null)
    {
        (ground ?? TerrainMap.SurfacePoint)(tile, tree.U, tree.V, out float x, out float y, out float z);
        var spec = TreeShapeSpec.From(tree, year, TreeSite.Open, 0) with { Leaves = LeafState.Full };
        var bands = spec.Bands;
        var traits = ForestSpeciesTraits.For(tree.Species);
        float fraction = TreeArchitecture.CrownFraction(tree.Species, phase, bands.Light);
        float radiusScale = TreeScale.MetresToWorld * (.74f + .26f * TreeArchitecture.LightResponse(tree.Species, bands.Light01));
        var crownForm = DendroCrownMesh.For(tree.Species, phase);
        whorled = DendroCrownMesh.Whorled(crownForm);
        // A negative profile gives the shared crown its lobe strength. Reuse the
        // detailed model's species/age roundness while keeping the same instance layout.
        float profile = crownForm switch {
            CrownForm.Spruce or CrownForm.Fir or CrownForm.Larch or CrownForm.YoungPine or CrownForm.Juniper => 1,
            CrownForm.Pine => .15f,
            _ => -1 + .65f * LobeCrownMesh.For(tree.Species, phase).GetValueOrDefault().Roundness
        };
        float pigment = ForestTreeVariation.Range(spec.Seed, 601, .90f, 1.08f);
        uint wood = TreeForm.Pack(traits.Bark, tree.Species, pigment);
        uint crown = (TreeForm.Pack(TreeForm.LeafTint(traits.Crown, spec), tree.Species, pigment) & 0xffffffu)
            | (uint)TreeScale.CrownSpeciesCode(tree.Species) << 24;
        var season = ForestSeasonRenderState.Create(spec);
        return new(new(x, y, z, spec.Size.CrownRadius * radiusScale),
            new(spec.Size.Height * TreeScale.MetresToWorld, fraction, spec.Size.Diameter * .5f * TreeScale.MetresToWorld, profile),
            new(tree.AnnualGrowth.CrownRadius * radiusScale, tree.AnnualGrowth.Height * TreeScale.MetresToWorld,
                tree.AnnualGrowth.Diameter * .5f * TreeScale.MetresToWorld, tree.Health),
            Unpack(crown), Unpack(wood), season.Tint, season.Bounds);

        static Vector4 Unpack(uint packed) =>
            new Vector4(packed & 255, (packed >> 8) & 255, (packed >> 16) & 255, packed >> 24) / 255f;
    }
}
