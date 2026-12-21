using ForesTycoon.Editor.Core;
using System.Linq;
using ForesTycoon.Rules;
using Xunit;

namespace ForesTycoon.Tests;

public sealed class RuleIndexTests
{
    private static EditorDocument Document(System.Action<RuleProject> setup)
    {
        var project = new RuleProject(); setup(project);
        var document = new EditorDocument(); document.Load(project); return document;
    }

    private static RuleProject Full(RuleProject p)
    {
        p.Rules.Add(new WorldRule { Id = "r1", Name = "Egy", Scope = "tile" });
        p.Behaviors.Graphs.Add(new BehaviorGraph { Id = "g1", Name = "Gráf", Hook = "site.response", Kind = "site" });
        p.Behaviors.Controllers.Add(new BehaviorController { Id = "c1", Name = "Vezérlés", Kind = "forwarder" });
        p.Dynamics.Stocks.Add(new DynamicsStock { Id = "s", Name = "Készlet" });
        p.Dynamics.Flows.Add(new DynamicsFlow { Id = "f", Name = "Áramlás", From = "s", To = "s" });
        return p;
    }

    [Fact]
    public void EveryKindGetsARow()
    {
        var items = RuleIndex.Build(Document(p => Full(p)), _ => 0).ToDictionary(i => i.Key);
        Assert.Equal(RuleKind.Change, items["rule:r1"].Kind);
        Assert.Equal(RuleKind.Calculate, items["behavior:g1"].Kind);
        Assert.Equal(RuleKind.Machine, items["controllerId:c1"].Kind);
        Assert.Equal(RuleKind.Stock, items["stock:s"].Kind);
        Assert.Equal(RuleKind.Stock, items["flow:f"].Kind);
    }

    [Fact]
    public void AnEmptyDocumentHasNoItems() =>
        Assert.DoesNotContain(RuleIndex.Build(Document(_ => { }), _ => 0), i => !i.Key.StartsWith("controller:"));

    [Fact]
    public void ARebuildDuringAGestureKeepsTheEarlierModifiedFlags()
    {
        var d = RuleDefaultsTests.Shipped();
        var before = RuleIndex.Build(d, _ => 0);
        var rule = d.Rules[0];
        d.RuleBook.Edit(rule, r => r.Description += " (húzás közben)");
        var created = d.RuleBook.CreateEmpty();
        var during = RuleIndex.Build(d, _ => 0, reuse: before);
        Assert.False(during.Single(i => i.Key == "rule:" + rule.Id).Modified);
        Assert.True(during.Single(i => i.Key == "rule:" + created.Id).Modified);
        Assert.True(RuleIndex.Build(d, _ => 0).Single(i => i.Key == "rule:" + rule.Id).Modified);
    }

    [Fact]
    public void ChangedOnlyKeepsModifiedItems()
    {
        var items = new[] { new RuleItem("rule:a", "A", RuleKind.Change, 0, true, true), new RuleItem("rule:b", "B", RuleKind.Change, 0, true) };
        Assert.Equal(new[] { "rule:a" }, RuleIndex.Filter(items, null, "", true).Select(i => i.Key));
    }

    [Fact]
    public void OnlyAResponseGetsASwitch()
    {
        var items = RuleIndex.Build(Document(p => {
            p.Behaviors.Graphs.Add(new BehaviorGraph { Id = "r", Hook = "site.response", Kind = "site" });
            p.Behaviors.Graphs.Add(new BehaviorGraph { Id = "p", Hook = "tree.process", Kind = "tree" });
        }), _ => 0);
        Assert.NotNull(items.Single(i => i.Key == "behavior:r").Enabled);
        Assert.Null(items.Single(i => i.Key == "behavior:p").Enabled);
    }

    [Fact]
    public void TheFallbackSkipsBuiltInsAndTrimsTheSearch()
    {
        Assert.Null(RuleIndex.Fallback(RuleIndex.Build(Document(_ => { }), _ => 0), null, ""));
        var items = RuleIndex.Build(Document(p => { p.Rules.Add(new WorldRule { Id = "a", Name = "Alfa" }); p.Rules.Add(new WorldRule { Id = "b", Name = "Béta" }); }), _ => 0);
        Assert.Equal("rule:b", RuleIndex.Fallback(items, null, "béta "));
    }

    [Fact]
    public void KeysOfDifferentKindsNeverCollide()
    {
        var items = RuleIndex.Build(Document(p => {
            p.Rules.Add(new WorldRule { Id = "x" });
            p.Behaviors.Graphs.Add(new BehaviorGraph { Id = "x", Hook = "site.response", Kind = "site" });
            p.Dynamics.Stocks.Add(new DynamicsStock { Id = "x" });
        }), _ => 0).Where(i => !i.Key.StartsWith("controller:")).ToList();
        Assert.Equal(3, items.Select(i => i.Key).Distinct().Count());
    }

    [Fact]
    public void AnAuthoredTopicWinsOverTheDerivedOne()
    {
        var document = Document(p => { Full(p); p.Authoring.Entries["r1"] = new RulePresentation { Topic = 4 }; p.Authoring.Entries["stock.s"] = new RulePresentation { Topic = 3 }; });
        var items = RuleIndex.Build(document, _ => 0).ToDictionary(i => i.Key);
        Assert.Equal(4, items["rule:r1"].Topic); Assert.Equal(3, items["stock:s"].Topic); Assert.Equal(5, items["flow:f"].Topic);
    }

    [Fact]
    public void ScopesFallIntoTopics()
    {
        Assert.Equal(0, RuleIndex.ScopeTopic("tree")); Assert.Equal(1, RuleIndex.ScopeTopic("tile"));
        Assert.Equal(3, RuleIndex.ScopeTopic("vehicle")); Assert.Equal(5, RuleIndex.ScopeTopic("zzz"));
    }

    [Fact]
    public void FilterKeepsOrderAndMatchesNameKeyAndKind()
    {
        var items = RuleIndex.Build(Document(p => Full(p)), _ => 0);
        Assert.Equal(items.Where(i => i.Kind == RuleKind.Stock).Select(i => i.Key), RuleIndex.Filter(items, RuleKind.Stock, "").Select(i => i.Key));
        Assert.Equal(items.Where(i => i.Kind == RuleKind.Calculate).Select(i => i.Key), RuleIndex.Filter(items, null, "SZÁMOL").Select(i => i.Key));
        Assert.Contains(RuleIndex.Filter(items, null, "r1"), i => i.Key == "rule:r1");
    }

    [Fact]
    public void AMissingMachineGetsABuiltInRow()
    {
        var items = RuleIndex.Build(Document(p => Full(p)), _ => 0);
        Assert.Contains(items, i => i.Key == "controller:truck" && i.Kind == RuleKind.Machine);
        Assert.DoesNotContain(items, i => i.Key == "controller:forwarder");
    }
}
