using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

// Taking down what the estate has built. Wood on its way to a place that is gone returns to a stack; the vehicles
// that worked for it go home, and those of a demolished yard move to the nearest one left or are given up.
internal sealed partial class ForestryLogistics
{
    /// <summary>The network left once the given facilities and tiles are gone; null when more than 32 pieces would remain.</summary>
    internal List<RailLine> CutTracks(IReadOnlySet<int> gone, Func<int, bool> facilityGone)
    {
        var kept = new List<RailLine>();
        foreach (var line in AllTracks) {
            int from = line.From >= 0 && facilityGone(line.From) ? -1 : line.From, to = line.To >= 0 && facilityGone(line.To) ? -1 : line.To;
            if (from == line.From && to == line.To && !line.Tiles.Any(gone.Contains)) { kept.Add(line); continue; }
            for (int start = 0, i = 0; i <= line.Tiles.Length; i++) {
                if (i < line.Tiles.Length && !gone.Contains(line.Tiles[i])) continue;
                if (i - start >= 2)
                    // The piece that keeps the landing keeps the line's account.
                    kept.Add(new RailLine { From = start == 0 ? from : -1, To = i == line.Tiles.Length ? to : -1, Tiles = line.Tiles[start..i],
                        Ledger = start == 0 && from >= 0 ? line.Ledger : default });
                start = i + 1;
            }
        }
        // Lines share trunks: a bare piece that another line covers is no track of its own.
        for (int i = kept.Count - 1; i >= 0; i--)
            if (kept[i] is { From: < 0, To: < 0 } bare && kept.Exists(other => other != bare && Covers(other.Tiles, bare.Tiles))) kept.RemoveAt(i);
        return kept.Count <= 32 ? kept : null;

        static bool Covers(int[] whole, int[] part)
        {
            int at = Array.IndexOf(whole, part[0]);
            if (at < 0) return false;
            int step = at + 1 < whole.Length && whole[at + 1] == part[1] ? 1 : -1;
            return part.Select((tile, k) => (tile, at: at + step * k)).All(p => p.at >= 0 && p.at < whole.Length && whole[p.at] == p.tile);
        }
    }

    /// <summary>Why the plan's depots must stay, or null: a hall goes with its lots, and a lot only while its vehicles find another place.</summary>
    internal string DepotsInUse(IReadOnlyCollection<Depot> gone)
    {
        if (gone.Any(hall => Depots.Exists(d => d.Hall == hall && !gone.Contains(d)))) return "Előbb a csarnok parkolóit bontsd le, vagy jelöld ki azokat is.";
        var lots = gone.Where(d => d.Hall != null && !gone.Contains(d.Hall)).ToArray();
        int moving = lots.Sum(Kept);
        if (moving == 0) return null;
        int room = Depots.Where(d => Mine(d.Estate) && d.Hall == null && !gone.Contains(d)).Sum(hall => {
            var left = lots.Where(d => d.Hall == hall).ToArray();
            return Math.Max(0, Places(hall) - left.Length * Depot.Places - (Occupied(hall) - left.Sum(Kept)));
        });
        return moving <= room ? null : $"A parkoló {moving} járműve máshol nem fér el. Előbb építs férőhelyet.";
    }

    /// <summary>Removes the plan's buildings, stacks and track. <paramref name="landing"/> takes the wood that has no other place, or is -1.</summary>
    internal IEnumerable<int> DemolishWork(BulldozePlan plan, int landing)
    {
        var mills = plan.Mills.ToHashSet(); var depots = plan.Depots.ToHashSet();
        var stacks = plan.Stacks.Select(StackAt).Where(s => s != null).ToHashSet();
        var tracks = CutTracks(plan.Rails.ToHashSet(), plan.FacilityGone);
        foreach (var stack in stacks) Stacks.Remove(stack);

        void Return(float volume, double value, TimberGrades grades, TimberStack preferred)
        {
            if (volume <= 0) return;
            var stack = preferred != null && Stacks.Contains(preferred) ? preferred : landing < 0 ? null : StackAt(landing);
            if (stack == null && landing >= 0) Stacks.Add(stack = new TimberStack { Id = nextStackId++, Tile = landing, Estate = Acting.Number });
            stack?.Add(volume, value, grades);
        }
        foreach (var stack in stacks) Return(stack.Volume, stack.Value, stack.Grades, null);

        // Trains stop where the track is cut: their wood goes back.
        foreach (var line in Railways.Where(l => !tracks.Contains(l)))
            Return(line.Timber, line.Value, line.Grades, line.From >= 0 ? StackAt(line.From) : null);
        if (!tracks.SequenceEqual(AllTracks)) {
            Railways.Clear(); UnfinishedTracks.Clear();
            foreach (var line in tracks) (line.Complete ? Railways : UnfinishedTracks).Add(line);
            foreach (int unit in terrain.ReplaceRailsWork(tracks.Select(l => l.Tiles).ToArray())) yield return unit;
            LinkLines();
        }

        foreach (var mill in mills) {
            Mills.Remove(mill); terrain.ClearBuildingFootprint(mill.Footprint); yield return 1;
            if (mill.Lane != null) foreach (int unit in RemoveLaneWork(mill.Lane)) yield return unit;
        }
        foreach (var stack in stacks) if (stack.Siding != null) foreach (int unit in RemoveLaneWork(stack.Siding)) yield return unit;
        foreach (var depot in depots) { Depots.Remove(depot); terrain.ClearBuildingFootprint(depot.Footprint); yield return 1; }

        if (Vehicles != null)
            foreach (var carrier in Vehicles.Vehicles.Where(v => v.Freight is { } order &&
                (mills.Any(m => m.TileId == order.Mill || m.TileId == order.Depot) || depots.Any(d => d.TileId == order.Depot) || Stranded(v))).ToArray())
                Vehicles.Remove(carrier);

        foreach (var truck in Trucks.ToArray()) {
            yield return 1;
            bool homeless = depots.Contains(truck.Home);
            var home = homeless ? Nearest(truck.Home) : truck.Home;
            if (home != null) truck.Home = home;
            if (home != null && !stacks.Contains(truck.Source) && !stacks.Contains(truck.Target) &&
                !mills.Any(m => m.TileId == truck.Destination) && (truck.Vehicle == null || !Stranded(truck.Vehicle) && !(homeless && truck.Phase == TruckPhase.ToHome))) continue;
            Return(truck.Vehicle?.TakeCargo(truck.Vehicle.CargoAmount) ?? 0, truck.CargoValue, truck.Grades, truck.Source);
            truck.CargoValue = 0; truck.Grades = default;
            Park(truck);
            if (home != null) continue;
            Trucks.Remove(truck);
            Controllers?.Forget("truck", (ulong)truck.Id);
        }
        foreach (var machine in Machines.ToArray()) {
            yield return 1;
            bool atHome = machine.AtHome;
            bool homeless = depots.Contains(machine.Home), stranded = machine.Path is { Length: > 0 } && plan.Cleared(machine.Tile) && !Passable(machine.Site, machine.Tile);
            var home = homeless ? Nearest(machine.Home) : machine.Home;
            if (machine.Haul is { } haul && (mills.Any(m => m.TileId == haul.MillTile) || stacks.Any(s => s.Id == haul.StackId) ||
                haul.Carrier == FleetVehicleType.Train && !Railways.Exists(r => StackAt(r.From)?.Id == haul.StackId && r.To == haul.MillTile))) machine.Haul = null;
            bool lost = stacks.Contains(machine.Source) || stacks.Contains(machine.Target) || machine.Destination >= 0 && mills.Any(m => Array.IndexOf(m.Footprint, machine.Destination) >= 0);
            if (homeless) machine.Home = home;
            if (!lost && !stranded && !homeless) continue;
            if (homeless && home != null && !lost && !stranded && !atHome) {
                // At work it simply returns to its new yard later; on the way home it plans the way again.
                if (!machine.Working) foreach (int unit in GoHomeWork(machine)) yield return unit;
                continue;
            }
            StowGrapple(machine);
            Return(machine.Cargo, machine.CargoValue, machine.Grades, machine.Crew != null ? StackAt(machine.Destination) : machine.Kind == ForestMachineKind.Harvester ? machine.Target : machine.Source);
            machine.Cargo = 0; machine.CargoValue = 0; machine.Grades = default; machine.Pieces = [];
            if (machine.Crew is { } crew) {
                foreach (var piece in crew.Landed.SelectMany(stem => stem.Pieces)) Return(piece.Volume, piece.Grades.Total.Value, piece.Grades, StackAt(machine.Destination));
                crew.Landed.Clear();
            }
            if (home == null) {
                Machines.Remove(machine);
                Controllers?.Forget(machine.Kind == ForestMachineKind.Harvester ? "processor" : "forwarder", (ulong)machine.Id);
                continue;
            }
            if (lost && !stranded && !atHome) {
                foreach (int unit in GoHomeWork(machine)) yield return unit;
                if (!machine.HomeRequested) continue;
                stranded = true; // No way home is left.
            }
            if (machine.Home?.Move.Machine == machine.Id) machine.Home.Move = default;
            Release(machine);
            machine.Passing = null;
            machine.Path = new[] { home.TileId }; machine.PathPosition = machine.PreviousPathPosition = 0;
            machine.State = machine.Goal = ForestMachineState.Parked; machine.WorkTime = 0; machine.WorkDeparture = null;
            machine.SteeringDriver = null; machine.PreviousRigPose = null; machine.Presentation.Reset();
        }
        InvalidateOrderPreviews();

        Depot Nearest(Depot old) => Depots.Where(d => d.Estate == old.Estate).OrderBy(d => FreePlaces(d.Site) == 0 || Kept(d) >= Depot.Places).ThenBy(d => (d.Position - old.Position).LengthSquared).FirstOrDefault();
        bool Stranded(Vehicle v) => v.Route.Any(t => !terrain.IsNetworkTile(t)) &&
            v.Route[Math.Clamp((int)Math.Round(VehicleRoadRoute.Directed(v.RoutePosition, v.Route.Length - 1, out _)), 0, v.Route.Length - 1)] is var tile && !terrain.IsNetworkTile(tile);
    }

    /// <summary>Takes an office down with its foresters; its waiting jobs are dropped. Returns how many jobs went with it.</summary>
    internal int RemoveOffice(ForestryOffice office)
    {
        if (!Offices.Remove(office)) return 0;
        foreach (var car in Foresters.Where(f => f.ShuttleOffice == office.Id)) {
            car.ShuttleOffice = 0;
            car.CruiseLimit = 0;
        }
        int dropped = ForesterJobs.RemoveAll(j => j.OfficeId == office.Id) + office.Foresters.Count(f => f.Job != null);
        terrain.ClearBuildingFootprint(office.Footprint);
        OfficeRevision++;
        return dropped;
    }
}
