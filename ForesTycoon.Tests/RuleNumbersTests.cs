using System;
using System.Linq;
using ForesTycoon.Editor.Core;
using ForesTycoon.Rules;
using ForesTycoon;
using Xunit;

namespace ForesTycoon.Tests;

public class RuleNumbersTests
{
    private static string Key(WorldRule r) => "rule:" + r.Id;

    [Fact]
    public void ARuleListsItsTermAmountsWithTheirShippedDefaults()
    {
        var d = RuleDefaultsTests.Shipped();
        var rule = d.Rules.First(r => r.Effects.Any(e => e.Influence?.Terms.Any(t => t.AmountField.Length == 0) == true));
        var n = RuleNumbers.For(d, Key(rule), Array.Empty<string>()).First(x => x.Id.StartsWith("term:"));
        Assert.False(n.Changed);
        RuleNumbers.Set(d, Key(rule), n.Id, n.Value + 1);
        Assert.True(RuleNumbers.For(d, Key(rule), Array.Empty<string>()).Single(x => x.Id == n.Id).Changed);
        d.History.Undo();
        Assert.False(RuleNumbers.For(d, Key(rule), Array.Empty<string>()).Single(x => x.Id == n.Id).Changed);
    }

    [Fact]
    public void ATermKeepsItsOwnDefaultWhenAnEarlierOneIsDeleted()
    {
        var d = RuleDefaultsTests.Shipped();
        var rule = d.Rules.First(r => r.Effects.Any(e => e.Influence?.Terms.Count(t => t.AmountField.Length == 0) >= 2
            && e.Influence.Terms.Select(t => t.Amount).Distinct().Count() > 1 && e.Influence.Terms.Select(t => t.Name).Distinct().Count() == e.Influence.Terms.Count));
        int e = rule.Effects.FindIndex(x => x.Influence?.Terms.Count(t => t.AmountField.Length == 0) >= 2);
        var terms = rule.Effects[e].Influence!.Terms;
        int first = terms.FindIndex(t => t.AmountField.Length == 0);
        var kept = terms.Skip(first + 1).First(t => t.AmountField.Length == 0);
        double own = kept.Amount;
        terms.RemoveAt(first);
        var number = RuleNumbers.For(d, Key(rule), Array.Empty<string>()).Single(n => n.Name == kept.Name);
        Assert.Equal(own, number.Default);
    }

    [Fact]
    public void AnObjectsCopyDefaultsToTheTypeRuleAsItIsNow()
    {
        var d = RuleDefaultsTests.Shipped();
        var type = d.Behaviors.Draft.Graphs.First(g => g.ObjectId == null && RuleIndex.Listed(g)
            && ResponseRuleDescription.ConnectedNodes(g).Any(n => n.Operation == BehaviorOperation.Constant));
        var node = ResponseRuleDescription.ConnectedNodes(type).First(n => n.Operation == BehaviorOperation.Constant);
        node.Value += 7;
        var copy = d.Behaviors.Graphs.CopyForObject(type, 42);
        var number = RuleNumbers.For(d, "behavior:" + copy.Id, Array.Empty<string>()).Single(n => n.Id == "node:" + node.Id);
        Assert.Equal(node.Value, number.Default);
    }

    [Fact]
    public void AGraphListsItsConnectedConstants()
    {
        var d = RuleDefaultsTests.Shipped();
        var graph = d.Behaviors.Draft.Graphs.First(g => ResponseRuleDescription.ConnectedNodes(g).Any(n => n.Operation == BehaviorOperation.Constant));
        var n = RuleNumbers.For(d, "behavior:" + graph.Id, Array.Empty<string>()).First(x => x.Id.StartsWith("node:"));
        RuleNumbers.Set(d, "behavior:" + graph.Id, n.Id, n.Value + 2);
        Assert.Equal(n.Value + 2, d.Behaviors.Draft.Graphs.Single(g => g.Id == graph.Id).Nodes.Single(x => "node:" + x.Id == n.Id).Value);
    }

    [Fact]
    public void TheTableFieldKeepsAConstantAndRefusesAnOverflow()
    {
        var node = new RuleNumber("node:a", "Állandó érték", 1, 1, "", -1e12, 1e12);
        Assert.Equal(5, TuningInput.Accept(RuleNumbers.Spec(node), 5));
        Assert.Equal(-3, TuningInput.Accept(RuleNumbers.Spec(node), -3));
        var d = RuleDefaultsTests.Shipped();
        var rule = d.Rules.First(r => r.Effects.Any(e => e.Influence?.Terms.Any(t => t.AmountField.Length == 0) == true));
        var term = RuleNumbers.For(d, Key(rule), Array.Empty<string>()).First(x => x.Id.StartsWith("term:"));
        Assert.True(double.IsFinite(TuningInput.Accept(RuleNumbers.Spec(term), (double)float.PositiveInfinity)));
        var constant = RuleNumbers.For(d, "behavior:" + d.Behaviors.Draft.Graphs.First(g => ResponseRuleDescription.ConnectedNodes(g).Any(n => n.Operation == BehaviorOperation.Constant)).Id, Array.Empty<string>()).First(x => x.Id.StartsWith("node:"));
        Assert.Equal(constant.Value + 2, TuningInput.Accept(RuleNumbers.Spec(constant), constant.Value + 2));
    }

    [Fact]
    public void TuningNumbersComeFromTheCatalogRule()
    {
        var spec = GameTuning.Specs.First(s => !s.Presentation);
        var d = RuleDefaultsTests.Shipped(); var rule = d.Rules[0];
        var n = RuleNumbers.For(d, Key(rule), new[] { spec.Rule }).Single(x => x.Id == "tuning:" + spec.Id);
        Assert.Equal(spec.Default, n.Default); Assert.Equal(spec.Unit, n.Unit);
    }

    [Fact]
    public void ANewRulesNumbersHaveNoDefault()
    {
        var d = RuleDefaultsTests.Shipped(); var rule = d.RuleBook.CreateEmpty();
        var effect = rule.Effects.First(e => e.Influence != null);
        d.RuleBook.Influences.EditEffect(rule, effect, e => e.Influence.Terms.Add(new InfluenceTerm()));
        var n = RuleNumbers.For(d, Key(rule), Array.Empty<string>()).Single(x => x.Id.StartsWith("term:"));
        Assert.True(double.IsNaN(n.Default)); Assert.False(n.Changed);
    }
}
