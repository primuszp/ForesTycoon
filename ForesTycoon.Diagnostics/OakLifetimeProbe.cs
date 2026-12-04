using System;
using System.IO;
using System.Linq;

namespace ForesTycoon;

internal static class OakLifetimeProbe
{
    // One of the three marked oaks of the shipped thinning scene. Keep one stem on the
    // prescription so that all timber received by the mill is attributable to this individual.
    private const int Tile = 137;
    private const ulong Id = 208;
    private const double Step = 1d / 30;

    internal static void Run(string directory)
    {
        using var world = WorldLoader.CreateStart(WorldLoader.ResolveSceneProjectPath(OakHaulScenario.ScenePath), false);
        var site = world.Logistics.Sites.Single();
        Require(site.MarkedTrees.Contains(Id), "The oak must belong to the thinning prescription.");
        site.MarkedTrees.IntersectWith([Id]);
        site.InitialVolume = world.Logistics.Volume(site);
        world.QueueFollowTree(Tile, Id);
        world.QueueCalendarSpeed(ForestCalendar.MaximumSpeed);
        world.QueueSendHome(Processor().Id, false);
        world.ExecutePendingCommands();
        ForestTree initial = Living();
        while (world.Forest.ForestYear < 1) world.Update(Step);
        var grown = Living();
        double year = world.Forest.ForestYear;
        var size = grown.At(year);
        Require(grown.Species == ForestSpecies.Oak && size.Height > initial.At(0).Height && size.Diameter > initial.At(0).Diameter,
            "The followed oak must grow before the fork.");
        Console.WriteLine(FormattableString.Invariant($"Oak {Id}: age {initial.Age(0):F2} -> {grown.Age(year):F2}, height {initial.At(0).Height:F4} -> {size.Height:F4} m, diameter {initial.At(0).Diameter:F5} -> {size.Diameter:F5} m."));
        using var save = new MemoryStream();
        world.Save(save);
        if (directory != null) {
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, "01-kozos-mentes.world.json"), save.ToArray());
        }
        Restore();
        var fleet = world.Logistics;
        var forwarder = fleet.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        var truck = fleet.Trucks.Single();
        world.QueueSendVehicle(Processor().Id, fleet.Stacks[0].Tile, -1, false);
        world.QueueSendVehicle(forwarder.Id, fleet.Stacks[0].Tile, fleet.Stacks[1].Tile, false);
        world.QueueSendVehicle(truck.Id, fleet.Stacks[1].Tile, fleet.Mills.Single().TileId, true);
        world.ExecutePendingCommands();
        double cut = 0;
        bool observedWork = false, resumed = false;
        for (int tick = 0; tick < 18000; tick++) {
            observedWork |= world.EffectiveCalendarSpeed == 1;
            world.Update(Step);
            if (cut == 0 && Patch().Stumps?.Find(s => s.Felled.Id == Id) is { } stump && stump.Felled.Id == Id)
            {
                cut = ForestTree.Volume(stump.Felled.Dimensions);
                Snapshot("02-kitermeles");
            }
            if (cut > 0 && Processor().Cargo > .0001)
                Require(world.EffectiveCalendarSpeed == 1, "The followed processor is still carrying this stem.");
            resumed |= observedWork && world.EffectiveCalendarSpeed == 200;
            if (cut > 0 && Math.Abs(fleet.Mills[0].Received - cut) < .0001) break;
        }
        Require(observedWork && resumed && cut > 0 && Math.Abs(fleet.Mills[0].Received - cut) < .0001,
            $"Incomplete harvest: cut={cut}, mill={fleet.Mills[0].Received}, observed={observedWork}, resumed={resumed}.");
        Console.WriteLine(FormattableString.Invariant($"Harvest: oak {Id}, {cut:F5} m³ cut, {fleet.Mills[0].Received:F5} m³ received."));
        Snapshot("03-malmi-atvetel");
        Restore();
        TreeMonthSample? mortality = null;
        world.Forest.MonthlyTreeObserved += sample => {
            if (sample.Id == Id && sample.Dead) mortality = sample;
        };
        while (world.Forest.ForestYear <= ForestSpeciesProfile.For(ForestSpecies.Oak).MaximumAgeYears + 1) {
            world.Update(Step);
            if (Patch().DeadTrees?.Find(d => d.Tree.Id == Id) is not {} dead || dead.Tree.Id != Id) continue;
            Require(Patch().Stumps?.Any(s => s.Felled.Id == Id) != true && world.Logistics.Mills[0].Received == 0,
                "The unharvested oak produced timber.");
            Require(mortality.HasValue, "Expected natural monthly mortality of the oak.");
            Console.WriteLine(FormattableString.Invariant($"Natural death: oak {Id}, age {dead.Tree.Age(dead.DeathYear):F2}, vitality={mortality.Value.Health:F3}, stressYears={mortality.Value.StressYears:F2}, windthrown={dead.Windthrown}, mill=0 m³."));
            Snapshot("04-termeszetes-elhalas");
            return;
        }
        throw new InvalidDataException("The selected oak exceeded its species lifespan.");

        ForestMachine Processor() => world.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        ForestTreeStore.Patch Patch() => world.Forest.TryGetPresentedPatch(Tile, out var patch) ? patch
            : throw new InvalidDataException("Missing oak patch.");
        ForestTree Living() => Patch().Trees.Take(Patch().Count).Single(t => t.Id == Id);
        void Snapshot(string name)
        {
            if (directory == null) return;
            using var output = File.Create(Path.Combine(directory, name + ".world.json"));
            world.Save(output);
        }

        void Restore()
        {
            save.Position = 0;
            world.Load(save);
            Require(Living() == grown && world.Calendar.FollowedTree == (int)Id && world.Calendar.Speed == 200 &&
                world.Forest.ForestYear == year, "The branches must start at the same saved oak and calendar.");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }
}
