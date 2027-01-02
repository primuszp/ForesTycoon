using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace ForesTycoon
{
    partial class SimulationWorld
    {
        internal WorldCheckpointData CaptureCheckpoint()
        {
            EnsureAvailable();
            if (BoundaryPending) throw new InvalidOperationException("A checkpoint requires a complete logical tick; queue it with AtTickBoundary.");
            CompleteForestDay();
            return new(2, worldTick, commandJournal.Count - commands.Count,
                commands.Count, map.Capture(), ecosystem.Capture(), wildlife.Capture(), Logistics.Capture(), vehicles.Capture(),
                timberCargo.Available, timberCargo.Delivered, effects.Capture(), lastForestryAction, lastForestryArea, Expenses,
                Tuning.ToValues(), roadWeatherSeconds, BehaviorDocument, BehaviorStates,
                dynamics.Document, dynamics.Capture(), ruleProjectName, ruleEngine.Capture(), ruleEngine.CaptureStep(), pendingForestRateRefresh,
                worldSpeciesDefinitions != null && SpeciesEdits(new WorldScenario { Species = worldSpeciesDefinitions.ToList() }).Count > 0
                    ? RuleProject.FromJson(new RuleProject { World = new WorldScenario { Species = worldSpeciesDefinitions.ToList() } }.ToJson()).World.Species.ToArray() : null,
                ruleProjectWorld?.CloneContent(),
                Presentation.Revision == PresentationProfile.Default.Revision ? null : Presentation.Capture(),
                roadMaintenance.Count == 0 ? null : new(roadMaintenance), disasters.Capture(),
                Calendar == ForestCalendar.Default ? null : Calendar, forestDebtSeconds,
                estateYear.PlantedTiles == 0 && estateYear.TendedTiles == 0 && estateYear.OpeningDeliveries == DeliveredTimber
                    && estateYear.OpeningIncome == Income && estateYear.OpeningBalance == Balance
                    ? null : estateYear,
                CareerCheckpoint.Of(Career));
        }

        private void RestoreCheckpoint(WorldCheckpointData s, System.Threading.CancellationToken cancellation)
        {
            SimulationWork.RequireSynchronousContext();
            using var context = ForestSpeciesBook.EnterContext(worldSpecies);
            foreach (int unit in RestoreCheckpointWork(s)) cancellation.ThrowIfCancellationRequested();
        }

        private IEnumerable<int> RestoreCheckpointWork(WorldCheckpointData s)
        {
            if (s.Scene != null) {
                ruleProjectWorld = s.Scene.CloneContent();
                ruleProjectWorld.Validate();
                foreach (var species in ruleProjectWorld.Species) _ = ShapeOverride(species);
                worldSpeciesDefinitions = ruleProjectWorld.Species.ToArray();
                worldSpecies = ForestSpeciesBook.Apply(SpeciesEdits(ruleProjectWorld));
                Environment.Springs = ruleProjectWorld.Springs;
            }
            else if (s.Species != null) {
                var scene = DefaultScenario(); scene.Species = s.Species.ToList(); scene.Validate();
                foreach (var species in scene.Species) _ = ShapeOverride(species);
                worldSpeciesDefinitions = scene.Species.ToArray();
                worldSpecies = ForestSpeciesBook.Apply(SpeciesEdits(scene));
            }
            Presentation = new PresentationProfile(s.Presentation ?? new());
            var programs = Task.Run(() => PrepareCheckpointPrograms(s));
            CheckpointGuard.Require(Enum.IsDefined(s.LastAction) && s.LastArea.TileCount >= 0 && s.LastArea.Applied >= 0 &&
                s.LastArea.Applied <= s.LastArea.TileCount, "forestry UI state");
            CheckpointGuard.NonNegative(s.LastArea.TimberVolume, "forestry volume");
            foreach (int unit in map.RestoreWork(s.Terrain)) yield return unit;
            roadMaintenance = new();
            if (s.RoadMaintenance != null) foreach (var (tile, state) in s.RoadMaintenance) {
                CheckpointGuard.Require(map.IsRoadTile(tile) && state != null, "managed road");
                CheckpointGuard.NonNegative(state.Traffic, "road traffic");
                CheckpointGuard.NonNegative(state.Year, "road traffic timestamp");
                roadMaintenance.Add(tile, state);
                yield return 1;
            }
            foreach (int unit in ecosystem.RestoreWork(s.Ecology)) yield return unit;
            foreach (int unit in Logistics.RestoreWork(s.Logistics)) yield return unit; timberCargo.Restore(s.AvailableTimber, s.DeliveredTimber);
            CheckpointGuard.Require(roadMaintenance.Values.All(r => (uint)r.Estate < (uint)Logistics.Estates.Count), "road upkeep");
            foreach (int unit in vehicles.RestoreWork(s.Vehicles, map.Tiles.Count)) yield return unit;
            foreach (int unit in Logistics.BindVehiclesWork(vehicles)) yield return unit;
            foreach (int unit in wildlife.RestoreWork(s.Wildlife, map.Tiles.Count)) yield return unit; effects.Restore(s.Effects);
            Calendar = (s.Calendar ?? ForestCalendar.Default).ClampSpeed().Validate(map.Tiles.Count);
            disasters.Restore(s.Disasters);
            foreach (var v in vehicles.Vehicles)
            {
                if (v.RoadRoute != null)
                    foreach (int unit in v.RoadRoute.RefreshLanesWork(map, v.Route)) yield return unit;
                yield return 1; if (v.LocalCargo) CheckpointGuard.Require(Logistics.Mills.Exists(m => m.TileId == v.SawmillTileId)
                || Logistics.StackAt(v.SawmillTileId) != null, "truck destination");
            }
            CheckpointGuard.NonNegative(s.Expenses, "expenses");
            CheckpointGuard.Require(double.IsFinite(s.RoadWeatherSeconds) && s.RoadWeatherSeconds >= 0 &&
                s.RoadWeatherSeconds < Math.Max(.5, DaySeconds) + 1e-9, "road weather remainder");
            roadWeatherSeconds = s.RoadWeatherSeconds;
            CheckpointGuard.Require(double.IsFinite(s.ForestDebtSeconds) && s.ForestDebtSeconds >= 0, "forest day debt");
            forestWork?.Dispose(); forestWork = null; forestDebtSeconds = s.ForestDebtSeconds;
            pendingForestRateRefresh = s.PendingForestRateRefresh;
            worldTick = s.Tick; lastForestryAction = s.LastAction; lastForestryArea = s.LastArea; Expenses = s.Expenses;
            while (SimulationWork.TaskPending(programs)) yield return SimulationWork.Wait();
            var compiled = programs.GetAwaiter().GetResult();
            dynamics = compiled.Dynamics; ruleEngine = compiled.Engine; behaviorPolicy = compiled.Policy;
            RestoreCareer(s.Career);
            for (int i = 0; i < (s.Logistics.Estates?.Length ?? 0); i++) {
                Logistics.Act(i + 1); RestoreCareer(s.Logistics.Estates[i].Career);
                if (s.Logistics.Estates[i].Forester is { } learnt) (Logistics.Acting.Forester = new(this, i + 1)).Restore(learnt);
            }
            Logistics.Act(0);
            RestoreEstateYear(s.EstateYear); // Reads the balance, so it follows the money and the balance rule.
            foreach (int unit in ruleEngine.MigrateCustomValuesWork(this)) yield return unit;
            ruleProjectName = s.RuleProjectName ?? "ForesTycoon szabályrendszer";
            foreach (int unit in ruleEngine.RestoreStepWork(this, s.RuleStep)) yield return unit;
            foreach (var state in BehaviorStates)
            {
                yield return 1; CheckpointGuard.Require(state.Kind == "truck" ? Logistics.Trucks.Exists(t => (ulong)t.Id == state.ObjectId)
                : Logistics.Machines.Exists(m => (ulong)m.Id == state.ObjectId &&
                (m.Kind == ForestMachineKind.Harvester ? "processor" : "forwarder") == state.Kind), "controller target");
            }
            BindBehaviors();
            ApplyTuning(GameTuning.FromOverrides(s.Tuning));
            if (s.Vehicles.Physics != null) { Tuning.RestoreTruck(s.Vehicles.Physics.Restore()); vehicles.Spec = Tuning.Truck; }
            foreach (int unit in PublishPresentationWork()) yield return unit;
        }

        /// <summary>The rule book and behaviors a checkpoint carries.</summary>
        internal static RuleProject CheckpointProject(WorldCheckpointData s) => new RuleProject {
            Presentation = (s.Presentation ?? new()).Clone(),
            Rules = RuleEngine.Clone(s.RuleBook?.Rules ?? RuleEngine.StarterRules()),
            Behaviors = (s.Behaviors ?? WorldBehaviorPolicy.DefaultDocument()).Clone() };

        private (DynamicsRuntime Dynamics, RuleEngine Engine, WorldBehaviorPolicy Policy) PrepareCheckpointPrograms(WorldCheckpointData s)
        {
            var runtime = new DynamicsRuntime(s.Dynamics ?? new DynamicsModel(), RuleWorldFields, ruleValues.ReadWorld);
            if (s.DynamicsValues != null) runtime.Restore(s.DynamicsValues);
            var migration = CheckpointProject(s);
            var rules = migration.Rules;
            var removed = s.RuleBook?.RemovedStarters ?? new();
            var engine = new RuleEngine(rules, s.RuleBook?.Fields ?? new(), runtime.Document.Stocks.Select(x => x.Id), ruleValues.ReadRule) { RemovedStarters = removed };
            engine.Restore(s.RuleBook?.Values); engine.RestoreKeyed(s.RuleBook?.KeyedValues); engine.RestoreFlows(s.RuleBook?.FlowTotals);
            var policy = new WorldBehaviorPolicy(migration.Behaviors, DynamicsRuntime.Keys(runtime.Document, RuleWorldFields), ruleValues.ReadRule);
            policy.Controllers.Restore(s.BehaviorStates ?? Array.Empty<BehaviorControllerSnapshot>());
            return (runtime, engine, policy);
        }

        private void ReplayTail(WorldSaveData save, System.Threading.CancellationToken cancellation)
        {
            var s = save.Checkpoint;
            // Older checkpoints omitted scene content. Recover the last applied scene from the journal,
            // without executing its terrain edits, resetting tuning, or replaying historical simulation.
            if (s.Scene == null) {
                for (int i = s.CommandCursor - 1; i >= 0; i--) {
                    if (save.Commands[i].Kind != WorldCommandKind.SetRuleProject) continue;
                    var scene = RuleProject.FromJson(save.Commands[i].RuleJson).World;
                    if (scene == null) continue;
                    ruleProjectWorld = scene.CloneContent(); ruleProjectWorld.Validate();
                    foreach (var species in ruleProjectWorld.Species) _ = ShapeOverride(species);
                    Environment.Springs = ruleProjectWorld.Springs;
                    break;
                }
            }
            int index = s.CommandCursor;
            for (int i = 0; i < s.PendingCommands; i++) commands.Enqueue(WorldCommandFactory.Create(save.Commands[index++]));
            // A checkpoint at the target tick restores pending input without applying it early.
            if (s.Tick == save.Tick)
            {
                CheckpointGuard.Require(index == save.Commands.Count, "commands after terminal checkpoint");
                return;
            }
            double dt = 1.0 / save.TickRate;
            for (ulong tick = s.Tick; ; tick++)
            {
                cancellation.ThrowIfCancellationRequested();
                while (index < save.Commands.Count && save.Commands[index].Tick == tick)
                    commands.Enqueue(WorldCommandFactory.Create(save.Commands[index++]));
                CheckpointGuard.Require(index == save.Commands.Count || save.Commands[index].Tick > tick, "command predates checkpoint");
                ExecutePendingCommands();
                if (tick == save.Tick) break;
                Update(dt);
            }
        }
    }
}
