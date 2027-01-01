using System;
using System.Collections.Generic;
using System.Linq;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>
/// The forestry office: a building on the road network whose foresters drive out to the compartments. When the estate
/// is supervised (<see cref="ForestryLogistics.SupervisionActive"/>) every field order on a compartment waits for a
/// forester to arrive at its entrance and finish the preparation; only then does the original order run.
/// </summary>
internal sealed class ForestryOffice
{
    internal int Id;
    internal int TileId;
    internal int[] Footprint;
    internal Vector3 Position;
    /// <summary>The side the player turned it to, 1 to 4; 0 faces the longest road.</summary>
    internal int Front;
    internal readonly List<Forester> Foresters = new();
    internal string Name => $"{Id}. erdészet";
}

internal enum ForesterPhase : byte { Parked, Driving, Working, Returning }

/// <summary>A forester and the off-road car. Moves tile by tile over the service network, like the fire engine.</summary>
internal sealed class Forester : ServiceCar
{
    internal int Id;
    internal ForestryOffice Office;
    internal readonly RigPresentation Presentation = new();
    internal int ShuttleOffice;
    internal ForesterPhase Phase;
    internal double WorkLeft;
    internal ulong BlockedAt = ulong.MaxValue;
    internal ForesterJob Job;
    internal bool WorkingOnSite => Phase == ForesterPhase.Working && (ShuttleOffice == 0 || Job != null);
}

internal enum ForesterJobKind : byte { Order, Survey }

/// <summary>Field work that waits for a forester. An order keeps the player's original compartment command.</summary>
internal sealed class ForesterJob
{
    internal int Id;
    internal ForesterJobKind Kind;
    internal int Compartment;
    internal int OfficeId;
    internal int Tile, Work, Option;
    internal string Payload;
    internal double QueuedYear;
    /// <summary>Navigation version at the last failed route search; the search is not repeated until the network changes.</summary>
    internal ulong BlockedAt = ulong.MaxValue;
    internal string Problem;
    internal string Describe(ForestryLogistics logistics) => Kind == ForesterJobKind.Survey
        ? $"Felmérés · {logistics.CompartmentName(Compartment)}"
        : $"{ForestryLogistics.WorkName((CompartmentWork)Work)} · {logistics.CompartmentName(Compartment)}";
}

internal enum CompartmentLink : byte { Connected, TooFar, NoRoad }

/// <summary>How a forestry office reaches a compartment: the entrance, the office and the service-route length in tiles.</summary>
internal readonly record struct CompartmentAccessInfo(CompartmentLink Link, int OfficeId, int Entrance, int Distance)
{
    internal bool Connected => Link == CompartmentLink.Connected;
}

/// <summary>A compartment order a forester has prepared; it runs through the ordinary command path, supervised.</summary>
internal readonly record struct SupervisedOrder(int Tile, int Work, int Option, string Payload, int JobId, ForesterJobKind Kind = ForesterJobKind.Order, int Compartment = 0);

internal sealed partial class ForestryLogistics
{
    internal readonly List<ForestryOffice> Offices = new();
    internal readonly List<ForesterJob> ForesterJobs = new();
    internal readonly List<SupervisedOrder> ReadyOrders = new();
    private int nextOfficeId = 1, nextForesterId = 1, nextForesterJobId = 1;
    internal int OfficeRevision { get; private set; }

    /// <summary>Supervised play: forestry orders wait for a forester. Old estates without an office keep immediate orders.</summary>
    internal bool SupervisionActive => Offices.Count > 0 || Tuning[Tune.ForestryOfficeRequired] >= .5;

    internal static bool NeedsForester(CompartmentWork work) => work is CompartmentWork.Plant or CompartmentWork.Tend or
        CompartmentWork.Thin or CompartmentWork.Harvest or CompartmentWork.ApplyTreatment or CompartmentWork.IssueStep or
        CompartmentWork.BuildFence or CompartmentWork.RepairFence;

    internal static string WorkName(CompartmentWork work) => work switch {
        CompartmentWork.Plant => "Telepítés", CompartmentWork.Tend => "Ápolás", CompartmentWork.Thin => "Gyérítés",
        CompartmentWork.Harvest => "Véghasználat", CompartmentWork.ApplyTreatment => "Kezelés",
        CompartmentWork.IssueStep => "Tervlépés", CompartmentWork.BuildFence => "Kerítésépítés",
        CompartmentWork.RepairFence => "Kerítésjavítás", _ => "Munka"
    };

    internal ForestryOffice OfficeAt(int tile) => Offices.Find(o => Array.IndexOf(o.Footprint, tile) >= 0);
    internal IEnumerable<Forester> Foresters => Offices.SelectMany(o => o.Foresters);

    internal IEnumerable<int> PlaceOfficeWork(int id, WorkResult<bool> result, int front = 0)
    {
        if (!terrain.TryGetSawmillFootprint(id, out var footprint, out var position)) {
            Status = "Az erdészethez 2×2 sík, száraz, szabad épülethely kell."; yield break;
        }
        bool trees = false;
        foreach (int tile in footprint) {
            if (StackAt(tile) != null) { Status = "A területet sarang foglalja."; yield break; }
            if (SiteAt(tile) != null) { Status = "Kijelölt munkaterületre nem épülhet erdészet."; yield break; }
            if (forest.HasPhysicalObjects(tile)) { Status = "Az erdészet helyét fa, tuskó vagy faanyag foglalja. A buldózer (B) megtisztítja."; yield break; }
            trees |= forest.TryGetStand(tile, out _); yield return 1;
        }
        if (terrain.FindNetworkDocks(footprint).Count == 0) { Status = "Az erdészetnek út mellé kell kerülnie."; yield break; }
        if (trees) foreach (int unit in forest.ClearTerrainTilesWork(footprint)) yield return unit;
        var office = new ForestryOffice { Id = nextOfficeId++, TileId = id, Footprint = footprint, Position = position, Front = front };
        Offices.Add(office); terrain.SetBuildingGates(footprint, TerrainMap.OneGate, face: front); terrain.SetBuildingFootprint(footprint); yield return 1;
        int count = (int)Math.Clamp(Math.Round(Tuning[Tune.ForestryOfficeForesters]), 0, Tuning[Tune.ForestryOfficeMaxForesters]);
        for (int i = 0; i < count; i++) AddForester(office);
        OfficeRevision++;
        Status = $"{office.Name} kész · {count} erdész terepjáróval.";
        result.Value = true;
    }

    internal Forester AddForester(ForestryOffice office)
    {
        var forester = new Forester { Id = nextForesterId++, Office = office, Tile = office.TileId };
        office.Foresters.Add(forester);
        OfficeRevision++;
        return forester;
    }

    internal bool CanHire(ForestryOffice office) => office.Foresters.Count < Tuning[Tune.ForestryOfficeMaxForesters];

    // ------------------------------------------------------------ access

    private ulong accessVersion = ulong.MaxValue;
    private int accessOffices = -1, accessCompartments = -1;
    private readonly Dictionary<int, CompartmentAccessInfo> accessCache = new();

    /// <summary>Entrances: network tiles inside the compartment or sharing an edge with it, or else the roads and landings whose buffer zone reaches it.</summary>
    internal List<int> Entrances(ForestCompartment parcel)
    {
        var seen = new HashSet<int>();
        var found = new List<int>();
        Span<int> next = stackalloc int[4];
        foreach (int tile in parcel.Tiles) {
            if (terrain.IsNetworkTile(tile) && seen.Add(tile)) found.Add(tile);
            int n = terrain.GetTileNeighbours(tile, next);
            for (int i = 0; i < n; i++)
                if (terrain.IsNetworkTile(next[i]) && seen.Add(next[i])) found.Add(next[i]);
        }
        // A road or trail at the boundary is where the machines go in; only without one do they come over open ground.
        if (found.Count == 0)
            foreach (int tile in OverlandEntrances(parcel))
                if (seen.Add(tile)) found.Add(tile);
        return found;
    }

    private bool ServiceOpen(int tile) => ForestAccess.Condition(terrain, tile) >= Tuning[Tune.MinimumServiceCondition];

    /// <summary>How (and whether) the offices reach the compartment. Cached until the network or the offices change.</summary>
    internal CompartmentAccessInfo AccessOf(ForestCompartment parcel)
    {
        if (accessVersion != terrain.NavigationVersion || accessOffices != OfficeRevision || accessCompartments != FenceRevision + Compartments.Count) {
            accessCache.Clear();
            accessVersion = terrain.NavigationVersion; accessOffices = OfficeRevision; accessCompartments = FenceRevision + Compartments.Count;
        }
        if (accessCache.TryGetValue(parcel.Number, out var known)) return known;
        var info = MeasureAccess(parcel);
        accessCache[parcel.Number] = info;
        return info;
    }

    internal void InvalidateAccess() => accessVersion = ulong.MaxValue;

    /// <summary>Access of a parcel that is not registered yet (a proposal): measured afresh, never cached.
    /// Without supervision only the road matters.</summary>
    internal CompartmentLink ProbeAccess(ForestCompartment parcel)
    {
        var info = MeasureAccess(parcel);
        return SupervisionActive || info.Link == CompartmentLink.Connected ? info.Link :
            info.Entrance >= 0 ? CompartmentLink.Connected : CompartmentLink.NoRoad;
    }

    private CompartmentAccessInfo MeasureAccess(ForestCompartment parcel)
    {
        var entrances = Entrances(parcel).Where(ServiceOpen).ToHashSet();
        if (Offices.Count == 0 || entrances.Count == 0) return new(CompartmentLink.NoRoad, 0, entrances.Count > 0 ? entrances.Min() : -1, -1);
        // Multi-source breadth-first search from every office dock over open service links.
        var distance = new Dictionary<int, (int Steps, int Office)>();
        var queue = new Queue<int>();
        foreach (var office in Offices.OrderBy(o => o.Id))
            foreach (int dock in terrain.FindNetworkDocks(office.Footprint))
                if (ServiceOpen(dock) && distance.TryAdd(dock, (1, office.Id))) queue.Enqueue(dock);
        Span<int> next = stackalloc int[4];
        int reach = (int)Tuning[Tune.ForesterReachTiles];
        while (queue.TryDequeue(out int tile)) {
            var here = distance[tile];
            if (entrances.Contains(tile))
                return new(here.Steps <= reach ? CompartmentLink.Connected : CompartmentLink.TooFar, here.Office, tile, here.Steps);
            int n = terrain.GetNetworkNeighbours(tile, next);
            for (int i = 0; i < n; i++)
                if (ServiceOpen(next[i]) && distance.TryAdd(next[i], (here.Steps + 1, here.Office))) queue.Enqueue(next[i]);
        }
        return new(CompartmentLink.NoRoad, 0, entrances.Min(), -1);
    }

    internal static string AccessText(CompartmentAccessInfo access, ForestryLogistics logistics) => access.Link switch {
        CompartmentLink.Connected => $"Bekötve · {logistics.Offices.Find(o => o.Id == access.OfficeId)?.Name} · {access.Distance} csempe",
        CompartmentLink.TooFar => $"Túl messze · {access.Distance} csempe (legfeljebb {logistics.Tuning[Tune.ForesterReachTiles]:0})",
        _ => logistics.Offices.Count == 0 ? "Nincs erdészet · építs erdészetet út mellé" : "Nincs útkapcsolat · építs utat az erdészettől"
    };

    // ------------------------------------------------------------ jobs

    /// <summary>Queues a compartment order for the office that reaches it. Returns the refusal, or null when queued.</summary>
    internal string QueueForesterOrder(ForestCompartment parcel, int tile, int work, int option, string payload, double year,
        ForesterJobKind kind = ForesterJobKind.Order, bool announce = true)
    {
        var access = AccessOf(parcel);
        if (!access.Connected) return AccessText(access, this);
        var job = new ForesterJob { Id = nextForesterJobId++, Kind = kind, Compartment = parcel.Number, OfficeId = access.OfficeId,
            Tile = tile, Work = work, Option = option, Payload = payload, QueuedYear = year };
        ForesterJobs.Add(job);
        int waiting = ForesterJobs.Count(j => j.OfficeId == access.OfficeId);
        if (announce) Status = $"{job.Describe(this)} · az erdész kimegy a helyszínre ({waiting}. a sorban).";
        return null;
    }

    internal bool HasPendingSurvey(int compartment) =>
        ForesterJobs.Exists(j => j.Kind == ForesterJobKind.Survey && j.Compartment == compartment) ||
        Foresters.Any(f => f.Job is { Kind: ForesterJobKind.Survey } j && j.Compartment == compartment);

    internal IEnumerable<ForesterJob> QueueOf(ForestryOffice office) => ForesterJobs.Where(j => j.OfficeId == office.Id);

    /// <summary>Average waiting time of the office's queue in forest years.</summary>
    internal double AverageWait(ForestryOffice office, double year)
    {
        var jobs = QueueOf(office).ToArray();
        return jobs.Length == 0 ? 0 : jobs.Average(j => year - j.QueuedYear);
    }

    internal IEnumerable<int> UpdateForestersWork(double seconds)
    {
        if (Offices.Count == 0) yield break;
        RunningCosts += Foresters.Count() * Tuning[Tune.ForesterWagePerHour] * seconds / 3600;
        foreach (var office in Offices) {
            foreach (var forester in office.Foresters) {
                yield return 1;
                switch (forester.Phase) {
                    case ForesterPhase.Parked:
                        if (forester.ShuttleOffice != 0 && forester.WorkLeft > 0) {
                            forester.WorkLeft = Math.Max(0, forester.WorkLeft - seconds);
                            if (forester.WorkLeft > 0) break;
                        }
                        foreach (int unit in DispatchWork(forester)) yield return unit;
                        break;
                    case ForesterPhase.Working:
                        forester.WorkLeft -= seconds;
                        if (forester.WorkLeft > 0) break;
                        if (forester.ShuttleOffice != 0 && forester.Job == null && !ClearGate(forester.Tile)) break;
                        FinishJob(forester);
                        foreach (int unit in ReturnHomeWork(forester)) yield return unit;
                        break;
                    default:
                        foreach (int unit in DriveWork(forester, seconds)) yield return unit;
                        break;
                }
            }
        }
    }

    private bool ClearGate(int tile)
    {
        var gate = MachineGuide.Tile(terrain, tile);
        foreach (var (car, _) in ServiceCars())
            if (car.Tile == tile || car.Ride != null && (car.Ride.Units[0].Axle - gate).Length < TileMetres) return false;
        if (Vehicles != null) foreach (var truck in Vehicles.Vehicles) {
            if (truck.DockQueued || truck.AtDepotGate || truck.TransitArrived || truck.Kinematics == null) continue;
            if ((truck.Kinematics.Units[0].Axle - gate).Length < 1.8 * TileMetres) return false;
        }
        return true;
    }

    private IEnumerable<int> DispatchWork(Forester forester)
    {
        ulong version = terrain.NavigationVersion;
        // Keep at least one driver available to carry out player orders at every office.
        bool coverFieldWork = forester.ShuttleOffice != 0 && forester.Office.Foresters.TrueForAll(f => f.ShuttleOffice != 0) &&
            ForesterJobs.Exists(j => j.OfficeId == forester.Office.Id && j.BlockedAt != version);
        if (forester.ShuttleOffice != 0 && !coverFieldWork) {
            if (forester.BlockedAt == version) yield break;
            var destination = Offices.Find(o => o.Id == forester.ShuttleOffice);
            if (destination != null) {
                var entrances = terrain.FindNetworkDocks(destination.Footprint).Where(ServiceOpen).ToHashSet();
                var route = new WorkResult<int[]>();
                foreach (int dock in terrain.FindNetworkDocks(forester.Office.Footprint)) {
                    if (!ServiceOpen(dock)) continue;
                    foreach (int unit in FireRouteWork(dock, entrances.Contains, route)) yield return unit;
                    if (route.Value is not { Length: > 1 } path) continue;
                    // Let the preceding car leave the gate before joining its lane.
                    if (!ClearGate(dock) || ServiceCars().Any(a => a.Car.Tile == path[1])) {
                        forester.WorkLeft = 1;
                        yield break;
                    }
                    forester.BlockedAt = ulong.MaxValue;
                    SetForesterRoute(forester, ForesterPhase.Driving, path);
                    yield break;
                }
                forester.BlockedAt = version;
                yield break;
            }
            forester.ShuttleOffice = 0;
            forester.CruiseLimit = 0;
        }
        foreach (var job in ForesterJobs.ToArray()) {
            if (job.OfficeId != forester.Office.Id || job.BlockedAt == version) continue;
            var parcel = job.Compartment >= 1 && job.Compartment <= Compartments.Count ? Compartments[job.Compartment - 1] : null;
            if (parcel == null) { job.BlockedAt = version; job.Problem = "A részlet megszűnt."; continue; }
            var entrances = Entrances(parcel).Where(ServiceOpen).ToHashSet();
            var route = new WorkResult<int[]>();
            foreach (int dock in terrain.FindNetworkDocks(forester.Office.Footprint)) {
                if (!ServiceOpen(dock)) continue;
                foreach (int unit in FireRouteWork(dock, entrances.Contains, route)) yield return unit;
                if (route.Value != null) break;
            }
            if (route.Value == null) {
                job.BlockedAt = version;
                job.Problem = "Nincs járható út a részlet bejáratáig.";
                continue;
            }
            if (!ClearGate(route.Value[0])) yield break;
            job.Problem = null;
            ForesterJobs.Remove(job);
            forester.Job = job;
            SetForesterRoute(forester, ForesterPhase.Driving, route.Value);
            yield break;
        }
    }

    private void SetForesterRoute(Forester forester, ForesterPhase phase, int[] path)
    {
        forester.Follow(path);
        forester.Phase = phase;
        if (forester.Path.Length > 0) forester.Tile = forester.Path[0];
        OfficeRevision++;
    }

    private IEnumerable<int> DriveWork(Forester forester, double seconds)
    {
        if (forester.Path.Length == 0) {
            // No route (it was cut): try again from where the car stands.
            if (forester.Phase == ForesterPhase.Returning) foreach (int unit in ReturnHomeWork(forester)) yield return unit;
            else { RequeueJob(forester); foreach (int unit in ReturnHomeWork(forester)) yield return unit; }
            yield break;
        }
        forester.Motion.Begin();
        if (!DriveCar(forester, Tuning[Tune.ForesterSpeed], seconds, (from, to) =>
                terrain.IsNetworkTile(to) && terrain.AreNetworkNeighbours(from, to) && ServiceOpen(to))) {
            if (forester.Phase == ForesterPhase.Driving) RequeueJob(forester);
            foreach (int unit in ReturnHomeWork(forester)) yield return unit;
            yield break;
        }
        yield return 1;
        if (!forester.AtEnd) yield break;
        if (forester.Phase == ForesterPhase.Returning) {
            forester.Phase = ForesterPhase.Parked;
            forester.Tile = forester.Office.TileId;
            forester.Follow([]);
            if (forester.ShuttleOffice != 0) forester.WorkLeft = 6;
        } else {
            forester.Phase = ForesterPhase.Working;
            // An interoffice trip turns around inside the destination yard.
            if (forester.ShuttleOffice != 0 && forester.Job == null) forester.Follow([]);
            forester.WorkLeft = forester.Job != null || forester.ShuttleOffice == 0 ? Tuning[Tune.ForesterWorkSeconds] : 4;
        }
        OfficeRevision++;
    }

    private void RequeueJob(Forester forester)
    {
        if (forester.Job == null) return;
        forester.Job.BlockedAt = ulong.MaxValue;
        ForesterJobs.Insert(0, forester.Job);
        forester.Job = null;
    }

    private void FinishJob(Forester forester)
    {
        var job = forester.Job;
        forester.Job = null;
        if (job == null) return;
        ReadyOrders.Add(new SupervisedOrder(job.Tile, job.Work, job.Option, job.Payload, job.Id, job.Kind, job.Compartment));
    }

    private IEnumerable<int> ReturnHomeWork(Forester forester)
    {
        var docks = terrain.FindNetworkDocks(forester.Office.Footprint).ToHashSet();
        var route = new WorkResult<int[]>();
        if (docks.Contains(forester.Tile) || !terrain.IsNetworkTile(forester.Tile)) {
            forester.Phase = ForesterPhase.Parked; forester.Tile = forester.Office.TileId; forester.Follow([]);
            OfficeRevision++;
            yield break;
        }
        if (forester.BlockedAt == terrain.NavigationVersion) { forester.Phase = ForesterPhase.Returning; yield break; }
        foreach (int unit in FireRouteWork(forester.Tile, docks.Contains, route)) yield return unit;
        // An empty route means wait where the car stands until the network changes.
        forester.BlockedAt = route.Value == null ? terrain.NavigationVersion : ulong.MaxValue;
        SetForesterRoute(forester, ForesterPhase.Returning, route.Value);
    }

    internal SupervisedOrder? TakeReadyOrder()
    {
        if (ReadyOrders.Count == 0) return null;
        var order = ReadyOrders[0];
        ReadyOrders.RemoveAt(0);
        return order;
    }
}

internal sealed partial class ForestryLogistics
{
    private static ForesterJobCheckpoint Capture(ForesterJob j) => j == null ? null :
        new(j.Id, j.Kind, j.Compartment, j.OfficeId, j.Tile, j.Work, j.Option, j.Payload, j.QueuedYear, j.Problem, j.BlockedAt);

    private static ForesterJob Restore(ForesterJobCheckpoint j) => j == null ? null : new ForesterJob {
        Id = j.Id, Kind = j.Kind, Compartment = j.Compartment, OfficeId = j.OfficeId, Tile = j.Tile, Work = j.Work,
        Option = j.Option, Payload = j.Payload, QueuedYear = j.QueuedYear, Problem = j.Problem, BlockedAt = j.BlockedAt };

    private ForestryOfficesCheckpoint CaptureOffices() => Offices.Count == 0 && ForesterJobs.Count == 0 && ReadyOrders.Count == 0 ? null : new(
        Offices.Select(o => new OfficeCheckpoint(o.Id, o.TileId, (int[])o.Footprint.Clone(), new(o.Position),
            o.Foresters.Select(f => new ForesterCheckpoint(f.Id, f.Phase, f.Tile, (int[])f.Path.Clone(), f.PathIndex, f.Progress, f.WorkLeft,
                Capture(f.Job), f.BlockedAt, f.Motion.Speed, f.Ride?.Capture(), f.ShuttleOffice, f.CruiseLimit, f.Passing)).ToArray(), o.Front)).ToArray(),
        ForesterJobs.Select(Capture).ToArray(), ReadyOrders.ToArray(), nextOfficeId, nextForesterId, nextForesterJobId);

    private void RestoreOffices(ForestryOfficesCheckpoint s)
    {
        Offices.Clear(); ForesterJobs.Clear(); ReadyOrders.Clear();
        nextOfficeId = 1; nextForesterId = 1; nextForesterJobId = 1;
        OfficeRevision++;
        if (s == null) return;
        foreach (var o in s.Offices ?? Array.Empty<OfficeCheckpoint>()) {
            CheckpointGuard.Require(o != null && o.Footprint is { Length: > 0 } && o.Footprint.All(terrain.IsValidTileId) && o.Id > 0 && o.Id < s.NextOffice && o.Front is >= 0 and <= 4, "forestry office");
            var office = new ForestryOffice { Id = o.Id, TileId = o.TileId, Footprint = (int[])o.Footprint.Clone(), Position = o.Position.Vector, Front = o.Front };
            terrain.SetBuildingGates(office.Footprint, TerrainMap.OneGate, face: office.Front);
            foreach (var f in o.Foresters ?? Array.Empty<ForesterCheckpoint>()) {
                CheckpointGuard.Require(f != null && f.Id > 0 && f.Id < s.NextForester && f.Path != null && f.PathIndex >= 0 &&
                    (f.Path.Length == 0 || f.PathIndex < f.Path.Length) && f.Path.All(terrain.IsValidTileId) && f.Progress is >= 0 and <= 1 && f.Speed is >= 0 and <= 10, "forester");
                CheckpointGuard.Require(f.ShuttleOffice >= 0 && f.CruiseLimit is >= 0 and <= 10 &&
                    (f.Passing == null || f.Passing.Centre >= 0 && f.Passing.Centre < f.Path.Length), "service route");
                office.Foresters.Add(new Forester { Id = f.Id, Office = office, Phase = f.Phase, Tile = f.Tile, Path = (int[])f.Path.Clone(),
                    Motion = new() { Position = f.PathIndex + f.Progress, Previous = f.PathIndex + f.Progress, Speed = f.Speed },
                    ShuttleOffice = f.ShuttleOffice, CruiseLimit = f.CruiseLimit, Passing = f.Passing, Aside = f.Passing?.Offset(f.PathIndex + f.Progress) ?? 0,
                    Ride = ServiceCar.RestoreRide(f.Ride, VehicleGeometryProfiles.Forester), WorkLeft = f.WorkLeft, Job = Restore(f.Job), BlockedAt = f.BlockedAt });
            }
            Offices.Add(office);
        }
        foreach (var j in s.Jobs ?? Array.Empty<ForesterJobCheckpoint>()) {
            CheckpointGuard.Require(j != null && j.Id > 0 && j.Id < s.NextJob, "forester job");
            ForesterJobs.Add(Restore(j));
        }
        ReadyOrders.AddRange(s.Ready ?? Array.Empty<SupervisedOrder>());
        nextOfficeId = Math.Max(1, s.NextOffice); nextForesterId = Math.Max(1, s.NextForester); nextForesterJobId = Math.Max(1, s.NextJob);
    }
}
