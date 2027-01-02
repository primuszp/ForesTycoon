using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ForesTycoon.Rules;

namespace ForesTycoon
{
    /// <summary>World-editor scenarios: a seed, the soil types and the painted soil map become a new world.</summary>
    partial class SimulationWorld
    {
        /// <summary>The built-in soil types, as an editable scenario on the given seed.</summary>
        internal static WorldScenario DefaultScenario(int seed = 42, int size = 64) => new() {
            Name = "Új pálya", Seed = seed, Size = size,
            SoilTypes = EditableSoils(SoilCatalog.Default, rounded: true),
            Species = ForestSpeciesTraits.Playable.Select(DefaultSpecies).ToList() };

        internal static List<SoilTypeDefinition> EditableSoils(SoilCatalog catalog, bool rounded = false) =>
            catalog.Profiles.ToArray().Select(p => new SoilTypeDefinition {
                Id = p.Id, Name = p.Name, Color = RgbHex.FromPackedAbgr(p.Color),
                PreferredMoisture = p.PreferredMoisture, PreferredTexture = p.PreferredTexture,
                Saturation = p.Properties.Saturation, FieldCapacity = p.Properties.FieldCapacity, WiltingPoint = p.Properties.WiltingPoint,
                InfiltrationPerHour = p.Properties.InfiltrationPerHour, DrainagePerHour = p.Properties.DrainagePerHour,
                Fertility = p.Properties.Fertility, BearingCapacity = rounded ? Math.Round(EnvironmentSystem.BearingCapacity(p.Properties), 2)
                    : EnvironmentSystem.BearingCapacity(p.Properties)
            }).ToList();

        private static SpeciesDefinition DefaultSpecies(ForestSpecies s)
        {
            var p = ForestSpeciesProfile.Builtin(s); var t = ForestSpeciesTraits.Builtin(s);
            return new SpeciesDefinition {
                Id = s.ToString(), Name = t.Name, Description = t.Description,
                MaximumAgeYears = p.MaximumAgeYears, MatureAgeYears = p.MatureAgeYears, MaximumBiomass = Math.Round(p.MaximumBiomass, 3),
                PreferredElevation = Math.Round(p.PreferredElevation, 3),
                ElevationTolerance = Math.Round(p.ElevationTolerance, 3), ShadeTolerance = Math.Round(p.ShadeTolerance, 3),
                DrySensitivity = Math.Round(t.DrySensitivity, 3),
                MatureHeight = Math.Round(t.MatureHeight, 2), MaxHeight = Math.Round(t.MaxHeight, 2), Capacity = t.Capacity,
                TimberPrice = ForestryLogistics.BuiltinTimberPrice(s) };
        }

        /// <summary>
        /// A species' authored tree form for the tree generator; null when it has none. Unknown parameter names are an error
        /// of the project, not something to drop silently.
        /// </summary>
        internal static TreeShapeOverride ShapeOverride(SpeciesDefinition species)
        {
            if (species.Shape == null || species.Shape.IsEmpty) return null;
            IReadOnlyDictionary<string, double> Checked(Dictionary<string, double> values)
            {
                foreach (string name in values.Keys)
                    if (!ForesTycoon.TreeModels.TreeShapeParameters.Known(name))
                        throw new System.IO.InvalidDataException($"{species.Name}: ismeretlen famegjelenési paraméter: {name}.");
                return new Dictionary<string, double>(values, StringComparer.Ordinal);
            }
            var phases = new Dictionary<TreeLifePhase, IReadOnlyDictionary<string, double>>();
            IReadOnlyDictionary<string, double> dead = null;
            foreach (var (name, values) in species.Shape.Phases ?? new())
                if (values is not { Count: > 0 }) continue;
                else if (name == TreeShapeDefinition.DeadState) dead = Checked(values);
                else if (Enum.TryParse(name, out TreeLifePhase phase)) phases[phase] = Checked(values);
            return TreeShapeOverride.Of(Checked(species.Shape.All ?? new()), phases, dead);
        }

        /// <summary>A species' authored colours and bark pattern for the tree meshes; null when it has none.</summary>
        internal static TreeLook Look(TreeColoursDefinition colours)
        {
            if (colours == null || colours.IsEmpty) return null;
            static System.Drawing.Color? C(string hex) => hex == null ? null
                : System.Drawing.Color.FromArgb(Convert.ToInt32(hex.Substring(1, 2), 16), Convert.ToInt32(hex.Substring(3, 2), 16), Convert.ToInt32(hex.Substring(5, 2), 16));
            // Pattern names in the order of TreeColoursDefinition.BarkPatterns; the codes are the surface shader's families.
            int? pattern = colours.BarkPattern == null ? null : new[] { 0, 2, 3, 4, 5 }[Array.IndexOf(TreeColoursDefinition.BarkPatterns, colours.BarkPattern)];
            return new(C(colours.Spring), C(colours.Summer), C(colours.Autumn), C(colours.Bark), C(colours.Dead), pattern);
        }

        /// <summary>Only the numbers that differ from the built-in species become edits.</summary>
        internal static Dictionary<ForestSpecies, ForestSpeciesEdit> SpeciesEdits(WorldScenario scenario)
        {
            var edits = new Dictionary<ForestSpecies, ForestSpeciesEdit>();
            foreach (var d in scenario?.Species ?? new()) {
                if (!Enum.TryParse(d.Id, out ForestSpecies s) || s == ForestSpecies.None) continue;
                var b = DefaultSpecies(s);
                float? F(double edited, double builtin) => Math.Abs(edited - builtin) > 1e-9 ? (float)edited : null;
                var edit = new ForestSpeciesEdit(d.Name != b.Name ? d.Name : null, d.Description != b.Description ? d.Description : null,
                    F(d.MaximumAgeYears, b.MaximumAgeYears), F(d.MatureAgeYears, b.MatureAgeYears), F(d.MaximumBiomass, b.MaximumBiomass),
                    F(d.PreferredElevation, b.PreferredElevation), F(d.ElevationTolerance, b.ElevationTolerance), F(d.ShadeTolerance, b.ShadeTolerance),
                    F(d.DrySensitivity, b.DrySensitivity), F(d.MatureHeight, b.MatureHeight), F(d.MaxHeight, b.MaxHeight),
                    d.Capacity != b.Capacity ? d.Capacity : null, F(d.TimberPrice, b.TimberPrice), ShapeOverride(d), Look(d.Colours));
                if (edit != new ForestSpeciesEdit()) edits[s] = edit;
            }
            return edits;
        }

        /// <summary>The soil model of a scenario: its types as a catalog, its paint as tile overrides.</summary>
        internal static SoilLandscapeDefinition SoilModel(WorldScenario scenario)
        {
            scenario.Validate();
            var data = new SoilCatalogData { Version = 1, Profiles = scenario.SoilTypes.Select(s => new SoilProfileData {
                Id = s.Id, Name = s.Name, Color = s.Color, PreferredMoisture = s.PreferredMoisture, PreferredTexture = s.PreferredTexture,
                Properties = new SoilProperties(s.Saturation, s.FieldCapacity, s.WiltingPoint, s.InfiltrationPerHour, s.DrainagePerHour, (float)s.Fertility)
                    { BearingCapacity = s.BearingCapacity }
            }).ToArray() };
            var catalog = SoilCatalog.From(data);
            var index = scenario.SoilTypes.Select((s, i) => (s.Id, i)).ToDictionary(p => p.Id, p => (byte)p.i, StringComparer.Ordinal);
            return new SoilLandscapeDefinition(1, catalog, scenario.SoilPaint.ToDictionary(p => p.Key, p => index[p.Value]));
        }

        internal static TerrainSettings ScenarioSettings(WorldScenario scenario) =>
            TerrainSettings.Default.WithNodeSize(scenario.Size + 1, scenario.Seed).WithMaxHeight(scenario.MaxHeight).WithRollingRelief(scenario.RollingRelief);

        /// <summary>Replaces this world with a new one built from the scenario; the scenario stays the project's map.</summary>
        internal void StartScenario(WorldScenario scenario, RuleProject definition = null)
        {
            SimulationWork.RequireSynchronousContext();
            EnsureAvailable(allowFaulted: true);
            VerifyPresentationAccess();
            ArgumentNullException.ThrowIfNull(scenario);
            BeginGeneration(PrepareScenarioWork(scenario, definition ?? RuleProjectDocument), null);
            while (!ContinueGeneration(256)) { }
            if (generationFailure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(generationFailure);
        }

        internal void InitializeProjectScene(RuleProject project) => WithSpecies(() => {
            SimulationWork.Complete(InitializeProjectSceneWork(project)); return 0;
        });

        internal IEnumerable<int> InitializeProjectSceneWork(RuleProject project)
        {
            var scenario = project.World;
            // Painting and construction use the authored graphs before journal publication below.
            var preparing = Task.Run(() => PrepareRuleProject(project, ReadWorldValue));
            while (SimulationWork.TaskPending(preparing)) yield return SimulationWork.Wait();
            var prepared = preparing.GetAwaiter().GetResult();
            forest.ResponseRules = Environment.ResponseRules = prepared.Policy.Responses;
            Logistics.Behaviors = prepared.Policy;
            Logistics.Gameplay = wildlife.Gameplay = map.Gameplay = prepared.Policy.Gameplay;
            // The painted map is the initial state: terrain (and so water) first, then the forest that grows on it.
            if (scenario != null) {
                worldSpecies = ForestSpeciesBook.Apply(SpeciesEdits(scenario));
                worldSpeciesDefinitions = scenario.Species?.ToArray();
                if (scenario.InitialState != null) {
                    var changed = new WorkResult<int[]>();
                    foreach (int unit in map.ApplyHeightTargetsWork(scenario.HeightPaint, changed)) yield return unit;
                    foreach (int unit in forest.ClearTerrainTilesWork(changed.Value)) yield return unit;
                }
                foreach (int unit in forest.PaintInitialForestWork(scenario.ForestPaint.ToDictionary(p => p.Key,
                    p => p.Value.Length == 0 ? ForestSpecies.None : Enum.TryParse(p.Value, out ForestSpecies s) ? s : ForestSpecies.None),
                    preserveUnpainted: scenario.InitialState != null)) yield return unit;
                foreach (int unit in forest.FellForEditorWork(scenario.ForestFelling)) yield return unit;
                foreach (int unit in BuildSceneStructuresWork(scenario)) yield return unit;
                if (scenario.Career != null) StartCareer(scenario.Career.Funds);
                if (scenario.Career?.Land != null) {
                    Logistics.Land = new(map.Settings.TileColumns, map.Settings.TileRows);
                    foreach (int parcel in scenario.Career.Land) Logistics.Land.Owners[parcel] = 0;
                    foreach (int parcel in scenario.Career.Rival?.Land ?? []) Logistics.Land.Owners[parcel] = 1;
                }
            }
            var command = Task.Run(() => new SetRuleProjectCommand(project));
            while (SimulationWork.TaskPending(command)) yield return SimulationWork.Wait();
            Enqueue(command.GetAwaiter().GetResult());
            do { ContinueCommands(16); yield return 16; } while (commands.WorkPending);
        }

        /// <summary>What the scene asked for but the map did not allow, e.g. a mill on a slope; shown in the editor.</summary>
        internal List<string> SceneProblems => state.SceneProblems;

        /// <summary>
        /// The scene's roads, sawmills and depots, built in that order like a player would, but free: they are the starting
        /// estate, not spending. Building footprints must be clear.
        /// </summary>

        private IEnumerable<int> BuildSceneStructuresWork(WorldScenario scenario)
        {
            SceneProblems.Clear();
            foreach (var corners in scenario.Compartments) {
                yield return 1;
                if (!Logistics.DefineCompartment(corners)) SceneProblems.Add(Logistics.Status);
            }
            if (scenario.StandTreatments != null) foreach (var (anchor, plan) in scenario.StandTreatments) {
                if (Logistics.CompartmentAt(anchor) is not { } parcel || parcel.Corners[0] != anchor)
                    SceneProblems.Add($"Hiányzó erdőrészlet a kezelési tervhez: #{anchor}.");
                else {
                    var command = new CompartmentOrderCommand(anchor, plan.Conversion ? CompartmentWork.PlanConversion : plan.ContinuousCover ? CompartmentWork.PlanContinuousCover : CompartmentWork.PlanRotation, plan.Percent);
                    foreach (int unit in ExecuteCommandWork(command)) yield return unit;
                    if (Logistics.TreatmentAt(anchor) != plan) SceneProblems.Add(Logistics.Status);
                }
            }
            if (scenario.Roads.Count + scenario.PassingPlaces.Count + scenario.Sawmills.Count + scenario.Depots.Count + scenario.Railways.Count + (scenario.Sidings?.Count ?? 0) + (scenario.GameFixtures?.Count ?? 0) == 0) yield break;
            string status = Logistics?.Status;
            // Timber felled for a road is stacked beside it: not where a later road, trail or building of the scene goes.
            var reserved = new HashSet<int>();
            foreach (var road in scenario.Roads)
                foreach (var step in map.RoadPlanSteps(map.Tiles[road.From], map.Tiles[road.To])) { reserved.Add(step.TileId); yield return 1; }
            foreach (int tile in scenario.Sawmills.Concat(scenario.Depots)) {
                yield return 1;
                if (map.TryGetBuildingFootprint(tile, scenario.Depots.Contains(tile) ? Depot.Side : scenario.IndustryKinds.GetValueOrDefault(tile).PlotSide(), out var footprint, out _)
                    || map.TryGetBuildingFootprint(tile, 2, out footprint, out _)) reserved.UnionWith(footprint);
            }
            foreach (var road in scenario.Roads.Where(r => r.Surface != "SkidTrail")) {
                var surface = Enum.Parse<RoadPaving>(road.Surface);
                foreach (int unit in RoadCommandWork(road.From, road.To, false, surface, startingEstate: true, reserved: reserved)) yield return unit;
                foreach (var step in map.BuildRoadPlan(map.Tiles[road.From], map.Tiles[road.To])) {
                    yield return 1;
                    // A lesser road leaves the two-lane road it joins as it is.
                    if (!map.ChangesRoad(step, surface) || (map.HasRoadStep(step) && map.GetRoadPaving(step.TileId).TwoLanes())) continue;
                    SceneProblems.Add($"Az út #{road.From} → #{road.To} nem teljes. Első hiányzó csempe: #{step.TileId}.");
                    break;
                }
            }
            foreach (var trail in scenario.Roads.Where(r => r.Surface == "SkidTrail")) {
                var changed = new WorkResult<int[]>();
                foreach (int unit in map.MarkConnectedSkidTrailPathWork(trail.From, trail.To, changed)) yield return unit;
                if (changed.Value.Length == 0) SceneProblems.Add($"Közelítőnyom #{trail.From} → #{trail.To}: nem csatlakozik járható úthálózathoz vagy foglalt.");
            }
            foreach (int tile in scenario.Sawmills) {
                var placed = new WorkResult<bool>();
                if (Logistics != null) foreach (int unit in Logistics.PlaceMillWork(tile, placed, scenario.IndustryKinds.GetValueOrDefault(tile), front: scenario.BuildingFronts?.GetValueOrDefault(tile) ?? 0)) yield return unit;
                // Scenes drawn before the big plants had big plots may have room for a small one only.
                if (Logistics != null && !placed.Value) foreach (int unit in Logistics.PlaceMillWork(tile, placed, scenario.IndustryKinds.GetValueOrDefault(tile), side: 2)) yield return unit;
                if (!placed.Value) SceneProblems.Add($"{scenario.IndustryKinds.GetValueOrDefault(tile).Label()} #{tile}: {Logistics?.Status ?? "nincs logisztika."}");
            }
            if (Logistics != null) Logistics.StartingFleet = scenario.Career?.Fleet.Select(Enum.Parse<FleetVehicleType>).ToArray();
            foreach (int tile in scenario.Depots) foreach (int unit in PlaceDepot(tile)) yield return unit;
            if (Logistics != null) Logistics.StartingFleet = null;
            foreach (int tile in scenario.Career?.Landings ?? []) foreach (int unit in PlaceLanding(tile)) yield return unit;
            if (scenario.Career?.Rival is { } rival) {
                Logistics.Act(FoundEstate(rival.Name, scenario.Career.Funds));
                Logistics.StartingFleet = scenario.Career.Fleet.Select(Enum.Parse<FleetVehicleType>).ToArray();
                foreach (int unit in PlaceDepot(rival.Depot)) yield return unit;
                Logistics.StartingFleet = null;
                foreach (int unit in PlaceLanding(rival.Landing)) yield return unit;
                Logistics.Acting.Forester = new(this, Logistics.Acting.Number);
                Logistics.Act(0);
            }
            IEnumerable<int> PlaceDepot(int tile) {
                var placed = new WorkResult<bool>();
                if (Logistics != null) foreach (int unit in Logistics.PlaceDepotWork(tile, placed, front: scenario.BuildingFronts?.GetValueOrDefault(tile) ?? 0)) yield return unit;
                if (!placed.Value) SceneProblems.Add($"Telephely #{tile}: {Logistics?.Status ?? "nincs logisztika."}");
            }
            IEnumerable<int> PlaceLanding(int tile) {
                foreach (int unit in forest.ClearTerrainTilesWork([tile])) yield return unit;
                if (Logistics?.PlaceStack(tile) == true && Logistics.IsRoadLanding(tile)) {
                    var landing = Logistics.StackAt(tile);
                    landing.Loader = true;
                    if (scenario.Career.Timber > 0) landing.Add((float)scenario.Career.Timber, scenario.Career.Timber * ForestryLogistics.TimberPrice(ForestSpecies.Spruce));
                }
                else SceneProblems.Add($"Rakodó #{tile}: {Logistics?.Status ?? "nincs logisztika."}");
            }
            foreach (int tile in scenario.Sidings ?? []) {
                yield return 1;
                if (Logistics?.FindSiding(tile) is not { } plan) { SceneProblems.Add($"Kitérős rakodó #{tile}: {NoSiding}"); continue; }
                foreach (int unit in forest.ClearTerrainTilesWork([.. plan.Tiles, plan.Landing])) yield return unit;
                foreach (int unit in Logistics.BuildSidingWork(tile, plan)) yield return unit;
            }
            foreach (var rail in scenario.Railways) {
                var plan = new WorkResult<RailPlan>();
                foreach (int unit in Logistics.PlanRailwayWork(rail.From, rail.To, plan, allowNewStack: true)) yield return unit;
                if (plan.Value.Problem != null || Logistics.StackAt(rail.From) == null && Logistics.SupplyYard(rail.From) == null && !Logistics.PlaceStack(rail.From)) {
                    SceneProblems.Add($"Kisvasút #{rail.From} → #{rail.To} · {plan.Value.Problem ?? Logistics.Status}");
                    continue;
                }
                foreach (int unit in Logistics.AddRailwayWork(plan.Value)) yield return unit;
            }
            foreach (var passing in scenario.PassingPlaces)
                foreach (int unit in PassingPlaceWork(passing.From, passing.To, false, startingEstate: true)) yield return unit;
            foreach (var (tile, fixture) in scenario.GameFixtures ?? new()) {
                yield return 1;
                if (Logistics == null) break;
                if (map.IsNetworkTile(tile) || !map.CanCarrySkidTrail(tile)) { SceneProblems.Add($"{fixture.Kind.Label()} #{tile}: {Logistics.GameFixtureProblem(tile)}"); continue; }
                foreach (int unit in forest.ClearTerrainTilesWork([tile])) yield return unit;
                Logistics.PlaceGameFixture(tile, fixture);
            }
            if (Logistics != null) Logistics.Status = status;
        }

        /// <summary>
        /// Terrain targets that make the tiles a lake: water fills closed hollows up to their rim (at most sea level), so the
        /// tiles' corners go to the water height and the corners of the surrounding tiles become a shore one step higher.
        /// Corners already painted as water are not raised, so neighbouring lakes join.
        /// </summary>
        internal Dictionary<int, int> LakeTargets(IEnumerable<int> lakeTiles, IReadOnlyDictionary<int, int> painted)
        {
            var (columns, rows) = TileGrid; int water = map.WaterHeight;
            var tiles = lakeTiles.ToHashSet();
            var bed = tiles.SelectMany(map.TileCorners).ToHashSet();
            var targets = bed.ToDictionary(n => n, _ => water);
            foreach (int tile in tiles)
                for (int dc = -1; dc <= 1; dc++)
                    for (int dr = -1; dr <= 1; dr++) {
                        int c = tile / rows + dc, r = tile % rows + dr;
                        if (c < 0 || r < 0 || c >= columns || r >= rows || tiles.Contains(c * rows + r)) continue;
                        foreach (int node in map.TileCorners(c * rows + r))
                            if (!bed.Contains(node) && !(painted.TryGetValue(node, out int h) && h <= water))
                                targets[node] = Math.Max(map.NodeHeight(node), water + 1);
                    }
            return targets;
        }
        /// <summary>Terrain targets that lift the tiles above the water.</summary>
        internal Dictionary<int, int> LandTargets(IEnumerable<int> tiles) =>
            tiles.SelectMany(map.TileCorners).Distinct().ToDictionary(n => n, n => Math.Max(map.NodeHeight(n), map.WaterHeight + 1));

        /// <summary>Column-major tile grid of the soil raster: tile ID = column × rows + row.</summary>
        internal (int Columns, int Rows) TileGrid => Soils == null ? (0, 0) : (Soils.Grid.Columns, Soils.Grid.Rows);
        internal int SoilIndex(int id) => Soils?.ProfileIndices[id] ?? 0;
        /// <summary>A tile's height within this map's own relief (0 lowest, 1 the map's maximum), for drawing maps.</summary>
        internal float TileElevation(int id) => Math.Clamp(TileLevel(id) / (float)Math.Max(1, map.MaximumHeight), 0f, 1f);
        /// <summary>The terrain level of a tile (its lowest corner) and its steepness, as the elevation zones read them.</summary>
        internal int TileLevel(int id) => map.Tiles[id].Low;
        internal TerrainSlope TileSlope(int id) => map.Tiles[id].Shape.Slope;
        /// <summary>The elevation zone of a tile under the running world's zones (the built-in ones before a scene sets them).</summary>
        internal int TileZoneIndex(int id) => (ruleProjectWorld ?? BuiltinZones).ZoneOf(TileLevel(id));
        /// <summary>A tile's zone and biome index under a scene: what the map hands the forest.</summary>
        private static (int Zone, int Biome) Landscape(WorldScenario scene, TerrainMap map, int id)
        {
            int level = map.Tiles[id].Low, rows = map.Settings.TileRows;
            return (scene.ZoneOf(level), scene.BiomeOf(level, id / rows, id % rows));
        }
        private static readonly WorldScenario BuiltinZones = new();
        /// <summary>The index of a tile's biome in the running world's biomes (the built-in ones before a scene sets them); -1 for none.</summary>
        internal int TileBiomeIndex(int id) => Landscape(ruleProjectWorld ?? BuiltinZones, map, id).Biome;
        /// <summary>The ground surface of a tile: its biome's materials, by the map's moisture and the tile's slope.</summary>
        internal float TileMoisture(int id) => ((IForestHabitat)map).GetMoisture(id);
        internal WorldScenario.GroundSurface TileGround(int id) =>
            (ruleProjectWorld ?? BuiltinZones).Ground(TileBiomeIndex(id), ((IForestHabitat)map).GetMoisture(id), (int)TileSlope(id));
        internal bool IsWaterTile(int id) => map.IsWaterTile(id);
        /// <summary>Game seconds per environment hour, and the area of one tile in square metres.</summary>
        internal double SecondsPerEnvironmentHour => Environment == null ? 45 : EnvironmentSystem.StepSeconds / Environment.HoursPerStep;
        internal double TileArea { get { var g = ((IForestHabitat)map).GetForestTileGeometry(0); return g.Width * g.Height; } }
        internal double TileSurfaceWater(int id) => Environment == null ? 0 : Environment.Cell(id).Surface;
        internal double TileWater(int id) => Environment == null ? 0 : Environment.Cell(id).Soil / Math.Max(1, Environment.Cell(id).Capacity);
        internal double TileForest(int id) => forest.TryGetStand(id, out var stand) && stand.Species != ForestSpecies.None ? ForestSystem.TimberCubicMetres(stand) : 0;
        internal bool IsUnpaved(int id) => !map.IsRoadTile(id);
        internal ForestSpecies TileSpecies(int id) => forest.TryGetStand(id, out var stand) ? stand.Species : ForestSpecies.None;
    }
}
