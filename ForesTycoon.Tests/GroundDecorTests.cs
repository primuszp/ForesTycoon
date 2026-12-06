namespace ForesTycoon.Tests;

[Collection("Graphics backend")]
public class GroundDecorTests
{
    [Fact]
    public void FloweringMonthsUseTheSameMarchBasedCalendarAsTheHud()
    {
        MeadowFlower[] Blooming(double year)
        {
            int month = new ForestWorkCalendar(year).Month;
            return Enum.GetValues<MeadowFlower>().Where(s => MeadowHerbs.Sample(GameplayProgram.Default, s, month).Bloom > 0).ToArray();
        }
        Assert.Equal([MeadowFlower.SweetViolet, MeadowFlower.Cowslip], Blooming(0));
        Assert.Equal([MeadowFlower.Daisy, MeadowFlower.Buttercup, MeadowFlower.Poppy, MeadowFlower.Yarrow], Blooming(.25));
        Assert.Equal([MeadowFlower.AutumnCrocus, MeadowFlower.Aster], Blooming(7.0 / 12));
        foreach (int month in new[] { 9, 10, 11 }) Assert.Empty(Blooming(month / 12.0));
        Assert.Equal(Blooming(0), Blooming(1));
    }

    [Fact]
    public void MeadowFlowersAndStonesFollowTheGroundToggleAndNewBuildingFootprints()
    {
        var backend = new GraphicsBackendTests.RecordingGraphicsBackend();
        var environment = new RenderEnvironment(backend);
        using var active = environment.Activate();
        using var resources = environment;
        using var terrain = new Terrain(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        terrain.UpdateVisibleTiles(new RenderContext(0, 0, 1, 0, 0, 0, false, false, 1, -60, -45, -100, -100, 100, 100, 10));
        long Draw()
        {
            backend.RangeVerticesDrawn = 0;
            terrain.DrawTerrainBase();
            Assert.Equal(0, backend.RangeVerticesDrawn);
            terrain.DrawGroundDecor();
            return terrain.StaticGpuPayloadBytes;
        }

        terrain.GroundDecor = false;
        long bare = Draw();
        terrain.GroundDecor = true;
        // Sand and grass have the same stone distribution on level ground. Only grass adds flowers.
        terrain.GroundOf = _ => new(.5f, .5f, .5f, 2, 0, 0);
        long sand = Draw();
        Assert.True(sand > bare);
        int stoneVertices = backend.RangeVerticesDrawn;
        terrain.GroundOf = _ => new(.5f, .5f, .5f, 0, 0, 0);
        terrain.InvalidateGround();
        long meadow = Draw();
        Assert.True(meadow > sand);
        int springVertices = backend.RangeVerticesDrawn;
        Assert.True(springVertices > stoneVertices);
        foreach (int month in new[] { 7, 10, 12, 1, 2, 3 })
        {
            terrain.SetHerbSeason(GameplayProgram.Default, month);
            Draw();
            Assert.Equal(0, terrain.StaticTerrainRebuilds);
            for (int frame = 0; terrain.HerbRebuildPending; frame++) { Assert.True(frame < 1000); Draw(); }   // a season change is sliced over frames
            // The hawthorn keeps its woody stems, even after all the flowers and grass have died back.
            Assert.True(backend.RangeVerticesDrawn > stoneVertices);
            if (month is 12 or 1 or 2) Assert.True(backend.RangeVerticesDrawn < springVertices);
        }
        Assert.Equal(springVertices, backend.RangeVerticesDrawn);
        terrain.Map.SetBuildingFootprint(terrain.Map.Tiles.Select(t => t.Id).ToArray());
        Assert.Equal(bare, Draw());
    }

    [Fact]
    public void DendroMeadowFormsHaveStableVariantsAndRespondToSeasonalOrgans()
    {
        var library = new MeadowPlantMesh();
        foreach (var plant in Enum.GetValues<MeadowPlant>())
        for (int seed = 0; seed < MeadowPlantMesh.Variants; seed++)
        {
            var dormant = library.Get(plant, seed, new(0, 0));
            var summer = library.Get(plant, seed, new(1, 1));
            Assert.Same(summer, library.Get(plant, seed + MeadowPlantMesh.Variants, new(1, 1)));
            Assert.Equal(dormant, library.Get(plant, seed, new(0, 0)));
            Assert.InRange(dormant.Length, 3, summer.Length - 3);
            Assert.True(summer.All(v => float.IsFinite(v.Position.LengthSquared) && Math.Abs(v.Normal.LengthSquared - 1) < .001f));
            Assert.NotEqual(summer[0].Position, library.Get(plant, seed + 1, new(1, 1))[0].Position);
        }
        var wood = library.Get(MeadowPlant.Hawthorn, 0, new(0, 0));
        var fruit = library.Get(MeadowPlant.Hawthorn, 0, new(0, 0, 1));
        Assert.True(fruit.Length > wood.Length);
        Assert.DoesNotContain(wood, v => v.Color == 0xff3449a9);
        Assert.Contains(fruit, v => v.Color == 0xff3449a9);
    }

    [Fact]
    public void MeadowMigrationAddsNewSpeciesAndPreservesExistingAuthoring()
    {
        var project = RuleProject.CreateDefault();
        project.Version = 20;
        project.Behaviors.Graphs.RemoveAll(g => g.Hook.StartsWith("herb.yarrow.") || g.Hook.StartsWith("herb.timothy.") || g.Hook.StartsWith("shrub.hawthorn."));
        project.Behaviors.Graphs.RemoveAll(g => g.Hook == "herb.poppy.bloom");
        RuleProjectMigrations.UpgradeProject(project);
        Assert.DoesNotContain(project.Behaviors.Graphs, g => g.Hook == "herb.poppy.bloom");
        var shrub = project.Behaviors.Graphs.Single(g => g.Hook == "shrub.hawthorn.density");
        shrub.Nodes.Single().Value = 0;
        var rules = new GameplayProgram(RuleProject.FromJson(project.ToJson()).Behaviors);
        Assert.Equal(0, MeadowHerbs.SampleUnderstory(rules, 5).ShrubDensity);
        Assert.True(MeadowHerbs.SampleUnderstory(rules, 8).Spike > 0);
        Assert.Equal(0, MeadowHerbs.SampleUnderstory(rules, 1).Blossom);
        Assert.Equal(0, MeadowHerbs.SampleUnderstory(rules, 1).GrassGrowth);
        Assert.True(MeadowHerbs.SampleUnderstory(rules, 10).Fruit > 0);
    }

    [Fact]
    public void ProjectCurvesDriveWinterShootsThenPetalsAndSurviveReload()
    {
        var project = RuleProject.CreateDefault();
        project.Version = 19;
        project.Behaviors.Graphs.RemoveAll(g => g.Hook.StartsWith("herb.") && g.Hook != "herb.poppy.growth");
        var growth = project.Behaviors.Graphs.Single(g => g.Hook == "herb.poppy.growth").Nodes.Single(n => n.Operation == BehaviorOperation.Curve);
        growth.Key = "curve.points(curveInput; 1; 0,25; 12; 0,25)";
        project = GameWorld.NormalizeRuleProject(project);
        Assert.Equal(RuleProject.CurrentVersion, project.Version);
        Assert.Equal(1, project.Behaviors.Graphs.Count(g => g.Hook == "herb.poppy.growth"));

        var backend = new GraphicsBackendTests.RecordingGraphicsBackend();
        var environment = new RenderEnvironment(backend);
        using var active = environment.Activate();
        using var resources = environment;
        using var terrain = new Terrain(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        terrain.GroundOf = _ => new(.5f, .5f, .5f, 0, 0, 0);
        terrain.GroundDecor = true;
        terrain.UpdateVisibleTiles(new RenderContext(0, 0, 1, 0, 0, 0, false, false, 1, -60, -45, -100, -100, 100, 100, 10));
        using var world = new GameWorld(TerrainSettings.Default.WithNodeSize(9, 42), enableRendering: false);
        int Draw()
        {
            backend.RangeVerticesDrawn = 0;
            terrain.SetHerbSeason(world.Forest.Gameplay, 1);
            terrain.DrawTerrainBase();
            // A season change is sliced over frames by a time budget; finish it so a busy machine sees the same result.
            for (int frame = 0; terrain.HerbRebuildPending; frame++) { Assert.True(frame < 1000); terrain.DrawTerrainBase(); }
            backend.RangeVerticesDrawn = 0;
            terrain.DrawGroundDecor();
            return backend.RangeVerticesDrawn;
        }
        int bare = Draw();
        void Apply()
        {
            world.QueueRuleProject(RuleProject.FromJson(project.ToJson()));
            world.ExecutePendingCommands();
        }
        Apply();
        int leaves = Draw();
        Assert.True(leaves > bare);
        Assert.Equal(.25f, MeadowHerbs.Sample(world.Forest.Gameplay, MeadowFlower.Poppy, 1).Growth);
        // Use the curve editor's edit operation and its saved draft as the next live project.
        var editor = new BehaviorEditorState();
        editor.Configure(WorldBehaviorPolicy.Hooks, new(), _ => 0);
        editor.LoadDraft(project.Behaviors);
        void SetCurve(string hook, double level)
        {
            var graph = editor.Draft.Graphs.Single(g => g.Hook == hook);
            var node = graph.Nodes.Single(n => n.Operation == BehaviorOperation.Curve);
            var curve = BehaviorCurves.Read(node.Key);
            curve.Points = new() { (1, level), (12, level) };
            editor.Graphs.EditNode(graph, node, n => n.Key = curve.ToFormula());
            project.Behaviors = editor.Capture();
        }
        SetCurve("herb.poppy.growth", 1);
        Apply();
        float shootTop = float.NegativeInfinity;
        backend.OnGeometryUpload = data => {
            foreach (var vertex in data)
                if (vertex.Color == 0xff39774fu) shootTop = Math.Max(shootTop, vertex.Position.Z); // Poppy stem, excluding winter shrubs.
        };
        Assert.Equal(leaves, Draw());
        float fullHeight = shootTop;
        SetCurve("herb.poppy.growth", .25);
        Apply();
        shootTop = float.NegativeInfinity;
        Assert.Equal(leaves, Draw());
        Assert.True(float.IsFinite(shootTop) && fullHeight > shootTop);
        SetCurve("herb.poppy.bloom", 1);
        Apply();
        int flowering = Draw();
        Assert.True(flowering > leaves);
        project.Behaviors.Graphs.Single(g => g.Hook == "herb.poppy.petals").Nodes.Single().Value = 8;
        Apply();
        Assert.True(Draw() > flowering);
        project.Behaviors.Graphs.RemoveAll(g => g.Hook == "herb.poppy.growth");
        Apply();
        Assert.Equal(bare, Draw());
    }
}
