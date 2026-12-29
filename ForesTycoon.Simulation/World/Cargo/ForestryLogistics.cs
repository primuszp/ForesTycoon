using System;
using System.Collections.Generic;
using System.Linq;
using OpenTK.Mathematics;
namespace ForesTycoon
{
    internal sealed class HarvestSite
    {
        internal int[] Tiles;
        // Null designates the whole stand. A thinning mark follows the tree ID through growth and regeneration.
        internal HashSet<ulong> MarkedTrees;
        // Both thinning and a final harvest in a compartment freeze the marked tree IDs.
        internal bool Thinning;
        internal float InitialVolume;
        internal double ExtractedVolume;
        internal int CompartmentNumber;
        internal int Food;
        internal long LastFedDay = -1;
    }
    internal sealed partial class Sawmill
    {
        internal int TileId;
        internal int[] Footprint;
        internal Vector3 Position;
        // Lifetime totals and many small processing debits must retain double precision.
        internal double Received, Stock, Processed;
        /// <summary>Mean trunk diameter of the logs in the yard, metres; 0 when unknown.</summary>
        internal float LogDiameter;
        /// <summary>Received since the estate year opened: above the yearly demand the price falls.</summary>
        internal double YearReceived;
    }
    internal sealed partial class ForestryLogistics
    {
        private readonly LogisticsRuleEvaluator rules = new();
        internal Action<TrafficPassage> Passage;
        internal IBehaviorPolicy Behaviors { get; set; }
        internal CompiledBehaviorControllers Controllers { get; set; }
        private readonly TerrainMap terrain;
        private readonly ForestSystem forest;
        internal readonly List<HarvestSite> Sites=new();
        internal readonly List<Sawmill> Mills=new();
        internal ForestSystem Forest => forest;
        internal string Status="Jelölj ki kitermelési területet, és helyezz el egy fűrészmalmot.";
        internal ForestryLogistics(TerrainMap terrain,ForestSystem forest){
            Gameplay = GameplayProgram.Default;
            this.terrain=terrain;this.forest=forest;
            terrain.GroundReserved = id => StackAt(id) != null;
            terrain.CrossingRefused = NearStation;
            terrain.VegetationOccupied = forest.HasPhysicalObjects;
            terrain.MobileOccupied = id => Machines.Exists(m => m.Path is { Length: > 0 } && m.Tile == id)
                || Vehicles?.Vehicles.Any(v => { v.GetSegment(v.RoutePosition, out int from, out int to, out float fraction); return (fraction < .5f ? from : to) == id; }) == true;
        }
        /// <summary>Standing timber of a site still to fell, m³.</summary>
        internal float Volume(HarvestSite site){float result=0;foreach(int id in site.Tiles)result+=forest.AvailableTimber(id, site.MarkedTrees);return result;}
        internal float DesignatedTimber(int tile) => SiteAt(tile) is { } site ? forest.AvailableTimber(tile, site.MarkedTrees) : 0;

        /// <summary>Timber not yet at a mill: standing in the sites, in stacks and on the machines, m³.</summary>
        internal float Remaining {get {float sum=0;foreach(var site in Sites)sum+=Volume(site);foreach(var s in Stacks)sum+=s.Volume;foreach(var m in Machines)sum+=m.Cargo+m.LogTransferVolume;foreach(var t in Trucks)sum+=t.Vehicle?.CargoAmount??0;foreach(var train in Railways)sum+=train.Timber;return sum;}}
        /// <summary>Last complete inventory publication. Presentation reads this without traversing the world.</summary>
        private TimberInventory staging = new();
        internal TimberInventory Inventory { get; private set; } = new();
        internal float PublishedRemaining => Inventory.Remaining;

        internal IEnumerable<int> PrepareInventoryWork()
        {
            staging.Clear();
            var result = new WorkResult<float>();
            foreach (int unit in RemainingWork(result, staging)) yield return unit;
            staging.Remaining = result.Value;
            if (Vehicles != null)
                foreach (var truck in Vehicles.Vehicles) {
                    staging.Trucks.Add(truck.Id, TruckLoad.Capture(truck, this));
                    yield return 1;
                }
            foreach (var mill in Mills) {
                staging.Mills.Add(mill.TileId, new(mill.Received, mill.Stock, mill.Processed, mill.Output, mill.Shipped, mill.Labour, mill.Kaolin, mill.Chemicals, mill.Coal, mill.Accounts, mill.YearReceived));
                yield return 1;
            }
        }

        internal void CommitInventory() => (Inventory, staging) = (staging, Inventory);

        internal bool ContainsTile(int id){foreach(var site in Sites)if(Array.IndexOf(site.Tiles,id)>=0)return true;return false;}
        internal int Designate(ReadOnlySpan<int> ids)
        {
            var result = new WorkResult<int>(); SimulationWork.Complete(DesignateWork(ids.ToArray(), result)); return result.Value;
        }
        internal IEnumerable<int> CollectOccupiedWork(HashSet<int> occupied, List<HarvestSite> finished)
        {
            // A completed thinning can be prescribed again. Keep worksite access until the fleet has left.
            for (int i = Sites.Count - 1; i >= 0; i--) {
                var site = Sites[i];
                var releasable = new WorkResult<bool>();
                foreach (int unit in CanReleaseSiteWork(site, releasable)) yield return unit;
                if (releasable.Value) {
                    finished?.Add(site);
                    continue;
                }
                foreach (int tile in site.Tiles) { occupied.Add(tile); yield return 1; }
            }
        }
        internal IEnumerable<int> DesignateWork(int[] ids, WorkResult<int> result, int thinningPercent = 0, WorkResult<ThinningPrescription> prescription = null, int compartmentNumber = 0, ReviewedThinning review = null)
        {
            CompartmentThinningPreview reviewed = null;
            if (review != null) {
                var parcel = CompartmentAt(ids[0]);
                var check = new WorkResult<CompartmentThinningPreview>();
                if (parcel != null && parcel.Number == compartmentNumber && review.Expected != null && review.Marking?.Valid == true)
                    foreach (int unit in PreviewCompartmentThinningWork(parcel, thinningPercent, check, review.Marking)) yield return unit;
                reviewed = check.Value;
                if (reviewed == null || !reviewed.CanIssue || !reviewed.Marks.SetEquals(review.Expected)) {
                    Status = "A jelölés megváltozott. Kérj új gyérítési előnézetet.";
                    result.Value = -1; yield break;
                }
            }
            var occupied = new HashSet<int>();
            var finished = new List<HarvestSite>();
            foreach (int unit in CollectOccupiedWork(occupied, finished)) yield return unit;
            if (thinningPercent != 0) {
                prescription ??= new();
                prescription.Value = reviewed?.Survey ?? new(thinningPercent, 0, 0, 0, 0);
            }
            // Every felling freezes its fellable stems: saplings too thin to cut never keep a job open.
            var marked = reviewed?.Marks ?? new HashSet<ulong>();
            var selected = new List<int>(); float volume = 0;
            foreach (int id in ids) {
                yield return 1;
                if (!occupied.Add(id)) continue;
                if (thinningPercent == 0 && TreatmentAt(id).ContinuousCover) continue;
                if (!CanDesignate(id, out float timber)) continue;
                if (reviewed != null) {
                    if (!reviewed.CutTiles.Contains(id)) continue;
                    timber = forest.AvailableTimber(id, marked);
                } else if (thinningPercent != 0) {
                    int previous = marked.Count;
                    foreach (int unit in MarkThinningWork(id, thinningPercent, marked, prescription)) yield return unit;
                    if (marked.Count == previous) continue;
                    timber = forest.AvailableTimber(id, marked);
                }
                else if (marked != null && forest.IndividualTrees.TryGet(id, out var patch)) {
                    // Freeze the prescription so later regeneration belongs to the next rotation.
                    for (int i = 0; i < patch.Count; i++) {
                        if (forest.CanFell(patch.Trees[i])) marked.Add(patch.Trees[i].Id);
                        yield return 1;
                    }
                    timber = forest.AvailableTimber(id, marked);
                    if (timber <= 0) continue;
                }
                selected.Add(id); volume += timber;
            }
            foreach (var site in finished) Sites.Remove(site);
            foreach (int tile in selected) {
                if (TreatmentAt(tile).ContinuousCover && CompartmentAt(tile) is { } parcel)
                    LastSelection[parcel.Number] = forest.ForestYear;
                yield return 1;
            }
            if (selected.Count > 0) Sites.Add(new HarvestSite { Tiles = selected.ToArray(), InitialVolume = volume,
                MarkedTrees = marked, Thinning = thinningPercent != 0, CompartmentNumber = compartmentNumber });
            Status = selected.Count > 0 ? $"{(thinningPercent == 0 ? "Kitermelés" : "Gyérítés")} kijelölve: {selected.Count} csempe, {volume:F1} m³." : "Nincs új kitermelhető erdő a kijelölésben.";
            if (prescription != null && prescription.Value.SurveyedTrees > 0)
                Status = selected.Count == 0
                    ? $"A megadott keretbe egy vágható törzs sem fért bele. {prescription.Value.Description}"
                    : $"{Status} {prescription.Value.Description}";
            if (selected.Count > 0) Status += " Kösd nyommal az úthálózathoz, jelölj ki mellé sarangot, és küldd ki a processzort.";
            result.Value = selected.Count;
        }
        internal bool CanDesignate(int tile, out float timber)
        {
            timber = forest.AvailableTimber(tile);
            forest.TryGetStand(tile, out var stand);
            return timber > 0 && Gameplay.Evaluate("forest.designateAllow", timber, stand.AgeYears, stand.Maturity) >= .5;
        }

        internal IEnumerable<int> CanReleaseSiteWork(HarvestSite site, WorkResult<bool> result)
        {
            result.Value = false;

            if (site.MarkedTrees == null && site.CompartmentNumber == 0) yield break;
            foreach (int tile in site.Tiles) {
                yield return 1;
                if (forest.AvailableTimber(tile, site.MarkedTrees) > 0) yield break;
            }
            result.Value = !Machines.Exists(m => m.Site == site || m.Path is { Length: > 0 } && Array.IndexOf(site.Tiles, m.Tile) >= 0);
        }

        internal (ThinningPrescription Survey, HashSet<ulong> Marks, bool Occupied) PreviewThinning(int tile, int percent)
        {
            if (percent is < 1 or > 99) throw new ArgumentOutOfRangeException(nameof(percent));
            var marks = new HashSet<ulong>();
            var survey = new WorkResult<ThinningPrescription> { Value = new(percent, 0, 0, 0, 0) };
            if (SiteAt(tile) is { } site) {
                var releasable = new WorkResult<bool>();
                SimulationWork.Complete(CanReleaseSiteWork(site, releasable));
                if (!releasable.Value) return (survey.Value, marks, true);
            }
            var access = new ForestAccess(terrain, this);
            SimulationWork.Complete(access.SurveyWork());
            if (access.Serves(tile) && CanDesignate(tile, out _)) SimulationWork.Complete(MarkThinningWork(tile, percent, marks, survey));
            return (survey.Value, marks, false);
        }

        private double AllowedThinningPercent(int tile, int percent) => TreatmentAt(tile).ContinuousCover
            ? Math.Min(percent, Gameplay.Evaluate("forest.selectionLimit")) : percent;

        internal IEnumerable<int> MarkThinningWork(int tile, int percent, HashSet<ulong> marked, WorkResult<ThinningPrescription> prescription, HashSet<ulong> eligible = null)
        {
            if (!forest.IndividualTrees.TryGet(tile, out var patch) || patch.Count == 0) yield break;
            // pi/4 cancels when comparing a fraction of basal area. Rank at designation time.
            var plan = TreatmentAt(tile);
            if (plan.ContinuousCover && forest.ForestYear < NextSelection(CompartmentAt(tile))) yield break;
            bool selection = plan.ContinuousCover;
            double sum = 0;
            var candidates = new List<(double Area, ulong Id)>(patch.Count);
            for (int i = 0; i < patch.Count; i++) {
                yield return 1;
                var tree = patch.Trees[i];
                var size = tree.At(forest.ForestYear);
                double area = (double)size.Diameter * size.Diameter;
                sum += area;
                if (patch.Count >= 2 && area > 0 &&
                    (!selection || Gameplay.Evaluate("forest.selectionAllow", size.Diameter, tree.Age(forest.ForestYear), (int)tree.Species) >= .5) &&
                    Gameplay.Evaluate("forest.fellAllow", tree.Age(forest.ForestYear),
                    size.Height, size.Diameter, (int)tree.Species) >= .5) {
                    candidates.Add((area, tree.Id));
                    eligible?.Add(tree.Id);
                }
            }
            candidates.Sort();
            // Conversion releases selected larger stems by taking eligible smaller competitors first.
            if (selection && !plan.Conversion) candidates.Reverse();
            double allowed = AllowedThinningPercent(tile, percent);
            double remaining = sum * allowed / 100;
            double markedArea = 0;
            int markedCount = 0;
            foreach (var tree in candidates) {
                yield return 1;
                if (tree.Area > remaining) {
                    if (selection) continue;
                    break;
                }
                remaining -= tree.Area;
                marked.Add(tree.Id);
                markedArea += tree.Area;
                markedCount++;
            }
            var prior = prescription.Value;
            prescription.Value = new(percent, prior.SurveyedTrees + patch.Count, prior.MarkedTrees + markedCount,
                prior.StandingBasalArea + sum * (Math.PI / 4), prior.MarkedBasalArea + markedArea * (Math.PI / 4));
        }

        internal IEnumerable<int> RemainingWork(WorkResult<float> result, TimberInventory inventory = null)
        {
            float sum = 0;
            foreach (var site in Sites) {
                float volume = 0;
                foreach (int id in site.Tiles) { volume += forest.AvailableTimber(id, site.MarkedTrees); yield return 1; }
                sum += volume;
                inventory?.Sites.Add(site, volume);
            }
            foreach (var stack in Stacks) {
                sum += stack.Volume;
                inventory?.Stacks.Add(stack.Tile, stack.Volume);
                inventory?.Pieces.Add(stack.Tile, stack.Pieces);
                yield return 1;
            }
            foreach (var machine in Machines) { sum += machine.Cargo + machine.LogTransferVolume; yield return 1; }
            foreach (var truck in Trucks) { sum += truck.Vehicle?.CargoAmount ?? 0; yield return 1; }
            foreach (var line in Railways) { sum += line.Timber; yield return 1; }
            result.Value = sum;
        }

        internal bool PlaceMill(int id)
        {
            var result = new WorkResult<bool>(); SimulationWork.Complete(PlaceMillWork(id, result)); return result.Value;
        }
        internal IEnumerable<int> PlaceMillWork(int id, WorkResult<bool> result, ForestIndustry kind = ForestIndustry.EstateSawmill)
        {
            result.Value = false;
            var problem = new WorkResult<string>();
            foreach (int unit in CheckMillWork(id, problem)) yield return unit;
            if (problem.Value != null) { Status = problem.Value; yield break; }
            terrain.TryGetSawmillFootprint(id, out var footprint, out var position);
            Mills.Add(new Sawmill { Kind = kind, Recipe = recipes[(int)kind], TileId = id, Footprint = footprint, Position = position });
            terrain.SetBuildingGates(footprint, TerrainMap.EverySide);
            terrain.SetBuildingFootprint(footprint);
            Status = $"{kind.Label()} elhelyezve. Kösd az úthálózathoz.";
            result.Value = true;
        }
        /// <summary>Why a mill cannot stand here, or null. The editor and the build command ask the same question.</summary>
        internal string MillProblem(int tile)
        {
            var problem = new WorkResult<string>(); SimulationWork.Complete(CheckMillWork(tile, problem)); return problem.Value;
        }
        private IEnumerable<int> CheckMillWork(int id, WorkResult<string> problem)
        {
            if (Gameplay.Evaluate("mill.placeAllow", Mills.Count) < .5) { problem.Value = "A projekt szabálya nem engedélyezi a malom építését."; yield break; }
            if (!terrain.TryGetSawmillFootprint(id, out var footprint, out _)) {
                problem.Value = "A malomhoz 2×2 sík, száraz, üres csempe szükséges."; yield break;
            }
            foreach (int tile in footprint) {
                yield return 1;
                if (StackAt(tile) != null) { problem.Value = "A területet sarang foglalja. Előbb szállítsd el a fát és szüntesd meg a sarangot."; yield break; }
                if (forest.HasPhysicalObjects(tile)) { problem.Value = "A malom helyét fa, tuskó vagy faanyag foglalja."; yield break; }
                foreach (var mill in Mills) {
                    yield return 1;
                    if (Array.IndexOf(mill.Footprint, tile) >= 0) { problem.Value = "Itt már áll egy malom."; yield break; }
                }
            }
        }
        private ForestIndustry? DestinationGrade(int tile) => MillAt(tile) is { Works: not null } mill ? mill.Kind : null;
        private float StockFor(FleetTruck truck) => truck?.Source?.Available(DestinationGrade(truck.Destination)) ?? 0;
        /// <summary>Wood the truck may load now: none while it waits for its source to gather a worthwhile load.</summary>
        internal float AvailableFor(FleetTruck truck) => truck?.AwaitsLoad == true ? 0 : StockFor(truck);

        private float IncomingSpace(FleetTruck truck, TimberStack target)
        {
            if (target == null || target.Capacity == 0) return float.PositiveInfinity;
            float space = target.FreeSpace;
            foreach (var other in Trucks)
                if (other != truck && other.Target == target) space -= other.Vehicle?.CargoAmount ?? 0;
            return Math.Max(0, space);
        }

        internal float Load(Vehicle vehicle,float requested)
        {
            var truck=TruckOf(vehicle);
            if(truck!=null){
                if (truck.AwaitsLoad || !AtDock(vehicle, [truck.Source.Tile], loading: true)) return 0;
                float limit = CargoRouting ? truck.PlannedLoad : vehicle.CargoCapacity;
                float space = Math.Min(limit, IncomingSpace(truck, truck.Target)) - vehicle.CargoAmount;
                requested = Math.Min(requested, Math.Max(0, space));
                var (taken,value)=truck.Source.Take(requested, DestinationGrade(truck.Destination), out var moved);
                truck.Grades += moved; vehicle.LogDiameter = truck.Grades.Total.MeanDiameter; truck.CargoValue+=value;return taken;
            }
            return 0;
        }
        internal void Deliver(Vehicle vehicle,float amount)
        {
            var truck=TruckOf(vehicle);
            if(truck!=null){
                if (MillAt(truck.Destination) is { AcceptsWood: false } || !AtDock(vehicle, DestinationFootprint(truck.Destination))) {
                    vehicle.Load(amount); vehicle.RouteBlocked = true; return;
                }
                // The share of the value goes with the share of the load (the vehicle already handed this amount over).
                float accepted = Math.Min(amount, truck.Target?.FreeSpace ?? float.PositiveInfinity);
                if (accepted < amount) {
                    vehicle.Load(amount - accepted);
                    Status = $"A #{truck.Destination} rakodó megtelt, a rönkszállító ürítésre vár.";
                    amount = accepted;
                }
                if (amount <= 0) return;
                float carried=vehicle.CargoAmount+amount;
                double value=carried>1e-6f?truck.CargoValue*amount/carried:truck.CargoValue;
                truck.CargoValue-=value;if(vehicle.CargoAmount<=1e-6f)truck.CargoValue=0;
                var moved = truck.Grades.Share(amount, carried);
                truck.Grades -= moved;
                truck.Ledger.Earned += Receive(truck.Destination,amount,value,moved);
                truck.Ledger.Moved += amount;
                truck.DeliveredOnOrder += amount;
                return;
            }
            var destination = Mills.Find(mill => mill.TileId == vehicle.SawmillTileId)
                ?? throw new InvalidOperationException("Missing sawmill destination.");
            if (!destination.AcceptsWood) { vehicle.Load(amount); vehicle.RouteBlocked = true; return; }
            destination.Received += amount;
            destination.Stock += amount;
            Vehicles?.ReceiveAtMill(amount);
        }
        internal void Update(double seconds) => SimulationWork.Complete(UpdateWork(seconds));
        internal IEnumerable<int> UpdateWork(double seconds){
            if (Vehicles != null) foreach (int unit in UpdateIndustryFreightWork()) yield return unit;
            foreach(var mill in Mills){yield return 1;
                double input = mill.Stock + mill.Coal;
                double cut = rules.Evaluate(Behaviors, "mill.process", "mill", (ulong)mill.TileId,
                    new(StepSeconds: seconds, MillStock: input, MillProcessed: mill.Processed));
                double previousOutput = mill.Output;
                if (mill.Works is { } works) {
                    if (!works.Operational) {
                        if (works.MaterialNeeded == 0) {
                            works.WorkRemaining = Math.Max(0, works.WorkRemaining - seconds / OutdoorWorkTimeFactor(mill.TileId));
                            if (works.Operational) works.Condition = 1;
                        }
                        continue;
                    }
                    RunningCosts += seconds * Gameplay.Evaluate("industry.upkeepRate");
                    works.Condition = Math.Max(0, works.Condition - seconds * Gameplay.Evaluate("industry.deteriorationRate"));
                    cut *= works.Condition;
                }
                if (mill.Trades) {
                    // A source stops when its store is full; a buyer's demand opens the same way.
                    mill.Output = Math.Max(mill.Output, Math.Min(mill.Output + seconds * SourceOutput * (mill.Works?.Condition ?? 1),
                        mill.Shipped + Gameplay.Evaluate("industry.storageLimit")));
                    continue;
                }
                mill.Process(cut);
                if (mill.Kind == ForestIndustry.PowerPlant && !mill.Recipe.Exportable && mill.Output > previousOutput) Income += Payout(mill, mill.Output - previousOutput);}
            var supply = new Dictionary<int, List<SupplyEdge>>();
            foreach (int unit in BuildSupplyIndexWork(supply)) yield return unit;
            foreach (var depot in Depots) depot.PreviousMove = depot.Move;
            Vehicles?.PrepareSharedRoad();
            foreach(int unit in UpdateMachinesWork(seconds, supply)) yield return unit;
            if(Vehicles!=null) foreach(int unit in UpdateTrucksWork(seconds, supply)) yield return unit;
            MarkSharedTrack();
            foreach (var line in Railways) { AdvanceTrain(line, seconds); yield return 1; }
            CloseCrossings();
            SwingBarriers(seconds);
            foreach (int unit in UpdateForestersWork(seconds)) yield return unit;
        }
    }
}
