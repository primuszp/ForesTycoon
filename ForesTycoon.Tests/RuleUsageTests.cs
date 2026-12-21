using System.Linq;
using ForesTycoon;
using ForesTycoon.Editor;
using ForesTycoon.Editor.Core;
using ForesTycoon.Rules;
using Xunit;

namespace ForesTycoon.Tests;

public sealed class RuleUsageTests
{
    private static RuleUsage Usage(EditorDocument? d = null) =>
        RuleUsage.Build(d ?? RuleDefaultsTests.Shipped(), CurrentGameRules.Build(), RuleWorkshopModel.CatalogRules);

    [Fact]
    public void ACatalogOnlyFieldListsTheEngineAsWriter()
    {
        var time = Usage().Field("calendar.time");
        Assert.NotNull(time);
        Assert.Contains(time.Writers, w => w.Kind == UserKind.Engine && w.Key == "catalog:time.world");
    }

    [Fact]
    public void ARuleThatComparesTheBiomeNumberIsItsReader()
    {
        var d = RuleDefaultsTests.Shipped();
        Assert.Empty(Usage(d).ReadersOf("tile.biome"));
        d.Rules.Add(new() { Id = "biom-proba", Name = "Biom", Scope = "tile", Condition = "biome = 2" });
        Assert.Contains(Usage(d).ReadersOf("tile.biome"), u => u.Key == "rule:biom-proba");
    }

    [Fact]
    public void RuleBookRulesReadSoilAndSpeciesDataThroughTheTileAndTheTree()
    {
        Assert.Contains(Usage().ReadersOf("tile.bearingCapacity"), u => u.Key == "rule:traffic.wear");
        Assert.Contains(Usage().ReadersOf("tree.maximumAge"), u => u.Key == "rule:forest.mortality");
    }

    [Fact]
    public void ReadersOfAPrefixListEachRuleOnce()
    {
        var usage = Usage();
        var readers = usage.ReadersOf("soil.");
        // Járhatósági átnedvesedés reads both water limits of the soil: one user all the same.
        Assert.Single(readers, u => u.Key == "behavior:default.environment.soil.wetness");
        Assert.Contains(readers, u => u.Key == "catalog:forest.site");
        Assert.Equal(readers.Count, readers.Select(u => u.Key).Distinct().Count());
        Assert.Empty(usage.ReadersOf("nincs."));
    }

    [Fact]
    public void RuleBookWritersAndReadersKeepTheirListKeys()
    {
        var d = RuleDefaultsTests.Shipped();
        var rule = d.Rules.First(r => r.Effects.Count > 0);
        Assert.Contains(Usage(d).Fields, f => f.Writers.Any(w => w.Key == "rule:" + rule.Id && w.Kind == UserKind.Rule));
    }

    [Fact]
    public void AGraphWritesWhatItsCatalogRuleWrites()
    {
        var d = RuleDefaultsTests.Shipped();
        var catalog = CurrentGameRules.Build();
        var graph = d.Behaviors.Draft.Graphs.First(g => RuleIndex.Listed(g)
            && RuleWorkshopModel.CatalogRules(g).Any(id => catalog.Rules.First(r => r.Id == id).Writes.Length > 0));
        string field = RuleWorkshopModel.CatalogRules(graph).Select(id => catalog.Rules.First(r => r.Id == id)).First(r => r.Writes.Length > 0).Writes[0];
        Assert.Contains(Usage(d).Field(field)!.Writers, w => w.Key == "behavior:" + graph.Id && w.Kind == UserKind.Graph);
    }

    [Fact]
    public void ADisabledWriterIsListedButNotShared()
    {
        var d = RuleDefaultsTests.Shipped();
        var rule = d.Rules.First(r => r.Effects.Count > 0 && r.Effects[0].Mode != "action");
        bool before = Usage(d).Fields.First(f => f.Writers.Any(w => w.Key == "rule:" + rule.Id)).Shared;
        var copy = d.RuleBook.CreateForTarget(rule.Scope, rule.Effects[0].Target, "add", "Másik író");
        var field = Usage(d).Fields.First(f => f.Writers.Any(w => w.Key == "rule:" + copy.Id));
        Assert.Contains(field.Writers, w => w.Key == "rule:" + rule.Id);
        Assert.Contains(field.Writers, w => w.Key == "rule:" + copy.Id && !w.Enabled);
        Assert.Equal(before, field.Shared);
    }

    [Fact]
    public void OnlyTheRuleBookMakesAFieldShared()
    {
        var usage = Usage();
        Assert.Equal(RuleDefaultsTests.Shipped().RuleBook.FieldUses().Count(u => u.Shared), usage.Fields.Count(f => f.Shared));
    }

    [Fact]
    public void ATuningNumberIsUsedByItsCatalogRuleAndItsGraphs()
    {
        var spec = GameTuning.Specs.First(s => !s.Presentation);
        Assert.Contains(Usage().NumberUsers(spec.Id), u => u.Key == "catalog:" + spec.Rule);
    }

    [Fact]
    public void AnObjectListsTheNumbersOfItsRules() =>
        Assert.Contains(Usage().ForObject("truck"), u => u.Kind == UserKind.Number && u.Key.StartsWith("number:"));

    [Fact]
    public void AGraphOnANumberOverridesItOnlyWhileEnabled()
    {
        var d = RuleDefaultsTests.Shipped();
        var spec = GameTuning.Specs.First(s => !s.Presentation);
        var graph = d.Behaviors.Draft.Graphs.Single(g => g.Hook == "tuning." + spec.Id);   // shipped as the game's own value
        Assert.Null(Usage(d).NumberOverride(spec.Id));
        graph.Nodes = new() { new() { Id = "c", Name = "Saját érték", Operation = BehaviorOperation.Constant, Value = spec.Min } };
        graph.Output = "c";
        Assert.Equal(UserKind.Graph, Usage(d).NumberOverride(spec.Id)!.Kind);
        graph.Disabled = true;
        Assert.Null(Usage(d).NumberOverride(spec.Id));
    }

    [Fact]
    public void AnOverridingGraphIsNotAlsoListedAsAReader()
    {
        var d = RuleDefaultsTests.Shipped();
        var spec = GameTuning.Specs.First(s => !s.Presentation);
        var graph = d.Behaviors.Draft.Graphs.Single(g => g.Hook == "tuning." + spec.Id);
        graph.Nodes = new() { new() { Id = "in", Name = "Saját", Operation = BehaviorOperation.NamedValue, Key = "tuning." + spec.Id },
            new() { Id = "c", Name = "Fél", Operation = BehaviorOperation.Constant, Value = .5 },
            new() { Id = "m", Name = "Szorzat", Operation = BehaviorOperation.Multiply, A = "in", B = "c" } };
        graph.Output = "m";
        var usage = Usage(d);
        Assert.NotNull(usage.NumberOverride(spec.Id));
        Assert.DoesNotContain(usage.NumberReaders(spec.Id), u => u.Key == "behavior:" + graph.Id);
    }

    [Fact]
    public void AnObjectsUsersAreWorkedOutOncePerDocumentVersion()
    {
        var usage = Usage();
        Assert.Same(usage.ForObject("truck"), usage.ForObject("truck"));
    }

    [Fact]
    public void ABuiltInWorkCycleActsOnItsMachine()
    {
        var d = RuleDefaultsTests.Shipped();
        foreach (string kind in RuleIndex.MissingMachines(d.Behaviors.Draft.Controllers))
            Assert.Contains(Usage(d).ForObject(kind), u => u.Key == "controller:" + kind && u.Kind == UserKind.Machine);
    }

    [Fact]
    public void AGraphStandingInForARuleIsItsStandIn()
    {
        var d = RuleDefaultsTests.Shipped();
        var graph = d.Behaviors.Draft.Graphs.First(g => RuleIndex.Listed(g) && RuleWorkshopModel.CatalogRules(g).Length > 0);
        string rule = RuleWorkshopModel.CatalogRules(graph)[0];
        Assert.Contains("behavior:" + graph.Id, Usage(d).StandIns(rule));
        Assert.Contains("catalog:" + rule, Usage(d).StandIns(rule));
    }

    [Fact]
    public void TheTruckIsNotWithoutRules() => Assert.True(Usage().ForObject("truck").Count >= 3);
}
