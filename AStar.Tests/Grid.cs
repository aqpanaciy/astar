using ClassLibraryAstar;
using Xunit;
using Cell = (int X, int Y);

namespace AStar.Tests;

// Small maps use 1-based coordinates to avoid the baseline's reserved origin.
internal sealed class Grid(params string[] rows)
{
    public Cell End => (rows[0].Length, rows.Length);
    public bool Open(int x, int y) =>
        y >= 1 && y <= rows.Length && x >= 1 && x <= rows[y - 1].Length && rows[y - 1][x - 1] == '.';

    public override string ToString() => string.Join("/", rows);

    public static Grid NextRandom(Random random)
    {
        var cells = new char[25];
        for (int j = 0; j < cells.Length; j++) cells[j] = random.Next(100) < 65 ? '.' : '#';
        cells[0] = cells[^1] = '.';
        return new Grid(Enumerable.Range(0, 5).Select(y => new string(cells, y * 5, 5)).ToArray());
    }

    public int? OptimalCost(AStarFinderOptimal finder, Heuristic heuristic)
    {
        var path = finder.FindPath(1, 1, End.X, End.Y, heuristic, Open, TestContext.Current.CancellationToken);
        return Validate(path?.Select(p => (p.Item1, p.Item2)).ToArray());
    }

    // Independent Dijkstra oracle. Scan all cells instead of sharing the production queue.
    public int? MinimumCost()
    {
        if (!Open(End.X, End.Y)) return null;
        var pending = new Dictionary<Cell, int>();
        for (int y = 1; y <= End.Y; y++)
        for (int x = 1; x <= End.X; x++)
            if (Open(x, y)) pending[(x, y)] = int.MaxValue;

        pending[(1, 1)] = 0;
        while (pending.Count > 0)
        {
            var (cell, cost) = pending.MinBy(pair => pair.Value);
            if (cost == int.MaxValue) break;
            if (cell == End) return cost;
            pending.Remove(cell);
            foreach (var next in pending.Keys)
            {
                int dx = Math.Abs(cell.X - next.X), dy = Math.Abs(cell.Y - next.Y);
                if (dx > 1 || dy > 1) continue;
                int candidate = cost + (dx + dy == 2 ? 14 : 10);
                if (candidate < pending[next]) pending[next] = candidate;
            }
        }
        return null;
    }

    public int? Validate(Cell[]? path)
    {
        if (path is null) return null;
        if (End == (1, 1))
        {
            Assert.Empty(path);
            return 0;
        }
        Assert.NotEmpty(path);
        Assert.Equal((1, 1), path[0]);
        Assert.Equal(End, path[^1]);
        int cost = 0;
        for (int i = 1; i < path.Length; i++)
        {
            var (x, y) = path[i];
            Assert.True(Open(x, y), $"Blocked cell ({x},{y}) in {this}");
            int dx = Math.Abs(path[i - 1].X - x), dy = Math.Abs(path[i - 1].Y - y);
            Assert.Equal(1, Math.Max(dx, dy));
            cost += dx == 0 || dy == 0 ? 10 : 14;
        }
        return cost;
    }
}

internal sealed class BaselineAdapter(AStarFinderReusable finder)
{
    public Cell[]? Search(Grid map, Heuristic heuristic) =>
        finder.FindPath(1, 1, map.End.X, map.End.Y, heuristic, map.Open, TestContext.Current.CancellationToken)
            ?.Select(p => (p.Item1, p.Item2)).ToArray();
}
