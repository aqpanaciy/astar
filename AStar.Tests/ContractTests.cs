using ClassLibraryAstar;
using Xunit;

namespace AStar.Tests;

public sealed class ContractTests : SearchContract
{
    protected override Search Create(Action<int, int>? onNewPoint = null) =>
        new AStarFinderReusable(onNewPoint).FindPath;
}

public sealed class OptimalContractTests : SearchContract
{
    protected override Search Create(Action<int, int>? onNewPoint = null) =>
        new AStarFinderOptimal(onNewPoint).FindPath;
}

public sealed class OctileContractTests : SearchContract
{
    protected override Search Create(Action<int, int>? onNewPoint = null)
    {
        var finder = new AStarFinderOptimal(onNewPoint);
        return (x, y, a, b, _, open, token) => finder.FindPath(x, y, a, b, open, token);
    }
}

public abstract class SearchContract
{
    protected delegate Tuple<int, int>[]? Search(int startX, int startY, int endX, int endY,
        Heuristic heuristic, AStarFinderReusable.PathFinderNodePassableHandler passable,
        CancellationToken cancellationToken);

    protected abstract Search Create(Action<int, int>? onNewPoint = null);

    private static int? Cost(Search search, Grid map) =>
        map.Validate(search(1, 1, map.End.X, map.End.Y, Heuristic.None, map.Open,
            TestContext.Current.CancellationToken)?.Select(p => (p.Item1, p.Item2)).ToArray());

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(1, -1)]
    [InlineData(2048, 1)]
    [InlineData(1, 2048)]
    [InlineData(0, 0)]
    public void InvalidCoordinatesAreRejectedAtEitherEnd(int x, int y)
    {
        var finder = Create();
        Assert.Null(finder(x, y, 1, 1, Heuristic.None, (_, _) => true, TestContext.Current.CancellationToken));
        Assert.Null(finder(1, 1, x, y, Heuristic.None, (_, _) => true, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(0, 1, 1, 0)]
    [InlineData(2047, 2047, 2046, 2047)]
    public void BoundaryCoordinatesRoundTrip(int x, int y, int a, int b)
    {
        var finder = Create();
        var path = finder(x, y, a, b, Heuristic.None, (i, j) =>
        {
            Assert.InRange(i, 0, 2047);
            Assert.InRange(j, 0, 2047);
            Assert.False(i == 0 && j == 0);
            return true;
        }, TestContext.Current.CancellationToken);
        Assert.Equal(new[] { Tuple.Create(x, y), Tuple.Create(a, b) }, path);
    }

    [Fact]
    public void OnlyTheDestinationMustBeOpen()
    {
        var finder = Create();
        Assert.Null(finder(1, 1, 2, 1, Heuristic.None, (x, _) => x == 1, TestContext.Current.CancellationToken));
        Assert.Null(finder(1, 1, 1, 1, Heuristic.None, (_, _) => false, TestContext.Current.CancellationToken));
        Assert.Empty(finder(1, 1, 1, 1, Heuristic.None, (_, _) => true, TestContext.Current.CancellationToken)!);
        Assert.Equal(new[] { Tuple.Create(1, 1), Tuple.Create(2, 1) },
            finder(1, 1, 2, 1, Heuristic.None, (x, _) => x == 2, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void CancellationAndCallbackFailureLeaveNoPendingNodes()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var search = Create((_, _) => source.Cancel());
        var map = new Grid("...", "...", "...");
        Assert.Null(search(1, 1, 3, 3, Heuristic.None, map.Open, source.Token));
        Assert.True(source.IsCancellationRequested);
        Assert.Null(search(1, 1, 3, 3, Heuristic.None, map.Open, source.Token));
        Assert.Equal(28, Cost(search, map));

        Assert.Throws<InvalidOperationException>(() =>
            search(1, 1, 3, 3, Heuristic.None,
                (x, y) => (x, y) == (2, 2) ? throw new InvalidOperationException() : map.Open(x, y), TestContext.Current.CancellationToken));
        var isolated = new Grid(".#.");
        Assert.Null(Cost(search, isolated));
        Assert.Equal(28, Cost(search, map));
    }

    [Fact]
    public void ReusingStampOneDoesNotHidePreviouslyVisitedCells()
    {
        var finder = Create();
        var map = new Grid("...");
        Assert.Equal(20, Cost(finder, map));
        // Keep the first map's cells untouched until the stamp wraps.
        for (int i = 0; i < 1022; i++)
            Assert.NotNull(finder(10, 10, 11, 10, Heuristic.None, (_, _) => true, TestContext.Current.CancellationToken));
        Assert.Equal(20, Cost(finder, map));
    }
}
