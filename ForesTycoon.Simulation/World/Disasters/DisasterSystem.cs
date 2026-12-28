using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Ecology;
using ForesTycoon.Rules;

namespace ForesTycoon
{
    internal enum PestKind : byte { None, GypsyMoth, BarkBeetle }
    internal enum FireTruckPhase : byte { Parked, Driving, Fighting, Returning }

    /// <summary>A burning tile: <c>Intensity</c> 0..1 of a fully developed fire, <c>Burned</c> 0..1 of its fuel.</summary>
    internal readonly record struct FireCell(float Intensity, float Burned);

    /// <summary>Insect population of a tile, relative to the defoliation threshold, and its natural enemies.</summary>
    internal readonly record struct PestCell(float Density, float Enemies);

    internal sealed class FireTruck : ServiceCar
    {
        internal int Id, Home, Target = -1;
        internal double Water;
        internal FireTruckPhase Phase;
    }

    /// <summary>
    /// Storm windthrow, forest fire and insect outbreaks. Every draw is a hash of the world seed, the tile and the
    /// step number, so the same seed and command journal always produce the same disasters. Parameters are the
    /// <c>disaster.*</c> and <c>vehicle.fireTruck</c> tunables of the rule project (docs/termeszeti-katasztrofak.hu.md).
    /// </summary>
    internal sealed class DisasterSystem : IWorldSystem
    {
        internal const double StepSeconds = 0.25;
        // The world that owns this state; a generated candidate world hands it over on adoption.
        private SimulationWorld world;
        internal SimulationWorld Owner { set => world = value; }
        private readonly SortedDictionary<int, FireCell> fires = new();
        private readonly SortedDictionary<int, double> scorched = new();
        private PestCell[] pests = Array.Empty<PestCell>();
        private float[] defoliation = Array.Empty<float>();
        private readonly List<FireTruck> trucks = new();
        private readonly int[] neighbours = new int[4];
        private double accumulated;
        private ulong step;
        private int insectYear = int.MinValue, nextTruckId = 1;

        internal DisasterSystem(SimulationWorld world) => this.world = world;

        internal IReadOnlyDictionary<int, FireCell> Fires => fires;
        internal IReadOnlyDictionary<int, double> Scorched => scorched;
        internal IReadOnlyList<FireTruck> Trucks => trucks;
        /// <summary>The share of the running operational step that has passed; the fire engines are drawn and met there.</summary>
        internal float StepPhase(double ahead = 0) => (float)Math.Clamp((accumulated + ahead * world.EffectiveCalendarSpeed) / StepSeconds, 0, 1);
        internal IEnumerable<(ServiceCar Car, float Phase)> EnginesUnderWay() =>
            from truck in trucks where truck.Phase is FireTruckPhase.Driving or FireTruckPhase.Returning && truck.Path.Length > 1 select ((ServiceCar)truck, StepPhase());
        internal int WindthrownTrees { get; private set; }
        internal int SnowBrokenTrees { get; private set; }
        // Presentation only: where trees fell lately, for the dust puff. Not saved; a reload simply shows no dust.
        private readonly Queue<(int Tile, ulong Step)> recentFalls = new();
        internal IEnumerable<(int Tile, ulong Step)> RecentFalls => recentFalls;
        internal ulong CurrentStep => step;
        private void RecordFall(int tile)
        {
            recentFalls.Enqueue((tile, step));
            while (recentFalls.Count > 256) recentFalls.Dequeue();
        }
        // Test-button snow load (kg/m²) on every crown; it thaws to zero over a day of game time.
        private double forcedSnowLoad;
        internal int BurnedTiles { get; private set; }
        /// <summary>Stem volume (m³) of the trees that burned, and its worth (eFt) at the species' timber price.</summary>
        internal double BurnedVolume { get; private set; }
        internal double BurnedValue { get; private set; }
        internal int InsectKilledTrees { get; private set; }
        /// <summary>Revision of everything the renderer draws; it changes whenever a fire, scorch or pest map changes.</summary>
        internal ulong Revision { get; private set; }
        internal float Defoliation(int tile) => (uint)tile < (uint)defoliation.Length ? defoliation[tile] : 0;
        internal double ScorchFadeYears => Tuning[Tune.ScorchFadeYears];
        /// <summary>Tiles whose crowns the insects visibly strip this year.</summary>
        // shortcut: scans every tile per call, fine for renderer frames on current map sizes; keep a sorted set if maps grow past ~1M tiles.
        internal IEnumerable<int> OutbreakTiles()
        {
            for (int tile = 0; tile < defoliation.Length; tile++) if (defoliation[tile] > .2f) yield return tile;
        }

        private GameTuning Tuning => world.Tuning;
        private ForestSystem Forest => world.Forest;
        private IForestHabitat Habitat => world.Forest.Habitat;
        private int TileCount => world.Map.Tiles.Count;
        private double Endemic => .001;

        public void Update(double fixedDeltaSeconds) => SimulationWork.Complete(UpdateWork(fixedDeltaSeconds));

        public IEnumerable<int> UpdateWork(double fixedDeltaSeconds)
        {
            if (!double.IsFinite(fixedDeltaSeconds) || fixedDeltaSeconds < 0) throw new ArgumentOutOfRangeException(nameof(fixedDeltaSeconds));
            EnsureSize();
            // Storm, snow, fire and the fire engines run on the forest calendar like the weather that drives them, so a
            // disaster ends the same way at every calendar speed.
            // shortcut: a computer that cannot keep up with 48x slows the weather, not the disasters; feed the days actually run if that shows.
            int speed = world.EffectiveCalendarSpeed;
            accumulated += fixedDeltaSeconds * speed;
            // Wind, snow, fire and insects change the tree lists a forest day in flight is still walking: they wait for
            // the day to end and then catch up on the accumulated time, so nothing is lost.
            if (world.ForestDayPending) yield break;
            while (accumulated >= StepSeconds) {
                accumulated -= StepSeconds;
                step++;
                double hours = world.Environment.HoursPerStep / EnvironmentSystem.StepSeconds * StepSeconds;
                bool changed = false;
                // Wind and snow walk the whole forest: once per operational step whatever the speed, with the hours of all of them.
                if (step % (ulong)speed == 0) {
                    foreach (int unit in WindWork(hours * speed, r => changed |= r)) yield return unit;
                    foreach (int unit in SnowWork(hours * speed, r => changed |= r)) yield return unit;
                }
                foreach (int unit in FireWork(hours, r => changed |= r)) yield return unit;
                foreach (int unit in TruckWork(hours)) yield return unit;
                foreach (int unit in InsectWork(r => changed |= r)) yield return unit;
                if (changed) foreach (int unit in Forest.CompleteDisturbanceWork()) yield return unit;
            }
        }

        public void Clear()
        {
            fires.Clear(); scorched.Clear(); trucks.Clear(); recentFalls.Clear();
            pests = Array.Empty<PestCell>(); defoliation = Array.Empty<float>();
            accumulated = 0; step = 0; insectYear = int.MinValue; nextTruckId = 1;
            WindthrownTrees = BurnedTiles = InsectKilledTrees = SnowBrokenTrees = 0; BurnedVolume = BurnedValue = forcedSnowLoad = 0;
            Revision++;
        }

        /// <summary>Puts out every fire, clears the charred ground and lifts the test snow load; dead trees stay dead.</summary>
        internal void ClearEffects()
        {
            fires.Clear(); scorched.Clear(); forcedSnowLoad = 0;
            Revision++;
        }

        private void EnsureSize()
        {
            if (pests.Length == TileCount) return;
            pests = new PestCell[TileCount]; defoliation = new float[TileCount];
            Array.Fill(pests, new PestCell((float)Endemic, 0));
        }

        // ---------------------------------------------------------------- windthrow
        // ForestGALES-style: the critical gust grows with stem taper (lower height/diameter) and anchorage,
        // falls on wet soil; the hazard follows a logistic curve around it (Gardiner et al. 2000, Peltola et al. 1999).

        private IEnumerable<int> WindWork(double hours, Action<bool> changed)
        {
            double gust = world.Environment.WindSpeed * Tuning[Tune.WindGustFactor];
            double spread = Tuning[Tune.WindthrowSpread];
            // Below the weakest possible tree's threshold nothing can fall: skip the whole forest.
            if (gust < Tuning[Tune.WindthrowCriticalGust] * .35 - 3 * spread) yield break;
            double hazard = Tuning[Tune.WindthrowHazardPerHour] * hours;
            for (int tile = 0; tile < TileCount; tile++) {
                yield return 1;
                int living = Forest.LivingTreesOn(tile);
                if (living == 0) continue;
                double wet = world.Environment.Trafficability(tile).Wetness;
                int killed = Forest.KillTrees(tile, tree => {
                    double p = 1 - Math.Exp(-hazard * WindthrowProbability(tree, gust, wet));
                    return Unit(Hash(tile, tree.Id * 0x9E3779B97F4A7C15UL ^ step, 1)) < p;
                }, windthrown: true);
                if (killed > 0) { RecordFall(tile); WindthrownTrees += killed; changed(true); Revision++; }
            }
        }

        internal double WindthrowProbability(ForestTree tree, double gust, double wetness)
        {
            var size = tree.Dimensions;
            if (size.Height < 4 || size.Diameter <= 0) return 0; // Young, flexible stems bend rather than break.
            double slenderness = size.Height / size.Diameter;
            double critical = Tuning[Tune.WindthrowCriticalGust] * Anchorage(tree.Species) * Math.Sqrt(80 / slenderness)
                * (1 - Tuning[Tune.WindthrowWetSoilPenalty] * Math.Clamp(wetness, 0, 1));
            return 1 / (1 + Math.Exp(-(gust - critical) / Tuning[Tune.WindthrowSpread]));
        }

        private double Anchorage(ForestSpecies species) => species switch {
            ForestSpecies.Spruce or ForestSpecies.Fir => Tuning[Tune.WindAnchorageSpruce],
            ForestSpecies.Pine or ForestSpecies.Larch => Tuning[Tune.WindAnchoragePine],
            _ => Tuning[Tune.WindAnchorageBroadleaf]
        };

        // ---------------------------------------------------------------- snow break
        // Peltola et al. (1999): the crown holds snow by its shape (dense conifer crowns most, bare broadleaves little);
        // slender stems bend and snap under a lower load. Same logistic hazard as windthrow.

        internal void ForceSnowLoad(double kgPerM2)
        {
            if (!double.IsFinite(kgPerM2) || kgPerM2 < 0) throw new ArgumentOutOfRangeException(nameof(kgPerM2));
            forcedSnowLoad = kgPerM2;
        }

        private IEnumerable<int> SnowWork(double hours, Action<bool> changed)
        {
            forcedSnowLoad = Math.Max(0, forcedSnowLoad - Tuning[Tune.SnowbreakTestLoad] * hours / 24);
            double hazard = Tuning[Tune.SnowbreakHazardPerHour] * hours;
            // Snow water equivalent in mm is kg/m²; without snow on any crown the whole forest is skipped.
            if (forcedSnowLoad <= 0 && world.Environment.MeanSnowCover <= 0) yield break;
            for (int tile = 0; tile < TileCount; tile++) {
                yield return 1;
                double snow = Math.Max(forcedSnowLoad, world.Environment.SnowWaterAt(tile));
                if (snow <= 0 || Forest.LivingTreesOn(tile) == 0) continue;
                int killed = Forest.KillTrees(tile, tree => {
                    double p = 1 - Math.Exp(-hazard * SnowbreakProbability(tree, snow));
                    return Unit(Hash(tile, tree.Id * 0x9E3779B97F4A7C15UL ^ step, 6)) < p;
                }, windthrown: false, snowBroken: true);
                if (killed > 0) { RecordFall(tile); SnowBrokenTrees += killed; changed(true); Revision++; }
            }
        }

        internal double SnowbreakProbability(ForestTree tree, double snowKgPerM2)
        {
            var size = tree.Dimensions;
            if (size.Height < 4 || size.Diameter <= 0) return 0; // Saplings bow under snow and spring back.
            double load = snowKgPerM2 * tree.Species switch {
                ForestSpecies.Spruce or ForestSpecies.Fir => 1.3,
                ForestSpecies.Pine => 1.1,
                ForestSpecies.Larch => .5,
                _ => .4
            };
            double critical = Tuning[Tune.SnowbreakCriticalLoad] * Math.Sqrt(80 / (size.Height / size.Diameter));
            if (load < critical * .5) return 0; // A dusting never snaps a stem; the logistic tail would.
            return 1 / (1 + Math.Exp(-(load - critical) / Tuning[Tune.SnowbreakSpread]));
        }

        // ---------------------------------------------------------------- fire
        // Cellular spread after Rothermel (1972): the base rate is scaled by an exponential wind factor along the
        // spread direction, by the upslope tan² term, and damped linearly towards the extinction moisture.

        internal bool Ignite(int tile, float intensity = .25f)
        {
            if ((uint)tile >= (uint)TileCount || fires.ContainsKey(tile) || Forest.LivingTreesOn(tile) == 0) return false;
            fires[tile] = new(Math.Clamp(intensity, .01f, 1), 0);
            Revision++;
            return true;
        }

        private IEnumerable<int> FireWork(double hours, Action<bool> changed)
        {
            var env = world.Environment;
            double years = StepSeconds / env.ForestYearSeconds;
            var rules = Rules;
            double meanDryness = Dryness(-1);
            if (meanDryness > 0 && Unit(Hash(-1, step, 2)) < rules.Evaluate("fire.ignition", meanDryness, Tuning[Tune.FireIgnitionPerYear]) * years)
                for (int attempt = 0; attempt < 32; attempt++)
                    if (Ignite((int)(Hash(attempt, step, 3) % (uint)TileCount))) break;
            if (fires.Count == 0) yield break;

            double wind = env.WindSpeed, angle = ForestTreeSites.PrevailingWindAngle;
            double windX = Math.Cos(angle), windY = Math.Sin(angle);
            int[] next = neighbours;
            var burning = fires.ToArray();
            foreach (var (tile, cell) in burning) {
                yield return 1;
                double damp = Dryness(tile);
                double suppression = TruckSuppression(tile);
                double rain = env.LiquidRainAt(tile);
                float intensity = (float)(cell.Intensity + rules.Evaluate("fire.intensityChange", cell.Intensity, damp, rain, suppression,
                    Tuning[Tune.FireGrowthPerHour], Tuning[Tune.FireRainQuench]) * hours);
                float burned = (float)(cell.Burned + rules.Evaluate("fire.burnRate", intensity, Tuning[Tune.FireBurnHours]) * hours);
                double state = rules.Evaluate("fire.extinguish", intensity, burned);
                if (state >= 1.5) { BurnOut(tile); changed(true); continue; }
                if (state >= .5) { fires.Remove(tile); Revision++; continue; }
                fires[tile] = new(Math.Min(1, intensity), burned);

                var from = Habitat.GetForestTileGeometry(tile);
                int count = Habitat.GetAdjacentTileIds(tile, next);
                for (int i = 0; i < count; i++) {
                    int n = next[i];
                    if (fires.ContainsKey(n) || scorched.ContainsKey(n) || Forest.LivingTreesOn(n) == 0) continue;
                    var to = Habitat.GetForestTileGeometry(n);
                    double dx = to.X - from.X, dy = to.Y - from.Y, distance = Math.Max(1e-3, Math.Sqrt(dx * dx + dy * dy));
                    double along = (dx * windX + dy * windY) / distance;
                    double tan = Math.Max(0, (Habitat.GetGroundHeight(n) - Habitat.GetGroundHeight(tile)) / distance);
                    double rate = rules.Evaluate("fire.spreadRate", intensity, Dryness(n), wind, along, tan, distance,
                        Tuning[Tune.FireSpreadMetresPerMinute], Tuning[Tune.FireWindCoefficient], Tuning[Tune.FireSlopeCoefficient]);
                    if (Unit(Hash(n, step, 4)) < 1 - Math.Exp(-rate * hours)) Ignite(n, .15f);
                }
            }
            double year = Forest.ForestYear, fade = Tuning[Tune.ScorchFadeYears];
            if (scorched.Count > 0 && step % 64 == 0)
                foreach (var tile in scorched.Where(s => year - s.Value > fade).Select(s => s.Key).ToArray()) { scorched.Remove(tile); Revision++; }
        }

        private void BurnOut(int tile)
        {
            fires.Remove(tile);
            scorched[tile] = Forest.ForestYear;
            var rules = Rules;
            double tune = Tuning[Tune.FireMortality];
            Forest.KillTrees(tile, tree => {
                if (Unit(Hash(tile, tree.Id, 5)) >= rules.Evaluate("fire.mortality", (int)tree.Species, tree.Dimensions.Diameter, tune)) return false;
                double volume = ForestTree.Volume(tree.Dimensions);
                BurnedVolume += volume; BurnedValue += volume * ForestryLogistics.TimberPrice(tree.Species);
                return true;
            }, windthrown: false, burned: true);
            BurnedTiles++; Revision++;
        }

        /// <summary>
        /// Dead fuel moisture of a tile (or the world mean with -1), as a fraction of dry mass: the equilibrium moisture
        /// of litter follows air humidity (about 3% in dry air, 28% when saturated; Simard 1968), wet soil adds to it and
        /// falling rain soaks the fuel above the extinction moisture.
        /// </summary>
        internal double FuelMoisture(int tile)
        {
            var env = world.Environment;
            double humidity = Math.Clamp(env.RelativeHumidity > 1 ? env.RelativeHumidity / 100 : env.RelativeHumidity, 0, 1);
            double soil = Math.Clamp(tile < 0 ? env.MeanSoil : env.PeriodSupply(tile), 0, 1);
            double rain = tile < 0 ? env.LiquidRainRate : env.LiquidRainAt(tile);
            return Rules.Evaluate("fire.fuelMoisture", humidity, soil, rain);
        }

        /// <summary>How readily a tile (or the world mean with -1) burns, 0..1; it scales ignition and spread.</summary>
        internal double Dryness(int tile) => Rules.Evaluate("fire.dryness", FuelMoisture(tile), Tuning[Tune.FireExtinctionMoisture]);
        /// <summary>The editable fire graphs (<c>fire.*</c>) of the world's rule project.</summary>
        private GameplayProgram Rules => world.Logistics.Gameplay ?? GameplayProgram.Default;

        // ---------------------------------------------------------------- fire trucks

        internal FireTruck AddTruck(Depot depot)
        {
            var truck = new FireTruck { Id = nextTruckId++, Home = depot.TileId, Tile = depot.TileId, Water = Tuning[Tune.FireTruckWater] };
            trucks.Add(truck); Revision++;
            return truck;
        }

        /// <summary>The yard is gone: its engines move to the nearest one left, or are given up.</summary>
        internal void LoseHome(Depot gone, ForestryLogistics logistics)
        {
            foreach (var truck in trucks.Where(t => t.Home == gone.TileId).ToArray()) {
                var home = logistics.Depots.Where(d => d.Hall == null).OrderBy(d => logistics.FreePlaces(d) == 0)
                    .ThenBy(d => (d.Position - gone.Position).LengthSquared).FirstOrDefault();
                if (home == null) { trucks.Remove(truck); continue; }
                truck.Home = home.TileId;
                if (truck.Phase == FireTruckPhase.Parked) truck.Tile = home.TileId;
                else if (truck.Phase == FireTruckPhase.Returning) truck.Path = Array.Empty<int>();
            }
            Revision++;
        }

        // Search the road network once, stopping at the first usable hose position.
        // A fire closer in a straight line may have no route from this depot.
        internal IEnumerable<int> FirePathWork(int from, int target, WorkResult<(int Target, int[] Path)> result,
            IReadOnlySet<int> covered = null)
        {
            double reach = Tuning[Tune.FireTruckReach] + .5;
            int chosen = -1;
            bool WithinReach(int tile)
            {
                if (!world.Map.IsNetworkTile(tile) ||
                    ForestAccess.Condition(world.Map, tile) < Tuning[Tune.MinimumServiceCondition]) return false;
                chosen = target >= 0 ? target : fires.Keys.FirstOrDefault(t => covered?.Contains(t) != true && TileDistance(tile, t) <= reach, -1);
                return chosen >= 0 && TileDistance(tile, chosen) <= reach;
            }
            var route = new WorkResult<int[]>();
            if (fires.Count > 0 && (target < 0 || fires.ContainsKey(target)))
                foreach (int unit in world.Logistics.FireRouteWork(from, WithinReach, route)) yield return unit;
            result.Value = (route.Value == null ? -1 : chosen, route.Value);
        }

        private void SetRoute(FireTruck truck, FireTruckPhase phase, int target, int[] path)
        {
            truck.Follow(path);
            truck.Target = target;
            truck.Phase = phase;
            Revision++;
        }

        internal IEnumerable<int> DispatchWork(int truckId, int target, WorkResult<string> status)
        {
            var truck = trucks.Find(t => t.Id == truckId);
            if (truck == null) { status.Value = "Nincs ilyen tűzoltóautó."; yield break; }
            if (truck.Phase != FireTruckPhase.Parked) { status.Value = "Az autó már szolgálatban van."; yield break; }
            if (fires.Count == 0 || target >= 0 && !fires.ContainsKey(target)) {
                status.Value = "Nincs égő erdő, ahová a tűzoltóautó indulhatna."; yield break;
            }
            var route = new WorkResult<(int Target, int[] Path)>();
            foreach (int unit in FirePathWork(truck.Tile, target, route)) yield return unit;
            if (route.Value.Path == null) { status.Value = "A tűzhöz nem vezet járható út a telephelyről."; yield break; }
            SetRoute(truck, FireTruckPhase.Driving, route.Value.Target, route.Value.Path);
            status.Value = $"Tűzoltóautó #{truck.Id} úton a #{truck.Target} csempéhez · {truck.Path.Length - 1} csempe.";
        }

        private IEnumerable<int> ReplanWork(FireTruck truck)
        {
            if (truck.Phase != FireTruckPhase.Returning && truck.Water > 0 && fires.Count > 0) {
                var route = new WorkResult<(int Target, int[] Path)>();
                int target = truck.Phase == FireTruckPhase.Driving && fires.ContainsKey(truck.Target) ? truck.Target : -1;
                foreach (int unit in FirePathWork(truck.Tile, target, route)) yield return unit;
                if (route.Value.Path != null || target >= 0) {
                    SetRoute(truck, FireTruckPhase.Driving, target >= 0 ? target : route.Value.Target, route.Value.Path);
                    yield break;
                }
            }
            var home = world.Logistics.Depots.Find(d => d.TileId == truck.Home);
            if (home != null && !world.Map.IsNetworkTile(truck.Tile) && Array.IndexOf(home.Footprint, truck.Tile) < 0) {
                // The road under it was demolished: it is towed home.
                SetRoute(truck, FireTruckPhase.Parked, -1, null);
                truck.Tile = home.TileId;
                yield break;
            }
            var path = new WorkResult<int[]>();
            if (home != null)
                foreach (int unit in world.Logistics.FireRouteWork(truck.Tile, t => Array.IndexOf(home.Footprint, t) >= 0, path)) yield return unit;
            // An empty route means wait at the present tile, including across saves.
            SetRoute(truck, FireTruckPhase.Returning, -1, path.Value);
        }

        private IEnumerable<int> TruckWork(double hours)
        {
            foreach (var truck in trucks) {
                yield return 1;
                truck.Motion.Begin();
                if (truck.Phase == FireTruckPhase.Parked) continue;
                if (truck.Phase == FireTruckPhase.Fighting) {
                    double reach = Tuning[Tune.FireTruckReach] + .5;
                    if (world.Map.IsNetworkTile(truck.Tile) && ForestAccess.Condition(world.Map, truck.Tile) >= Tuning[Tune.MinimumServiceCondition] &&
                        truck.Water > 0 && fires.Keys.Any(t => TileDistance(t, truck.Tile) <= reach)) {
                        truck.Water = Math.Max(0, truck.Water - Tuning[Tune.FireTruckWaterPerHour] * hours);
                        if (truck.Water > 0) continue;
                    }
                    foreach (int unit in ReplanWork(truck)) yield return unit;
                    continue;
                }
                if (truck.Path.Length == 0 || truck.Phase == FireTruckPhase.Driving && !fires.ContainsKey(truck.Target)) {
                    foreach (int unit in ReplanWork(truck)) yield return unit;
                    continue;
                }
                if (!world.Logistics.DriveCar(truck, Tuning[Tune.FireTruckSpeed], StepSeconds * Tuning[Tune.VehicleTimeScale], world.Logistics.FireLinkOpen)) {
                    foreach (int unit in ReplanWork(truck)) yield return unit;
                    continue;
                }
                if (!truck.AtEnd) continue;
                if (truck.Phase == FireTruckPhase.Returning) {
                    truck.Phase = FireTruckPhase.Parked;
                    truck.Water = Tuning[Tune.FireTruckWater];
                    // One call lasts until no reachable tile burns: a refilled truck sets out again.
                    var route = new WorkResult<(int Target, int[] Path)>();
                    foreach (int unit in FirePathWork(truck.Tile, -1, route)) yield return unit;
                    if (route.Value.Path != null) SetRoute(truck, FireTruckPhase.Driving, route.Value.Target, route.Value.Path);
                } else truck.Phase = FireTruckPhase.Fighting;
                Revision++;
            }
        }

        private double TruckSuppression(int tile)
        {
            double total = 0, reach = Tuning[Tune.FireTruckReach] + .5;
            foreach (var truck in trucks)
                if (truck.Phase == FireTruckPhase.Fighting && truck.Water > 0 && TileDistance(tile, truck.Tile) <= reach &&
                    world.Map.IsNetworkTile(truck.Tile) && ForestAccess.Condition(world.Map, truck.Tile) >= Tuning[Tune.MinimumServiceCondition])
                    total += Tuning[Tune.FireTruckSuppression];
            return total;
        }

        /// <summary>Distance in tiles between tile centres.</summary>
        internal double TileDistance(int a, int b)
        {
            var p = Habitat.GetForestTileGeometry(a); var q = Habitat.GetForestTileGeometry(b);
            return Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y)) / Math.Max(1e-3, p.Width);
        }

        // ---------------------------------------------------------------- insects
        // A host–natural-enemy model (Berryman 1996; Dwyer et al. 2004): the population grows logistically and is cut
        // by enemies that respond to it with a lag and persist between years. With the defaults it cycles every 8–11 years.
        // Spruce hosts the bark beetle, whose breeding is boosted by windthrown spruce; broadleaves host the gypsy moth.

        internal void SeedOutbreak(int tile, float density)
        {
            EnsureSize();
            if ((uint)tile < (uint)pests.Length) { pests[tile] = pests[tile] with { Density = density }; Revision++; }
        }

        internal static PestKind HostOf(ForestSpecies species) => species switch {
            ForestSpecies.Spruce => PestKind.BarkBeetle,
            ForestSpecies.Oak or ForestSpecies.SessileOak or ForestSpecies.TurkeyOak or ForestSpecies.Beech or ForestSpecies.Birch
                or ForestSpecies.Maple or ForestSpecies.Hazel => PestKind.GypsyMoth,
            _ => PestKind.None
        };

        internal PestKind PestAt(int tile) => Forest.TryGetStand(tile, out var stand) ? HostOf(stand.Species) : PestKind.None;

        private IEnumerable<int> InsectWork(Action<bool> changed)
        {
            int year = (int)Math.Floor(Forest.ForestYear + 1e-9);
            if (year == insectYear) yield break;
            bool first = insectYear == int.MinValue;
            insectYear = year;
            if (first) yield break;
            var previous = (PestCell[])pests.Clone();
            int[] next = neighbours;
            double weather = Gaussian(Hash(-2, (ulong)year, 6), Hash(-3, (ulong)year, 7)) * Tuning[Tune.MothWeatherVariance];
            double threshold = Tuning[Tune.DefoliationThreshold];
            for (int tile = 0; tile < previous.Length; tile++) {
                yield return 1;
                var kind = PestAt(tile);
                if (kind == PestKind.None || Forest.LivingTreesOn(tile) == 0) {
                    if (previous[tile].Density != (float)Endemic || previous[tile].Enemies != 0 || defoliation[tile] != 0) {
                        pests[tile] = new((float)Endemic, 0); defoliation[tile] = 0; Revision++;
                    }
                    continue;
                }
                bool beetle = kind == PestKind.BarkBeetle;
                double r = beetle ? Tuning[Tune.BeetleGrowthRate] : Tuning[Tune.MothGrowthRate];
                double c = beetle ? Tuning[Tune.BeetleEnemyResponse] : Tuning[Tune.MothEnemyResponse];
                if (beetle) r += Tuning[Tune.BeetleBreedingBoost] * FreshWindthrow(tile);
                // Site noise keeps neighbouring stands out of perfect lockstep; the year term synchronises regions (Moran effect).
                r *= .85 + .3 * Unit(Hash(tile, 0, 8));
                // Moths and beetles disperse only into stands of their own host.
                double inflow = 0; int count = Habitat.GetAdjacentTileIds(tile, next);
                for (int i = 0; i < count; i++) inflow += PestAt(next[i]) == kind ? previous[next[i]].Density : Endemic;
                double m = Tuning[Tune.MothDispersal];
                double x = previous[tile].Density * (1 - m) + (count == 0 ? 0 : m * inflow / count);
                double y = previous[tile].Enemies;
                var (grown, enemies) = PestStep(x, y, r, c, Tuning[Tune.MothEnemyPersistence], weather, Endemic);
                pests[tile] = new((float)grown, (float)enemies);
                float defol = (float)Math.Clamp((grown - .25 * threshold) / (.75 * threshold), 0, 1);
                if (defol != defoliation[tile]) { defoliation[tile] = defol; Revision++; }
                if (defol <= 0) continue;
                if (beetle) {
                    double kill = Tuning[Tune.BeetleKillRate] * defol;
                    int killed = Forest.KillTrees(tile, tree => tree.Species == ForestSpecies.Spruce && Unit(Hash(tile, tree.Id * 0x9E3779B97F4A7C15UL ^ (ulong)year, 9)) < kill, windthrown: false);
                    InsectKilledTrees += killed;
                } else Forest.Defoliate(tile, (float)(Tuning[Tune.DefoliationHealthLoss] * defol), (float)(Tuning[Tune.DefoliationStress] * defol));
                changed(true);
            }
        }

        /// <summary>One year of the host–enemy model: logistic growth cut by the enemies, which respond to last year's hosts.</summary>
        internal static (double Density, double Enemies) PestStep(double x, double y, double r, double c, double persistence, double weather, double endemic)
            => (Math.Min(5, x * Math.Exp(r * (1 - x) - y + weather) + endemic * .1), persistence * y + c * x);

        /// <summary>Share of the tile's spruce that the storm threw in the last two years: bark beetle breeding material.</summary>
        private double FreshWindthrow(int tile)
        {
            if (!Forest.IndividualTrees.TryGet(tile, out var patch) || patch.DeadTrees == null) return 0;
            double year = Forest.ForestYear; int fresh = 0;
            foreach (var dead in patch.DeadTrees) if (dead.Windthrown && !dead.SnowBroken && dead.Tree.Species == ForestSpecies.Spruce && year - dead.DeathYear < 2) fresh++;
            return fresh == 0 ? 0 : Math.Min(1, fresh / (double)Math.Max(1, fresh + patch.Count));
        }

        // ---------------------------------------------------------------- persistence

        internal DisasterCheckpoint Capture() => new(accumulated, step, insectYear, nextTruckId,
            fires.Select(f => new FireCheckpoint(f.Key, f.Value.Intensity, f.Value.Burned)).ToArray(),
            scorched.Select(s => new ScorchCheckpoint(s.Key, s.Value)).ToArray(),
            Enumerable.Range(0, pests.Length).Where(t => pests[t] != new PestCell((float)Endemic, 0) || defoliation[t] != 0)
                .Select(t => new PestCheckpoint(t, pests[t].Density, pests[t].Enemies, defoliation[t])).ToArray(),
            trucks.Select(t => new FireTruckCheckpoint(t.Id, t.Home, t.Tile, t.Target, t.PathIndex, t.Path.ToArray(), t.Progress, t.Water, t.Phase, t.Motion.Speed, t.Ride?.Capture())).ToArray(),
            WindthrownTrees, BurnedTiles, InsectKilledTrees, SnowBrokenTrees, forcedSnowLoad, BurnedVolume, BurnedValue);

        internal void Restore(DisasterCheckpoint state)
        {
            Clear();
            if (state == null) return;
            CheckpointGuard.Require(double.IsFinite(state.Accumulated) && state.Accumulated >= 0, "disaster clock");
            accumulated = state.Accumulated; step = state.Step; insectYear = state.InsectYear; nextTruckId = state.NextTruckId;
            EnsureSize();
            foreach (var f in state.Fires) {
                CheckpointGuard.Require((uint)f.Tile < (uint)TileCount && f.Intensity > 0 && f.Intensity <= 1 && f.Burned >= 0 && f.Burned < 1, "fire");
                fires[f.Tile] = new(f.Intensity, f.Burned);
            }
            foreach (var s in state.Scorched) { CheckpointGuard.Require((uint)s.Tile < (uint)TileCount && double.IsFinite(s.Year), "scorched ground"); scorched[s.Tile] = s.Year; }
            foreach (var p in state.Pests) {
                CheckpointGuard.Require((uint)p.Tile < (uint)TileCount && float.IsFinite(p.Density) && p.Density >= 0 && float.IsFinite(p.Enemies)
                    && p.Enemies >= 0 && p.Defoliation >= 0 && p.Defoliation <= 1, "insect population");
                pests[p.Tile] = new(p.Density, p.Enemies); defoliation[p.Tile] = p.Defoliation;
            }
            foreach (var t in state.Trucks) {
                CheckpointGuard.Require(t.Path != null && t.Path.All(world.Map.IsValidTileId) && t.PathIndex >= 0 && t.PathIndex <= Math.Max(0, t.Path.Length - 1) && Enum.IsDefined(t.Phase)
                    && (uint)t.Tile < (uint)TileCount && double.IsFinite(t.Water) && t.Water >= 0 && t.Progress is >= 0 and <= 1 && t.Speed is >= 0 and <= 10, "fire truck");
                trucks.Add(new FireTruck { Id = t.Id, Home = t.Home, Tile = t.Tile, Target = t.Target, Path = t.Path.ToArray(),
                    Motion = new() { Position = t.PathIndex + t.Progress, Previous = t.PathIndex + t.Progress, Speed = t.Speed },
                    Ride = ServiceCar.RestoreRide(t.Ride, VehicleGeometryProfiles.FireEngine), Water = t.Water, Phase = t.Phase });
            }
            WindthrownTrees = state.WindthrownTrees; BurnedTiles = state.BurnedTiles; InsectKilledTrees = state.InsectKilledTrees;
            CheckpointGuard.Require(double.IsFinite(state.ForcedSnowLoad) && state.ForcedSnowLoad >= 0, "snow load");
            SnowBrokenTrees = state.SnowBrokenTrees; forcedSnowLoad = state.ForcedSnowLoad;
            CheckpointGuard.Require(double.IsFinite(state.BurnedVolume) && state.BurnedVolume >= 0 && double.IsFinite(state.BurnedValue) && state.BurnedValue >= 0, "burned timber");
            BurnedVolume = state.BurnedVolume; BurnedValue = state.BurnedValue;
        }

        // ---------------------------------------------------------------- deterministic draws

        private uint Hash(int tile, ulong salt, uint stream)
        {
            uint value = unchecked((uint)Habitat.Seed * 0x27D4EB2Fu) ^ unchecked((uint)tile * 0x9E3779B9u) ^ stream * 0x165667B1u;
            value ^= unchecked((uint)salt * 0x85EBCA6Bu); value ^= unchecked((uint)(salt >> 32) * 0xC2B2AE35u);
            return Hash32.Mix(value);
        }
        private static double Unit(uint value) => (value >> 8) * (1.0 / 16777216.0);
        private static double Gaussian(uint a, uint b) => Math.Sqrt(-2 * Math.Log(Math.Max(1e-9, Unit(a)))) * Math.Cos(2 * Math.PI * Unit(b));
    }
}
