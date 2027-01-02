using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon
{
    internal sealed partial class ForestryLogistics
    {
        internal LogisticsCheckpoint Capture() => new(
            Sites.Select(s => new HarvestCheckpoint((int[])s.Tiles.Clone(), s.InitialVolume, MarkedTrees: s.MarkedTrees?.OrderBy(id => id).ToArray(), Food: s.Food, LastFedDay: s.LastFedDay, CompartmentNumber: s.CompartmentNumber, ExtractedVolume: s.ExtractedVolume, Thinning: s.Thinning, Estate: s.Estate)).ToArray(),
            Mills.Select(m => new MillCheckpoint(m.TileId, (int[])m.Footprint.Clone(), new(m.Position), m.Received, m.Stock, m.Processed, m.Kind, m.Labour, m.Kaolin, m.Chemicals, m.Coal, m.Progress, m.Output, m.Shipped, m.Kind == ForestIndustry.PaperMill || m.Works != null ? m.Accounts : null,
                m.Works is { } works ? works with { } : null, m.LogDiameter, m.YearReceived, (int[])m.Lane?.Clone(), m.Front, m.Estate)).ToArray(), Status,
            Machines.Select(m => new ForestMachineCheckpoint(m.Id, m.Kind, m.Site == null ? -1 : Sites.IndexOf(m.Site), (int[])m.Path.Clone(), m.PathPosition,
                m.PreviousPathPosition, m.State, m.Goal, m.Cargo, m.WorkTime, m.Home == null ? -1 : Depots.IndexOf(m.Home), m.HomeRequested,
                m.Source?.Id ?? -1, m.Target?.Id ?? -1, m.Destination, m.CargoValue, m.FuelUsed, m.UnitPrice, Capture(m.Upkeep), m.HasWork, m.LogTransferVolume, m.LogTransferValue, m.LogCycleDuration, m.LogGripPhase, m.LogReleasePhase, m.SteeringDriver?.Capture(), m.ProcessorStem, m.WorkDeparture, m.Grades, m.GrappleGrades, m.EnteredRut, m.LastLoadedRoute, m.LastHaulActual, m.Haul, m.FollowedTreeInLoad, m.StemWait, m.StemWaitStem, m.Ledger, m.LegacyDiameters.Length > 0 ? (float[])m.LegacyDiameters.Clone() : null, m.Skidder, m.Pieces.Length == 0 ? null : m.Pieces, m.GrapplePiece, m.GrapplePiece == null ? 0 : m.PickIndex + 1, m.Bundle, m.Passing, m.WaitWhenEmpty, m.Crew?.Capture())).ToArray(), nextMachineId,
            Depots.Select(d => new DepotCheckpoint(d.TileId, (int[])d.Footprint.Clone(), new(d.Position), d.Move, Depots.IndexOf(d.Hall) + 1, d.Front, d.Estate)).ToArray(),
            Trucks.Select(t => new TruckCheckpoint(t.Id, Depots.IndexOf(t.Home), t.Phase, t.Vehicle?.Id ?? -1, t.Source?.Id ?? -1, t.Destination,
                t.HomeRequested, t.Target?.Id ?? -1, t.CargoValue, t.FuelCharged, Capture(t.Upkeep), t.RepeatHaul, t.Grades,
                t.PlannedLoad, t.DeliveredOnOrder, t.YieldingBay, t.BayPriority, t.Ledger, t.AwaitsLoad, t.Kind == TruckKind.Semi, t.Rigid == null ? TruckKind.Crane : t.Kind, t.Dispatched)).ToArray(), nextTruckId,
            Stacks.Select(s => new StackCheckpoint(s.Id, s.Tile, s.StoredVolume, s.Value, s.Capacity, s.Grades, s.Pieces.Length == 0 ? null : s.Pieces, s.Loader, (int[])s.Siding?.Clone(), s.Estate)).ToArray(), nextStackId, Income, RunningCosts, Compartments.Count == 0 ? null : Compartments.Select(p => (int[])p.Corners.Clone()).ToArray(),
            FencedCompartments.Count == 0 ? null : FencedCompartments.Order().ToArray(), FenceWearClock,
            fenceServicedAt.Count == 0 ? null : new Dictionary<int, double>(fenceServicedAt),
            MaintainedFences.Count == 0 ? null : MaintainedFences.ToArray(),
            Treatments.Count == 0 ? null : new Dictionary<int, StandTreatment>(Treatments),
            LastSelection.Count == 0 ? null : new Dictionary<int, double>(LastSelection),
            Plans.Count == 0 ? null : new(Plans), PlanTemplates.Count == 0 ? null : new(PlanTemplates),
            CompartmentNames.Count == 0 ? null : new(CompartmentNames),
            Railways.Count + UnfinishedTracks.Count == 0 ? null : AllTracks.Select(r => new RailCheckpoint(r.From, r.To, r.Tiles.ToArray(),
                r.Running, r.Returning, r.Position, r.Cargo, r.Value, r.Grades, r.Delivered, r.Dwell, !r.Complete, r.Supply, r.Motion.Speed, r.Ledger)).ToArray(),
            CaptureOffices(), Surveys.Count == 0 ? null : Surveys.ToDictionary(p => p.Key, p => p.Value.ToArray()),
            SurveyedYear == int.MinValue ? null : SurveyedYear, CaptureBarriers(), GameFixtures.Count == 0 ? null : new(GameFixtures),
            Estates.Count == 1 ? null : [.. Estates.Skip(1).Select(e => new EstateCheckpoint(e.Name, e.Income, e.RunningCosts, e.Expenses, e.Delivered, e.Status, CareerCheckpoint.Of(e.Career), e.Forester?.Capture(), [.. e.Worth], e.Warned, e.Dissolved))], (int[])Land?.Owners.Clone(),
            Estates.Count == 1 ? null : [.. Estates[0].Worth]);

        private Dictionary<int, float> CaptureBarriers()
        {
            Dictionary<int, float> active = null;
            foreach (var (tile, arm) in barriers)
                if (arm > 0 && terrain.IsRoadTile(tile) && terrain.IsRail(tile))
                    (active ??= new())[tile] = arm;
            return active;
        }

        internal void Restore(LogisticsCheckpoint s) => SimulationWork.Complete(RestoreWork(s));

        internal IEnumerable<int> RestoreWork(LogisticsCheckpoint s)
        {
            CheckpointGuard.Require(s != null && s.Sites != null && s.Mills != null && s.Status != null, "logistics system");
            var estates = new List<Estate> { Estates[0] };
            void Worth(Estate estate, double[] saved)
            {
                CheckpointGuard.Require(saved == null || saved.All(double.IsFinite), "estate worth");
                estate.Worth.Clear(); estate.Worth.AddRange(saved ?? []);
            }
            Worth(Estates[0], s.Worth);
            foreach (var e in s.Estates ?? []) {
                foreach (double amount in new[] { e.RunningCosts, e.Expenses, e.Delivered }) CheckpointGuard.NonNegative(amount, "estate accounts");
                CheckpointGuard.Require(double.IsFinite(e.Income) && !string.IsNullOrWhiteSpace(e.Name), "estate");
                estates.Add(new(estates.Count, e.Name) { Income = e.Income, RunningCosts = e.RunningCosts, Expenses = e.Expenses, Delivered = e.Delivered, Status = e.Status ?? "", Warned = e.Warned, Dissolved = e.Dissolved });
                Worth(estates[^1], e.Worth);
            }
            int Owner(int estate) { CheckpointGuard.Require((uint)estate < (uint)estates.Count, "owner"); return estate; }
            var used = new HashSet<int>(); var sites = new List<HarvestSite>(); var mills = new List<Sawmill>();
            int nextStack = Math.Max(1, s.NextStackId);
            var stacks = new List<TimberStack>(); var stackIds = new Dictionary<int, TimberStack>(); var stackTiles = new HashSet<int>();
            void AddStack(TimberStack stack, string what)
            {
                CheckpointGuard.Require(terrain.IsValidTileId(stack.Tile) && stackTiles.Add(stack.Tile) && stackIds.TryAdd(stack.Id, stack), what);
                CheckpointGuard.NonNegative(stack.Volume, what); CheckpointGuard.NonNegative(stack.Value, what);
                stack.Grades.Validate(stack.Volume, stack.Value);
                stacks.Add(stack);
            }
            foreach (var st in s.Stacks ?? Array.Empty<StackCheckpoint>())
            { yield return 1;
                CheckpointGuard.Require(st != null && st.Id > 0 && st.Id < nextStack && st.Capacity >= 0, "timber stack");
                CheckpointGuard.Require(st.Siding == null || st.Siding.Length == 4 && st.Siding.All(terrain.IsRoadTile) && terrain.IsNetworkDock(st.Siding[2], [st.Tile]) &&
                    Enumerable.Range(1, 3).All(i => terrain.AreNetworkNeighbours(st.Siding[i - 1], st.Siding[i])), "landing siding");
                AddStack(new TimberStack { Id = st.Id, Tile = st.Tile, Estate = Owner(st.Estate), StoredVolume = st.Volume, Value = st.Value, Grades = st.Grades, Capacity = st.Capacity, Loader = st.Loader, Siding = (int[])st.Siding?.Clone(), Pieces = CutLog.Restore(st.Pieces, st.Volume, st.Value) }, "timber stack");
            }
            foreach (var site in s.Sites)
            { yield return 1;
                CheckpointGuard.Require(site != null && site.Tiles != null && site.Tiles.Length > 0, "harvest site");
                foreach (int id in site.Tiles) { yield return 1; CheckpointGuard.Require(terrain.IsValidTileId(id) && used.Add(id), "harvest tile"); }
                CheckpointGuard.NonNegative(site.InitialVolume, "harvest volume");
                CheckpointGuard.NonNegative(site.ExtractedVolume, "extracted volume");
                HashSet<ulong> marks = null;
                if (site.MarkedTrees != null) {
                    marks = new();
                    foreach (ulong id in site.MarkedTrees) {
                        yield return 1;
                        CheckpointGuard.Require(id > 0 && id < (ulong)forest.IndividualTrees.StateSize && marks.Add(id), "marked tree identity");
                    }
                }
                CheckpointGuard.Require(site.Food is >= 0 and <= 1000000 && site.LastFedDay >= -1 &&
                    site.LastFedDay <= new ForestWorkCalendar(forest.ForestYear).Day, "harvest camp supply");
                CheckpointGuard.Require(!site.Thinning || marks is { Count: > 0 }, "thinning marks");
                sites.Add(new HarvestSite { Estate = Owner(site.Estate), ExtractedVolume = site.ExtractedVolume, CompartmentNumber = site.CompartmentNumber, Food = site.Food, LastFedDay = site.LastFedDay, Tiles = (int[])site.Tiles.Clone(), InitialVolume = site.InitialVolume, MarkedTrees = marks, Thinning = site.Thinning });
                // Older saves kept felled wood as piles and a landing stock: they become stacks.
                foreach (var pile in site.Piles ?? Array.Empty<PileCheckpoint>())
                    { yield return 1; if (pile != null && pile.Volume > 0 && !stackTiles.Contains(pile.Tile))
                        AddStack(new TimberStack { Id = nextStack++, Tile = pile.Tile, Volume = pile.Volume, Value = pile.Volume * TimberPrice(ForestSpecies.Spruce) }, "log pile"); }
                if (site.LandingStock > 0 && site.Landing >= 0 && !stackTiles.Contains(site.Landing))
                    AddStack(new TimberStack { Id = nextStack++, Tile = site.Landing, Volume = site.LandingStock,
                        Value = site.LandingStock * TimberPrice(ForestSpecies.Spruce) }, "landing stock");
            }
            var footprints = new HashSet<int>(); var destinations = new HashSet<int>();
            foreach (var m in s.Mills)
            { yield return 1;
                CheckpointGuard.Require(m != null && terrain.IsValidTileId(m.TileId) && destinations.Add(m.TileId) &&
                    m.Footprint != null && (m.Footprint.Length == 4 || Enum.IsDefined(m.Kind) && m.Footprint.Length == m.Kind.PlotSide() * m.Kind.PlotSide()) && Array.IndexOf(m.Footprint, m.TileId) >= 0, "sawmill footprint");
                foreach (int id in m.Footprint) { yield return 1;
                    // Saves from when a plant could be built on a marked felling: its plot leaves the felling.
                    if (used.Remove(id) && sites.Find(x => Array.IndexOf(x.Tiles, id) >= 0) is { } felling) felling.Tiles = Array.FindAll(felling.Tiles, t => t != id);
                    CheckpointGuard.Require(terrain.IsValidTileId(id) && terrain.IsBuildingTile(id) && footprints.Add(id) && !sites.Exists(x => Array.IndexOf(x.Tiles, id) >= 0), "sawmill tile"); }
                int plot = (int)Math.Round(Math.Sqrt(m.Footprint.Length));
                CheckpointGuard.Require(m.Front is >= 0 and <= 4, "plant front");
                // The first saves with a lane did not name the side: it is the one the lane runs along.
                int front = m.Front > 0 || m.Lane == null ? m.Front : Enumerable.Range(1, 4).FirstOrDefault(f => terrain.LaneStart(m.Footprint, m.Lane, f - 1) == 0);
                CheckpointGuard.Require(m.Lane == null || (m.Lane.Length == plot + 2 || m.Lane.Length == 3 * plot + 4) && front > 0 &&
                    terrain.LaneStart(m.Footprint, m.Lane, front - 1) is >= 0 and var start && start + plot + 1 < m.Lane.Length &&
                    m.Lane.All(terrain.IsRoadTile) && Enumerable.Range(1, m.Lane.Length - 1).All(i => terrain.AreNetworkNeighbours(m.Lane[i - 1], m.Lane[i])), "receiving lane");
                m.Position.Validate(); CheckpointGuard.NonNegative(m.Received, "mill received"); CheckpointGuard.NonNegative(m.YearReceived, "mill year received");
                CheckpointGuard.Require(Enum.IsDefined(m.Kind) && m.Labour is >= 0 and <= 1000000 && m.Kaolin is >= 0 and <= 1000000 &&
                    m.Chemicals is >= 0 and <= 1000000 && m.Coal is >= 0 and <= 1000000 && m.Shipped >= 0 && m.Shipped <= (m.Output ?? m.Processed) && m.Progress >= 0 &&
                    m.Progress < 1, "industry inventory");
                CheckpointGuard.NonNegative(m.Output ?? m.Processed, "industry output");
                CheckpointGuard.NonNegative(m.Stock, "mill stock"); CheckpointGuard.NonNegative(m.Processed, "mill processed");
                CheckpointGuard.Require(Math.Abs(m.Received - m.Stock - m.Processed) <= Math.Max(1, m.Received) * 1e-5, "mill mass balance");
                if (m.Works != null) {
                    CheckpointGuard.Require(m.Works.MaterialNeeded >= 0 && m.Kind != ForestIndustry.EstateSawmill, "construction materials");
                    CheckpointGuard.NonNegative(m.Works.WorkRemaining, "construction time");
                    CheckpointGuard.Unit(m.Works.Condition, "plant condition");
                }
                mills.Add(new Sawmill { Estate = Owner(m.Estate), Works = m.Works is { } restoredWorks ? restoredWorks with { } : null, Lane = (int[])m.Lane?.Clone(), Front = front, TileId = m.TileId, Footprint = (int[])m.Footprint.Clone(), Position = m.Position.Vector,
                    LogDiameter = float.IsFinite(m.LogDiameter) ? Math.Clamp(m.LogDiameter, 0, 1.5f) : 0,
                    Received = m.Received, YearReceived = m.YearReceived, Stock = m.Stock, Processed = m.Processed, Kind = m.Kind, Recipe = recipes[(int)m.Kind], Labour = m.Labour,
                    Kaolin = m.Kaolin, Chemicals = m.Chemicals, Coal = m.Coal, Progress = m.Progress, Output = m.Output ?? m.Processed, Shipped = m.Shipped, Accounts = m.Accounts ?? new() });
                if (m.Accounts != null) {
                    CheckpointGuard.NonNegative(m.Accounts.Purchases, "industry purchases");
                    CheckpointGuard.NonNegative(m.Accounts.Freight, "industry freight");
                    CheckpointGuard.NonNegative(m.Accounts.Sales, "industry sales");
                }
            }
            var depots = new List<Depot>();
            foreach (var d in s.Depots ?? Array.Empty<DepotCheckpoint>())
            { yield return 1;
                CheckpointGuard.Require(d != null && terrain.IsValidTileId(d.TileId) && d.Footprint != null && (d.Footprint.Length == 4 || d.Footprint.Length == Depot.Side * Depot.Side) &&
                    Array.IndexOf(d.Footprint, d.TileId) >= 0, "depot footprint");
                foreach (int id in d.Footprint) { yield return 1; CheckpointGuard.Require(terrain.IsValidTileId(id) && terrain.IsBuildingTile(id) &&
                    footprints.Add(id) && !used.Contains(id), "depot tile"); }
                var hall = d.Hall == 0 ? null : (uint)(d.Hall - 1) < (uint)depots.Count ? depots[d.Hall - 1] : throw new System.IO.InvalidDataException("Invalid world checkpoint: parking lot hall.");
                CheckpointGuard.Require(hall == null || hall.Hall == null && d.Footprint.Length == Depot.LotSide * Depot.LotSide &&
                    depots.Count(x => x.Hall == hall) < Depot.MaxLots, "parking lot");
                CheckpointGuard.Require(d.Front is >= 0 and <= 4, "depot front");
                d.Position.Validate();
                CheckpointGuard.Unit(d.Move.Progress, "depot manoeuvre");
                depots.Add(new Depot { Estate = Owner(d.Estate), TileId = d.TileId, Footprint = (int[])d.Footprint.Clone(), Position = d.Position.Vector, Hall = hall, Front = d.Front,
                    PreviousMove = d.Move, Move = d.Move });
            }
            TimberStack Stack(int id) => id < 0 ? null : stackIds.TryGetValue(id, out var st) ? st : throw new System.IO.InvalidDataException("Invalid world checkpoint: stack reference.");
            var trucks = new List<FleetTruck>(); var truckIds = new HashSet<int>(); var pending = new List<(FleetTruck, int)>();
            foreach (var t in s.Trucks ?? Array.Empty<TruckCheckpoint>())
            { yield return 1;
                CheckpointGuard.Require(t != null && t.Id > 0 && t.Id < s.NextTruckId && truckIds.Add(t.Id) && (uint)t.Home < (uint)depots.Count &&
                    (!t.YieldingBay || t.Phase == TruckPhase.ToHome && !t.HomeRequested) &&
                    Enum.IsDefined(t.Phase) && (t.Phase == TruckPhase.Parked) == (t.Vehicle < 0) &&
                    (t.Phase == TruckPhase.Parked || (t.Source >= 0 && terrain.IsValidTileId(t.Destination))), "fleet truck");
                CheckpointGuard.NonNegative(t.CargoValue, "truck cargo value"); CheckpointGuard.NonNegative(t.FuelCharged, "truck fuel");
                CheckpointGuard.Require(Enum.IsDefined(t.Kind), "truck kind");
                CheckpointGuard.Require(t.PlannedLoad is >= 0 and <= Vehicle.StandardCapacity, "truck loading limit");
                CheckpointGuard.NonNegative(t.DeliveredOnOrder, "truck receipts");
                CheckpointGuard.NonNegative(t.BayPriority, "bay priority");
                CheckpointGuard.Require(t.Ledger.Valid, "truck ledger");
                var truck = new FleetTruck { Id = t.Id, Kind = t.Craneless ? TruckKind.Semi : t.Kind, Home = depots[t.Home], Phase = t.Phase, Source = Stack(t.Source), Destination = t.Destination,
                    Target = Stack(t.Target), Grades = t.Grades, RepeatHaul = t.RepeatHaul, Dispatched = t.Dispatched, HomeRequested = t.HomeRequested, CargoValue = t.CargoValue, FuelCharged = t.FuelCharged,
                    PlannedLoad = t.PlannedLoad, DeliveredOnOrder = t.DeliveredOnOrder, YieldingBay = t.YieldingBay, AwaitsLoad = t.AwaitsLoad, BayPriority = t.BayPriority, Ledger = t.Ledger,
                    Upkeep = Restore(t.Upkeep, (uint)t.Id * 2246822519u + 1) };
                if (t.Vehicle < 0) t.Grades.Validate(0, 0);
                trucks.Add(truck);
                if (t.Vehicle >= 0) pending.Add((truck, t.Vehicle));
            }
            CheckpointGuard.Require(s.NextTruckId >= 1 && s.NextMachineId >= 1, "fleet ids");
            var machines = new List<ForestMachine>(); var ids = new HashSet<int>();
            foreach (var m in s.Machines ?? Array.Empty<ForestMachineCheckpoint>())
            { yield return 1;
                CheckpointGuard.Require(m != null && ids.Add(m.Id) && m.Id > 0 && m.Id < s.NextMachineId && Enum.IsDefined(m.Kind) &&
                    Enum.IsDefined(m.State) && Enum.IsDefined(m.Goal) && m.Site >= -1 && m.Site < sites.Count && m.Home >= -1 && m.Home < depots.Count &&
                    m.Path != null && m.Path.Length > 0 && Array.TrueForAll(m.Path, terrain.IsValidTileId), "forest machine");
                CheckpointGuard.Require(double.IsFinite(m.Position) && m.Position >= 0 && m.Position <= m.Path.Length - 1 &&
                    double.IsFinite(m.PreviousPosition) && m.PreviousPosition >= 0 && m.PreviousPosition <= m.Path.Length - 1, "forest machine position");
                CheckpointGuard.NonNegative(m.Cargo, "forest machine cargo"); CheckpointGuard.Require(double.IsFinite(m.WorkTime) && m.WorkTime > -1, "forest machine work time");   // the wait for a trail once ended a step below zero
                CheckpointGuard.NonNegative(m.LogTransferVolume, "grapple volume"); CheckpointGuard.NonNegative(m.LogTransferValue, "grapple value"); CheckpointGuard.NonNegative(m.LogCycleDuration, "log cycle duration");
                CheckpointGuard.Require(double.IsFinite(m.LogGripPhase) && double.IsFinite(m.LogReleasePhase) && m.LogGripPhase >= .01 &&
                    m.LogReleasePhase > m.LogGripPhase && m.LogReleasePhase <= .99, "grapple timing");
                if (m.Passing is { } pass)
                    CheckpointGuard.Require(m.State == ForestMachineState.Driving && pass.Obstacle != 0 &&
                        Math.Abs(pass.Centre - m.Position) <= PassingMove.HalfLength, "machine pass");
                if (m.Bundle is { } bundle)
                    CheckpointGuard.Require(m.Kind == ForestMachineKind.Harvester && float.IsFinite(bundle.X) &&
                        float.IsFinite(bundle.Y) && float.IsFinite(bundle.Yaw) && bundle.Lift is >= 0 and <= 1, "ground bundle");
                if (m.GrapplePiece is { } held) {
                    CutLog.Restore([held], m.LogTransferVolume, m.LogTransferValue);
                    CheckpointGuard.Require(Math.Abs(held.Volume - m.LogTransferVolume) < .00001, "grapple piece");
                }
                CheckpointGuard.Require((m.GrapplePiece != null || m.LogTransferVolume <= ForwarderLoading.LogVolume + .001f) && (m.LogTransferVolume == 0 || (m.Kind == ForestMachineKind.Forwarder && m.LogCycleDuration > 0 && m.State is ForestMachineState.Loading or ForestMachineState.Unloading)), "grapple state");
                CheckpointGuard.NonNegative(m.CargoValue, "forest machine cargo value"); CheckpointGuard.NonNegative(m.FuelUsed, "forest machine fuel");
                CheckpointGuard.Require(m.Cargo <= GameTuning.Spec(Tune.ForwarderCapacity).Max + 0.001f && m.Destination >= -1 && m.Destination < terrain.Tiles.Count, "forest machine cargo");
                m.Grades.Validate(m.Cargo, m.CargoValue);
                CheckpointGuard.Require(m.Ledger.Valid, "machine ledger");
                CheckpointGuard.Require(m.PieceDiameters == null || Array.TrueForAll(m.PieceDiameters, d => float.IsFinite(d) && d >= 0), "bunk piece diameters");
                if (m.EnteredRut is float rut) CheckpointGuard.Unit(rut, "machine passage rut");
                if (m.LastHaulActual is { } actual) {
                    CheckpointGuard.Require(m.LastLoadedRoute != null, "loaded haul measurement");
                    CheckpointGuard.NonNegative(actual.Seconds, "loaded haul duration");
                    CheckpointGuard.NonNegative(actual.Litres, "loaded haul diesel");
                }
                if (m.LastLoadedRoute is { } route) {
                    bool Valid(HaulRouteEstimate option) => option != null && option.Segments >= 0 &&
                        double.IsFinite(option.Score) && option.Score >= 0 &&
                        (option.Seconds == null || double.IsFinite(option.Seconds.Value) && option.Seconds >= 0);
                    CheckpointGuard.Require(m.Kind == ForestMachineKind.Forwarder && terrain.IsValidTileId(route.From) &&
                        terrain.IsValidTileId(route.Via) && terrain.IsValidTileId(route.To) && float.IsFinite(route.Cargo) &&
                        route.Cargo > 0 && Valid(route.Selected) && (route.Shorter == null ||
                        Valid(route.Shorter) && route.Shorter.Segments < route.Selected.Segments), "loaded route decision");
                }
                m.GrappleGrades.Validate(m.LogTransferVolume, m.LogTransferValue);
                if (m.WorkDeparture is { } origin)
                    CheckpointGuard.Require(double.IsFinite(origin.X) && double.IsFinite(origin.Y), "work departure");
                if (m.ProcessorStem is { } stem)
                    CheckpointGuard.Require(m.Kind == ForestMachineKind.Harvester && stem.Id < (ulong)forest.IndividualTrees.StateSize &&
                        Enum.IsDefined(stem.Species) && float.IsFinite(stem.X) && float.IsFinite(stem.Y) && float.IsFinite(stem.Z) &&
                        stem.GripTime is >= 0 and <= ProcessorStem.CutSeconds && stem.FallRemaining is >= 0 and <= ProcessorStem.FallSeconds &&
                        float.IsFinite(stem.DirectionX) && float.IsFinite(stem.DirectionY) && float.IsFinite(stem.Diameter) && stem.Diameter >= 0, "processor stem");
                if (m.Haul is {} haul) CheckpointGuard.Require(m.Kind == ForestMachineKind.Harvester && haul.ProcessorId == m.Id &&
                    haul.Compartment > 0 && haul.Compartment <= (s.Compartments?.Length ?? 0) && haul.StackId > 0 &&
                    terrain.IsValidTileId(haul.MillTile) && haul.Carrier is FleetVehicleType.Forwarder or FleetVehicleType.Truck or FleetVehicleType.Train &&
                    haul.CarrierId > 0 && (m.Target < 0 || m.Target == haul.StackId), "processor timber haul");
                machines.Add(new ForestMachine { Id = m.Id, Kind = m.Kind, Skidder = m.Skidder && m.Kind == ForestMachineKind.Forwarder, Crew = m.Skidder ? SkidderCrew.Restore(m.Crew, terrain.IsValidTileId) : null, TuningSource = this, Haul = m.Haul, WaitWhenEmpty = m.WaitWhenEmpty, Site = m.Site < 0 ? null : sites[m.Site], Path = (int[])m.Path.Clone(),
                    Home = m.Home < 0 ? null : depots[m.Home], HomeRequested = m.HomeRequested, Source = Stack(m.Source), Target = Stack(m.Target),
                    Destination = m.Destination, PathPosition = m.Position, PreviousPathPosition = m.PreviousPosition, State = m.State, Goal = m.Goal,
                    Pieces = CutLog.Restore(m.Pieces, m.Cargo, m.CargoValue), GrapplePiece = m.GrapplePiece, PickIndex = m.PickPosition - 1, Bundle = m.Bundle, Passing = m.Passing,
                    Grades = m.Grades, GrappleGrades = m.GrappleGrades, Ledger = m.Ledger, LegacyDiameters = (float[])(m.PieceDiameters ?? []).Clone(), EnteredRut = m.EnteredRut, LastLoadedRoute = m.LastLoadedRoute, LastHaulActual = m.LastHaulActual, WorkDeparture = m.WorkDeparture, ProcessorStem = m.ProcessorStem, FollowedTreeInLoad = m.FollowedTreeInLoad, StemWait = m.StemWait, StemWaitStem = m.StemWaitStem, Cargo = m.Cargo, CargoValue = m.CargoValue, WorkTime = Math.Max(0, m.WorkTime), FuelUsed = m.FuelUsed, UnitPrice = Math.Max(0, m.UnitPrice),
                    Upkeep = Restore(m.Upkeep, (uint)m.Id * 2654435761u), HasWork = m.HasWork, LogTransferVolume = m.LogTransferVolume, LogTransferValue = m.LogTransferValue, LogCycleDuration = m.LogCycleDuration,
                    LogGripPhase = m.LogGripPhase, LogReleasePhase = m.LogReleasePhase,
                    SteeringDriver = m.Rig == null ? null : new RigPathFollower(VehicleKinematics.Restore(m.Rig), m.Rig.DriveGear, m.Rig.DriveLeg, m.Rig.AppliedSpeed) });
            }
            // Before the crews a skidder carried from stack to stack. It puts down what it holds and goes home.
            var outdated = new List<ForestMachine>();
            foreach (var m in s.Machines ?? [])
                if (m.Skidder && m.Crew == null && m.Source >= 0) outdated.Add(machines.Find(machine => machine.Id == m.Id));
            foreach (var machine in outdated) machine.HomeRequested = true;
            foreach (var depot in depots) {
                var move = depot.Move;
                if (move == default) continue;
                CheckpointGuard.Require(move.Machine == 0 && trucks.Exists(t => t.Id == move.Truck && t.Home == depot &&
                        (move.Parking ? t.Phase != TruckPhase.Parked : t.Phase == TruckPhase.ToWork)) ||
                    move.Truck == 0 && machines.Exists(m => m.Id == move.Machine && m.Home == depot &&
                        m.State == ForestMachineState.Driving && (move.Parking ? m.Arrived : m.InYard)), "depot vehicle");
            }
            CheckpointGuard.NonNegative(s.Income, "income"); CheckpointGuard.NonNegative(s.RunningCosts, "running costs");
            fenceServicedAt.Clear();
            CheckpointGuard.NonNegative(s.FenceWearClock, "fence wear clock");
            FenceWearClock = s.FenceWearClock;
            FenceRevision++;
            Compartments.Clear(); compartmentAt.Clear(); outlines.Clear(); CompartmentNames.Clear();
            foreach (var corners in s.Compartments ?? Array.Empty<int[]>()) {
                yield return 1;
                CheckpointGuard.Require(DefineCompartment(corners), "forest compartment boundary");
            }
            foreach (int number in s.Fences ?? Array.Empty<int>()) {
                double serviced = s.FenceServicedAt?.GetValueOrDefault(number) ?? 0;
                CheckpointGuard.Require(number > 0 && number <= Compartments.Count && serviced >= 0 && serviced <= FenceWearClock &&
                    fenceServicedAt.TryAdd(number, serviced), "compartment fence");
            }
            if (s.CompartmentNames != null) foreach (var (number, name) in s.CompartmentNames) {
                CheckpointGuard.Require(number >= 1 && number <= Compartments.Count && !string.IsNullOrWhiteSpace(name) && name.Length <= NameLength, "compartment name");
                CompartmentNames.Add(number, name);
            }
            LastSelection.Clear();
            if (s.LastSelection != null) foreach (var (number, year) in s.LastSelection) {
                CheckpointGuard.Require(number > 0 && number <= Compartments.Count, "last selection parcel");
                CheckpointGuard.NonNegative(year, "selection year");
                LastSelection.Add(number, year);
            }
            Treatments.Clear();
            if (s.Treatments != null) foreach (var (number, treatment) in s.Treatments) {
                CheckpointGuard.Require(number >= 1 && number <= Compartments.Count && treatment.Percent is >= 1 and <= 99 && (!treatment.Conversion || treatment.ContinuousCover), "stand treatment");
                Treatments.Add(number, treatment);
                yield return 1;
            }
            Plans.Clear();
            if (s.Plans != null) foreach (var (number, plan) in s.Plans) {
                CheckpointGuard.Require(number >= 1 && number <= Compartments.Count && plan is { Revision: > 0, Issued: >= 0 } &&
                    double.IsFinite(plan.StartYear) && plan.StartYear >= 0 && TreatmentStep.ValidSequence(plan.Steps) && plan.Issued <= plan.Steps.Length, "treatment plan");
                Plans.Add(number, plan);
                yield return 1;
            }
            PlanTemplates.Clear();
            if (s.PlanTemplates != null) foreach (var (name, steps) in s.PlanTemplates) {
                CheckpointGuard.Require(!string.IsNullOrWhiteSpace(name) && TreatmentStep.ValidSequence(steps) && steps.Length > 0 &&
                    steps.All(step => step.Marking == null || step.Marking.Cut.Length + step.Marking.Keep.Length == 0) &&
                    PlanTemplates.TryAdd(name, steps), "treatment template");
                yield return 1;
            }
            MaintainedFences.Clear();
            foreach (int number in s.MaintainedFences ?? Array.Empty<int>())
                CheckpointGuard.Require(fenceServicedAt.ContainsKey(number) && MaintainedFences.Add(number), "maintained fence");
            CheckpointGuard.Require(s.FenceServicedAt == null || s.FenceServicedAt.Count == fenceServicedAt.Count &&
                s.FenceServicedAt.Keys.All(fenceServicedAt.ContainsKey), "fence service history");
            foreach (var site in sites)
                CheckpointGuard.Require(site.CompartmentNumber == 0 || site.Tiles.All(id => CompartmentAt(id)?.Number == site.CompartmentNumber), "harvest compartment");
            foreach (var machine in machines) if (machine.Site?.Tiles.Length == 0) machine.Site = null;   // the plant took the whole felling
            Sites.Clear(); Sites.AddRange(sites.Where(site => site.Tiles.Length > 0)); Mills.Clear(); Mills.AddRange(mills);
            Estates.Clear(); Estates.AddRange(estates); Act(0);
            Land = null;
            if (s.Land != null) {
                var land = new LandRegister(terrain.Settings.TileColumns, terrain.Settings.TileRows);
                CheckpointGuard.Require(s.Land.Length == land.Owners.Length && Array.TrueForAll(s.Land, o => o >= LandRegister.State && o < estates.Count), "land register");
                s.Land.CopyTo(land.Owners, 0);
                Land = land;
            }
            Status = s.Status;
            Machines.Clear(); Machines.AddRange(machines); nextMachineId = s.NextMachineId;
            if (outdated.Count > 0) Status = $"{MachineName(outdated[0])} új munkarendet kapott: leteszi, ami nála van, és hazamegy. Ezután jelölt vágásba küldhető.";
            Depots.Clear(); Depots.AddRange(depots); Trucks.Clear(); Trucks.AddRange(trucks); nextTruckId = s.NextTruckId;
            Stacks.Clear(); Stacks.AddRange(stacks); nextStackId = nextStack; Income = s.Income; RunningCosts = s.RunningCosts;
            RestoreGameFixtures(s.GameFixtures);
            foreach (int unit in RestoreRailwaysWork(s.Railways)) yield return unit;
            barriers.Clear();
            if (s.BarrierArms != null) foreach (var (tile, arm) in s.BarrierArms) {
                CheckpointGuard.Require(terrain.IsValidTileId(tile) && terrain.IsRoadTile(tile) && terrain.IsRail(tile), "level crossing");
                CheckpointGuard.Unit(arm, "barrier arm");
                barriers[tile] = arm;
            }
            CloseCrossings();
            RestoreOffices(s.ForestryOffices);
            Surveys.Clear();
            if (s.Surveys != null) foreach (var (number, list) in s.Surveys) {
                CheckpointGuard.Require(number >= 1 && number <= Compartments.Count && list != null && list.All(v => v != null && double.IsFinite(v.Year)), "stand survey");
                Surveys.Add(number, list.ToList());
            }
            SurveyedYear = s.SurveyedYear ?? int.MinValue;
            foreach (var machine in machines)
                if (machine.Haul is { Carrier: FleetVehicleType.Train } rail)
                    CheckpointGuard.Require(rail.CarrierId == rail.StackId && Railways.Exists(r =>
                        StackAt(r.From)?.Id == rail.StackId && r.To == rail.MillTile), "rail haul destination");
            // Older saves used four tiles. Grow only into vacant land, preserving the original access and anchor.
            foreach (var depot in depots) {
                if (!depot.Compact || !terrain.TryGetBuildingFootprint(depot.TileId, Depot.Side, out var pad, out var centre, depot.Footprint)
                    || !depot.Footprint.All(pad.Contains) || pad.Any(id => StackAt(id) != null || forest.HasPhysicalObjects(id)
                        || forest.TryGetStand(id, out _) || sites.Any(site => site.Tiles.Contains(id)))) continue;
                terrain.SetBuildingFootprint(pad);
                depot.Footprint = pad;
                depot.Position = centre;
                yield return 1;
            }
            foreach (var mill in Mills) SetGates(mill);
            foreach (var stack in Stacks) SetLane(stack);
            foreach (var depot in Depots) SetGates(depot);
            pendingTruckVehicles.Clear(); pendingTruckVehicles.AddRange(pending);
        }

        private static UpkeepCheckpoint Capture(VehicleUpkeep u) => new(u.Wear, u.Broken, u.RepairLeft, u.Seed, u.Breakdowns, u.ServiceBooked);

        private static VehicleUpkeep Restore(UpkeepCheckpoint u, uint seed)
        {
            if (u == null) return new VehicleUpkeep(seed);
            CheckpointGuard.Unit(u.Wear, "vehicle wear"); CheckpointGuard.NonNegative(u.RepairLeft, "vehicle repair");
            CheckpointGuard.Require(u.Breakdowns >= 0 && u.RepairLeft <= GameTuning.Spec(Tune.RepairSeconds).Max, "vehicle breakdowns");
            var restored = VehicleUpkeep.FromState(u.Seed);
            restored.ServiceBooked = u.ServiceBooked; restored.Wear = u.Wear; restored.Broken = u.Broken; restored.RepairLeft = u.RepairLeft; restored.Breakdowns = u.Breakdowns;
            return restored;
        }

        // Fleet trucks refer to their road vehicles by id; vehicles are restored after the logistics.
        private readonly List<(FleetTruck Truck, int Vehicle)> pendingTruckVehicles = new();

        internal void BindVehicles(VehicleSystem vehicles) => SimulationWork.Complete(BindVehiclesWork(vehicles));
        internal IEnumerable<int> BindVehiclesWork(VehicleSystem vehicles)
        {
            Vehicles = vehicles;
            var assigned = new HashSet<int>();
            foreach (var (truck, id) in pendingTruckVehicles)
            {
                yield return 1;
                CheckpointGuard.Require(assigned.Add(id), "duplicate fleet vehicle");
                truck.Vehicle = vehicles.Find(id);
                CheckpointGuard.Require(truck.Vehicle != null && truck.Vehicle.Transit == (truck.Phase != TruckPhase.Working), "fleet truck vehicle");
                if (truck.Rigid is { } rigid) { CheckpointGuard.Require(truck.Vehicle.CargoCapacity == rigid.Capacity, "truck capacity"); truck.Vehicle.Rigid = rigid; }
                truck.Grades.Validate(truck.Vehicle.CargoAmount, truck.CargoValue);
                truck.Vehicle.LogDiameter = truck.Grades.Total.MeanDiameter;
            }
            foreach (var carrier in vehicles.Vehicles) {
                if (carrier.Freight is { } order)
                    CheckpointGuard.Require(MillAt(order.Mill) is { } plant && plant.Kind != ForestIndustry.EstateSawmill && (Depots.Exists(d => d.TileId == order.Depot) || MillAt(order.Depot) is { } partner && partner.TileId == order.Depot && (order.Cargo == IndustrySupply.Export ? partner.Buys == plant.Kind : partner.Product == order.Cargo)) && !assigned.Contains(carrier.Id), "freight destination");
                yield return 1;
            }
            pendingTruckVehicles.Clear();
        }
    }
}
