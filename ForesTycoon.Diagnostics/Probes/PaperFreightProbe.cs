using System;
using OpenTK.Mathematics;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ForesTycoon;

/// <summary>Exercises the same command queue, published loads and rendered windows in both hosts.</summary>
internal sealed class PaperFreightProbe(string directory) : IViewProbe
{
    private readonly Stopwatch elapsed = Stopwatch.StartNew();
    private readonly HashSet<int> observed = new();
    private double initialExpenses, fees, proceeds, purchases;
    private int phase;
    private bool timberSeen;
    private ulong? lastRequested;

    internal static string CreateScene(string directory)
    {
        Directory.CreateDirectory(directory);
        using var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.QueueRoadPath(34, 210, false);
        world.QueuePlaceDepot(67);
        world.QueuePlaceIndustry(195, ForestIndustry.PaperMill);
        world.QueueStackSite(147, false);
        world.QueueCompartment([70, 102, 105, 73]);
        world.ExecutePendingCommands();
        world.Logistics.StackAt(147).Add(8, 8 * ForestryLogistics.TimberPrice(ForestSpecies.Oak));
        var project = world.RuleProjectDocument;
        project.World = SimulationLoader.CaptureScenario(world);
        project.World.Name = "Papírüzemi fuvarpróba";
        string path = Path.GetFullPath(Path.Combine(directory, "paper.project.json"));
        File.WriteAllText(path, project.ToJson());
        return path;
    }

    public float FocusScale => 1;

    public bool Check(GameWorld world, WorldPresentationFrame frame, int width, int height, FixedStepClock clock, Action<Vector3> focus = null)
    {
        if (elapsed.Elapsed.TotalMinutes > 4) throw new TimeoutException($"Paper freight phase {phase}, {world.Logistics.Status}");
        if (world.BoundaryPending) return false;
        clock.IsPaused = false;
        clock.Speed = 0;
        if (lastRequested != clock.Tick) {
            lastRequested = clock.Tick;
            clock.RequestTick();
        }
        var logistics = world.Logistics;
        var mill = logistics.Mills.Single();
        if (!timberSeen && frame.Timber.Trucks.Values.Any(t => t.Volume > 0)) {
            timberSeen = true;
            Capture("timber");
        }
        foreach (var truck in world.VehicleState.Vehicles) {
            if (truck.Freight is not { } contract || truck.RoutePosition <= 0 || truck.TransitArrived || observed.Contains(truck.Id)) continue;
            if (!frame.Timber.Trucks.TryGetValue(truck.Id, out var load) || load.Amount != 8 || load.Freight != contract || Math.Abs(load.Fill * truck.CargoCapacity - 8) > .0001) continue;
            if (contract.Cargo == IndustrySupply.Export && (mill.Shipped != 0 || logistics.Income != 0))
                throw new InvalidDataException("Sale booked before arrival.");
            if (contract.Cargo != IndustrySupply.Export && mill.SupplyLevel(contract.Cargo) != 0)
                throw new InvalidDataException("Supplies credited before arrival.");
            observed.Add(truck.Id);
            fees += contract.Fee;
            proceeds += contract.Sale;
            Capture(contract.Cargo.ToString());
        }
        switch (phase) {
            case 0:
                initialExpenses = world.Expenses;
                world.QueueSendVehicle(logistics.Trucks.Single().Id, 147, mill.TileId, true);
                Order(IndustrySupply.Kaolin); Order(IndustrySupply.Chemicals);
                phase++; break;
            case 1 when mill.Kaolin == 8 && mill.Chemicals == 8:
                Order(IndustrySupply.Labour);
                phase++; break;
            case 2 when mill.Output >= 8:
                Order(IndustrySupply.Export);
                phase++; break;
            case 3 when mill.Shipped == 8:
                if (!timberSeen || Math.Abs(mill.Received - 8) > .001 || logistics.StackAt(147).Volume != 0 || observed.Count != 4 || mill.Output != 8 || Math.Abs(mill.Stock) > .0001 || mill.Labour != 4 || mill.Kaolin != 4 || mill.Chemicals != 4 ||
                    Math.Abs(world.Expenses - initialExpenses - purchases) > .001 || logistics.RunningCosts < fees - .001 ||
                    Math.Abs(logistics.Income - proceeds) > .001 || (Math.Abs(mill.Accounts.Purchases - purchases) > .001 || Math.Abs(mill.Accounts.Freight - fees) > .001 || Math.Abs(mill.Accounts.Sales - proceeds) > .001)) throw new InvalidDataException($"Paper ledger mismatch. Timber seen={timberSeen}, received={mill.Received:R}, stack={logistics.StackAt(147).Volume:R}, contracts={observed.Count}, wood={mill.Stock:R}, output={mill.Output:R}, additives={mill.Labour}/{mill.Kaolin}/{mill.Chemicals}, expenses={world.Expenses - initialExpenses:R}/{purchases:R}, running={logistics.RunningCosts:R}, freight={fees:R}, sales={logistics.Income:R}/{proceeds:R}, accounts={mill.Accounts}.");
                Capture("delivered"); return true;
        }
        return false;

        void Order(IndustrySupply cargo) {
            world.QueueIndustrySupply(mill.TileId, cargo);
            if (cargo != IndustrySupply.Export) purchases += logistics.Gameplay.Evaluate("industry.purchaseCost", 8, (int)cargo);
        }
        void Capture(string stage) {
            FramebufferCapture.SavePng(Path.Combine(directory, stage + ".png"), width, height);
            Console.WriteLine(FormattableString.Invariant($"{stage} tick={world.SimulationTick} received={mill.Received:F3} wood={mill.Stock:F3} labour={mill.Labour} kaolin={mill.Kaolin} chemicals={mill.Chemicals} paper={mill.Output} shipped={mill.Shipped} purchases={world.Expenses - initialExpenses:F2} freight={mill.Accounts.Freight:F2} fleetTotal={logistics.RunningCosts:F2} sales={logistics.Income:F2}"));
        }
    }
}
