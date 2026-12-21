using System.Linq;
using ForesTycoon.Editor.Core;
using ForesTycoon.Rules;
using Xunit;

namespace ForesTycoon.Tests;

public class RuleDefaultsTests
{
    internal static EditorDocument Shipped() { var d = new EditorDocument(); d.Load(RuleProject.CreateDefault()); return d; }

    [Fact]
    public void AShippedRuleIsUnmodifiedUntilEdited()
    {
        var d = Shipped(); var rule = d.Rules[0];
        Assert.False(RuleDefaults.Modified(d, "rule:" + rule.Id));
        d.RuleBook.Edit(rule, r => r.Description += "x");
        Assert.True(RuleDefaults.Modified(d, "rule:" + rule.Id));
    }

    [Fact]
    public void ARuleMadeFromATemplateIsUnmodifiedUntilEdited()
    {
        var d = Shipped();
        var starter = RuleEngine.StarterRules().First();   // already in the book: the copy gets an id of its own
        var rule = d.RuleBook.AddStarter(starter);
        Assert.False(RuleDefaults.Modified(d, "rule:" + rule.Id));
        rule.Description += " (átírva)";
        Assert.True(RuleDefaults.Modified(d, "rule:" + rule.Id));
    }

    [Fact]
    public void MovingANodeDoesNotChangeTheRule()
    {
        var d = Shipped();
        var graph = d.Behaviors.Draft.Graphs.First(g => g.ObjectId == null && g.Nodes.Count > 0);
        graph.Nodes[0].X += 40; graph.Nodes[0].Y -= 25;
        Assert.False(RuleDefaults.Modified(d, "behavior:" + graph.Id));
    }

    [Fact]
    public void GroupAndSwitchAreNotModifications()
    {
        var d = Shipped(); var rule = d.Rules[0];
        d.RuleBook.MoveToGroup(rule, "Saját"); d.RuleBook.Edit(rule, r => r.Enabled = !r.Enabled);
        Assert.False(RuleDefaults.Modified(d, "rule:" + rule.Id));
    }

    [Fact]
    public void ANewItemIsModifiedAndHasNoDefault()
    {
        var d = Shipped(); var created = d.RuleBook.CreateEmpty();
        Assert.True(RuleDefaults.Modified(d, "rule:" + created.Id));
        Assert.False(RuleDefaults.CanRestore(d, "rule:" + created.Id));
    }

    [Fact]
    public void RestoringAnEditedRuleUndoesInOneStep()
    {
        var d = Shipped(); var rule = d.Rules[0]; string before = rule.Description;
        d.RuleBook.Edit(rule, r => r.Description = "x");
        Assert.True(RuleDefaults.CanRestore(d, "rule:" + rule.Id));
        RuleDefaults.Restore(d, "rule:" + rule.Id);
        Assert.Equal(before, d.Rules[0].Description);
        Assert.False(RuleDefaults.Modified(d, "rule:" + rule.Id));
        d.History.Undo(); Assert.Equal("x", d.Rules[0].Description);
    }

    [Fact]
    public void RestoringAnEditedGraphBringsBackTheShippedOne()
    {
        var d = Shipped(); var graph = d.Behaviors.Draft.Graphs.First(g => g.ObjectId == null && RuleIndex.Listed(g));
        d.Behaviors.Graphs.Edit(graph, g => g.Name += " (saját)");
        Assert.True(RuleDefaults.Modified(d, "behavior:" + graph.Id));
        RuleDefaults.Restore(d, "behavior:" + graph.Id);
        Assert.False(RuleDefaults.Modified(d, "behavior:" + graph.Id));
    }

    [Fact]
    public void AnObjectCopyIsModifiedAndItsDefaultIsTheTypeGraph()
    {
        var d = Shipped(); var type = d.Behaviors.Draft.Graphs.First(g => g.ObjectId == null && RuleIndex.Listed(g));
        var copy = d.Behaviors.Graphs.CopyForObject(type, 7);
        Assert.True(RuleDefaults.Modified(d, "behavior:" + copy.Id));
        Assert.Equal(type.Hook, RuleDefaults.ShippedGraph(copy)!.Hook);
    }
}
