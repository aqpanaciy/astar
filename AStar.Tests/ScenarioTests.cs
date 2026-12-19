using System.Security.Cryptography;
using System.Text;
using AStar.Benchmarks;
using ClassLibraryAstar;
using Xunit;

namespace AStar.Tests;

public sealed class ScenarioTests(ITestOutputHelper output)
{
    // Fingerprints cover row-major cells without platform-specific line endings.
    // The full-size optimal costs were cross-checked with heap-based Dijkstra.
    [Theory]
    [InlineData("Short-Empty", "A27806E97A96DE60", 336, 336)]
    [InlineData("Short-Random10", "848185936A8C1182", 342, 342)]
    [InlineData("Short-Random30", "93A30BE387E35B8E", 382, 388)]
    [InlineData("Short-Random45", "DA593DE3824298D5", 428, 468)]
    [InlineData("Short-Wall", "61A63757FACA71CC", 408, 448)]
    [InlineData("Short-Maze", "BE3671EE4B7918A6", 1296, 1296)]
    [InlineData("Short-Unreachable", "03AEA245439DED41", null, null)]
    [InlineData("Long-Empty", "AE56B0A3609A6674", 2800, 2800)]
    [InlineData("Long-Random10", "0559B45B1FBF4B27", 2836, 2892)]
    [InlineData("Long-Random30", "643E7E0D5E6218C1", 2956, 3122)]
    [InlineData("Long-Random45", "3426D4F08E8EB807", 3226, 3348)]
    [InlineData("Long-Wall", "5A98A40D1DEAC2D1", 3400, 3806)]
    [InlineData("Long-Maze", "7FB37F6979E4032E", 10800, 10812)]
    [InlineData("Long-Unreachable", "C15DBCBE59DA1D29", null, null)]
    public void CheckBenchmarkInput(string name, string fingerprint, int? optimal, int? baseline)
    {
        var scenario = Scenario.All.Single(s => s.ToString() == name);
        var rows = scenario.Rows();
        var digest = SHA256.HashData(Encoding.ASCII.GetBytes(string.Concat(rows)));
        Assert.Equal(fingerprint, Convert.ToHexString(digest)[..16]);
        var grid = new Grid(rows);
        Assert.True(grid.Open(1, 1) && grid.Open(scenario.Size, scenario.Size));
        if (scenario.Size == 25)
            Assert.Equal(optimal, grid.MinimumCost());

        var original = new AStarFinderReusable();
        var server = new ServerAdapter();
        int accepted = 0;
        bool ServerPassable(int x, int y)
        {
            if (!grid.Open(x, y)) return false;
            accepted++;
            return true;
        }

        // All scenarios have a passable goal distinct from the start. The initial
        // goal check accounts for the start node. Each later hit creates a Node
        // before the server tests its stamp, including already discovered cells.
        var baselinePath = new BaselineAdapter(original).Search(grid, Heuristic.Manhattan);
        Assert.Equal(baselinePath, server.Search(grid, Heuristic.Manhattan, ServerPassable));
        var cost = grid.Validate(baselinePath);
        output.WriteLine($"{name} Manhattan original={cost} optimal={optimal} serverNodes={accepted} seed={scenario.Seed}");
        Assert.Equal(baseline, cost);
        Assert.Equal(optimal.HasValue, cost.HasValue);
        if (optimal.HasValue) Assert.True(cost >= optimal);

        var candidate = new AStarFinderOptimal();
        int probes = 0;
        bool Passable(int x, int y)
        {
            probes++;
            return grid.Open(x, y);
        }

        foreach (var estimate in new[] { Heuristic.None, Heuristic.Chebyshev })
        {
            probes = 0;
            var oldPath = original.FindPath(1, 1, grid.End.X, grid.End.Y, estimate, Passable,
                TestContext.Current.CancellationToken);
            int oldProbes = probes;
            probes = 0;
            var newPath = candidate.FindPath(1, 1, grid.End.X, grid.End.Y, estimate, Passable,
                TestContext.Current.CancellationToken);
            var oldCells = oldPath?.Select(p => (p.Item1, p.Item2)).ToArray();
            accepted = 0;
            Assert.Equal(oldCells, server.Search(grid, estimate, ServerPassable));
            var oldCost = grid.Validate(oldCells);
            var newCost = grid.Validate(newPath?.Select(p => (p.Item1, p.Item2)).ToArray());
            Assert.Equal(optimal, newCost);
            Assert.Equal(optimal.HasValue, oldCost.HasValue);
            if (optimal.HasValue) Assert.True(oldCost >= optimal);
            string label = estimate == Heuristic.None ? "None" : "Chebyshev";
            output.WriteLine($"{name} {label} original={oldCost} optimal={newCost} serverNodes={accepted} probes={oldProbes}/{probes}");
        }
    }
}
