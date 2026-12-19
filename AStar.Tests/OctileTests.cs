using ClassLibraryAstar;
using Xunit;
using static ClassLibraryAstar.AStarFinderOptimal;

namespace AStar.Tests;

public sealed class OctileTests
{
    [Theory]
    [InlineData(7, 9, 7, 9, 0)]
    [InlineData(1, 3, 10, 3, 90)]
    [InlineData(5, 9, 5, 2, 70)]
    [InlineData(1, 1, 101, 101, 1400)]
    [InlineData(9, 1, 2, 4, 82)]
    [InlineData(0, 2047, 2047, 0, 28658)]
    public void EstimateUsesMovementCosts(int x, int y, int a, int b, int expected)
    {
        Assert.Equal(expected, OctileCost(x, y, a, b));
        Assert.Equal(expected, OctileCost(a, b, x, y));
        Assert.Equal(expected, OctileCost(y, x, b, a));
    }

    [Fact]
    public void EstimateIsConsistentAcrossAllEightMoves()
    {
        for (int x = 1; x <= 33; x++)
        for (int y = 1; y <= 33; y++)
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
        {
            if (dx == 0 && dy == 0) continue;
            int step = dx == 0 || dy == 0 ? 10 : 14;
            Assert.True(OctileCost(x, y, 17, 17) <= step + OctileCost(x + dx, y + dy, 17, 17));
        }
    }

    [Fact]
    public void DefaultSearchMatchesDijkstraOnSeededMaps()
    {
        var random = new Random(42);
        var finder = new AStarFinderOptimal();
        int reachable = 0;
        for (int i = 0; i < 10_000; i++)
        {
            var map = Grid.NextRandom(random);
            int? expected = map.MinimumCost();
            var path = finder.FindPath(1, 1, 5, 5, map.Open, TestContext.Current.CancellationToken);
            int? actual = map.Validate(path?.Select(p => (p.Item1, p.Item2)).ToArray());
            Assert.True(expected == actual, $"index={i} map={map} expected={expected} actual={actual}");
            if (actual.HasValue) reachable++;
        }
        Assert.Equal(8327, reachable);
    }
}
