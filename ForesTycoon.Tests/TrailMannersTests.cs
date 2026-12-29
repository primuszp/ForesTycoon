using OpenTK.Mathematics;

namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class TrailMannersTests
{
    private static GameWorld BigEstate()
    {
        var world = WorldLoader.CreateStart(Path.Combine(AppContext.BaseDirectory, "Content", "Scenes", "kettos-gerinc.project.json"), enableRendering: false);
        var tuning = world.Tuning.ToOverrides(); tuning["VehicleTimeScale"] = 16;
        world.QueueTuning(tuning); world.ExecutePendingCommands();
        return world;
    }

    /// <summary>A forwarder brings a pile out of a dead-end trail that ends at the lake, or in the densest wood.</summary>
    [Trait("Category", "Slow")]
    [Theory] [InlineData(true)] [InlineData(false)]
    public void AForwarderKeepsOutOfTheWaterAndTheStandingTrees(bool lake)
    {
        using var world = BigEstate();
        var logistics = world.Logistics; var map = world.Map; int rows = world.TileGrid.Rows;
        int Steps(int a, int b) => Math.Abs(a / rows - b / rows) + Math.Abs(a % rows - b % rows);
        bool Water(int t) => map.ShouldDrawStandingWater(map.Tiles[t]);
        int[] Around(int t) { var next = new int[4]; return next[..map.GetTileNeighbours(t, next)]; }
        int Beside(int t) => Around(t).FirstOrDefault(n => logistics.CanPlaceStack(n) && !map.IsNetworkTile(n), -1);
        var roads = Enumerable.Range(0, map.Tiles.Count).Where(map.IsRoadTile).ToArray();
        int Far(int t) => roads.Min(r => Steps(r, t));
        var ends = Enumerable.Range(0, map.Tiles.Count).Where(map.CanCarrySkidTrail);
        ends = lake ? ends.Where(t => Around(t).Any(Water)).OrderBy(Far)
            : ends.Where(t => Far(t) is > 5 and < 20).OrderByDescending(world.Forest.LivingTreesOn);
        int pile = -1, target = -1;
        foreach (int end in ends.ToArray()) {
            int road = roads.MinBy(r => Steps(r, end));
            if (map.MarkSkidTrailPath(road, end) is not { Length: > 3 } || !map.IsSkidTrail(end)) continue;
            pile = Beside(end); target = Beside(road);
            if (pile < 0 || target < 0 || pile == target) continue;
            world.QueueSkidTrailPath(road, end, false); world.ExecutePendingCommands();
            break;
        }
        logistics.PlaceStack(pile); logistics.PlaceStack(target);
        logistics.StackAt(pile).Add(30, 3000);
        var forwarder = logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        Assert.True(logistics.AssignForwarder(forwarder, logistics.StackAt(pile), target), logistics.Status);

        var brushed = new HashSet<ulong>();
        for (int s = 0; s < 45000 && logistics.StackAt(target).Volume < 25; s++) {
            world.Update(1d / 30);
            if (forwarder.Kinematics == null || forwarder.InYard) continue;
            foreach (var unit in forwarder.Kinematics.Units) {
                var at = unit.Axle * WorldScale.MetresToWorld;
                if (!map.TryGetTileCoordinates(at.X, at.Y, out int a, out int b, out _, out _)) continue;
                int tile = a * rows + b;
                Assert.False(Water(tile), $"In the water on {tile}, {forwarder.State} at {forwarder.PathPosition:F2}.");
                foreach (int near in Around(tile).Append(tile)) {
                    if (!world.Forest.IndividualTrees.TryGet(near, out var patch)) continue;
                    for (int i = 0; i < patch.Count; i++) {
                        var tree = patch.Trees[i];
                        TerrainMap.SurfacePoint(map.Tiles[near], tree.U, tree.V, out float x, out float y, out _);
                        var off = new PlanPoint(x / WorldScale.MetresToWorld, y / WorldScale.MetresToWorld) - unit.Axle;
                        if (Math.Abs(off.Dot(PlanPoint.Left(unit.Yaw))) < 1.45 && Math.Abs(off.Dot(PlanPoint.Forward(unit.Yaw))) < 2) brushed.Add(tree.Id);
                    }
                }
            }
        }
        Assert.True(logistics.StackAt(target).Volume >= 25, logistics.Status);
        // The square corner of the measured box may touch a stem that the rounded machine clears.
        Assert.True(brushed.Count <= 1, $"{brushed.Count} trees driven down.");
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void ACrewWorksPastItsStandingMachinesAndTruck()
    {
        using var world = BigEstate();
        var logistics = world.Logistics;
        world.QueueDispatchCrew(CrewDispatchTests.MarkFellingOnATrail(world)); world.ExecutePendingCommands();
        static IEnumerable<PlanPoint> Body(VehicleKinematics k) => k.Units.SelectMany(u => new[] { -1.8, 0, 1.8 }.Select(d => u.Axle + PlanPoint.Forward(u.Yaw) * d));
        int through = 0;
        int steps = (int)(world.Environment.ForestYearSeconds * 30 * 10 / 12);
        for (int s = 0; s < steps; s++) {
            world.Update(1d / 30);
            var rigs = logistics.Machines.Where(m => m.Kinematics != null && !m.InYard).ToArray();
            foreach (var a in rigs) {
                // Side by side at one pile is allowed for a moment; closer than a metre and a half between centre lines is one body inside the other.
                foreach (var b in rigs) if (a.Id < b.Id && Body(a.Kinematics).Any(p => Body(b.Kinematics).Any(q => (p - q).Length < 1.5))) through++;
                foreach (var t in logistics.Trucks)
                    if (t.Vehicle is { Kinematics: not null, AtDepotGate: false, DockQueued: false } v &&
                        Body(a.Kinematics).Any(p => Enumerable.Range(0, 9).Any(i => (p - v.BodySample(i / 8d)).Length < 1.5))) through++;
            }
        }
        Assert.True(through < 120, $"Machines stood inside each other for {through / 30d:F1} s.");
        Assert.True(world.DeliveredTimber > 10, $"Delivered {world.DeliveredTimber:F1} m³.");
    }
}
