using ClassLibraryAstar;
using Xunit;
using Cell = (int X, int Y);

namespace AStar.Tests;

// Dijkstra on a finite test map. A blocked start can be the source but never
// a destination. Diagonal legality is checked independently of the finder.
internal sealed class MovementOracle(Func<int, int, bool> passable, MovementRules rules)
{
    private bool Open(Cell p) =>
        p.X is >= 0 and < 2048 && p.Y is >= 0 and < 2048 &&
        (p != (0, 0) || rules.HasFlag(MovementRules.AllowOrigin)) && passable(p.X, p.Y);

    private int? Step(Cell from, Cell to)
    {
        int dx = Math.Abs(from.X - to.X), dy = Math.Abs(from.Y - to.Y);
        if (Math.Max(dx, dy) != 1 || !Open(to)) return null;
        if (dx + dy == 1) return 10;
        if (rules.HasFlag(MovementRules.NoCornerCutting) &&
            !(Open((from.X, to.Y)) && Open((to.X, from.Y)))) return null;
        return 14;
    }

    public int? Minimum(Cell start, Cell goal)
    {
        if (start == (0, 0) && !rules.HasFlag(MovementRules.AllowOrigin)) return null;
        if (!Open(goal) || (!Open(start) && rules.HasFlag(MovementRules.RequireOpenStart)))
            return null;

        var costs = new Dictionary<Cell, int> { [start] = 0 };
        var pending = new PriorityQueue<Cell, int>();
        pending.Enqueue(start, 0);
        while (pending.TryDequeue(out var cell, out int cost))
        {
            if (cost != costs[cell]) continue;
            if (cell == goal) return cost;
            for (int x = cell.X - 1; x <= cell.X + 1; x++)
            for (int y = cell.Y - 1; y <= cell.Y + 1; y++)
            {
                if (Step(cell, (x, y)) is not int step) continue;
                int candidate = cost + step;
                if (costs.TryGetValue((x, y), out int best) && best <= candidate) continue;
                costs[(x, y)] = candidate;
                pending.Enqueue((x, y), candidate);
            }
        }
        return null;
    }

    public void CheckRoute(Cell start, Cell goal, int? minimum, PathResult result)
    {
        Assert.Equal(minimum, result.Cost);
        if (minimum is null)
        {
            Assert.Equal(PathStatus.NoPath, result.Status);
            Assert.Null(result.Path);
            return;
        }

        Assert.Equal(PathStatus.Found, result.Status);
        Assert.NotNull(result.Path);
        if (start == goal)
        {
            Assert.Empty(result.Path);
            Assert.Equal(0, result.Cost);
            return;
        }

        Assert.NotEmpty(result.Path);
        Assert.Equal(new GridPoint(start.X, start.Y), result.Path[0]);
        Assert.Equal(new GridPoint(goal.X, goal.Y), result.Path[^1]);
        int sum = 0;
        for (int i = 1; i < result.Path.Length; i++)
        {
            var from = result.Path[i - 1];
            var to = result.Path[i];
            var step = Step((from.X, from.Y), (to.X, to.Y));
            Assert.NotNull(step);
            sum += step.Value;
        }
        Assert.Equal(minimum, sum);
    }
}
