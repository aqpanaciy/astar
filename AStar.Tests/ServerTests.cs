using ClassLibraryAstar;
using Perpetuum.Services.PathFind;
using System.Drawing;
using Xunit;
using ServerFinder = Perpetuum.PathFinders.AStarFinderReusable;
using ServerHeuristic = Perpetuum.PathFinders.Heuristic;

namespace AStar.Tests;

// Keep request construction and result conversion out of the server snapshot.
internal sealed class ServerAdapter
{
    private readonly ServerFinder _finder = new();

    public (int X, int Y)[]? Search(Grid map, Heuristic heuristic, Func<int, int, bool>? passable = null)
    {
        var estimate = heuristic switch
        {
            _ when heuristic == Heuristic.None => ServerHeuristic.None,
            _ when heuristic == Heuristic.Chebyshev => ServerHeuristic.Chebyshev,
            _ when heuristic == Heuristic.Manhattan => ServerHeuristic.Manhattan,
            _ when heuristic == Heuristic.Euclidean => ServerHeuristic.Euclidean,
            _ => throw new ArgumentException("Unknown heuristic.", nameof(heuristic))
        };
        var request = new PathFindInfo(new(1, 1), new(map.End.X, map.End.Y), estimate, passable ?? map.Open, 0);
        return _finder.FindPathHome(request, TestContext.Current.CancellationToken)
            ?.Select(p => (p.X, p.Y)).ToArray();
    }
}

public sealed class ServerTests
{
    [Fact]
    public void ServerAllowsTheOriginAsAnEndpointAndProbesItAsANeighbor()
    {
        var finder = new ServerFinder();
        var origin = new Point(0, 0);
        var next = new Point(1, 0);
        var end = new Point(0, 1);
        var token = TestContext.Current.CancellationToken;
        var request = new PathFindInfo(origin, next, ServerHeuristic.None, (_, _) => true, 0);
        Assert.Equal(new[] { origin, next }, finder.FindPathHome(request, token));
        Assert.Equal(new[] { next, origin }, finder.FindPathHome(
            new PathFindInfo(next, origin, ServerHeuristic.None, (_, _) => true, 0), token));

        bool visited = false;
        finder.FindPathHome(new PathFindInfo(next, end, ServerHeuristic.None, (x, y) =>
        {
            visited |= x == 0 && y == 0;
            return true;
        }, 0), token);
        Assert.True(visited);
        Assert.Null(new AStarFinderReusable().FindPath(0, 0, 1, 0, Heuristic.None, (_, _) => true, token));
        Assert.Null(new AStarFinderOptimal().FindPath(0, 0, 1, 0, Heuristic.None, (_, _) => true, token));
    }

    [Fact]
    public void WorkerCanReuseServerFinderAfterCancellationAndCallbackFailure()
    {
        var finder = new ServerFinder();
        var token = TestContext.Current.CancellationToken;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(token);
        var start = new Point(1, 1);
        var end = new Point(3, 3);
        var request = new PathFindInfo(start, end, ServerHeuristic.None, (x, y) =>
        {
            if (x == 2 && y == 2) source.Cancel();
            return true;
        }, 0);
        Assert.Null(finder.FindPathHome(request, source.Token));
        Assert.True(source.IsCancellationRequested);
        var failing = new PathFindInfo(start, end, ServerHeuristic.None,
            (x, y) => (x, y) == (2, 2) ? throw new InvalidOperationException() : true, 0);
        Assert.Throws<InvalidOperationException>(() => finder.FindPathHome(failing, token));
        var isolated = new PathFindInfo(start, end, ServerHeuristic.None,
            (x, y) => x == 3 && y == 3, 0);
        Assert.Null(finder.FindPathHome(isolated, token));
        Assert.Equal(new[] { start, new Point(2, 2), end }, finder.FindPathHome(request, token));
    }
}
