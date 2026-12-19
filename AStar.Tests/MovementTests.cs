using ClassLibraryAstar;
using Perpetuum.Services.PathFind;
using Xunit;
using Server = Perpetuum.PathFinders;
using Cell = (int X, int Y);

namespace AStar.Tests;

public sealed class MovementTests(ITestOutputHelper output)
{
    private static void CheckFailure(PathStatus expected, PathResult result)
    {
        Assert.Equal(expected, result.Status);
        Assert.Null(result.Path);
        Assert.Null(result.Cost);
    }

    [Fact]
    public void InvalidInputsNeverProbeTheMap()
    {
        var finder = new AStarFinderOptimal();
        var token = TestContext.Current.CancellationToken;
        static bool Unexpected(int x, int y) => throw new InvalidOperationException();
        foreach (var (x, y) in new[] { (-1, 0), (0, -1), (2048, 1), (1, 2048), (0, 0) })
        {
            CheckFailure(PathStatus.InvalidInput, finder.FindPathDetailed(x, y, 1, 1, Unexpected, cancellationToken: token));
            CheckFailure(PathStatus.InvalidInput, finder.FindPathDetailed(1, 1, x, y, Unexpected, cancellationToken: token));
        }
        CheckFailure(PathStatus.InvalidInput, finder.FindPathDetailed(1, 1, 2, 2, null, cancellationToken: token));
        CheckFailure(PathStatus.InvalidInput, finder.FindPathDetailed(1, 1, 2, 2, Unexpected,
            (MovementRules)8, cancellationToken: token));
        CheckFailure(PathStatus.InvalidInput, finder.FindPathDetailed(1, 1, 2, 2, Unexpected,
            estimate: (PathEstimate)99, cancellationToken: token));
    }

    [Fact]
    public void CancellationIsDistinctFromExhaustionAndDoesNotPoisonReuse()
    {
        var token = TestContext.Current.CancellationToken;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(token);
        var finder = new AStarFinderOptimal((_, _) => source.Cancel());
        var map = new Grid("...", "...", "...");
        CheckFailure(PathStatus.Cancelled, finder.FindPathDetailed(1, 1, 3, 3, map.Open, cancellationToken: source.Token));
        CheckFailure(PathStatus.Cancelled, finder.FindPathDetailed(1, 1, 1, 1,
            (_, _) => throw new InvalidOperationException(), cancellationToken: source.Token));
        CheckFailure(PathStatus.InvalidInput, finder.FindPathDetailed(0, 0, 1, 1, map.Open, cancellationToken: source.Token));
        Assert.Empty(finder.FindPath(1, 1, 1, 1, map.Open, source.Token)!);
        Assert.Equal(28, finder.FindPathDetailed(1, 1, 3, 3, map.Open, cancellationToken: token).Cost);

        using var lastProbe = CancellationTokenSource.CreateLinkedTokenSource(token);
        var cancelled = finder.FindPathDetailed(1, 1, 3, 3, (x, y) =>
        {
            if ((x, y) == (3, 3)) return true;
            lastProbe.Cancel();
            return false;
        }, cancellationToken: lastProbe.Token);
        CheckFailure(PathStatus.Cancelled, cancelled);
        CheckFailure(PathStatus.NoPath, finder.FindPathDetailed(1, 1, 3, 3,
            (x, y) => (x, y) == (3, 3), cancellationToken: token));
    }

    [Fact]
    public void StrictCornersRespectReservedOriginAndMapBounds()
    {
        var finder = new AStarFinderOptimal();
        var token = TestContext.Current.CancellationToken;
        static bool Open(int x, int y) => x <= 1 && y <= 1;
        Assert.Equal(20, finder.FindPathDetailed(0, 1, 1, 0, Open,
            MovementRules.NoCornerCutting, cancellationToken: token).Cost);
        Assert.Equal(14, finder.FindPathDetailed(0, 1, 1, 0, Open,
            MovementRules.AllowOrigin | MovementRules.NoCornerCutting, cancellationToken: token).Cost);
        var edge = finder.FindPathDetailed(2047, 2047, 2046, 2046, (x, y) =>
        {
            Assert.InRange(x, 0, 2047);
            Assert.InRange(y, 0, 2047);
            return true;
        }, MovementRules.NoCornerCutting, cancellationToken: token);
        Assert.Equal(14, edge.Cost);
    }

    [Fact]
    public void StrictModeCanBeCombinedWithTheServerOriginAndResetOnTheNextCall()
    {
        var finder = new AStarFinderOptimal();
        var token = TestContext.Current.CancellationToken;
        static bool Open(int x, int y) => x <= 2 && y <= 2 && (x, y) != (1, 0);
        var detour = finder.FindPathDetailed(0, 0, 2, 2, Open,
            MovementRules.AllowOrigin | MovementRules.NoCornerCutting, cancellationToken: token);
        Assert.Equal(34, detour.Cost);
        Assert.Equal(28, finder.FindPathDetailed(0, 0, 2, 2, Open,
            MovementRules.AllowOrigin, cancellationToken: token).Cost);
        CheckFailure(PathStatus.InvalidInput, finder.FindPathDetailed(0, 0, 2, 2, Open, cancellationToken: token));
        CheckFailure(PathStatus.NoPath, finder.FindPathDetailed(1, 0, 2, 2, Open,
            MovementRules.RequireOpenStart, cancellationToken: token));
        Assert.Equal(24, finder.FindPathDetailed(1, 0, 2, 2, Open, cancellationToken: token).Cost);
    }

    [Fact]
    public void AllThreeByThreeMapsMatchTheMovementOracle()
    {
        var original = new AStarFinderReusable();
        var server = new Server.AStarFinderReusable();
        var finder = new AStarFinderOptimal();
        var token = TestContext.Current.CancellationToken;
        (Cell Start, Cell Goal)[] pairs =
        [
            ((0, 0), (2, 2)), ((2, 2), (0, 0)), ((0, 0), (0, 0)),
            ((1, 1), (1, 1)), ((0, 1), (1, 0)), ((1, 1), (2, 2)), ((2, 0), (0, 2))
        ];
        var estimates = Enum.GetValues<PathEstimate>();
        int checks = 0;
        for (int mask = 0; mask < 512; mask++)
        {
            bool Open(int x, int y) => x is >= 0 and < 3 && y is >= 0 and < 3 &&
                (mask & (1 << (3 * y + x))) != 0;
            foreach (var (start, goal) in pairs)
            {
                var (x, y) = start;
                var (a, b) = goal;
                var oldPath = original.FindPath(x, y, a, b, Heuristic.None, Open, token);
                var request = new PathFindInfo(new(x, y), new(a, b), Server.Heuristic.None, Open, 0);
                var serverPath = server.FindPathHome(request, token);
                for (int flags = 0; flags < 8; flags++)
                {
                    var rules = (MovementRules)flags;
                    var oracle = new MovementOracle(Open, rules);
                    var minimum = oracle.Minimum(start, goal);
                    if (rules == MovementRules.Compatibility) Assert.Equal(oldPath != null, minimum.HasValue);
                    if (rules == MovementRules.AllowOrigin) Assert.Equal(serverPath != null, minimum.HasValue);
                    foreach (var estimate in estimates)
                    {
                        try
                        {
                            var result = finder.FindPathDetailed(x, y, a, b, Open, rules, estimate, token);
                            if (!rules.HasFlag(MovementRules.AllowOrigin) && (start == (0, 0) || goal == (0, 0)))
                                CheckFailure(PathStatus.InvalidInput, result);
                            else
                                oracle.CheckRoute(start, goal, minimum, result);
                            checks++;
                        }
                        catch
                        {
                            output.WriteLine($"mask={mask} start={start} goal={goal} rules={rules} estimate={estimate}");
                            throw;
                        }
                    }
                }
            }
        }
        Assert.Equal(86_016, checks);
    }
}
