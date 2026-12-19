using ClassLibraryAstar;
using Xunit;

namespace AStar.Tests;

public sealed class ContractTests
{
    private readonly AStarFinderReusable finder = new();

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(1, -1)]
    [InlineData(2048, 1)]
    [InlineData(1, 2048)]
    [InlineData(0, 0)]
    public void InvalidCoordinatesAreRejectedAtEitherEnd(int x, int y)
    {
        Assert.Null(finder.FindPath(x, y, 1, 1, Heuristic.None, (_, _) => true, TestContext.Current.CancellationToken));
        Assert.Null(finder.FindPath(1, 1, x, y, Heuristic.None, (_, _) => true, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(0, 1, 1, 0)]
    [InlineData(2047, 2047, 2046, 2047)]
    public void BoundaryCoordinatesRoundTrip(int x, int y, int a, int b)
    {
        var path = finder.FindPath(x, y, a, b, Heuristic.None, (i, j) =>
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
        Assert.Null(finder.FindPath(1, 1, 2, 1, Heuristic.None, (x, _) => x == 1, TestContext.Current.CancellationToken));
        Assert.Null(finder.FindPath(1, 1, 1, 1, Heuristic.None, (_, _) => false, TestContext.Current.CancellationToken));
        Assert.Empty(finder.FindPath(1, 1, 1, 1, Heuristic.None, (_, _) => true, TestContext.Current.CancellationToken)!);
        Assert.Equal(new[] { Tuple.Create(1, 1), Tuple.Create(2, 1) },
            finder.FindPath(1, 1, 2, 1, Heuristic.None, (x, _) => x == 2, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void CancellationAndCallbackFailureLeaveNoPendingNodes()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var search = new AStarFinderReusable((_, _) => source.Cancel());
        var map = new Grid("...", "...", "...");
        Assert.Null(search.FindPath(1, 1, 3, 3, Heuristic.None, map.Open, source.Token));
        Assert.True(source.IsCancellationRequested);
        Assert.Null(search.FindPath(1, 1, 3, 3, Heuristic.None, map.Open, source.Token));
        Assert.Equal(28, map.Validate(new BaselineAdapter(search).Search(map, Heuristic.None)));

        Assert.Throws<InvalidOperationException>(() =>
            search.FindPath(1, 1, 3, 3, Heuristic.None,
                (x, y) => (x, y) == (2, 2) ? throw new InvalidOperationException() : map.Open(x, y), TestContext.Current.CancellationToken));
        var isolated = new Grid(".#.");
        Assert.Null(new BaselineAdapter(search).Search(isolated, Heuristic.None));
        Assert.Equal(28, map.Validate(new BaselineAdapter(search).Search(map, Heuristic.None)));
    }

    [Fact]
    public void ReusingStampOneDoesNotHidePreviouslyVisitedCells()
    {
        var adapter = new BaselineAdapter(finder);
        var map = new Grid("...");
        Assert.Equal(20, map.Validate(adapter.Search(map, Heuristic.None)));
        // Keep the first map's cells untouched until the stamp wraps.
        for (int i = 0; i < 1022; i++)
            Assert.NotNull(finder.FindPath(10, 10, 11, 10, Heuristic.None, (_, _) => true, TestContext.Current.CancellationToken));
        Assert.Equal(20, map.Validate(adapter.Search(map, Heuristic.None)));
    }
}
