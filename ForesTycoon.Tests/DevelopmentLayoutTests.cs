using System.Drawing;

namespace ForesTycoon.Tests;

public sealed class DevelopmentLayoutTests
{
    [Theory]
    [InlineData(1240, 600)]
    [InlineData(1500, 760)]
    [InlineData(1700, 940)]
    public void CardsAndArrowsKeepClearOfEachOther(float width, float height)
    {
        var layout = new DevelopmentLayout(width, height);
        var cards = layout.Cards.ToArray();
        Assert.Equal(DevelopmentTree.Nodes.Count, cards.Length);
        Assert.All(cards, c => Assert.True(c.Value is { Width: >= 150, Height: >= 74 } && c.Value.Right <= width && c.Value.Bottom <= layout.DetailArea.Top));
        foreach (var a in cards) foreach (var b in cards) if (a.Key != b.Key) Assert.False(a.Value.IntersectsWith(b.Value), $"{a.Key} / {b.Key}");
        Assert.Equal(DevelopmentTree.Nodes.Count(n => n.Parent != null), layout.Arrows.Count);
        foreach (var (to, line) in layout.Arrows) {
            // The straight part before the head is long enough to read as an arrow.
            Assert.True(line[^1].X - line[^2].X - DevelopmentLayout.Head >= 16, to);
            for (int i = 1; i < line.Length; i++) {
                var leg = RectangleF.FromLTRB(Math.Min(line[i - 1].X, line[i].X) + 1, Math.Min(line[i - 1].Y, line[i].Y) - 1.5f, Math.Max(line[i - 1].X, line[i].X) - .5f, Math.Max(line[i - 1].Y, line[i].Y) + 1.5f);
                Assert.DoesNotContain(cards, c => c.Value.IntersectsWith(leg));
            }
        }
        foreach (var (toA, a) in layout.Arrows) foreach (var (toB, b) in layout.Arrows) if (toA != toB)
            for (int i = 1; i < a.Length; i++) for (int j = 1; j < b.Length; j++) Assert.False(Cross(a[i - 1], a[i], b[j - 1], b[j]), $"{toA} × {toB}");

        static bool Cross(PointF p, PointF q, PointF r, PointF s) =>
            Math.Min(p.X, q.X) <= Math.Max(r.X, s.X) && Math.Min(r.X, s.X) <= Math.Max(p.X, q.X) && Math.Min(p.Y, q.Y) <= Math.Max(r.Y, s.Y) && Math.Min(r.Y, s.Y) <= Math.Max(p.Y, q.Y);
    }

    [Fact]
    public void EveryElementVehicleAndPlantHasItsPictureOnTheSheet()
    {
        var pictures = DevelopmentTree.Nodes.Select(Portraits.Of).Concat(Enum.GetValues<FleetVehicleType>().Select(Portraits.Of))
            .Concat(Enum.GetValues<ForesTycoon.Rules.ForestIndustry>().Select(Portraits.Of)).Select(p => p.Item1).OfType<Portrait>().ToArray();
        Assert.All(pictures, p => Assert.True(Portraits.Region(p).Max is { X: <= 1, Y: <= 1 }, p.ToString()));
        Assert.Equal(DevelopmentTree.Nodes.Count - 3, DevelopmentTree.Nodes.Count(n => Portraits.Of(n).Item1 != null));   // three are drawn with icons
    }
}
