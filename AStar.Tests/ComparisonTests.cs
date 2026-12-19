using ClassLibraryAstar;
using System.Diagnostics;
using Xunit;
using Cell = (int X, int Y);

namespace AStar.Tests;

public sealed class ComparisonTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("....", 30)]
    [InlineData("././.", 20)]
    [InlineData(".#/#.", 14)]
    [InlineData(".#./...", 24)]
    [InlineData(".#.", null)]
    [InlineData(".", 0)]
    public void KnownDistances(string rows, int? expected)
    {
        var grid = new Grid(rows.Split('/'));
        Assert.Equal(expected, grid.MinimumCost());
        var path = new BaselineAdapter(new()).Search(grid, Heuristic.None);
        Assert.Equal(expected, grid.Validate(path));
    }

    [Fact]
    public void ManhattanRegressionDocumentsNonOptimalRoute()
    {
        var grid = new Grid(".##..", "..##.", ".###.", "....#", ".....");
        Assert.Equal(68, grid.MinimumCost());
        Assert.Equal(76, grid.Validate(new BaselineAdapter(new()).Search(grid, Heuristic.Manhattan)));
    }

    [Fact]
    public void ValidatorRejectsCorruptRoutes()
    {
        var map = new Grid(".#.", "...");
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => map.Validate([(1, 1), (3, 2)]));
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => map.Validate([(1, 1), (2, 1), (3, 2)]));
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => map.Validate([(1, 1), (2, 2)]));
    }

    [Theory]
    [InlineData("None", 8)]
    [InlineData("Chebyshev", 379)]
    [InlineData("Euclidean", 475)]
    [InlineData("Manhattan", 668)]
    public void ReproduceBaseline(string name, int expectedSuboptimal)
    {
        var heuristic = name switch
        {
            "None" => Heuristic.None,
            "Chebyshev" => Heuristic.Chebyshev,
            "Euclidean" => Heuristic.Euclidean,
            "Manhattan" => Heuristic.Manhattan,
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };
        var direct = new AStarFinderReusable();
        var adapter = new BaselineAdapter(new());
        var server = new ServerAdapter();
        var candidate = heuristic == Heuristic.None || heuristic == Heuristic.Chebyshev
            ? new AStarFinderOptimal() : null;
        var random = new Random(42);
        int reachable = 0, suboptimal = 0;
        var raw = new Samples();
        var adapted = new Samples();
        output.WriteLine($"runtime={Environment.Version} OS={Environment.OSVersion} seed=42 heuristic={name}");
        for (int i = 0; i < Samples.Count; i++)
        {
            var cells = new char[25];
            for (int j = 0; j < cells.Length; j++) cells[j] = random.Next(100) < 65 ? '.' : '#';
            cells[0] = cells[^1] = '.';
            var map = new Grid(Enumerable.Range(0, 5).Select(y => new string(cells, y * 5, 5)).ToArray());
            try
            {
                var optimal = map.MinimumCost();
                var path = raw.Measure(i, () => direct.FindPath(1, 1, 5, 5, heuristic, map.Open, TestContext.Current.CancellationToken));
                var converted = adapted.Measure(i, () => adapter.Search(map, heuristic));
                Cell[]? original = path?.Select(p => (p.Item1, p.Item2)).ToArray();
                Assert.Equal(original, converted);
                Assert.Equal(original, server.Search(map, heuristic));
                var actual = map.Validate(converted);
                if (candidate is not null)
                    Assert.Equal(optimal, map.OptimalCost(candidate, heuristic));
                Assert.Equal(optimal.HasValue, actual.HasValue);
                if (optimal is null) continue;
                reachable++;
                Assert.True(actual >= optimal);
                if (actual > optimal)
                {
                    if (suboptimal == 0) output.WriteLine($"First deviation: index={i} map={map} cost={actual} optimal={optimal}");
                    suboptimal++;
                }
            }
            catch
            {
                output.WriteLine($"Failed at index={i} map={map}");
                throw;
            }
        }
        output.WriteLine($"reachable={reachable} suboptimal={suboptimal}");
        output.WriteLine($"Direct: {raw}");
        output.WriteLine($"Adapter: {adapted}");
        Assert.Equal(8327, reachable);
        Assert.Equal(expectedSuboptimal, suboptimal);
    }

    // Diagnostic snapshots only. No timing thresholds on shared CI runners.
    private sealed class Samples
    {
        public const int Count = 10_000;
        private readonly long[] ticks = new long[Count];
        private long bytes;

        public T Measure<T>(int index, Func<T> search)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            var result = search();
            ticks[index] = Stopwatch.GetTimestamp() - start;
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            return result;
        }

        public override string ToString()
        {
            Array.Sort(ticks);
            double us = 1_000_000d / Stopwatch.Frequency;
            return $"median={ticks[Count / 2] * us:F2} us p95={ticks[Count * 95 / 100 - 1] * us:F2} us allocated={bytes / (double)Count:F1} B/query";
        }
    }
}
