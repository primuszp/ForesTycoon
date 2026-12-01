using System;
using System.Collections.Generic;

namespace ForesTycoon.Map;

/// <summary>Settles a finite volume on the node grid. Two depressions exchange water
/// only when one reaches their common sill. The final leaf represents off-map drainage.</summary>
internal sealed class BasinStorage
{
    private readonly record struct Event(int A, int B);
    private struct Basin
    {
        public int Left, Right, LeftBank, RightBank;
        public int First, End; // Contiguous interval in the depth-first leaf order.
        public double Volume, Capacity;
    }

    private readonly int outside;
    private readonly Basin[] tree;
    private readonly int[] bed;
    private readonly PriorityQueue<Event, (float Level, int Sequence)> events = new();
    private int sequence;

    internal BasinStorage(int nodeCount)
    {
        outside = nodeCount;
        tree = new Basin[2 * nodeCount + 1];
        bed = new int[nodeCount];
    }

    internal void AddColumn(int id, int elevation, float depth)
    {
        bed[id] = elevation;
        tree[id].Volume = depth;
        // A bank can relay overflow at the freeboard-adjusted sill before its
        // own ground is submerged. Start counting its storage area at bed height.
        events.Enqueue(new(id, -1), (elevation, sequence++));
    }

    internal void AddPass(int a, int b, float sill) => events.Enqueue(new(a, b), (sill, sequence++));

    internal IEnumerable<int> SettleWork(float[] depths)
    {
        var parent = new int[tree.Length];
        var area = new int[tree.Length];
        var bedSum = new double[tree.Length];
        var drains = new bool[tree.Length];
        drains[outside] = true;
        for (int i = 0; i <= outside; i++) { parent[i] = i; yield return 1; }
        int last = outside;
        while (events.TryDequeue(out var edge, out var key))
        {
            yield return 1;
            int a = Root(edge.A);
            if (edge.B < 0)
            {
                area[a]++;
                bedSum[a] += bed[edge.A];
                continue;
            }
            int b = Root(edge.B);
            if (a == b) continue;
            int join = ++last;
            parent[a] = parent[b] = parent[join] = join;
            tree[a].Capacity = drains[a] ? double.PositiveInfinity : area[a] * (double)key.Level - bedSum[a];
            tree[b].Capacity = drains[b] ? double.PositiveInfinity : area[b] * (double)key.Level - bedSum[b];
            area[join] = area[a] + area[b];
            bedSum[join] = bedSum[a] + bedSum[b];
            drains[join] = drains[a] || drains[b];
            tree[join] = new() { Left = a, Right = b, LeftBank = edge.A, RightBank = edge.B };
        }

        int Root(int node)
        {
            while (parent[node] != node)
            {
                parent[node] = parent[parent[node]];
                node = parent[node];
            }
            return node;
        }

        var leaves = new int[outside + 1];
        var pending = new Stack<int>();
        pending.Push(last);
        int nextLeaf = 0;
        while (pending.TryPop(out int node))
        {
            yield return 1;
            if (node <= outside)
            {
                tree[node].First = nextLeaf;
                leaves[nextLeaf++] = node;
                tree[node].End = nextLeaf;
            }
            else
            {
                pending.Push(tree[node].Right);
                pending.Push(tree[node].Left);
            }
        }
        // Children were built before their parent. Store water locally first;
        // send only the excess across this specific pass into the opposite branch.
        for (int node = outside + 1; node <= last; node++)
        {
            yield return 1;
            var basin = tree[node];
            tree[node].First = tree[basin.Left].First;
            tree[node].End = tree[basin.Right].End;
            double left = tree[basin.Left].Volume, right = tree[basin.Right].Volume;
            tree[node].Volume = left + right;
            double overflowLeft = Math.Max(0, left - tree[basin.Left].Capacity);
            double overflowRight = Math.Max(0, right - tree[basin.Right].Capacity);
            tree[basin.Left].Volume -= overflowLeft;
            tree[basin.Right].Volume -= overflowRight;
            if (overflowLeft > 0)
                foreach (int unit in PourWork(basin.Right, basin.RightBank, overflowLeft)) yield return unit;
            if (overflowRight > 0)
                foreach (int unit in PourWork(basin.Left, basin.LeftBank, overflowRight)) yield return unit;
        }

        pending.Push(last);
        while (pending.TryPop(out int node))
        {
            yield return 1;
            if (node == outside) continue;
            var basin = tree[node];
            if (node < outside)
            {
                depths[node] = (float)basin.Volume;
                continue;
            }
            if (basin.Volume == 0)
            {
                for (int k = basin.First; k < basin.End; k++)
                {
                    yield return 1;
                    if (leaves[k] != outside) depths[leaves[k]] = 0;
                }
                continue;
            }
            if (basin.Volume < tree[basin.Left].Capacity + tree[basin.Right].Capacity)
            {
                pending.Push(basin.Right);
                pending.Push(basin.Left);
                continue;
            }
            // Both children reached the connecting sill. Find their single
            // horizontal stage from volume and the area's discrete bed elevations.
            var heights = new SortedDictionary<int, int>();
            for (int k = basin.First; k < basin.End; k++)
            {
                yield return 1;
                int z = bed[leaves[k]];
                heights[z] = heights.GetValueOrDefault(z) + 1;
            }
            int wetArea = 0;
            double filled = 0, floor = 0;
            foreach (var (z, width) in heights)
            {
                yield return 1;
                double next = filled + wetArea * (z - floor);
                if (wetArea > 0 && next >= basin.Volume) break;
                floor = z;
                filled = next;
                wetArea += width;
            }
            double level = floor + (basin.Volume - filled) / wetArea;
            for (int k = basin.First; k < basin.End; k++)
            {
                yield return 1;
                int id = leaves[k];
                float depth = (float)(level - bed[id]);
                depths[id] = Math.Max(0, depth);
            }
        }
    }

    // Fill the branch reached at the inlet first. A full branch can be marked
    // in one operation; its descendants will share its stage during publication.
    private IEnumerable<int> PourWork(int node, int inlet, double available)
    {
        while (available > 0)
        {
            yield return 1;
            var basin = tree[node];
            double amount = Math.Min(available, basin.Capacity - basin.Volume);
            tree[node].Volume += amount;
            if (node <= outside || amount <= 0 || tree[node].Volume >= basin.Capacity) yield break;
            int first = basin.Left, second = basin.Right, otherBank = basin.RightBank;
            if (tree[inlet].First >= tree[second].First)
            {
                (first, second) = (second, first);
                otherBank = basin.LeftBank;
            }
            double room = tree[first].Capacity - tree[first].Volume;
            if (amount <= room)
            {
                node = first;
                available = amount;
            }
            else
            {
                tree[first].Volume = tree[first].Capacity;
                node = second;
                inlet = otherBank;
                available = amount - room;
            }
        }
    }
}
