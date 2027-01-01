using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ForesTycoon;

/// <summary>Where the cards, the arrows and the details of the development tree stand in a window of a given size.</summary>
internal sealed class DevelopmentLayout
{
    internal const float Header = 40, Details = 128, Label = 118, Edge = 14, Gap = 36, RowGap = 12, Head = 11, Shaft = 18;
    internal readonly Dictionary<string, RectangleF> Cards = new(StringComparer.Ordinal);
    /// <summary>The corners of each arrow; its head ends at the last one, and the line stops at the base of the head.</summary>
    internal readonly List<(string To, PointF[] Line)> Arrows = new();
    internal RectangleF DetailArea { get; }

    internal DevelopmentLayout(float width, float height)
    {
        var column = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var branch in DevelopmentTree.Nodes.GroupBy(n => n.Branch)) { int i = 0; foreach (var node in branch) column[node.Id] = i++; }
        int columns = column.Values.Max() + 1, rows = Enum.GetValues<DevelopmentBranch>().Length;
        float cardWidth = MathF.Floor((width - 2 * Edge - Label - (columns - 1) * Gap) / columns);
        float cardHeight = MathF.Floor((height - Header - Details - rows * RowGap) / rows);
        foreach (var node in DevelopmentTree.Nodes)
            Cards[node.Id] = new(Edge + Label + column[node.Id] * (cardWidth + Gap), Header + (int)node.Branch * (cardHeight + RowGap), cardWidth, cardHeight);
        foreach (var node in DevelopmentTree.Nodes) {
            if (node.Parent == null) continue;
            RectangleF from = Cards[node.Parent], to = Cards[node.Id];
            float y = from.Y + from.Height / 2, end = to.X - 1;
            if (column[node.Id] == column[node.Parent] + 1) { Arrows.Add((node.Id, [new(from.Right, y), new(end, y)])); continue; }
            // Over the card between them: up in the first gap, along the row gap, and down again before the card.
            float low = from.Y + from.Height * .25f, high = from.Y - RowGap / 2, turn = end - Head - Shaft;
            Arrows.Add((node.Id, [new(from.Right, low), new(from.Right + Gap / 2, low), new(from.Right + Gap / 2, high), new(turn, high), new(turn, low), new(end, low)]));
        }
        DetailArea = new(0, height - Details, width, Details);
    }
}
