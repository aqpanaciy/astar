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
        var candidate = new AStarFinderOptimal();
        int probes = 0, accepted = 0;
        bool Passable(int x, int y)
        {
            probes++;
            if (!grid.Open(x, y)) return false;
            accepted++;
            return true;
        }

        // Every expanded cell on these maps has eight in-bounds neighbors.
        // Exclude the initial goal check. Only the local start skips (0, 0).
        void Record(string method, int? cost, bool isServer = false)
        {
            int neighborChecks = probes - 1 + (isServer ? 0 : 1);
            Assert.Equal(0, neighborChecks % 8);
            int expanded = neighborChecks / 8;
            Assert.Equal(optimal.HasValue, cost.HasValue);
            if (optimal.HasValue) Assert.True(cost >= optimal);
            if (method.StartsWith("Optimal", StringComparison.Ordinal))
                Assert.Equal(optimal, cost);
            if (method == "OptimalOctile" && scenario.Terrain == Terrain.Empty)
                Assert.Equal(scenario.Size - 1, expanded);
            output.WriteLine($"Search {name} {method} cost={cost} minimum={optimal} expanded={expanded}");
        }

        var token = TestContext.Current.CancellationToken;
        foreach (var (label, estimate) in new[]
        {
            ("Manhattan", Heuristic.Manhattan), ("Euclidean", Heuristic.Euclidean),
            ("None", Heuristic.None), ("Chebyshev", Heuristic.Chebyshev)
        })
        {
            probes = 0;
            var oldPath = original.FindPath(1, 1, grid.End.X, grid.End.Y, estimate, Passable, token);
            var oldCells = oldPath?.Select(p => (p.Item1, p.Item2)).ToArray();
            int? oldCost = grid.Validate(oldCells);
            Record("Original" + label, oldCost);

            // The positive goal check accounts for the start node. Each later
            // passable neighbor creates a server Node before the stamp check.
            accepted = probes = 0;
            Assert.Equal(oldCells, server.Search(grid, estimate, Passable));
            int serverNodes = accepted;
            if (estimate == Heuristic.Manhattan)
            {
                Assert.Equal(baseline, oldCost);
                Record("Server", oldCost, isServer: true);
            }
            if (estimate == Heuristic.None || estimate == Heuristic.Chebyshev)
            {
                probes = 0;
                var path = candidate.FindPath(1, 1, grid.End.X, grid.End.Y, estimate, Passable, token);
                Record("Optimal" + label, grid.Validate(path?.Select(p => (p.Item1, p.Item2)).ToArray()));
            }
            output.WriteLine($"{name} {label} original={oldCost} optimal={optimal} serverNodes={serverNodes} seed={scenario.Seed}");
        }

        probes = 0;
        var octile = candidate.FindPath(1, 1, grid.End.X, grid.End.Y, Passable, token);
        Record("OptimalOctile", grid.Validate(octile?.Select(p => (p.Item1, p.Item2)).ToArray()));

        foreach (var (method, rules) in new[]
        {
            ("Compatibility", MovementRules.Compatibility),
            ("ServerRules", MovementRules.AllowOrigin),
            ("NoCornerCutting", MovementRules.NoCornerCutting)
        })
        {
            var oracle = new MovementOracle(grid.Open, rules);
            int? minimum = oracle.Minimum((1, 1), grid.End);
            probes = 0;
            var result = candidate.FindPathDetailed(1, 1, grid.End.X, grid.End.Y, Passable, rules,
                cancellationToken: token);
            oracle.CheckRoute((1, 1), grid.End, minimum, result);
            if (rules != MovementRules.NoCornerCutting)
            {
                Assert.Equal(optimal, minimum);
                Assert.Equal(octile?.Select(p => new GridPoint(p.Item1, p.Item2)).ToArray(), result.Path);
            }
            output.WriteLine($"Movement {name} {method} cost={result.Cost} minimum={minimum} probes={probes}");
        }
    }
}
