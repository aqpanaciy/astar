using ClassLibraryAstar;
using Xunit;

namespace AStar.Tests;

public sealed class OptimalTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("..#../...../.##../.#.##/.....", false, 76, 74)]
    [InlineData(".##../..##./.###./....#/.....", true, 76, 68)]
    public void CheaperArrivalReplacesTheParent(string rows, bool informed, int original, int optimum)
    {
        var grid = new Grid(rows.Split('/'));
        var heuristic = informed ? Heuristic.Chebyshev : Heuristic.None;
        Assert.Equal(optimum, grid.MinimumCost());
        Assert.Equal(original, grid.Validate(new BaselineAdapter(new()).Search(grid, heuristic)));
        Assert.Equal(optimum, grid.OptimalCost(new(), heuristic));
    }

    [Fact]
    public void SupersededEntriesDoNotExpandOrNotifyAgain()
    {
        // An isolated goal forces the queue to drain after improvements on this map.
        var grid = new Grid(".##..", "..##.", ".###.", "....#", ".....");
        var discovered = new HashSet<(int, int)> { (11, 11) };
        var finder = new AStarFinderOptimal((x, y) => Assert.True(discovered.Add((x, y))));
        int probes = 0;
        var path = finder.FindPath(11, 11, 17, 17, Heuristic.Chebyshev, (x, y) =>
        {
            probes++;
            return (x, y) == (17, 17) || grid.Open(x - 10, y - 10);
        }, TestContext.Current.CancellationToken);

        Assert.Null(path);
        Assert.Contains((15, 15), discovered);
        // All reachable cells are interior. One goal check precedes eight probes per expansion.
        Assert.Equal(1 + 8 * discovered.Count, probes);
    }

    [Fact]
    public void NewSearchIgnoresOldScoresEvenWhenTheRouteGetsLonger()
    {
        var finder = new AStarFinderOptimal();
        var open = new Grid("...", "...", "...");
        var detour = new Grid("...", "##.", "...");
        Assert.Equal(28, open.OptimalCost(finder, Heuristic.Chebyshev));
        Assert.Equal(34, detour.OptimalCost(finder, Heuristic.Chebyshev));
        Assert.Equal(28, open.OptimalCost(finder, Heuristic.None));
    }

    [Fact]
    public void RejectsUnverifiedHeuristics()
    {
        var finder = new AStarFinderOptimal();
        foreach (var estimate in new[] { Heuristic.Manhattan, Heuristic.Euclidean, new Heuristic((x, y) => x + y) })
            Assert.Throws<ArgumentException>(() => finder.FindPath(1, 1, 2, 2, estimate,
                (_, _) => true, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ReportConstructorAllocations()
    {
        static long Measure(Func<object> create)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var instance = create();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            GC.KeepAlive(instance);
            return bytes;
        }

        // Exclude one-time type initialization and any later queue growth.
        _ = new Perpetuum.PathFinders.AStarFinderReusable();
        _ = new AStarFinderReusable();
        _ = new AStarFinderOptimal();
        var server = Measure(() => new Perpetuum.PathFinders.AStarFinderReusable());
        var original = Measure(() => new AStarFinderReusable());
        var optimal = Measure(() => new AStarFinderOptimal());
        output.WriteLine($"Constructor bytes: server={server} original={original} optimal={optimal} delta={optimal - original}");
    }
}
