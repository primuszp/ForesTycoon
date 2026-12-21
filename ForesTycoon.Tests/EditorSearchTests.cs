using ForesTycoon.Editor.Core;
using Xunit;

namespace ForesTycoon.Tests;

public sealed class EditorSearchTests
{
    private static readonly SearchHit[] all = {
        new("Fák növekedése", "Szabály", "rule:a"), new("Útkopás mértéke", "Szám", "number:b"),
        new("Fa · egészség", "Mező", "field:tree.health"), new("Teherautó", "Objektum", "object:truck") };

    [Fact]
    public void AnEmptyQueryFindsNothing()
    {
        Assert.Empty(EditorSearch.Find("", all));
        Assert.Empty(EditorSearch.Find("   ", all));
    }

    [Fact]
    public void AccentsDoNotMatter() => Assert.Equal("rule:a", EditorSearch.Find("fak", all)[0].Target);

    [Fact]
    public void APrefixRanksFirst() => Assert.Equal("object:truck", EditorSearch.Find("teher", all)[0].Target);

    [Fact]
    public void AWordStartRanksBeforeAnInnerMatch() =>
        Assert.Equal(new[] { "field:tree.health", "rule:a" }, System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(EditorSearch.Find("egesz", new[] { all[0] with { Label = "Fák megegészsége" }, all[2] }), h => h.Target)));

    [Fact]
    public void AnExactNameRanksFirst() =>
        Assert.Equal("object:truck", EditorSearch.Find("teherauto", new[] { new SearchHit("Teherautó útvonalköltsége", "Szabály", "rule:x"), all[3] })[0].Target);

    [Fact]
    public void TheLimitHolds() => Assert.Single(EditorSearch.Find("a", all, limit: 1));
}
