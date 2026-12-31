using ForesTycoon.Rules;

namespace ForesTycoon.Tests;

/// <summary>The contract lorries of the plants with a receiving lane: they come empty, load at one stand, unload at the other and leave.</summary>
[SpeciesBook]
public sealed class ContractLorryTests
{
    private const int Side = 24;
    private static int At(int u, int v) => u * Side + v;

    /// <summary>Lets the lorries on the road arrive while the plants stand still.</summary>
    internal static void Arrive(SimulationWorld world)
    {
        for (int i = 0; i < 20000 && world.VehicleState.Count > 0; i++) { world.VehicleState.Update(1d / 30); world.Logistics.Update(1e-9); }
        Assert.Empty(world.VehicleState.Vehicles);
    }

    private static SimulationWorld Estate(params (ForestIndustry Kind, int Tile)[] plants) => Estate(RoadPaving.Asphalt, plants);
    private static SimulationWorld Estate(RoadPaving paving, params (ForestIndustry Kind, int Tile)[] plants)
    {
        var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(Side + 1, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(At(0, 11), At(Side - 1, 11), paving);
        foreach (var (kind, tile) in plants) {
            var placed = new WorkResult<bool>();
            SimulationWork.Complete(world.Logistics.PlaceMillWork(tile, placed, kind));
            Assert.True(placed.Value, world.Logistics.Status);
            Assert.NotNull(world.Logistics.MillAt(tile).Lane);
        }
        Assert.True(world.Logistics.PlaceDepot(At(0, 8)), world.Logistics.Status);
        return world;
    }

    public static TheoryData<ForestIndustry, ForestIndustry, string> Chains() => new() {
        { ForestIndustry.CoalMine, ForestIndustry.PowerPlant, nameof(IndustrySupply.Coal) }, { ForestIndustry.KaolinPit, ForestIndustry.PaperMill, nameof(IndustrySupply.Kaolin) },
        { ForestIndustry.ChemicalWorks, ForestIndustry.PaperMill, nameof(IndustrySupply.Chemicals) }, { ForestIndustry.TimberMerchant, ForestIndustry.Sawmill, nameof(IndustrySupply.Export) },
        { ForestIndustry.PrintWorks, ForestIndustry.PaperMill, nameof(IndustrySupply.Export) } };

    [Theory]
    [MemberData(nameof(Chains))]
    public void ALorryFetchesUnloadsAndLeavesWithoutStandingOnThePublicRoad(ForestIndustry partner, ForestIndustry plant, string goods)
    {
        var cargo = Enum.Parse<IndustrySupply>(goods);
        using var world = Estate((partner, At(6, 13)), (plant, At(15, 13)));
        var l = world.Logistics; var map = world.Map;
        var (other, mill) = (l.MillAt(At(6, 13)), l.MillAt(At(15, 13)));
        int load = l.ContractSize;
        bool export = cargo == IndustrySupply.Export;
        other.Output = load; if (export) mill.Output = load;
        world.QueueIndustrySupply(mill.TileId, cargo); world.ExecutePendingCommands();
        var lorry = Assert.Single(world.VehicleState.Vehicles);
        Assert.Equal((FreightLeg.Collect, 0f), (lorry.Freight.Leg, lorry.CargoAmount));
        Assert.Equal((load, 0), (l.InTransit(mill.TileId, cargo), other.SourceStock));
        int from = Assert.Single(map.FindNetworkDocks((export ? mill : other).Footprint)), to = Assert.Single(map.FindNetworkDocks((export ? other : mill).Footprint));

        var stages = new List<string>();
        for (int tick = 0; tick < 12000 && world.VehicleState.Count > 0; tick++) {
            string stage = lorry.LocalCargo ? lorry.TransportState.ToString() : lorry.Freight.Leg.ToString();
            if (stages.Count == 0 || stages[^1] != stage) { stages.Add(stage); DemolitionTests.AssertSaves(world); }
            if (lorry.LocalCargo) Assert.Equal(lorry.TransportState == VehicleTransportState.Loading ? from : to, lorry.Route[lorry.TransportState == VehicleTransportState.Loading ? 0 : ^1]);
            Assert.True(lorry.SteeringBlockedReason == null, lorry.SteeringBlockedReason);
            Assert.False(lorry.Kinematics?.Turning == true, "turns round at tick " + tick);
            // Nothing arrives before it is unloaded.
            if (lorry.CargoAmount > 0 || lorry.Freight.Leg == FreightLeg.Collect) Assert.Equal(0, export ? mill.Shipped : mill.SupplyLevel(cargo));
            world.Update(1d / 30);
        }
        Assert.Equal(["Collect", "Loading", "Haul", "Unloading", "Leave"], stages);
        Assert.Empty(world.VehicleState.Vehicles);
        Assert.Equal(load, export ? mill.Shipped : mill.Processed + mill.SupplyLevel(cargo) + mill.Output);
        if (export) Assert.True(l.Income > 0);
        Assert.True(mill.Accounts.Freight > 0);
    }

    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(ForestIndustry.KaolinPit, ForestIndustry.PaperMill, false)] [InlineData(ForestIndustry.KaolinPit, ForestIndustry.PaperMill, true)]
    [InlineData(ForestIndustry.TimberMerchant, ForestIndustry.Sawmill, false)] [InlineData(ForestIndustry.TimberMerchant, ForestIndustry.Sawmill, true)]
    public void TimberAndGoodsShareTheStands(ForestIndustry partner, ForestIndustry plant, bool macadam)
    {
        using var world = Estate(macadam ? RoadPaving.Macadam : RoadPaving.Asphalt, (partner, At(5, 13)), (plant, At(14, 13)));
        var l = world.Logistics; var (other, mill) = (l.MillAt(At(5, 13)), l.MillAt(At(14, 13)));
        foreach (int landing in new[] { At(11, 12), At(21, 12) }) {
            Assert.True(l.PlaceStack(landing), l.Status);
            var stack = l.StackAt(landing);
            stack.Add(400, 40000);
            l.AddFleetVehicle(l.Depots[0], FleetVehicleType.Truck);
            Assert.True(l.AssignTruck(l.Trucks[^1], stack, mill.TileId), l.Status);
            l.Trucks[^1].RepeatHaul = true;
        }
        int orders = 0;
        for (int tick = 0; tick < 15000; tick++) {
            // A lorry a minute, nearly three times what a source gives. Twice that starves a landing right beside a lane with a single stand.
            if (tick % 1800 == 0) {
                other.Output = other.Shipped + l.ContractSize; mill.Output = mill.Shipped + 100;
                mill.Kaolin = mill.Chemicals = 0;
                var cargo = tick % 3600 == 0 && plant == ForestIndustry.PaperMill ? IndustrySupply.Kaolin : IndustrySupply.Export;
                int before = l.InTransit(mill.TileId, cargo);
                world.QueueIndustrySupply(mill.TileId, cargo);
                world.ExecutePendingCommands();
                Assert.True(l.InTransit(mill.TileId, cargo) == before + l.ContractSize, l.Status);
                orders++;
            }
            world.Update(1d / 30);
            Assert.True(world.VehicleState.Vehicles.All(v => v.TrafficWait < 240), Report());
        }
        Assert.True(mill.Received >= 75, $"{mill.Received} m³ of timber");
        Assert.True(mill.Accounts.Freight > 0 && world.VehicleState.Vehicles.Count(v => v.Freight != null) < orders / 2, Report());
        DemolitionTests.AssertSaves(world);

        string Report() => $"{mill.Accounts.Freight:0.0} eFt, {l.Status}" + string.Concat(world.VehicleState.Vehicles.Select(v => {
            v.GetSegment(v.RoutePosition, out int a, out int b, out float f);
            return $"\n#{v.Id} {v.Freight?.Leg.ToString() ?? "timber"} {v.Freight?.Cargo} {v.TransportState} {v.RoutePosition:0.00}/{v.Route.Length - 1} at ({(f < .5f ? a : b) / Side}, {(f < .5f ? a : b) % Side}) to {v.Route[^1] / Side},{v.Route[^1] % Side} {(v.RouteBlocked ? "blocked" : "")} {v.TrafficReason} by {v.BlockingVehicle} {v.TrafficWait:0} s";
        }));
    }
}
