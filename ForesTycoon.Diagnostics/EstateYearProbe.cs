using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace ForesTycoon;

/// <summary>Plays two forest years on a scene's first compartment with the game's own orders: final felling when its season opens,
/// replanting oak after the haul, tending in the care season. Writes the monthly ledger, so prices are set from a measured year.</summary>
internal static class EstateYearProbe
{
    /// <param name="tuning">Key=value tuning overrides, for trying a price level before it goes into the project.</param>
    internal static void Run(string scene, string output, params string[] tuning)
    {
        string path = WorldLoader.ResolveSceneProjectPath(scene), trial = path + "." + Guid.NewGuid().ToString("N") + ".trial.json";
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        foreach (var pair in tuning.Select(t => t.Split('=')))
            (document["tuning"] ??= new System.Text.Json.Nodes.JsonObject())[pair[0]] = double.Parse(pair[1], System.Globalization.CultureInfo.InvariantCulture);
        File.WriteAllText(trial, document.ToJsonString());
        GameWorld loaded;
        try { loaded = WorldLoader.CreateStart(trial, enableRendering: false); } finally { File.Delete(trial); }
        using var world = loaded;
        var l = world.Logistics;
        var parcel = l.Compartments.First();
        double standing = parcel.Tiles.Sum(t => world.Forest.AvailableTimber(t));
        int ticksPerMonth = (int)Math.Round(world.Environment.ForestYearSeconds * 30 / 12);
        bool felled = false, planted = false, tended = false;
        double winterIncome = 0, winterRunning = 0, program = 0, lowest = 0;
        var booked = new System.Collections.Generic.Dictionary<string, double>();
        l.FleetCostBooked += (kind, cost) => {
            string key = (kind?.ToString() ?? "Truck") + (cost >= 50 ? " repair" : " running");
            booked[key] = booked.GetValueOrDefault(key) + cost;
        };
        using var csv = File.CreateText(output);
        csv.WriteLine("year,month,income,expenses,running,balance,delivered,standing,sites,event");
        for (int m = 0; m < 24; m++) {
            var calendar = new ForestWorkCalendar(world.Forest.ForestYear);
            bool Open(string hook) => calendar.Allows(world.Forest.Gameplay, hook);
            string note = "";
            if (!felled && Open("forest.fellSeason")) { Order(CompartmentWork.Harvest); felled = l.Sites.Count > 0; note = felled ? "harvest" : l.Status; }
            else if (felled && !planted && l.Sites.Count == 0 && Open("forest.plantSeason")) {
                double before = world.Expenses; Order(CompartmentWork.Plant, (int)ForestSpecies.Oak);
                planted = world.Expenses > before; program += world.Expenses - before; note = planted ? "plant" : l.Status;
            }
            else if (planted && !tended && Open("forest.careSeason")) {
                double before = world.Expenses; Order(CompartmentWork.Tend);
                tended = world.Expenses > before; program += world.Expenses - before; note = tended ? "tend" : l.Status;
            }
            double income = world.Income, running = l.RunningCosts;
            for (int step = 0; step < ticksPerMonth; step++) { world.Update(1d / 30); lowest = Math.Min(lowest, world.Balance); }
            if (felled && !planted) { winterIncome += world.Income - income; winterRunning += l.RunningCosts - running; }
            csv.WriteLine(FormattableString.Invariant($"{calendar.YearNumber},{calendar.Month},{world.Income:F1},{world.Expenses:F1},{l.RunningCosts:F1},{world.Balance:F1},{world.DeliveredTimber:F2},{parcel.Tiles.Sum(t => world.Forest.AvailableTimber(t)):F1},{l.Sites.Count},{note.Replace(',', ';')}"));
        }
        double net = winterIncome - winterRunning;
        Console.WriteLine(FormattableString.Invariant(
            $"{scene}: area {parcel.Tiles.Length * world.TileArea / 10000:F2} ha, standing {standing:F0} m3, left {parcel.Tiles.Sum(t => world.Forest.AvailableTimber(t)):F0} m3, harvest income {winterIncome:F0}, fleet {winterRunning:F0}, net {net:F0} eFt; summer program {program:F0} eFt; covers {(program > 0 ? net / program : 0):P0}; lowest balance {lowest:F0}."));

        foreach (var (key, cost) in booked.OrderByDescending(p => p.Value)) Console.WriteLine(FormattableString.Invariant($"  {key}: {cost:F0} eFt"));
        Console.WriteLine(FormattableString.Invariant($"  other running: {l.RunningCosts - booked.Values.Sum():F0} eFt"));

        void Order(CompartmentWork work, int option = 0) { world.QueueCompartmentOrder(parcel.Tiles[0], work, option); world.ExecutePendingCommands(); }
    }
}
