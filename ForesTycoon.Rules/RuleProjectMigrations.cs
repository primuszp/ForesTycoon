using System;
using System.Linq;

namespace ForesTycoon.Rules;

/// <summary>One-time conversion of the old wildlife query overrides into editable object state equations.</summary>
public static class RuleProjectMigrations
{
    public static void UpgradeProject(RuleProject project)
    {
        UpgradeObjectSimulation(project);
        UpgradePopulationPolicies(project);
        if (project.Version < 5) {
            foreach (var graph in RuleProject.CreateDefault().Behaviors.Graphs.Where(g => g.Hook is "trail.drivingCondition" or "wildlife.timeScale"))
                if (!project.Behaviors.Graphs.Any(g => g.Hook == graph.Hook && g.Kind == graph.Kind && !g.ObjectId.HasValue)) project.Behaviors.Graphs.Add(graph);
            project.Version = 5;
        }
        UpgradeGeometry(project);
        UpgradeModelBinding(project);
        if (project.Version >= 6) { UpgradePresentationAndForestry(project); return; }
        var defaults = RuleProject.CreateDefault();
        string[] keys = { "DirtBuild", "DirtWeather", "DirtRainWeather", "AsphaltBufferMetres", "MacadamBufferMetres", "DirtBufferMetres", "TrailBufferMetres" };
        foreach (string key in keys) {
            project.Tuning.TryAdd(key, defaults.Tuning[key]);
            foreach (var graph in defaults.Behaviors.Graphs.Where(g => g.Hook == "tuning." + key))
                if (!project.Behaviors.Graphs.Any(g => g.Hook == graph.Hook && g.Kind == graph.Kind && !g.ObjectId.HasValue)) project.Behaviors.Graphs.Add(graph);
        }
        foreach (string id in new[] { "road.weather", "traffic.wear" }) {
            var current = project.Rules.FirstOrDefault(r => r.Id == id);
            var target = current?.Effects.FirstOrDefault(e => e.Target == (id == "road.weather" ? "condition" : "road.condition"))?.Influence;
            if (target == null) continue;
            string surface = id == "road.weather" ? "surface" : "road.surface";
            if (target.Terms.Any(t => t.Conditions.Any(c => c.Field == surface && c.Value == 2))) continue;
            foreach (var term in defaults.Rules.Single(r => r.Id == id).Effects[0].Influence.Terms
                .Where(t => t.Conditions.Any(c => c.Field == surface && c.Value == 2))) target.Terms.Add(term);
        }
        project.Version = 6;
        UpgradeGeometry(project);
        UpgradeModelBinding(project);
        UpgradePresentationAndForestry(project);
    }
    private static void UpgradePresentationAndForestry(RuleProject project)
    {
        if (project.Version is 8 or 9) {
            project.Presentation ??= new();
            project.Version = 10;
        }
        if (project.Version == 10) {
            var defaults = RuleProject.CreateDefault();
            project.Tuning.TryAdd("SeasonalForestry", defaults.Tuning["SeasonalForestry"]);
            foreach (var graph in defaults.Behaviors.Graphs.Where(g => g.Hook.StartsWith("industry.", StringComparison.Ordinal) ||
                g.Hook.StartsWith("forest.camp", StringComparison.Ordinal) || g.Hook.StartsWith("forest.care", StringComparison.Ordinal) || g.Hook is "forest.plantSeason" or "forest.fellSeason" or "tuning.SeasonalForestry"))
                if (!project.Behaviors.Graphs.Any(g => g.Hook == graph.Hook && g.Kind == graph.Kind && !g.ObjectId.HasValue)) project.Behaviors.Graphs.Add(graph);
            project.Version = 11;
        }
        if (project.Version == 11) {
            foreach (var graph in RuleProject.CreateDefault().Behaviors.Graphs.Where(g => g.Hook is "forest.fenceUnitCost" or "forest.fenceProtection"))
                if (!project.Behaviors.Graphs.Any(g => g.Hook == graph.Hook && g.Kind == graph.Kind && !g.ObjectId.HasValue))
                    project.Behaviors.Graphs.Add(graph);
            project.Version = 12;
        }
        if (project.Version == 12) {
            foreach (var graph in RuleProject.CreateDefault().Behaviors.Graphs.Where(g => g.Hook is "forest.fenceWear" or "forest.fenceRepairCost"))
                if (!project.Behaviors.Graphs.Any(g => g.Hook == graph.Hook && g.Kind == graph.Kind && !g.ObjectId.HasValue))
                    project.Behaviors.Graphs.Add(graph);
            project.Version = 13;
        }
        if (project.Version == 13) {
            foreach (var graph in RuleProject.CreateDefault().Behaviors.Graphs.Where(g => g.Hook is "road.recentTraffic" or "road.maintain"))
                if (!project.Behaviors.Graphs.Any(g => g.Hook == graph.Hook && g.Kind == graph.Kind && !g.ObjectId.HasValue))
                    project.Behaviors.Graphs.Add(graph);
            project.Version = 14;
        }
        if (project.Version == 14) {
            foreach (var graph in RuleProject.CreateDefault().Behaviors.Graphs.Where(g => g.Hook is "forest.selectionAllow" or "forest.selectionLimit"))
                if (!project.Behaviors.Graphs.Any(g => g.Hook == graph.Hook && g.Kind == graph.Kind && !g.ObjectId.HasValue))
                    project.Behaviors.Graphs.Add(graph);
            project.Version = 15;
        }
        if (project.Version == 15) {
            foreach (var graph in RuleProject.CreateDefault().Behaviors.Graphs.Where(g => g.Hook is "fleet.processorPrice" or "fleet.forwarderPrice" or "fleet.truckPrice" or "forest.selectionInterval" or "industry.sawDiameter" or "industry.pulpDiameter" or "industry.buildPrice" or "industry.buildMaterials" or "industry.buildSeconds" or "industry.upkeepRate" or "industry.deteriorationRate" or "industry.renovationCost"))
                if (!project.Behaviors.Graphs.Any(g => g.Hook == graph.Hook && g.Kind == graph.Kind && !g.ObjectId.HasValue))
                    project.Behaviors.Graphs.Add(graph);
            project.Version = 16;
        }
        if (project.Version == 16) {
            foreach (var graph in RuleProject.CreateDefault().Behaviors.Graphs.Where(g => g.Hook is "field.uphillDelay" or "field.surfaceDelay" or "field.rainDelay" or "field.snowGripLoss"))
                if (!project.Behaviors.Graphs.Any(g => g.Hook == graph.Hook && g.Kind == graph.Kind && !g.ObjectId.HasValue))
                    project.Behaviors.Graphs.Add(graph);
            project.Version = 17;
        }
        if (project.Version == 17) {
            var defaults = RuleProject.CreateDefault();
            foreach (var (ruleId, target, name) in new[] {
                ("traffic.wear", "trail.wear", "A rakomány tovább mélyíti a nyomot"),
                ("trail.age", "wear", "Vályú regenerációja")
            }) {
                var term = project.Rules.FirstOrDefault(r => r.Id == ruleId)?.Effects.FirstOrDefault(e => e.Target == target)
                    ?.Influence?.Terms.FirstOrDefault(t => t.Name == name);
                if (term == null || term.Factors.Any(f => f.Source == "tile.wetness")) continue;
                var template = defaults.Rules.Single(r => r.Id == ruleId).Effects.Single(e => e.Target == target)
                    .Influence.Terms.Single(t => t.Name == name);
                term.Factors.Add(template.Factors.Single(f => f.Source == "tile.wetness"));
            }
            project.Version = 18;
        }
        if (project.Version == 18) {
            if (!project.Behaviors.Graphs.Any(g => g.Hook == "field.loadedRutDelay" && !g.ObjectId.HasValue))
                project.Behaviors.Graphs.Add(RuleProject.CreateDefault().Behaviors.Graphs.Single(g => g.Hook == "field.loadedRutDelay"));
            project.Version = 19;
        }
        if (project.Version == 19) {
            foreach (var graph in RuleProject.CreateDefault().Behaviors.Graphs.Where(g => g.Hook.StartsWith("herb.", StringComparison.Ordinal)))
                if (!project.Behaviors.Graphs.Any(g => g.Hook == graph.Hook && g.Kind == graph.Kind && !g.ObjectId.HasValue))
                    project.Behaviors.Graphs.Add(graph);
            project.Version = 20;
        }
        if (project.Version == 20) {
            var additions = RuleProject.CreateDefault().Behaviors.Graphs.Where(g => g.Hook.StartsWith("herb.yarrow.", StringComparison.Ordinal)
                || g.Hook.StartsWith("herb.timothy.", StringComparison.Ordinal) || g.Hook.StartsWith("shrub.hawthorn.", StringComparison.Ordinal));
            foreach (var graph in additions)
                if (!project.Behaviors.Graphs.Any(g => g.Hook == graph.Hook && g.Kind == graph.Kind && !g.ObjectId.HasValue))
                    project.Behaviors.Graphs.Add(graph);
            project.Version = 21;
        }
        if (project.Version == 21) {
            foreach (var graph in RuleProject.CreateDefault().Behaviors.Graphs.Where(g => g.Hook.StartsWith("fire.", StringComparison.Ordinal)))
                if (!project.Behaviors.Graphs.Any(g => g.Hook == graph.Hook && g.Kind == graph.Kind && !g.ObjectId.HasValue))
                    project.Behaviors.Graphs.Add(graph);
            project.Version = 22;
        }
        if (project.Version == 22) {
            var defaults = RuleProject.CreateDefault();
            foreach (string key in new[] { "ForestWorkReach", "MinimumServiceCondition" }) {
                project.Tuning.TryAdd(key, defaults.Tuning[key]);
                string hook = "tuning." + key;
                if (!project.Behaviors.Graphs.Any(g => g.Hook == hook && !g.ObjectId.HasValue))
                    project.Behaviors.Graphs.Add(defaults.Behaviors.Graphs.Single(g => g.Hook == hook));
            }
            project.Version = 23;
        }
    }
    private static void UpgradeGeometry(RuleProject project)
    {
        if (project.Version < 6 || project.Version >= 7) return;
        var defaults = RuleProject.CreateDefault();
        string[] keys = { "TruckWheelbase", "TruckTrack", "TruckWheelRadius", "TruckMaxSteer", "TruckSteerRate", "TruckRearAxles", "TruckAxleSpacing", "TruckTrailerLayout", "TruckHitchOffset", "TruckDrawbarLength", "TruckTrailerLength", "TruckTrailerAxles", "TruckTrailerAxleSpacing", "TruckTrailerMaxAngle", "ForwarderFrontLength", "ForwarderRearLength", "ForwarderTrack", "ForwarderWheelRadius", "ForwarderMaxSteer", "ForwarderSteerRate", "ForwarderFrontAxles", "ForwarderRearAxles", "ForwarderAxleSpacing", "ProcessorFrontLength", "ProcessorRearLength", "ProcessorTrack", "ProcessorWheelRadius", "ProcessorMaxSteer", "ProcessorSteerRate", "ProcessorFrontAxles", "ProcessorRearAxles", "ProcessorAxleSpacing", "ProcessorSteeringModel", "ProcessorWheelbase" };
        foreach (string key in keys) {
            project.Tuning.TryAdd(key, defaults.Tuning[key]);
            foreach (var graph in defaults.Behaviors.Graphs.Where(g => g.Hook == "tuning." + key))
                if (!project.Behaviors.Graphs.Any(g => g.Hook == graph.Hook && g.Kind == graph.Kind && !g.ObjectId.HasValue)) project.Behaviors.Graphs.Add(graph);
        }
        project.Version = 7;
    }
    private static void UpgradeModelBinding(RuleProject project)
    {
        if (project.Version != 7) return;
        var defaults = RuleProject.CreateDefault();
        string[] keys = { "TruckModelWheelbase", "TruckModelTrack", "TruckModelWheelRadius", "TruckModelHitch", "TruckModelTrailerLength", "ForwarderModelFrontLength", "ForwarderModelRearLength", "ForwarderModelTrack", "ForwarderModelWheelRadius", "ProcessorModelFrontLength", "ProcessorModelRearLength", "ProcessorModelTrack", "ProcessorModelWheelRadius" };
        foreach (string key in keys) {
            project.Tuning.TryAdd(key, defaults.Tuning[key]);
            foreach (var graph in defaults.Behaviors.Graphs.Where(g => g.Hook == "tuning." + key))
                if (!project.Behaviors.Graphs.Any(g => g.Hook == graph.Hook && g.Kind == graph.Kind && !g.ObjectId.HasValue)) project.Behaviors.Graphs.Add(graph);
        }
        project.Version = 8;
    }
    private static void UpgradePopulationPolicies(RuleProject project)
    {
        if (project.Version >= 4) return;
        var defaults = RuleProject.CreateDefault();
        foreach (var graph in defaults.Behaviors.Graphs.Where(g => g.Hook.StartsWith("control.") || g.Hook == "supply.active" ||
            g.Hook is "wildlife.walkable" or "wildlife.neighbour" or "wildlife.habitatRank" or "wildlife.habitatCapacity" or "mission.state"))
            if (!project.Behaviors.Graphs.Any(g => g.Hook == graph.Hook && g.Kind == graph.Kind && !g.ObjectId.HasValue)) project.Behaviors.Graphs.Add(graph);
        foreach (var rule in defaults.Rules.Where(r => r.Schedule == "population" || r.Id == "wildlife.initialize"))
            if (!project.Rules.Any(r => r.Id == rule.Id)) {
                if (rule.Id == "wildlife.initialize") project.Rules.Insert(0, rule);
                else project.Rules.Add(rule);
            }
        var body = project.Rules.FirstOrDefault(r => r.Id == "wildlife.body");
        if (body != null) foreach (var effect in defaults.Rules.Single(r => r.Id == "wildlife.body").Effects
            .Where(e => e.Target is "noiseTimeScale" or "noiseTileScale" or "rainScale"))
            if (!body.Effects.Any(e => e.Target == effect.Target)) body.Effects.Add(effect);
        project.Version = 4;
    }
    /// <summary>
    /// The retired separate road wear model ("road"). Its untouched form, traffic × surface × 1, is what the rule book's
    /// passage graph computes, so it is dropped; an edited one would change the game and is refused, never dropped silently.
    /// </summary>
    public static string RemoveRetiredRoadModel(string json)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(json) as System.Text.Json.Nodes.JsonObject;
        if (root == null || !root.TryGetPropertyValue("road", out var road)) return json;
        if (!IsNeutralRoadModel(road))
            throw new System.IO.InvalidDataException("A projekt megszűnt külön útkopási modellt tartalmaz (road), módosított értékekkel. A forgalmi kopást a közös szabálykönyv áthaladási gráfja szerkeszti; a módosítást ott kell újra megadni.");
        root.Remove("road");
        return root.ToJsonString();
    }
    private static bool IsNeutralRoadModel(System.Text.Json.Nodes.JsonNode road)
    {
        if (road?["nodes"] is not System.Text.Json.Nodes.JsonArray nodes || nodes.Count == 0) return false;
        foreach (var node in nodes) {
            string operation = node?["operation"]?.GetValue<string>();
            if (operation is "TrafficWear" or "SurfaceFactor" or "Multiply") continue;
            if (operation == "Constant" && node["value"]?.GetValue<double>() == 1) continue;
            return false;
        }
        return true;
    }
    public static readonly string[] RetiredWildlifeQueries = { "wildlife.forageRecovery", "wildlife.hungerRate", "wildlife.eatingRate", "wildlife.depletionRate", "wildlife.wanderRate", "wildlife.walkSpeed", "wildlife.wanderRelief" };
    public static void UpgradeObjectSimulation(RuleProject project)
    {
        if (project.Version >= 3) return;
        foreach (var graph in RuleProject.CreateDefault().Behaviors.Graphs.Where(g => g.Hook is "machine.workflow" or "truck.workflow"))
            if (!project.Behaviors.Graphs.Any(g => g.Hook == graph.Hook && g.Kind == graph.Kind && !g.ObjectId.HasValue)) project.Behaviors.Graphs.Add(graph);
        foreach (var rule in RuleProject.CreateDefault().Rules.Where(r => r.Schedule == "wildlife"))
            if (!project.Rules.Any(r => r.Id == rule.Id)) project.Rules.Add(rule);
        Move("wildlife.forageRecovery", "wildlife.forageRecovery", "depletion", -1);
        Move("wildlife.hungerRate", "wildlife.ageAndHunger", "hunger", 1);
        Move("wildlife.eatingRate", "wildlife.grazing", "hunger", -1);
        Move("wildlife.depletionRate", "wildlife.grazing", "tile.forageDepletion", 1);
        Move("wildlife.wanderRate", "wildlife.grazing", "wanderNeed", 1);
        Move("wildlife.walkSpeed", "wildlife.body", "movementSpeed", 0);
        Move("wildlife.wanderRelief", "wildlife.wanderRelief", "wanderNeed", -2);
        project.Behaviors.Graphs.RemoveAll(g => g.Kind == "gameplay" && RetiredWildlifeQueries.Contains(g.Hook));
        project.Version = 3;

        void Move(string query, string ruleId, string target, int scale)
        {
            var old = project.Behaviors.Graphs.SingleOrDefault(g => g.Kind == "gameplay" && g.Hook == query && !g.ObjectId.HasValue);
            if (old == null) return;
            var graph = new BehaviorModel { Graphs = new() { old } }.Clone().Graphs[0];
            if (graph.Disabled) {
                graph.Nodes = new() { new() { Id = "fixed", Name = graph.Name, Operation = BehaviorOperation.Constant, Value = graph.DisabledValue ?? 0 } };
                graph.Output = "fixed"; graph.Disabled = false; graph.DisabledValue = null;
            }
            foreach (var node in graph.Nodes.Where(n => n.Operation == BehaviorOperation.Input))
                node.Key = node.Key switch { "food.amount" => "food", "animal.hunger" => "hunger", "body.walkSpeed" => "bodyWalkingSpeed", _ => node.Key };
            string NewId(string id) { while (graph.Nodes.Any(n => n.Id == id)) id += "_"; return id; }
            if (scale != 0) {
                string clock = NewId("migration.clock");
                graph.Nodes.Add(new() { Id = clock, Name = scale == -2 ? "Megtett út" : "Lépés hossza", Operation = scale == -2 ? BehaviorOperation.Input : BehaviorOperation.Delta, Key = scale == -2 ? "distanceMoved" : "" });
                string product = NewId("migration.change");
                graph.Nodes.Add(new() { Id = product, Name = "Állapotváltozás", Operation = BehaviorOperation.Multiply, A = graph.Output, B = clock }); graph.Output = product;
                if (scale < 0) {
                    string negative = NewId("migration.decrease");
                    graph.Nodes.Add(new() { Id = negative, Name = "Csökkenés", Operation = BehaviorOperation.Negate, A = graph.Output }); graph.Output = negative;
                }
            }
            var effect = project.Rules.Single(r => r.Id == ruleId).Effects.Single(e => e.Target == target);
            effect.Formula = ""; effect.Influence = null; effect.Computation = graph;
        }
    }
}
