namespace ForesTycoon.Tests;

public class HydrologyPublicationTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void CuttingAChannelTransfersStoredWaterFromUpperToLowerPool(bool mirror, bool fed)
    {
        var (map,upper,lower,notch) = TwoPools(mirror,10.5f,fed);
        float volume = map.Hydrology.NodeWaterDepth.Sum();
        Assert.Equal(10.5f,Stage(upper));
        Assert.Equal(5.5f,Stage(lower));
        map.Hydrology.Rebuild();
        Assert.Equal(10.5f,Stage(upper));
        Assert.Equal(5.5f,Stage(lower));
        Assert.NotEmpty(map.EditElevationAtNode(notch.Id,-1,0,1));
        Assert.Equal(9.5f,Stage(upper),4);
        Assert.InRange(Stage(lower),5.51f,9.5f);
        Assert.Equal(volume,map.Hydrology.NodeWaterDepth.Sum(),3);

        var after = map.Capture();
        map.Restore(after);
        map.Hydrology.Rebuild();
        for (int i=0; i<after.WaterDepth.Length; i++)
            Assert.Equal(after.WaterDepth[i],map.Hydrology.NodeWaterDepth[i],4);

        float Stage(Node node) => node.zPos+map.Hydrology.NodeWaterDepth[node.Id];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LowerPoolCannotFloodAHigherHollowAcrossADryChannel(bool fed)
    {
        var (map,upper,lower,notch) = TwoPools(false,0,fed);
        float volume = map.Hydrology.NodeWaterDepth.Sum();
        Assert.NotEmpty(map.EditElevationAtNode(notch.Id,-1,0,1));
        Assert.All(map.Nodes.Where(n => n.U <= notch.U),n => Assert.Equal(0,map.Hydrology.NodeWaterDepth[n.Id]));
        Assert.False(map.HasDynamicWater(map.GetTile(upper.U,upper.V)));
        Assert.Equal(5.5f,map.Hydrology.RestWaterLevel(lower),4);
        Assert.Equal(volume,map.Hydrology.NodeWaterDepth.Sum(),3);
    }

    [Fact]
    public void DeepChannelJoinsBothPoolsAtOneLevelAndPreservesTheirWater()
    {
        int[] profile = {6,5,4,3,4,5,4,3,2,3,4};
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(11,42),
            (u,v) => Math.Min(6,profile[u]+Math.Abs(v-5)));
        var saved = map.Capture();
        map.Restore(saved with { WaterModelVersion=2,
            WaterDepth=map.Nodes.Select(n => Math.Max(0,(n.U<5 ? 8.5f : 5f)-n.zPos)).ToArray() });
        float volume = map.Hydrology.NodeWaterDepth.Sum();
        var channel = Enumerable.Range(4,4).ToDictionary(u => map.GetNode(u,5).Id,_ => 3);
        Assert.NotEmpty(map.ApplyHeightTargets(channel));
        float stage = map.Hydrology.RestWaterLevel(map.GetNode(8,5));
        Assert.InRange(stage,6.01f,7.49f);
        for (int u=3; u<=8; u++) {
            var n = map.GetNode(u,5);
            Assert.True(map.Hydrology.NodeWaterDepth[n.Id] >= map.Settings.MinimumWaterDepth);
            Assert.Equal(stage,map.Hydrology.RestWaterLevel(n),4);
        }
        Assert.Equal(volume,map.Hydrology.NodeWaterDepth.Sum(),4);
        var joined = map.Capture();
        map.Restore(joined);
        map.Hydrology.Rebuild();
        Assert.Equal(joined.WaterDepth,map.Hydrology.NodeWaterDepth);
    }

    [Fact]
    public void SharedDryBankCannotDrawTheLowerPoolUpTowardTheUpperShore()
    {
        int[] profile = {6,5,4,4,5,4,3,4,5,6,6};
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(11,42),
            (u,v) => Math.Min(6,profile[u]+Math.Abs(v-5)));
        var saved = map.Capture();
        map.Restore(saved with { WaterModelVersion=2,
            WaterDepth=map.Nodes.Select(n => Math.Max(0,(n.U<4 ? 9f : 8.5f)-n.zPos)).ToArray() });
        var bank = map.GetNode(4,5);
        Assert.Equal(0,map.Hydrology.NodeWaterDepth[bank.Id]);
        Assert.Equal(9f,map.Hydrology.RestWaterLevel(map.GetNode(3,5)));
        Assert.Equal(8.5f,map.Hydrology.RestWaterLevel(bank));
    }

    [Fact]
    public void RaisingAnEstablishedInletCannotLiftItsSupplyAndReloadCannotRestartIt()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(9,42),
            (u,v) => Math.Min(5,2+Math.Abs(v-4)+Math.Max(0,4-u)));
        var spring = map.GetNode(4,4);
        map.Hydrology.RiverNodeIds.Add(spring.Id);
        map.Hydrology.Rebuild();
        Assert.True(map.Hydrology.NodeWaterDepth[spring.Id]>0);
        Assert.NotEmpty(map.EditElevationAtNode(spring.Id,1,0,1));
        map.Hydrology.Rebuild();
        Assert.Equal(0,map.Hydrology.NodeWaterDepth[spring.Id]);
        map.Restore(map.Capture());
        map.Hydrology.Rebuild();
        Assert.Equal(0,map.Hydrology.NodeWaterDepth[spring.Id]);
    }

    private static (TerrainMap Map, Node Upper, Node Lower, Node Notch) TwoPools(bool mirror,float upperStage,bool fed)
    {
        int[] profile = {7,7,6,5,4,4,5,6,5,4,3,2,2,3,4,5,6};
        int X(int u) => mirror ? 16-u : u;
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17,42).WithMaxHeight(7),
            (u,v) => Math.Min(7,profile[X(u)]+Math.Abs(v-8)));
        var upper = map.GetNode(X(4),8);
        var lower = map.GetNode(X(11),8);
        var saved = map.Capture();
        map.Restore(saved with {
            WaterModelVersion = 2,
            WaterDepth = map.Nodes.Select(n => Math.Max(0,(X(n.U)<7 ? upperStage : 5.5f)-n.zPos)).ToArray(),
            RiverNodes = fed ? (upperStage>0 ? new[]{upper.Id,lower.Id} : new[]{lower.Id}) : Array.Empty<int>()
        });
        return (map,upper,lower,map.GetNode(X(7),8));
    }

    [Fact]
    public void LoweringTheOutletDropsTheWholeFedLakeToTheNextSill()
    {
        int[] profile = {1,2,3,4,3,2,2,2,3,4,5};
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(11,42),
            (u,v) => Math.Min(5,profile[u]+Math.Abs(v-5)));
        var water = map.Hydrology;
        var inlet = map.GetNode(7,5);
        var bottom = map.GetNode(5,5);
        Assert.Equal(0f,water.NodeWaterDepth[bottom.Id]); // Dry upland hollow before it is supplied.
        water.RiverNodeIds.Add(inlet.Id);
        water.Rebuild();
        VerifyLake(7.5f);
        var saved = map.Capture();
        map.Restore(saved with { WaterModelVersion = 0, WaterDepth = new float[saved.WaterDepth.Length] });
        VerifyLake(7.5f); // Old saves recover their lake before a terrain edit.
        Lower(3);
        VerifyLake(5.5f);
        water.RiverNodeIds.Clear();
        water.Rebuild();
        VerifyLake(5.5f); // Water below the sill stays even if the feeder is diverted.
        Lower(3);
        VerifyLake(5.5f); // Two other crests still obstruct this route.
        Lower(2); Lower(4);
        Assert.Equal(0f,water.NodeWaterDepth[map.GetNode(6,4).Id]);
        Assert.InRange(water.NodeWaterDepth[bottom.Id],0,map.Settings.RiverWaterHeight+.0001f);
        Assert.Equal(map.Settings.GroundwaterLevel, water.RestWaterLevel(map.GetNode(0,5)));

        void VerifyLake(float level)
        {
            for (int u=5; u<=7; u++) {
                var node = map.GetNode(u,5);
                Assert.Equal(level,node.zPos+water.NodeWaterDepth[node.Id]);
            }
        }
        void Lower(int u) => Assert.NotEmpty(map.EditElevationAtNode(map.GetNode(u,5).Id,-1,0,1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void IsolatedSavedWaterDropsOnceAndKeepsItsVolumeAcrossReloads(int oldVersion)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(9,42),
            (u,v) => 2 + Math.Min(2, Math.Max(0,Math.Max(Math.Abs(u-4), Math.Abs(v-4))-1)));
        var bottom = map.GetNode(4,4);
        var saved = map.Capture();
        // A diverted feeder left a partially filled lake at 6 m, below its 8 m sill.
        var historical = map.Nodes.Select(n => Math.Max(0f,6f-n.zPos)).ToArray();
        map.Restore(saved with { WaterModelVersion = oldVersion, WaterDepth = historical });
        Assert.Equal(5.5f,map.Hydrology.RestWaterLevel(bottom));
        map.Hydrology.Rebuild();
        map.Restore(map.Capture());
        Assert.Equal(5.5f,map.Hydrology.RestWaterLevel(bottom));
        Assert.Equal(2f,historical[bottom.Id]);
    }

    [Fact]
    public void WaterCrossesAnUnbankedShelfAndStillFeedsTheLakeDownstream()
    {
        int[] bed = {5,4,4,4,3,2,3,2,1};
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(9,42),(u,v) =>
            Math.Min(6,bed[u]+Math.Max(0,Math.Abs(v-4)-(u == 2 ? 1 : 0))));
        var water = map.Hydrology;
        var shelf = map.GetNode(2,4);
        water.RiverNodeIds.Add(shelf.Id);
        water.Rebuild();
        Assert.Equal(0f,water.NodeWaterDepth[shelf.Id]);
        Assert.Equal(5.5f,water.RestWaterLevel(map.GetNode(5,4)));
        Assert.Equal(map.Settings.GroundwaterLevel,water.RestWaterLevel(map.GetNode(8,4)));
    }

    [Fact]
    public void AStreamWithTwoRaisedBanksRetainsItsFlowDepth()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(9,42),(u,v) => 2+Math.Min(2,Math.Abs(v-4)));
        var water = map.Hydrology;
        for (int u=0; u<9; u++) water.RiverNodeIds.Add(map.GetNode(u,4).Id);
        water.Rebuild();
        for (int u=0; u<9; u++) Assert.Equal(map.Settings.RiverWaterHeight,water.NodeWaterDepth[map.GetNode(u,4).Id],4);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void BrushEditNeverRemovesDistantWaterBetweenWorkSlices(int delta)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 1);
        var distant = map.GetNode(1, 1);
        float depth = map.Hydrology.NodeWaterDepth[distant.Id];
        Assert.True(depth > 0);
        var changed = new WorkResult<int[]>();
        int steps = 0;
        foreach (int unit in map.EditElevationAtNodeWork(map.GetNode(8, 8).Id, delta, 1, 1, changed))
        {
            Assert.Equal(depth, map.Hydrology.NodeWaterDepth[distant.Id]);
            steps++;
        }
        Assert.True(steps > 1000);
        Assert.NotEmpty(changed.Value);
        Assert.Equal(depth, map.Hydrology.NodeWaterDepth[distant.Id]);
    }

    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SlicedRebuildKeepsPublishedWaterUntilCompletion(bool cancel)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42),
            (u, v) => u >= 5 && u <= 11 && v >= 5 && v <= 11 ? 0 : 1);
        var hydro = map.Hydrology;
        var depths = hydro.NodeWaterDepth;
        var moisture = hydro.TileMoisture;
        var standing = hydro.StandingWaterTileIds;
        var oldDepths = depths.ToArray();
        var oldMoisture = moisture.ToArray();
        var oldStanding = standing.OrderBy(id => id).ToArray();
        Assert.Contains(depths, depth => depth > 0);
        // Change the input without publishing a new water state.
        foreach (var node in map.Nodes) node.zPos = 10;
        using var work = hydro.RebuildWork().GetEnumerator();
        int steps = 0;
        while (work.MoveNext())
        {
            Assert.Same(depths, hydro.NodeWaterDepth);
            Assert.Same(moisture, hydro.TileMoisture);
            Assert.Same(standing, hydro.StandingWaterTileIds);
            Assert.Equal(oldDepths, hydro.NodeWaterDepth);
            Assert.Equal(oldMoisture, hydro.TileMoisture);
            Assert.Equal(oldStanding, hydro.StandingWaterTileIds.OrderBy(id => id));
            if (++steps == 1000 && cancel) break;
        }
        Assert.True(steps >= 1000);
        if (cancel)
        {
            work.Dispose();
            Assert.Same(depths, hydro.NodeWaterDepth);
            Assert.Equal(oldDepths, hydro.NodeWaterDepth);
        }
        else
        {
            Assert.NotSame(depths, hydro.NodeWaterDepth);
            Assert.NotSame(moisture, hydro.TileMoisture);
            Assert.All(hydro.NodeWaterDepth, depth => Assert.Equal(0f, depth));
        }
    }
}
