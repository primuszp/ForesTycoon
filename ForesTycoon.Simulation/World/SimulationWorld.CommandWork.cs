using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using OpenTK.Mathematics;

namespace ForesTycoon;

partial class SimulationWorld
{
    internal bool CommandPending => commands.WorkPending || supervisedWork != null;
    private IEnumerator<int> supervisedWork;
    private bool SupervisedReady => Logistics?.ReadyOrders.Count > 0 || supervisedWork != null;
    internal bool HasQueuedOrRunningCommands => commands.Count > 0 || CommandPending;
    private bool RulesBlockCommands => ruleEngine?.StepPending == true && !(CommandPending && (activePassage != null || growthRuleActive));
    internal bool ForegroundPending => generationWork != null || RuleExportPending || (commands.Count > 0 || SupervisedReady) && !UpdatePending && !RulesBlockCommands && !ForestDayPending;
    internal bool BoundaryPending => UpdatePending || CommandPending || generationWork != null || RuleExportPending || trafficPassages.Count > 0;

    // Direct calls and queued interactive commands share exactly this work implementation.
    internal void ExecuteCommandSynchronously(IWorldCommand command)
    {
        SimulationWork.RequireSynchronousContext(); EnsureAvailable(); VerifyPresentationAccess();
        if (BoundaryPending) throw new InvalidOperationException("Direct commands require a completed world boundary.");
        CompleteForestDay();
        try { WithSpecies(() => { SimulationWork.Complete(ExecuteCommandWork(command)); return 0; }); }
        catch { faulted = true; throw; }
        finally { Logistics.Act(0); }
    }

    private void RepairFence(ForestCompartment parcel)
    {
        if (!Logistics.FencedCompartments.Contains(parcel.Number)) { Logistics.Status = "Nincs javítható vadkerítés."; return; }
        if (Logistics.FenceDamage(parcel.Number) <= 0) { Logistics.Status = "A vadkerítés ép."; return; }
        double cost = Logistics.FenceRepairPrice(parcel.Number, Logistics.FenceLength(parcel));
        if (!Fundable(cost)) return;
        Expenses += cost;
        Logistics.RestoreFence(parcel.Number);
        wildlife.InvalidateRules();
        Logistics.Status = $"Vadkerítés kijavítva · {cost:F1} eFt.";
    }

    // The only command dispatcher; callers choose a work budget, never a different gameplay implementation.
    private IEnumerable<int> ExecuteCommandWork(IWorldCommand command)
    {
        if (command is not EstateOrder rival) {
            Logistics.Act(0);
            foreach (int unit in ExecuteOrderWork(command)) yield return unit;
            yield break;
        }
        // What the player is told about the last forest work stays about the player's.
        var told = (lastForestryAction, lastForestryArea);
        Logistics.Act(rival.Estate);
        foreach (int unit in ExecuteOrderWork(rival.Order)) yield return unit;
        (lastForestryAction, lastForestryArea) = told;
        Logistics.Act(0);
    }

    private IEnumerable<int> ExecuteOrderWork(IWorldCommand command)
    {
        if (command is ForestCalendarCommand calendar) {
            ExecuteForestCalendar(calendar);
            yield break;
        }
        var record = command.ToRecord(worldTick);
        if ((ForeignOrder(command, record) ?? LandRefusal(command, record)) is { } refusal) { Logistics.Status = refusal; yield break; }
        ForestCompartment parcel = null;
        TreatmentPlan issuing = null;
        if (command is TimberHaulOrder haul) {
            foreach (int unit in Logistics.AssignTimberHaulWork(haul)) yield return unit;
            foreach (int unit in PublishPresentationWork()) yield return unit;
            Logistics.InvalidateOrderPreviews();
            yield break;
        }
        if (record.Kind == WorldCommandKind.CompartmentOrder) {
            parcel = Logistics.CompartmentAt(record.A);
            if (parcel == null) { Logistics.Status = "A kijelölt csempe egyik erdőrészlethez sem tartozik."; yield break; }
            // Supervised estate: the order waits in the office queue until a forester has been on site.
            if (!record.Flag && Logistics.SupervisionActive && ForestryLogistics.NeedsForester((CompartmentWork)record.B)) {
                string declined = Logistics.QueueForesterOrder(parcel, record.A, record.B, record.C, record.RuleJson, forest.ForestYear);
                if (declined != null) {
                    Logistics.Status = declined;
                    lastForestryAction = ForestryActionResult.NoAccess;
                    lastForestryArea = new(parcel.Tiles.Length, 0, 0);
                }
                yield break;
            }
            if ((CompartmentWork)record.B == CompartmentWork.BuildFence) {
                if (Logistics.FencedCompartments.Contains(parcel.Number)) { Logistics.Status = "A vadkerítés már áll."; yield break; }
                double cost = Logistics.FenceLength(parcel) * Logistics.Gameplay.Evaluate("forest.fenceUnitCost");
                if (!Fundable(cost)) yield break;
                Expenses += cost;
                Logistics.RestoreFence(parcel.Number);
                wildlife.InvalidateRules();
                Logistics.Status = $"Vadkerítés elkészült · {cost:F1} eFt.";
                yield break;
            }
            if ((CompartmentWork)record.B == CompartmentWork.RepairFence) {
                RepairFence(parcel);
                yield break;
            }
            if ((CompartmentWork)record.B == CompartmentWork.SetFenceMaintenance) {
                if (!Logistics.FencedCompartments.Contains(parcel.Number)) { Logistics.Status = "Nincs karbantartható vadkerítés."; yield break; }
                if (record.C == 1) Logistics.MaintainedFences.Add(parcel.Number);
                else Logistics.MaintainedFences.Remove(parcel.Number);
                yield break;
            }
            var work = (CompartmentWork)record.B;
            if (work == CompartmentWork.Reshape) {
                if (parcel.Number == record.C && Logistics.DefineCompartment(JsonSerializer.Deserialize<int[]>(record.RuleJson), parcel))
                    foreach (int unit in PublishPresentationWork()) yield return unit;
                yield break;
            }
            if (work == CompartmentWork.Merge) {
                var other = record.C >= 1 && record.C <= Logistics.Compartments.Count ? Logistics.Compartments[record.C - 1] : null;
                if (other != null && Logistics.MergeCompartments(parcel, other))
                    foreach (int unit in PublishPresentationWork()) yield return unit;
                yield break;
            }
            if (work == CompartmentWork.Rename) {
                if (parcel.Number == record.C) Logistics.RenameCompartment(parcel.Number, JsonSerializer.Deserialize<string>(record.RuleJson));
                yield break;
            }
            if (work == CompartmentWork.SavePlan) {
                Logistics.SavePlan(parcel.Number, record.C, JsonSerializer.Deserialize<TreatmentStep[]>(record.RuleJson));
                yield break;
            }
            if (work == CompartmentWork.SaveTemplate) {
                Logistics.SaveTemplate(JsonSerializer.Deserialize<TreatmentTemplate>(record.RuleJson));
                yield break;
            }
            if (work == CompartmentWork.IssueStep) {
                if (!Logistics.Plans.TryGetValue(parcel.Number, out issuing) || issuing.Revision != record.C || issuing.Issued >= issuing.Steps.Length) {
                    Logistics.Status = "A terv megváltozott, vagy minden lépése ki lett adva."; yield break;
                }
                var step = issuing.Steps[issuing.Issued];
                if (forest.ForestYear < issuing.StartYear + step.Year) { Logistics.Status = "Ez a beavatkozás még nem esedékes."; yield break; }
                if (step.Work == CompartmentWork.Thin && (record.RuleJson == null ||
                    !(step.Marking ?? StemMarking.Suggested).Matches(ReviewedThinning.Read(record.RuleJson)?.Marking))) {
                    Logistics.Status = "A kiadáshoz nyisd meg a mentett lépés gyérítési előnézetét."; yield break;
                }
                record = record with { B = (int)step.Work, C = step.Option };
            }
            if (work is CompartmentWork.PlanRotation or CompartmentWork.PlanContinuousCover or CompartmentWork.PlanConversion) {
                if (record.C is < 1 or > 99) throw new ArgumentOutOfRangeException(nameof(record.C));
                bool continuous = work != CompartmentWork.PlanRotation;
                if (continuous && !Logistics.TreatmentAt(record.A).ContinuousCover) {
                    foreach (var site in Logistics.Sites) {
                        bool overlaps = false;
                        foreach (int tile in site.Tiles) {
                            yield return 1;
                            if (Logistics.CompartmentAt(tile) == parcel) { overlaps = true; break; }
                        }
                        if (!overlaps) continue;
                        var free = new WorkResult<bool>();
                        foreach (int unit in Logistics.CanReleaseSiteWork(site, free)) yield return unit;
                        if (!free.Value) { Logistics.Status = "Az üzemmódváltás előtt fejezd be a kijelölt kitermelést."; yield break; }
                    }
                }
                Logistics.Treatments[parcel.Number] = new(continuous, record.C, work == CompartmentWork.PlanConversion);
                Logistics.Status = $"#{parcel.Number} · kezelési terv mentve.";
                yield break;
            }
            if (work == CompartmentWork.ApplyTreatment)
                record = record with { B = (int)CompartmentWork.Thin, C = Logistics.TreatmentAt(record.A).Percent };
            var kind = (CompartmentWork)record.B switch {
                CompartmentWork.Plant when Enum.IsDefined((ForestSpecies)record.C) && record.C != (int)ForestSpecies.None => WorldCommandKind.PlantForestArea,
                CompartmentWork.Tend => WorldCommandKind.TendPlantation,
                CompartmentWork.Thin when record.C is > 0 and < 100 => WorldCommandKind.ThinForestArea,
                CompartmentWork.Harvest => WorldCommandKind.HarvestForestArea,
                _ => throw new ArgumentException("Invalid compartment prescription.")
            };
            record = record with { Kind = kind, B = record.A };
            // Machines enter a compartment from a road or trail on or beside it; without one no work can be ordered there.
            // A guided estate already limits work to the network's reach (below), which may end short of the boundary.
            if (Tuning[Tune.ForestWorkReach] <= 0 && Logistics.AccessOf(parcel).Entrance < 0) {
                Logistics.Status = $"#{parcel.Number} · nincs út a részlethez. Építs utat vagy közelítőnyomot a határáig.";
                lastForestryAction = ForestryActionResult.NoAccess;
                yield break;
            }
        }
        bool planting = record.Kind is WorldCommandKind.PlantForest or WorldCommandKind.PlantForestArea;
        bool tending = record.Kind == WorldCommandKind.TendPlantation;
        bool marking = record.Kind is WorldCommandKind.HarvestForest or WorldCommandKind.HarvestForestArea or WorldCommandKind.ThinForestArea;
        int[] workTiles = null;
        int requested = 0;
        bool denied = false;
        if (planting || tending || marking) {
            workTiles = parcel?.Tiles ?? (record.Kind is WorldCommandKind.PlantForest or WorldCommandKind.HarvestForest
                ? new[] { record.A } : AreaTiles(record.A, record.B));
            // What lies beyond the border was not asked for.
            if (Logistics?.Land != null) workTiles = Array.FindAll(workTiles, t => !map.IsValidTileId(t) || Logistics.OwnLand(t));
            requested = workTiles.Length;
            bool guided = Tuning[Tune.ForestWorkReach] > 0;
            bool seasonal = Tuning[Tune.SeasonalForestry] >= .5;
            bool thin = record.Kind == WorldCommandKind.ThinForestArea;
            string season = tending ? "forest.careSeason" : planting ? "forest.plantSeason" : Logistics.FellingSeason(thin);
            if (requested == 0 && Logistics?.Land != null) {
                lastForestryAction = ForestryActionResult.NotOwnLand;
                Logistics.Status = StateLand;
                denied = true;
            } else if ((tending || seasonal && (planting || guided)) && !new ForestWorkCalendar(forest.ForestYear).Allows(forest.Gameplay, season)) {
                lastForestryAction = ForestryActionResult.OutOfSeason;
                Logistics.Status = planting ? "A projekt idényrendje ebben a hónapban nem enged telepítést."
                    : tending ? "Az ápolási idény zárva."
                    : thin ? "A gyérítési idény zárva. A kitermelt fa tovább szállítható."
                    : "A véghasználati idény zárva. A kitermelt fa tovább szállítható.";
                denied = true;
            } else if (guided) {
                var access = new ForestAccess(this);
                foreach (int unit in access.SurveyWork()) yield return unit;
                var served = new List<int>();
                foreach (int tile in workTiles) {
                    if (access.Serves(tile)) served.Add(tile);
                    yield return 1;
                }
                workTiles = served.ToArray();
                if (workTiles.Length == 0 || issuing != null && workTiles.Length < requested) {
                    denied = true;
                    Logistics.Status = "Hiányos útkapcsolat. Építs vagy javíts utat a gépudvartól a részletig.";
                    lastForestryAction = ForestryActionResult.NoAccess;
                }
            }
        }
        if (denied) lastForestryArea = new(requested, 0, 0);
        else if ((planting && Tuning[Tune.PlantingCostPerHa] > 0 ||
            record.Kind == WorldCommandKind.TendPlantation && Tuning[Tune.TendingCostPerHa] > 0) && !Fundable()) {
            lastForestryAction = ForestryActionResult.None;
            lastForestryArea = default;
        } else if (LockedOrder(record) is { } locked) Logistics.Status = locked;
        else switch (record.Kind)
        {
            case WorldCommandKind.DefineCompartment:
                // Registering a compartment includes the first desk survey of the stand.
                if (Logistics.DefineCompartment(System.Text.Json.JsonSerializer.Deserialize<int[]>(record.RuleJson)))
                    Logistics.AddSurvey(Logistics.Compartments[^1].Number, StandSurvey.Measure(forest, Logistics.Compartments[^1].Tiles, TileArea));
                break;
            case WorldCommandKind.PlaceForestryOffice:
                {
                    double price = Tuning[Tune.ForestryOfficePrice];
                    if (!CanAfford(price)) { Logistics.Status = Economy.NoFunds; break; }
                    var placed = new WorkResult<bool>();
                    foreach (int unit in Logistics.PlaceOfficeWork(record.A, placed, record.B)) yield return unit;
                    if (!placed.Value) break;
                    Expenses += price;
                    effects.Spawn(WorldEffectKind.StructurePlaced, Logistics.Offices[^1].Position, 0.9);
                    break;
                }
            case WorldCommandKind.Bulldoze:
                foreach (int unit in BulldozeWork(record.A, record.B, (BulldozeFilter)record.C)) yield return unit;
                break;
            case WorldCommandKind.HireForester:
                {
                    var office = Logistics.Offices.Find(o => o.Id == record.A);
                    if (office == null) { Logistics.Status = "Nincs ilyen erdészet."; break; }
                    if (!Logistics.CanHire(office)) { Logistics.Status = $"{office.Name}: a létszám betelt."; break; }
                    double price = Tuning[Tune.ForesterHirePrice];
                    if (!CanAfford(price)) { Logistics.Status = Economy.NoFunds; break; }
                    Expenses += price;
                    Logistics.AddForester(office);
                    Logistics.Status = $"{office.Name}: új erdész terepjáróval · {office.Foresters.Count} fő.";
                    break;
                }
            case WorldCommandKind.RequestSurvey:
                {
                    var surveyed = Logistics.CompartmentAt(record.A);
                    if (surveyed == null) { Logistics.Status = "A kijelölt csempe egyik erdőrészlethez sem tartozik."; break; }
                    if (!Logistics.SupervisionActive) { RecordStandSurvey(surveyed); break; }
                    if (Logistics.HasPendingSurvey(surveyed.Number)) { Logistics.Status = "A felmérés már sorban áll."; break; }
                    string declined = Logistics.QueueForesterOrder(surveyed, record.A, 0, 0, null, forest.ForestYear, ForesterJobKind.Survey);
                    if (declined != null) Logistics.Status = declined;
                    break;
                }
            case WorldCommandKind.SetBehaviors:
                foreach (int unit in ApplyBehaviorsWork(record.RuleJson)) yield return unit;
                break;
            case WorldCommandKind.BuildIndustrialPlant:
                {
                    var kind = (ForestIndustry)record.B;
                    if (!Enum.IsDefined(kind) || kind == ForestIndustry.EstateSawmill) break;
                    double price = Logistics.PlantPrice(kind);
                    if (!CanAfford(price)) { Logistics.Status = Economy.NoFunds; break; }
                    var placed = new WorkResult<bool>();
                    foreach (int unit in Logistics.PlaceMillWork(record.A, placed, kind, front: record.C)) yield return unit;
                    if (!placed.Value) break;
                    Expenses += price;
                    Logistics.Mills[^1].Works = new IndustrialWorks {
                        MaterialNeeded = (int)Logistics.Gameplay.Evaluate("industry.buildMaterials"),
                        WorkRemaining = Logistics.Gameplay.Evaluate("industry.buildSeconds") };
                    effects.Spawn(WorldEffectKind.StructurePlaced, Logistics.Mills[^1].Position, 0.9);
                    Logistics.Status = "Építési terület lefoglalva. Az üzemi panelen rendeld meg az építőanyagot.";
                    break;
                }
            case WorldCommandKind.PlaceSawmill:
                if (Logistics != null)
                {
                    var placedMill = new WorkResult<bool>();
                    foreach (int unit in Logistics.PlaceMillWork(record.A, placedMill, (ForestIndustry)record.B, front: record.C)) yield return unit;
                    if (placedMill.Value) effects.Spawn(WorldEffectKind.StructurePlaced, Logistics.Mills[^1].Position, 0.9);
                }
                break;
            case WorldCommandKind.SupplyIndustry:
                if (Fundable()) {
                    var expense = new WorkResult<double>();
                    foreach (int unit in Logistics.SupplyIndustryWork(record.A, (IndustrySupply)record.B, expense)) yield return unit;
                    Expenses += expense.Value;
                }
                break;
            case WorldCommandKind.TendPlantation:
                {
                    int[] tiles = workTiles;
                    var tended = new WorkResult<int>();
                    double perTended = TileArea / 10000 * Tuning[Tune.TendingCostPerHa];
                    foreach (int unit in forest.TendPlantationWork(tiles, tended, done => perTended == 0 || Fundable((done + 1) * perTended))) yield return unit;
                    if (tended.Value > 0 && Logistics.Acting.Number == 0) estateYear = estateYear with { TendedTiles = estateYear.TendedTiles + tended.Value };
                    Expenses += tended.Value * perTended;
                    lastForestryArea = new(requested, tended.Value, 0);
                    if (parcel != null) Logistics.Status = tended.Value > 0
                        ? $"#{parcel.Number} · ápolás elvégezve {tended.Value}/{requested} csempén."
                        : !new ForestWorkCalendar(forest.ForestYear).Allows(forest.Gameplay, "forest.careSeason")
                            ? "A projekt idényrendje ebben a hónapban nem enged ápolást."
                            : "Nincs ebben az idényben még ápolható telepítés a részletben.";
                    lastForestryAction = tended.Value > 0 ? ForestryActionResult.Tended :
                        new ForestWorkCalendar(forest.ForestYear).Allows(forest.Gameplay, "forest.careSeason") ? ForestryActionResult.NoEligiblePlantation : ForestryActionResult.OutOfSeason;
                    break;
                }
            case WorldCommandKind.PlaceDepot:
            case WorldCommandKind.PlaceParking:
                if (Logistics != null)
                {
                    bool lot = record.Kind == WorldCommandKind.PlaceParking;
                    double cost = lot ? Tuning[Tune.ParkingPrice] : DepotPrice;
                    if (cost > 0 && !CanAfford(cost)) { Logistics.Status = Economy.NoFunds; break; }
                    var placedDepot = new WorkResult<bool>();
                    foreach (int unit in Logistics.PlaceDepotWork(record.A, placedDepot, lot, record.B)) yield return unit;
                    if (placedDepot.Value) Expenses += cost;
                    if (placedDepot.Value) effects.Spawn(WorldEffectKind.StructurePlaced, Logistics.Depots[^1].Position, 0.9);
                }
                break;
            case WorldCommandKind.TrafficPassage:
                RecordPassage(System.Text.Json.JsonSerializer.Deserialize<TrafficPassage>(record.RuleJson));
                foreach (int unit in TrafficWork()) yield return unit;
                break;
            case WorldCommandKind.EditElevation:
                {
                    var changed = new WorkResult<int[]>();
                    foreach (int unit in map.EditElevationAtNodeWork(record.A, record.B, record.C, record.D, changed)) yield return unit;
                    if (record.Flag) { foreach (int unit in forest.RefreshHabitatWork()) yield return unit; }
                    else { foreach (int unit in forest.ClearTerrainTilesWork(changed.Value)) yield return unit; }
                    if (changed.Value.Length > 0 && map.TryGetNodePosition(record.A, out var position)) effects.Spawn(WorldEffectKind.TerrainChanged, position);
                    break;
                }
            case WorldCommandKind.DigCanal:
                {
                    var changed = new WorkResult<int[]>();
                    foreach (int unit in map.DigCanalWork(record.A, record.B, changed)) yield return unit;
                    foreach (int unit in forest.ClearTerrainTilesWork(changed.Value)) yield return unit;
                    if (changed.Value.Length > 0 && map.TryGetTileCenter(record.B, out var position)) effects.Spawn(WorldEffectKind.TerrainChanged, position);
                    break;
                }
            case WorldCommandKind.PassingPlace:
                foreach (int unit in PassingPlaceWork(record.A, record.B, record.Flag)) yield return unit;
                break;
            case WorldCommandKind.RoadPath:
                {
                    ulong revision = map.NavigationVersion;
                    foreach (int unit in RoadCommandWork(record.A, record.B, record.Flag, (RoadPaving)record.C, bend: (RoadBend)record.D)) yield return unit;
                    if (command is RoadPathCommand { MeasureTraffic: true } && revision != map.NavigationVersion)
                        Logistics.Traffic.RoadBuilt(map.NavigationVersion);
                    break;
                }
            case WorldCommandKind.RailBuild:
                foreach (int unit in BuildRailwayWork(((RailBuildCommand)command).Plan)) yield return unit;
                break;
            case WorldCommandKind.RailService:
                if (Logistics.Railways.Find(r => r.From == record.A) is { } line) {
                    line.Running = record.Flag;
                    Logistics.Status = line.Running ? "Kisvasút elindítva. A járat a kiinduló állomásról szállít." : "A kisvasút szünetel. A rakomány megmaradt.";
                } else Logistics.Status = "A kiválasztott vasútvonal már nem létezik.";
                break;
            case WorldCommandKind.RoadMaintenance:
                var route = new WorkResult<(int[] Path, float Cost)>();
                foreach (int unit in map.MaintenancePathWork(record.A, record.B, route)) yield return unit;
                foreach (int tile in route.Value.Path) {
                    if (record.Flag) roadMaintenance.TryAdd(tile, new(0, forest.ForestYear, Logistics.Acting.Number));
                    else if (roadMaintenance.TryGetValue(tile, out var kept) && kept.Estate == Logistics.Acting.Number) roadMaintenance.Remove(tile);
                    yield return 1;
                }
                Logistics.Status = route.Value.Path.Length == 0 ? "A két végpont között nincs összefüggő fuvarút."
                    : $"Útfenntartás {(record.Flag ? "kijelölve" : "megszüntetve")}, {route.Value.Path.Length} csempe.";
                break;
            case WorldCommandKind.RoadRepair:
                {
                    var repaired = new WorkResult<(int Tile, float Damage)[]>();
                    foreach (int unit in map.RepairRoadPathWork(record.A, record.B, repaired, Tuning[Tune.MinimumServiceCondition], apply: false)) yield return unit;
                    double repairCost = 0;
                    foreach (var (tile, damage) in repaired.Value) { repairCost += RoadTileRepairCost(tile, damage); yield return 1; }
                    if (!Fundable(repairCost)) break;
                    foreach (int unit in map.RepairRoadPathWork(record.A, record.B, repaired, Tuning[Tune.MinimumServiceCondition])) yield return unit;
                    Expenses += repairCost;
                    if (map.TryGetRoadTileCenter(record.B, out var position)) effects.Spawn(WorldEffectKind.RoadChanged, position);
                    break;
                }
            case WorldCommandKind.SkidTrailPath:
                {
                    TrailRefusal = "A közelítő nyomra nincs fedezet.";
                    if (!record.Flag && map.IsValidTileId(record.A) && map.IsValidTileId(record.B)) {
                        int fresh = 0;
                        foreach (var step in map.RoadPlanSteps(map.Tiles[record.A], map.Tiles[record.B])) {
                            if (map.CanMarkSkidTrail(step.TileId)) {
                                if (map.JoinsOccupiedPassingPlace(step, false, BlocksPassingPlaceEdit)) {
                                    TrailRefusal = Logistics.Status = "A kitérő foglalt.";
                                    yield break;
                                }
                                if (!map.IsSkidTrail(step.TileId)) fresh++;
                            }
                            yield return 1;
                        }
                        if (!Fundable(fresh == 0 ? 0 : behaviorPolicy.Gameplay.Evaluate("trail.buildCost", fresh, Tuning[Tune.TrailCost]))) break;
                    }
                    var changed = new WorkResult<int[]>();
                    var work = record.Flag ? map.RemoveSkidTrailPathWork(record.A, record.B, changed) : map.MarkConnectedSkidTrailPathWork(record.A, record.B, changed);
                    foreach (int unit in work) yield return unit;
                    if (!record.Flag) {
                        TrailRefusal = null;
                        if (changed.Value.Length == 0) {
                            var check = new WorkResult<(int Blocked, bool Connected)>();
                            foreach (int unit in map.CheckSkidTrailPathWork(record.A, record.B, check)) yield return unit;
                            TrailRefusal = RoadNetworkPlan.TrailProblem(map, record.A, record.B, check.Value)?.Message;
                        }
                    }
                    if (!record.Flag && map.IsValidTileId(record.A) && map.IsValidTileId(record.B)) {
                        var cleared = new WorkResult<bool>();
                        foreach (int unit in ClearTrailLaneWork(record.A, record.B, cleared)) yield return unit;
                        if (cleared.Value) TrailRefusal = null;
                    }
                    if (changed.Value.Length == 0) break;
                    if (!record.Flag) Expenses += behaviorPolicy.Gameplay.Evaluate("trail.buildCost", changed.Value.Length, Tuning[Tune.TrailCost]);
                    foreach (int unit in vehicles.RemoveInvalidRoutesWork(map.IsNetworkTile)) yield return unit;
                    if (map.Roads.HasPassingPlaces)
                        foreach (int unit in RefreshRoadLanesWork()) yield return unit;
                    if (map.TryGetTileCenter(record.B, out var position)) effects.Spawn(WorldEffectKind.RoadChanged, position);
                    break;
                }
            case WorldCommandKind.PlantForest:
                {
                    var result = new WorkResult<ForestryActionResult>();
                    foreach (int unit in forest.PlantWork(record.A, (ForestSpecies)record.B, result)) yield return unit;
                    lastForestryAction = result.Value;
                    if (result.Value == ForestryActionResult.Planted) {
                        CountPlanted(1);
                        Expenses += TileArea / 10000 * Tuning[Tune.PlantingCostPerHa];
                    }
                    if (map.TryGetTileCenter(record.A, out var position)) effects.Spawn(result.Value == ForestryActionResult.Planted ? WorldEffectKind.TreePlanted : WorldEffectKind.ForestryRejected, position);
                    break;
                }
            case WorldCommandKind.PlantForestArea:
                {
                    int[] ids = workTiles; int planted = 0, area = forest.AllocatePlantationId();
                    double perTile = TileArea / 10000 * Tuning[Tune.PlantingCostPerHa];
                    foreach (int id in ids)
                    {
                        if (perTile > 0 && !Fundable((planted + 1) * perTile)) break;
                        var result = new WorkResult<ForestryActionResult>();
                        foreach (int unit in forest.PlantInAreaWork(id, (ForestSpecies)record.C, area, result)) yield return unit;
                        lastForestryAction = result.Value;
                        if (lastForestryAction == ForestryActionResult.Planted) planted++;
                        yield return 1;
                    }
                    Expenses += planted * perTile;
                    CountPlanted(planted);
                    lastForestryArea = new(requested, planted, 0f);
                    if (parcel != null) Logistics.Status = $"#{parcel.Number} · telepített csempék {planted}/{requested}.";
                    if (planted > 0) foreach (int unit in forest.FinishPlantingAreaWork(area)) yield return unit;
                    SpawnAreaEffect(record.A, record.B, planted > 0 ? WorldEffectKind.TreePlanted : WorldEffectKind.ForestryRejected);
                    break;
                }
            case WorldCommandKind.HarvestForest:
            case WorldCommandKind.ThinForestArea:
            case WorldCommandKind.HarvestForestArea:
                {
                    int[] ids = workTiles;
                    var applied = new WorkResult<int>();
                    bool thinning = record.Kind == WorldCommandKind.ThinForestArea;
                    var prescription = thinning ? new WorkResult<ThinningPrescription>() : null;
                    var expected = thinning && parcel != null && record.RuleJson != null
                        ? ReviewedThinning.Read(record.RuleJson) : null;
                    foreach (int unit in Logistics.DesignateWork(ids, applied, thinning ? record.C : 0, prescription, parcel?.Number ?? 0, expected)) yield return unit;
                    if (applied.Value < 0) {
                        lastForestryAction = ForestryActionResult.PreviewChanged;
                        lastForestryArea = default;
                        break;
                    }
                    if (thinning) {
                        lastForestryAction = applied.Value > 0 ? ForestryActionResult.ThinningDesignated : ForestryActionResult.NoForest;
                        lastForestryArea = new(requested, applied.Value, applied.Value == 0 ? 0 : Logistics.Sites[^1].InitialVolume) { Thinning = prescription.Value };
                    } else {
                        var remaining = new WorkResult<float>();
                        foreach (int unit in Logistics.RemainingWork(remaining)) yield return unit;
                        lastForestryAction = applied.Value > 0 ? ForestryActionResult.Designated : ForestryActionResult.NoForest;
                        lastForestryArea = new(requested, applied.Value, remaining.Value);
                    }
                    SpawnAreaEffect(record.A, record.Kind == WorldCommandKind.HarvestForest ? record.A : record.B,
                        applied.Value > 0 ? WorldEffectKind.ForestHarvested : WorldEffectKind.ForestryRejected);
                    break;
                }
            case WorldCommandKind.SendVehicle:
                {
                    var source = Logistics.StackAt(record.B); var result = new WorkResult<bool>();
                    if (record.Flag)
                    {
                        var truck = Logistics.Trucks.Find(t => t.Id == record.A);
                        if (truck == null) break;
                        if (source == null) { Logistics.Status = "A rönkszállító forrása egy sarang legyen."; break; }
                        foreach (int unit in Logistics.AssignTruckWork(truck, source, record.C - 1, result)) yield return unit;
                    }
                    else
                    {
                        var machine = Logistics.Machines.Find(m => m.Id == record.A);
                        if (machine == null) break;
                        if (machine.Skidder) {
                            foreach (int unit in Logistics.AssignSkidderWork(machine, record.B, result)) yield return unit;
                            break;
                        }
                        bool harvester = machine.Kind == ForestMachineKind.Harvester;
                        if (harvester && record.C > 0) {
                            int destination = record.C - 1;
                            foreach (int unit in Logistics.AssignProcessorWork(machine, Logistics.StackAt(destination), result,
                                destination, record.B)) yield return unit;
                            break;
                        }
                        int mill = harvester && source == null ? Logistics.MillAt(record.B)?.TileId ?? -1 : -1;
                        if (source == null && mill < 0) { Logistics.Status = harvester ? "A processzort egy sarangra küldd: oda hordja a fát." : "A forwarder forrása egy sarang legyen."; break; }
                        var work = harvester ? Logistics.AssignProcessorWork(machine, source, result, mill)
                            : Logistics.AssignForwarderWork(machine, source, record.C - 1, result);
                        foreach (int unit in work) yield return unit;
                    }
                    break;
                }
            case WorldCommandKind.SetRuleProject:
                foreach (int unit in ApplyRuleProjectJsonWork(record.RuleJson)) yield return unit;
                break;
            case WorldCommandKind.DispatchFireTruck: {
                    var status = new WorkResult<string>();
                    foreach (int unit in disasters.DispatchWork(record.A, record.B - 1, status)) yield return unit;
                    Logistics.Status = status.Value;
                    break;
                }
            case WorldCommandKind.RepeatHaul: ExecuteRepeatHaul(record.A, record.Flag, record.B == 1); yield return 1; break;
            case WorldCommandKind.DispatchCrew: foreach (int unit in Logistics.DispatchCrewWork(record.A)) yield return unit; break;
            case WorldCommandKind.SetLandingCapacity: ExecuteLandingCapacity(record.A, record.B); yield return 1; break;
            case WorldCommandKind.BuyLand: ExecuteBuyLand(record.A); yield return 1; break;
            case WorldCommandKind.DissolveEstate: foreach (int unit in DissolveEstateWork()) yield return unit; break;
            case WorldCommandKind.OpenDevelopment: ExecuteOpenDevelopment(record.A); yield return 1; break;
            case WorldCommandKind.BuildLandingLoader: ExecuteLandingLoader(record.A); yield return 1; break;
            case WorldCommandKind.BuyFleetVehicle: ExecuteBuyFleetVehicle(record.A, (FleetVehicleType)record.B); yield return 1; break;
            case WorldCommandKind.ScheduleFleetService: ExecuteFleetService(record.A, record.Flag); yield return 1; break;
            case WorldCommandKind.RenovateIndustrialPlant: ExecutePlantRenovation(record.A); yield return 1; break;
            case WorldCommandKind.BuildLandingSiding: foreach (int unit in LandingSidingWork(record.A)) yield return unit; break;
            case WorldCommandKind.PlaceGameFixture: foreach (int unit in GameFixtureWork(record.A, new((GameFixture)record.B, record.C))) yield return unit; break;
            case WorldCommandKind.StackSite: ExecuteStackSite(record.A, record.Flag); yield return 1; break;
            case WorldCommandKind.SendHome: ExecuteSendHome(record.A, record.Flag); yield return 1; break;
            case WorldCommandKind.TriggerDisturbance: ExecuteDisturbance((DisturbanceTrigger)record.A, record.B); yield return 1; break;
            case WorldCommandKind.SetWeather: Environment.ForceWeather((WeatherPreset)record.A, record.B, record.C); yield return 1; break;
            case WorldCommandKind.SetTuning: ApplyTuning(GameTuning.FromJson(record.RuleJson)); yield return 1; break;
            case WorldCommandKind.SpawnVehicle: ExecuteSpawnVehicle(); yield return 1; break;
            default: throw new InvalidOperationException($"Unknown world command kind: {record.Kind}.");
        }
        if (!denied && workTiles != null && workTiles.Length < requested)
            Logistics.Status = $"Kezelve {lastForestryArea.Applied}/{requested} csempe. Útkapcsolat nélkül maradt {requested - workTiles.Length}.";
        if (issuing != null && lastForestryArea.Applied > 0)
            Logistics.Plans[parcel.Number] = issuing with { Revision = issuing.Revision + 1, Issued = issuing.Issued + 1 };
        foreach (int unit in PublishPresentationWork()) yield return unit;
        Logistics.InvalidateOrderPreviews();
        if (command is SetRuleProjectCommand projectCommand) projectCommand.AppliedTick = worldTick;
    }

    private int[] AreaTiles(int start, int end)
    {
        var ids = new int[TerrainMap.MaximumAreaTiles];
        int count = map.GetTileRectangle(start, end, ids);
        Array.Resize(ref ids, count); return ids;
    }

    public void QueuePassingPlace(int start, int end, bool remove) => Enqueue(new PassingPlaceCommand(start, end, remove));

    private IEnumerable<int> PassingPlaceWork(int start, int end, bool remove, bool startingEstate = false)
    {
        var plan = RoadNetworkPlan.PassingPlace(this, start, end, remove, startingEstate);
        if (plan.Problem is { } problem) {
            if (startingEstate) SceneProblems.Add($"Kitérő #{start} → #{end} · {problem.Message}");
            else Logistics.Status = problem.Message;
            yield break;
        }
        bool changed = false;
        for (int tile = plan.From; tile <= plan.To; tile += plan.Step) changed |= map.SetPassingPlace(tile, !remove);
        if (!changed) yield break;
        Expenses += plan.Cost;
        if (startingEstate) yield break;
        foreach (int unit in RefreshRoadLanesWork()) yield return unit;
        Logistics.Traffic.RoadBuilt(map.NavigationVersion);
        Logistics.Status = remove ? "A kitérő megszűnt, az út megmaradt." : $"Kitérő épült · {plan.Summary}";
        if (map.TryGetRoadTileCenter(end, out var position)) effects.Spawn(WorldEffectKind.RoadChanged, position);
    }

    private bool BlocksPassingPlaceEdit(int tile)
    {
        if (!map.IsPassingPlace(tile)) return false;
        int step = map.PassingAxis(tile);
        bool Busy(int id) => map.IsPassingPlace(id) && RoadNetworkPlan.Occupied(this, id);
        return Busy(tile) || step != 0 && (Busy(tile - step) || Busy(tile + step));
    }

    private IEnumerable<int> RoadCommandWork(int start, int end, bool remove, RoadPaving surface, bool startingEstate = false, RoadBend bend = RoadBend.Natural,
        HashSet<int> reserved = null)
    {
        if (!remove && !startingEstate && !Fundable()) yield break;
        if (!map.IsValidTileId(start) || !map.IsValidTileId(end)) yield break;
        var landing = new WorkResult<int> { Value = -1 };
        bool needsLanding = false;
        var stroke = new List<int>();
        if (remove) {
            foreach (var step in map.RoadPlanSteps(map.Tiles[start], map.Tiles[end], bend)) {
                if (BlocksPassingPlaceEdit(step.TileId)) { Logistics.Status = "A kitérő foglalt."; yield break; }
                yield return 1;
            }
        } else {
            int changes = 0;
            foreach (var step in map.RoadPlanSteps(map.Tiles[start], map.Tiles[end], bend)) {
                int tile = step.TileId;
                stroke.Add(tile);
                if (map.ChangesRoad(step, surface)) {
                    if (BlocksPassingPlaceEdit(tile) || map.JoinsOccupiedPassingPlace(step, true, BlocksPassingPlaceEdit)) {
                        Logistics.Status = "A kitérő foglalt.";
                        yield break;
                    }
                    changes++;
                }
                needsLanding |= forest.AvailableTimber(tile) > 0 || forest.IndividualTrees.TryGet(tile, out var p) && p.DeadTrees?.Count > 0;
                yield return 1;
            }
            if (!startingEstate && changes > 0 && !Fundable(RoadNetworkPlan.StrokeCost(this, changes, surface))) yield break;
            if (needsLanding) {
                foreach (int unit in Logistics.ConstructionLandingWork(stroke.ToArray(), landing, reserved)) yield return unit;
                // With no other place left the road still gets its landing; what it displaces is reported when its turn comes.
                if (landing.Value < 0 && reserved != null)
                    foreach (int unit in Logistics.ConstructionLandingWork(stroke.ToArray(), landing)) yield return unit;
                if (landing.Value < 0) { Logistics.Status = RoadNetworkPlan.NoLanding; yield break; }
            }
        }
        var changed = new WorkResult<int[]>();
        foreach (int unit in map.RoadPathWork(start, end, remove, surface, changed, bend)) yield return unit;
        if (changed.Value.Length == 0) yield break;
        if (!remove && !startingEstate) Expenses += RoadNetworkPlan.StrokeCost(this, changed.Value.Length, surface);
        var unavailable = new List<int>();
        foreach (int id in changed.Value) {
            if (remove && !map.IsRoadTile(id)) roadMaintenance.Remove(id);
            if (!((IForestHabitat)map).CanSupportForest(id)) unavailable.Add(id);
            yield return 1;
        }
        if (!remove && needsLanding) {
            if (Logistics.StackAt(landing.Value) == null && unavailable.Exists(t => forest.AvailableTimber(t) > 0
                || forest.IndividualTrees.TryGet(t, out var p) && p.DeadTrees?.Count > 0)) unavailable.Add(landing.Value);
            var cleared = new WorkResult<ForestClearance[]>();
            foreach (int unit in forest.ClearForConstructionWork(unavailable.ToArray(), cleared)) yield return unit;
            float recovered = 0;
            foreach (var wood in cleared.Value) { recovered += Logistics.StoreConstructionTimber(landing.Value, wood); yield return 1; }
            if (recovered > 0) Logistics.Status = $"Útépítés: {recovered:F1} m³ faanyag a #{landing.Value} sarangon.";
        } else foreach (int unit in forest.ClearTerrainTilesWork(unavailable.ToArray())) yield return unit;
        foreach (int unit in vehicles.RemoveInvalidRoutesWork(map.IsNetworkTile)) yield return unit;
        foreach (int unit in RefreshRoadLanesWork()) yield return unit;
        if (!map.TryGetRoadTileCenter(end, out var position)) yield break;
        effects.Spawn(WorldEffectKind.RoadChanged, position);
    }

    private IEnumerable<int> GameFixtureWork(int tile, GameFixtureSite site)
    {
        if (!site.Valid) yield break;
        if (Logistics.GameFixtureProblem(tile) is { } problem) { Logistics.Status = problem; yield break; }
        if (!CanAfford(site.Kind.Price())) { Logistics.Status = Economy.NoFunds; yield break; }
        foreach (int unit in forest.ClearTerrainTilesWork([tile])) yield return unit; // stumps and dead wood
        Logistics.PlaceGameFixture(tile, site);
        Expenses += site.Kind.Price();
        Logistics.Status = $"{site.Kind.Label()} elkészült · {site.Kind.Price():N0} eFt.";
        if (map.TryGetTileCenter(tile, out var position)) effects.Spawn(WorldEffectKind.TerrainChanged, position);
    }

    private IEnumerable<int> LandingSidingWork(int tile)
    {
        if (Logistics.FindSiding(tile) is not { } plan) { Logistics.Status = NoSiding; yield break; }
        if (Logistics.StackAt(tile) is { } old && Logistics.StackInUse(old) is { } busy) { Logistics.Status = busy + " Előbb hívd haza."; yield break; }
        double price = RoadNetworkPlan.StrokeCost(this, plan.Tiles.Length, plan.Paving);
        if (!CanAfford(price)) { Logistics.Status = Economy.NoFunds; yield break; }
        // As with a road, the trees in its way go; their wood stays on the landing.
        var cleared = new WorkResult<ForestClearance[]>();
        foreach (int unit in forest.ClearForConstructionWork([.. plan.Tiles, plan.Landing], cleared)) yield return unit;
        foreach (int unit in Logistics.BuildSidingWork(tile, plan)) yield return unit;
        foreach (var wood in cleared.Value) { Logistics.StoreConstructionTimber(plan.Landing, wood); yield return 1; }
        Expenses += price;
        foreach (int unit in RefreshRoadLanesWork()) yield return unit;
        if (map.TryGetRoadTileCenter(tile, out var position)) effects.Spawn(WorldEffectKind.RoadChanged, position);
        Logistics.Status = $"Kitérős rakodó elkészült · {price:N0} eFt. A kocsik nem a közúton rakodnak.";
    }

    // The machines' lane through the wood. As with a road, the timber goes to the nearest landing.
    // Drawing over an older trail clears what has stayed or grown in it.
    private IEnumerable<int> ClearTrailLaneWork(int start, int end, WorkResult<bool> result)
    {
        var lane = new List<int>(); var stroke = new List<int>(); bool timber = false;
        foreach (var step in map.RoadPlanSteps(map.Tiles[start], map.Tiles[end])) {
            yield return 1;
            stroke.Add(step.TileId);
            if (!map.IsSkidTrail(step.TileId) || !forest.IndividualTrees.TryGet(step.TileId, out var patch)) continue;
            lane.Add(step.TileId);
            for (int i = 0; i < patch.Count && !timber; i++) timber = Logistics.InTrailLane(step.TileId, patch.Trees[i].U, patch.Trees[i].V);
            timber |= patch.DeadTrees?.Exists(d => Logistics.InTrailLane(step.TileId, d.Tree.U, d.Tree.V)) == true;
        }
        if (!timber) yield break;
        result.Value = true;
        var landing = new WorkResult<int>();
        foreach (int unit in Logistics.ConstructionLandingWork(stroke.ToArray(), landing)) yield return unit;
        var wood = landing.Value < 0 ? null : new List<ForestClearance>();
        foreach (int unit in forest.ClearStemsWork(lane.ToArray(), Logistics.InTrailLane, wood)) yield return unit;
        if (wood == null) yield break;
        if (Logistics.StackAt(landing.Value) == null && wood.Exists(w => w.Volume > 0)) {
            var cleared = new WorkResult<ForestClearance[]>();
            foreach (int unit in forest.ClearForConstructionWork([landing.Value], cleared)) yield return unit;
            wood.AddRange(cleared.Value);
        }
        float recovered = 0;
        foreach (var piece in wood) { recovered += Logistics.StoreConstructionTimber(landing.Value, piece); yield return 1; }
        if (recovered > 0) Logistics.Status = $"Közelítő nyom: {recovered:F1} m³ faanyag a #{landing.Value} sarangon.";
    }

    private IEnumerable<int> RefreshRoadLanesWork()
    {
        foreach (var v in vehicles.Vehicles)
            if (v.RoadRoute != null)
                foreach (int unit in v.RoadRoute.RefreshLanesWork(map, v.Route)) yield return unit;
    }

    internal int ContinueCommands(int budget = 16)
        => WithSpecies(() => ContinueCommandsCore(budget));

    private int ContinueCommandsCore(int budget)
    {
        EnsureAvailable(allowFaulted: GenerationPending); VerifyPresentationAccess();
        if (generationWork != null) { ContinueGeneration(budget); return 0; }
        // Player commands queue while a forest day is in flight: they may plant, fell or clear the trees it is walking.
        if (UpdatePending || RulesBlockCommands || ForestDayPending) return 0;
        if (RuleExportPending) { ContinueRuleExport(budget); return 0; }
        int completed;
        // Orders a forester has prepared run between player commands, through the same dispatcher.
        if (!commands.WorkPending && SupervisedReady) {
            int units = 0;
            try {
                while (units < budget) {
                    if (supervisedWork == null) {
                        if (Logistics.TakeReadyOrder() is not { } order) break;
                        supervisedWork = SupervisedOrderWork(order).GetEnumerator();
                    }
                    if (SimulationWork.MoveNext(supervisedWork, budget - units)) { units += Math.Max(1, supervisedWork.Current); continue; }
                    supervisedWork.Dispose(); supervisedWork = null; units++;
                }
            } catch { faulted = true; throw; }
            if (supervisedWork != null) return 0;
        }
        int outside = Logistics.Acting.Number;
        Logistics.Act(commandEstate);
        try { completed = commands.Continue(ExecuteCommandWork, budget); }
        catch { faulted = true; throw; }
        finally { commandEstate = Logistics.Acting.Number; Logistics.Act(outside); }
        if (!BoundaryPending) PublishBoundaryActions();
        return completed;
    }

    private IEnumerable<int> SupervisedOrderWork(SupervisedOrder order)
    {
        var parcel = order.Compartment >= 1 && order.Compartment <= Logistics.Compartments.Count ? Logistics.Compartments[order.Compartment - 1] : Logistics.CompartmentAt(order.Tile);
        if (order.Kind == ForesterJobKind.Survey) {
            if (parcel != null) RecordStandSurvey(parcel);
            yield break;
        }
        foreach (int unit in ExecuteCommandWork(new CompartmentOrderCommand(order.Tile, (CompartmentWork)order.Work, order.Option, order.Payload, supervised: true)))
            yield return unit;
    }

    private void PublishBoundaryActions()
    {
        int count = tickBoundaryActions.Count;
        for (int i = 0; i < count && !BoundaryPending; i++) tickBoundaryActions.Dequeue()();
    }
}
