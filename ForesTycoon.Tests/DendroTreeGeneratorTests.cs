using OpenTK.Mathematics;

namespace ForesTycoon.Tests;

public class DendroTreeGeneratorTests
{
    private readonly record struct MeshRequest(TreeShapeSpec Spec, ForestLod Lod) : ITreeMeshRequest;

    private readonly record struct StoppingMeshRequest(TreeShapeSpec Spec, CancellationTokenSource Stop) : ITreeMeshRequest
    {
        public ForestLod Lod
        {
            get {
                Stop.Cancel();
                return ForestLod.Medium;
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ObsoleteMeshBatchStopsWithoutACancellationException(bool stopBeforeStart)
    {
        using var stop = new CancellationTokenSource();
        var oak = new TreeShapeSpec(ForestSpecies.Oak, 42, TreeLifePhase.Sapling, new(.012f, .8f, .24f),
            1, TreeSite.Open, LeafState.Full, .4f);
        var requests = Enumerable.Repeat(new StoppingMeshRequest(oak, stop), 16).ToArray();
        var meshes = new DendroTreeGenerator.Mesh[requests.Length];

        if (stopBeforeStart) stop.Cancel();
        await TreeMeshBatch.StartWorker(requests, meshes, stop.Token);

        int built = meshes.Count(mesh => mesh != null);
        if (stopBeforeStart) Assert.Equal(0, built);
        else Assert.InRange(built, 1, requests.Length - 1);
    }

    [Fact]
    public void BackgroundAndInlineBatchesPreserveTreeOrderAndGeometry()
    {
        var oak = new TreeShapeSpec(ForestSpecies.Oak, 42, TreeLifePhase.Sapling, new(.012f, .8f, .24f),
            1, TreeSite.Open, LeafState.Full, .4f);
        MeshRequest[] input = [new(oak, ForestLod.Medium), new(oak with { Dead = true }, ForestLod.Near)];
        var inline = new DendroTreeGenerator.Mesh[input.Length];
        var scheduled = new DendroTreeGenerator.Mesh[input.Length];
        foreach (bool _ in TreeMeshBatch.Generate(input, inline, synchronous: true)) { }
        foreach (bool _ in TreeMeshBatch.Generate(input, scheduled, synchronous: false)) Thread.Yield();
        Assert.NotEmpty(inline[0].Crown);
        Assert.Empty(inline[1].Crown);
        for (int i = 0; i < inline.Length; i++) {
            Assert.Equal(inline[i].Trunk, scheduled[i].Trunk);
            Assert.Equal(inline[i].Branches, scheduled[i].Branches);
            Assert.Equal(inline[i].Crown, scheduled[i].Crown);
        }
    }

    public static IEnumerable<object[]> JuvenileSpecies => Enum.GetValues<ForestSpecies>()
        .Where(species => species != ForestSpecies.None).Select(species => new object[] { species });

    [Theory]
    [MemberData(nameof(JuvenileSpecies))]
    internal void JuvenileStagesHaveDistinctArchitectureAtTheSameSize(ForestSpecies species)
    {
        var seedling = new TreeShapeSpec(species, 42, TreeLifePhase.Seedling, new(.012f, .8f, .24f),
            1, new TreeSite(.85f), LeafState.Full, .4f);
        var sapling = seedling with { Phase = TreeLifePhase.Sapling };
        var first = DendroTreeGenerator.Generate(seedling, ForestLod.Near);
        var branched = DendroTreeGenerator.Generate(sapling, ForestLod.Near);
        var young = DendroTreeGenerator.Generate(sapling with { Phase = TreeLifePhase.Young }, ForestLod.Near);
        Assert.Empty(first.Branches);
        Assert.NotEmpty(branched.Branches);
        Assert.False(branched.Crown.SequenceEqual(young.Crown));
        foreach (var stage in new[] { seedling, sapling })
        foreach (var lod in Enum.GetValues<ForestLod>())
        {
            var mesh = DendroTreeGenerator.GenerateSeasonal(stage, lod);
            Assert.NotEmpty(mesh.Crown);
            foreach (var vertex in mesh.Crown)
                Assert.True(float.IsFinite(vertex.Position.LengthSquared) && Math.Abs(vertex.Normal.Length - 1) < .0001f);
            if (TreePhenology.Evergreen(species)) continue;
            var winter = DendroTreeGenerator.Generate(stage with { Leaves = LeafState.Bare }, lod);
            Assert.Equal(winter.Trunk, mesh.Trunk);
            Assert.Equal(winter.Branches, mesh.Branches);
            Assert.Empty(winter.Crown);
        }
    }

    public static IEnumerable<object[]> Cases => Enum.GetValues<ForestSpecies>().Where(s => s != ForestSpecies.None)
        .SelectMany(s => Enum.GetValues<TreeLifeStage>().SelectMany(stage => new[] { 0, 42, -1, int.MinValue }
            .Select(seed => new object[] { s, stage, seed })));

    [Trait("Category", "Slow")]
    [Theory]
    [MemberData(nameof(Cases))]
    internal void GeneratedTreeHasClosedFoliageAndFiniteNondegenerateWood(
        ForestSpecies species, TreeLifeStage stage, int seed)
    {
        var size = ForestTreeGrowth.Initial(species, stage == TreeLifeStage.Seedling ? 0.1f : 40, 1);
        var mesh = DendroTreeGenerator.Generate(species, seed, stage, 0.8f, size, 0.7f, ForestLod.Near);
        bool detailedPine = species == ForestSpecies.Pine && stage is TreeLifeStage.Mature or TreeLifeStage.Old;
        Assert.True(mesh.StemCount > 1); Assert.True(mesh.LeafCount > 0);
        Assert.NotEmpty(mesh.Trunk);
        // Sub-pixel limbs are culled; broad-leaved scaffold limbs stay visible under the crown.
        if (species is ForestSpecies.Oak or ForestSpecies.Beech && stage is TreeLifeStage.Mature or TreeLifeStage.Old)
            Assert.NotEmpty(mesh.Branches);
        // Broadleaves keep their 384-point lattice; adult pine distributes a denser budget
        // over many small shoot groups. Whorled conifers retain up to 16 ring sides.
        Assert.InRange(mesh.Crown.Length / 3, 1, detailedPine ? 3200 : 900);
        Assert.InRange((mesh.Trunk.Length + mesh.Branches.Length + mesh.Crown.Length) / 3, 1, detailedPine ? 5200 : 1800);
        var edges = new Dictionary<(Vector3, Vector3), int>();
        var neighbours = new Dictionary<Vector3, HashSet<Vector3>>();
        for (int i = 0; i < mesh.Crown.Length; i += 3)
        {
            Vector3 a = mesh.Crown[i].Position, b = mesh.Crown[i + 1].Position, c = mesh.Crown[i + 2].Position;
            Vector3 face = Vector3.Cross(b - a, c - a);
            Assert.True(face.LengthSquared > 1e-14f);
            Assert.True(Vector3.Dot(face, mesh.Crown[i].Normal + mesh.Crown[i + 1].Normal + mesh.Crown[i + 2].Normal) > 0);
            Edge(a, b); Edge(b, c); Edge(c, a);
        }
        Assert.All(edges.Values, count => Assert.Equal(2, count));
        var reached = new HashSet<Vector3>(); var work = new Stack<Vector3>();
        work.Push(neighbours.Keys.First());
        while (work.TryPop(out var p)) if (reached.Add(p)) foreach (var n in neighbours[p]) work.Push(n);
        if (stage == TreeLifeStage.Seedling)
        {
            // Separate closed blades meet at a node. Different nodes leave the stem visible.
            Assert.True(reached.Count < neighbours.Count);
        }
        else if (LobeCrownMesh.Applies(species, TreeLifePhases.From(stage)) && reached.Count != neighbours.Count)
            AssertOverlappingMasses(mesh.Crown);
        else
            Assert.Equal(neighbours.Count, reached.Count);
        Assert.Equal(size.Height * TreeScale.MetresToWorld, mesh.Crown.Max(v => v.Position.Z), 5);
        foreach (var vertices in new[] { mesh.Trunk, mesh.Branches, mesh.Crown })
        {
            Assert.All(vertices, v => {
                Assert.True(float.IsFinite(v.Position.X + v.Position.Y + v.Position.Z));
                Assert.Equal(1, v.Normal.Length, 4);
                Assert.Equal((uint)(ReferenceEquals(vertices, mesh.Crown)
                    ? TreeScale.CrownSpeciesCode(species) : Terrain.SurfaceSpeciesCode(species)), v.Color >> 24);
            });
            for (int i = 0; i < vertices.Length; i += 3)
                Assert.True(Vector3.Cross(vertices[i+1].Position - vertices[i].Position, vertices[i+2].Position - vertices[i].Position).LengthSquared > 0);
        }
        void Edge(Vector3 a, Vector3 b)
        {
            if (!neighbours.TryGetValue(a, out var ns)) neighbours.Add(a, ns = new()); ns.Add(b);
            if (!neighbours.TryGetValue(b, out ns)) neighbours.Add(b, ns = new()); ns.Add(a);
            if (a.X > b.X || (a.X == b.X && (a.Y > b.Y || (a.Y == b.Y && a.Z > b.Z)))) (a, b) = (b, a);
            edges[(a, b)] = edges.GetValueOrDefault((a, b)) + 1;
        }
    }

    // Close broad-leaved foliage consists of closed masses rather than one shell.
    // A connected intersection graph proves there are no floating foliage balls.
    private static void AssertOverlappingMasses(Vertex[] crown)
    {
        Assert.Equal(0, crown.Length % 60); // 20 triangles per closed icosahedron
        var masses = crown.Chunk(60).ToArray();
        Assert.InRange(masses.Length, 2, 9);
        var centres = masses.Select(m => m.Aggregate(Vector3.Zero, (sum, v) => sum + v.Position) / m.Length).ToArray();
        var reached = new HashSet<int> { 0 };
        bool changed;
        do
        {
            changed = false;
            for (int a = 0; a < masses.Length; a++)
            for (int b = 0; b < masses.Length; b++)
            {
                if (!reached.Contains(a) || reached.Contains(b)) continue;
                Vector3 delta = centres[b] - centres[a]; float distance = delta.Length;
                if (distance > 1e-7f && !Inside(a, b) && !Inside(b, a))
                {
                    var direction = delta / distance;
                    if (Reach(a, direction) + Reach(b, -direction) < distance) continue;
                }
                reached.Add(b); changed = true;
            }
        } while (changed);
        Assert.Equal(masses.Length, reached.Count);

        // Some vertex of one mass lies within all face planes of the other (masses are near-convex).
        bool Inside(int outer, int inner)
        {
            var faces = masses[outer];
            foreach (var vertex in masses[inner])
            {
                bool inside = true;
                for (int i = 0; i < faces.Length && inside; i += 3)
                {
                    Vector3 a = faces[i].Position;
                    Vector3 normal = Vector3.Cross(faces[i + 1].Position - a, faces[i + 2].Position - a);
                    inside = Vector3.Dot(normal, vertex.Position - a) < 0;
                }
                if (inside) return true;
            }
            return false;
        }

        float Reach(int mass, Vector3 direction)
        {
            float reach = float.MaxValue;
            var vertices = masses[mass];
            for (int i = 0; i < vertices.Length; i += 3)
            {
                Vector3 a = vertices[i].Position;
                Vector3 normal = Vector3.Cross(vertices[i + 1].Position - a, vertices[i + 2].Position - a).Normalized();
                float facing = Vector3.Dot(normal, direction);
                if (facing > 1e-6f) reach = Math.Min(reach, Vector3.Dot(normal, a - centres[mass]) / facing);
            }
            return reach;
        }
    }

    [Fact]
    public void MatureOakFoliageRotatesWithItsSkeleton()
    {
        var size = new ForestTreeDimensions(0.85f, 18, 8);
        Vertex[] Build(float yaw) => DendroTreeGenerator.Generate(ForestSpecies.Oak, 42,
            TreeLifeStage.Mature, 1, size, yaw, ForestLod.Near).Crown;
        var source = Build(0); var rotated = Build(1.2f);
        Assert.Equal((2 * 384 - 4) * 3, source.Length); // one closed detailed lattice
        Assert.Equal(source.Length, rotated.Length);
        float c = MathF.Cos(1.2f), s = MathF.Sin(1.2f);
        for (int i = 0; i < source.Length; i++)
        {
            var p = source[i].Position;
            Vector3 expected = new(p.X * c - p.Y * s, p.X * s + p.Y * c, p.Z);
            Assert.InRange((rotated[i].Position - expected).Length, 0, 0.0002f); // float noise of a ~1 unit crown
        }
    }

    [Theory]
    [InlineData(ForestSpecies.Spruce)]
    [InlineData(ForestSpecies.Birch)]
    [InlineData(ForestSpecies.Oak)]
    [InlineData(ForestSpecies.Beech)]
    internal void SeedAgeAndLightChangeStructureAtEqualPhysicalSizeAndReplayIsExact(ForestSpecies species)
    {
        var size = ForestTreeGrowth.Initial(species, 40, 1);
        DendroTreeGenerator.Mesh Build(int seed, TreeLifeStage stage, float light, ForestLod lod = ForestLod.Near) =>
            DendroTreeGenerator.Generate(species, seed, stage, light, size, 0, lod);
        var full = Build(42, TreeLifeStage.Mature, 1);
        Assert.Equal(full.Trunk, Build(42, TreeLifeStage.Mature, 1).Trunk);
        Assert.Equal(full.Branches, Build(42, TreeLifeStage.Mature, 1).Branches);
        Assert.Equal(full.Crown, Build(42, TreeLifeStage.Mature, 1).Crown);
        Assert.False(full.Crown.SequenceEqual(Build(43, TreeLifeStage.Mature, 1).Crown));
        Assert.False(full.Crown.SequenceEqual(Build(42, TreeLifeStage.Young, 1).Crown));
        Assert.False(full.Crown.SequenceEqual(Build(42, TreeLifeStage.Old, 1).Crown));
        var shade = Build(42, TreeLifeStage.Mature, 0.1f);
        Assert.True(shade.StemCount < full.StemCount);
        Assert.True(shade.Crown.Max(v => v.Position.Xy.Length) < full.Crown.Max(v => v.Position.Xy.Length));
        Assert.True(shade.Crown.Min(v => v.Position.Z) > full.Crown.Min(v => v.Position.Z));
        var medium = Build(42, TreeLifeStage.Mature, 1, ForestLod.Medium);
        var far = Build(42, TreeLifeStage.Mature, 1, ForestLod.Far);
        Assert.True(far.Crown.Length < medium.Crown.Length && medium.Crown.Length < full.Crown.Length);
        Assert.InRange((medium.Trunk.Length + medium.Branches.Length + medium.Crown.Length) / 3, 1, 480);
        Assert.Equal(species == ForestSpecies.Spruce ? 20 : 30, far.Crown.Length / 3);
        Assert.Empty(far.Trunk); Assert.Empty(far.Branches);
    }

    [Fact]
    public void GpuStatePublishesContinuousLightWithoutChangingGrowthScales()
    {
        var size = new ForestTreeDimensions(0.3f, 18, 4);
        var tree = new ForestTree(1, 0, ForestSpecies.Oak, 0.5f, 0.5f, 42, -30, 0,
            size, new(0.01f, 0.2f, 0.05f), 0.8f, new(1, 1, 1));
        var sunny = ForestTreeRenderState.Create(tree, size, 0.2);
        var shaded = ForestTreeRenderState.Create(tree with { Resources = new(0.12f, 1, 1) }, size, 0.2);
        Assert.Equal(sunny.Scale, shaded.Scale);
        Assert.Equal(sunny.Rate.Xyz, shaded.Rate.Xyz);
        Assert.Equal(1, sunny.Rate.W); Assert.Equal(0.12f, shaded.Rate.W);
    }

    [Fact]
    public void CrownFollowsLeafPositionsWithoutChangingTopologyBudget()
    {
        Vertex[] Build(Vector3 leaf) => DendroCrownMesh.Build(CrownForm.Oak, 42,
            TreeLifeStage.Mature, 6, 2, 0.7f, 0, new[] { leaf }, 0xffffffff, ForestLod.Near);
        var east = Build(new(1.5f, 0, 4));
        var west = Build(new(-1.5f, 0, 4));
        Assert.Equal(east.Length, west.Length);
        Assert.False(east.SequenceEqual(west));
        Assert.True(east.Max(v => v.Position.X) > west.Max(v => v.Position.X));
    }

    [Fact]
    public void ShrubHasLeafDrivenLowCrownAndBoundedGeometry()
    {
        var size = new ForestTreeDimensions(0.06f, 1.8f, 1.4f);
        var mesh = DendroTreeGenerator.GenerateShrub(42, TreeLifeStage.Mature, 1, size, 0, ForestLod.Near);
        Assert.True(mesh.LeafCount > 0);
        Assert.True(mesh.StemCount > 3);
        Assert.NotEmpty(mesh.Trunk);
        Assert.True(mesh.Crown.Min(v => v.Position.Z) < size.Height * TreeScale.MetresToWorld * 0.15f);
        Assert.True(mesh.Crown.Max(v => v.Position.Xy.Length) * 2 > mesh.Crown.Max(v => v.Position.Z));
        Assert.InRange((mesh.Trunk.Length + mesh.Branches.Length + mesh.Crown.Length) / 3, 1, 640);
        Assert.Equal(mesh.Crown, DendroTreeGenerator.GenerateShrub(42, TreeLifeStage.Mature, 1, size, 0, ForestLod.Near).Crown);
    }

    [Theory]
    [InlineData(0.5f, 1)]
    [InlineData(2f, 1)]
    [InlineData(6f, 1)]
    [InlineData(1f, 0.5f)]
    public void SidesKeepSilhouetteChordErrorWithinTolerance(float radius, float tolerance)
    {
        foreach (var lod in Enum.GetValues<ForestLod>())
        {
            int sides = DendroCrownMesh.Sides(radius, lod, 3, 64, tolerance);
            float pixels = radius * DendroCrownMesh.ReferencePixels(lod);
            Assert.True(sides == 3 || pixels * (1 - MathF.Cos(MathF.PI / sides)) <= tolerance + 1e-4f);
            // Minimal: one side fewer would exceed the tolerance.
            if (sides > 3) Assert.True(pixels * (1 - MathF.Cos(MathF.PI / (sides - 1))) > tolerance);
        }
    }

    [Theory]
    [InlineData(ForestSpecies.Spruce)]
    [InlineData(ForestSpecies.Oak)]
    [InlineData(ForestSpecies.Birch)]
    [InlineData(ForestSpecies.Beech)]
    internal void SmallTreesSpendFewerTrianglesThanLargeOnesInTheSameLod(ForestSpecies species)
    {
        int Triangles(float age) => DendroTreeGenerator.Generate(species, 42, TreeLifeStage.Mature, 0.85f,
            ForestTreeGrowth.Initial(species, age, 1), 0, ForestLod.Near).Crown.Length / 3;
        Assert.True(Triangles(2) < Triangles(80));
    }

    [Theory]
    [InlineData(ForestSpecies.Fir)]
    [InlineData(ForestSpecies.Larch)]
    [InlineData(ForestSpecies.Birch)]
    internal void SeasonalMeshKeepsSummerFoliageAndTheExpectedWinterWood(ForestSpecies species)
    {
        var spec = new TreeShapeSpec(species, 13, TreeLifePhase.Old, ForestTreeGrowth.Initial(species, 80, 1),
            .5f, new TreeSite(.6f), LeafState.Full, .4f);
        foreach (var lod in Enum.GetValues<ForestLod>())
        {
            var summer = DendroTreeGenerator.Generate(spec, lod);
            var winter = TreePhenology.Evergreen(species) ? summer
                : DendroTreeGenerator.Generate(spec with { Leaves = LeafState.Bare }, lod);
            var seasonal = DendroTreeGenerator.GenerateSeasonal(spec, lod);
            Assert.Equal(summer.Crown, seasonal.Crown);
            Assert.Equal(winter.Trunk, seasonal.Trunk);
            Assert.Equal(winter.Branches, seasonal.Branches);
        }
    }

    [Fact]
    public void OldSilverFirReachesFullHeightOnAnOuterShoot()
    {
        var size = new ForestTreeDimensions(.5f, 24, 4);
        var spec = new TreeShapeSpec(ForestSpecies.Fir, 42, TreeLifePhase.Old, size, 1, new TreeSite(1), LeafState.Full, 0);
        var rim = DendroTreeGenerator.Generate(spec, ForestLod.Near).Crown.MaxBy(v => v.Position.Z);
        var leader = DendroTreeGenerator.Generate(spec with { Phase = TreeLifePhase.Young }, ForestLod.Near).Crown.MaxBy(v => v.Position.Z);
        Assert.Equal(size.Height * TreeScale.MetresToWorld, rim.Position.Z, 4);
        Assert.True(rim.Position.Xy.Length > size.CrownRadius * TreeScale.MetresToWorld * .25f);
        Assert.Equal(0f, leader.Position.Xy.Length, 4);
    }

    [Fact]
    public void OldFirHasBroaderUpperWhorlsThanAYoungFirAtTheSameSize()
    {
        float Shoulder(TreeLifeStage stage)
        {
            var crown = DendroCrownMesh.Build(CrownForm.Fir, 42, stage, 6, 2, .9f, 0,
                Array.Empty<Vector3>(), 0xffffffff, ForestLod.Near);
            float widest = crown.Max(v => v.Position.Xy.Length);
            return crown.Where(v => v.Position.Z >= 5.4f).Max(v => v.Position.Xy.Length) / widest;
        }
        Assert.True(Shoulder(TreeLifeStage.Old) > Shoulder(TreeLifeStage.Young) + .30f);
    }

    [Fact]
    public void SpruceCrownIsTieredAndWidestNearItsBase()
    {
        var size = ForestTreeGrowth.Initial(ForestSpecies.Spruce, 60, 1);
        var crown = DendroTreeGenerator.Generate(ForestSpecies.Spruce, 42, TreeLifeStage.Mature, 0.85f, size, 0, ForestLod.Near).Crown;
        var rings = crown.GroupBy(v => MathF.Round(v.Position.Z, 4)).OrderBy(g => g.Key)
            .Select(g => (Z: g.Key, Radius: g.Max(v => v.Position.Xy.Length))).Where(r => r.Radius > 1e-4f).ToArray();
        int tiers = 0;
        for (int i = 1; i < rings.Length; i++) if (rings[i].Radius > rings[i - 1].Radius * 1.1f) tiers++;
        Assert.True(tiers >= 3, $"only {tiers} whorl tiers");
        float bottom = rings[0].Z, top = crown.Max(v => v.Position.Z);
        var widest = rings.MaxBy(r => r.Radius);
        Assert.True((widest.Z - bottom) / (top - bottom) < 0.35f);
    }

    [Fact]
    public void ShrubFormsDifferAndAreDeterministic()
    {
        var size = new ForestTreeDimensions(0.06f, 3f, 1.8f);
        DendroTreeGenerator.Mesh Build(ShrubForm form) =>
            DendroTreeGenerator.GenerateShrub(7, TreeLifeStage.Mature, 0.85f, size, 0, ForestLod.Near, form);
        var hazel = Build(ShrubForm.Hazel);
        var hawthorn = Build(ShrubForm.Hawthorn);
        Assert.Equal(hazel.Crown, Build(ShrubForm.Hazel).Crown);
        Assert.False(hazel.Crown.SequenceEqual(hawthorn.Crown));
        // Hazel: open vase, widest high up. Hawthorn: rounder, widest lower.
        static float WidestAt(Vertex[] crown)
        {
            float top = crown.Max(v => v.Position.Z), bottom = crown.Min(v => v.Position.Z);
            return (crown.MaxBy(v => v.Position.Xy.Length).Position.Z - bottom) / (top - bottom);
        }
        Assert.True(WidestAt(hazel.Crown) > WidestAt(hawthorn.Crown),
            $"widest crown height: hazel {WidestAt(hazel.Crown)}, hawthorn {WidestAt(hawthorn.Crown)}");
        Assert.True(hazel.StemCount > hawthorn.StemCount / 4);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DendroTreeGenerator.GenerateShrub(7, TreeLifeStage.Mature, 1, size, 0, ForestLod.Near, (ShrubForm)9));
    }
}
