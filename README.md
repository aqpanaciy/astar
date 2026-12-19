# Perpetuum A*

This repository preserves a reusable A* pathfinder adapted from the Perpetuum
MMORPG server. It includes a console visualizer and a regression suite for
comparing [AStarFinderOptimal](ClassLibraryAstar/AStarFinderOptimal.cs) with
the [original baseline](https://github.com/aqpanaciy/astar/tree/ee112f7c5151e14c7a3f611d377854d3d8d32acc).

**The baseline can return a route that costs more than the shortest path.**
It records a cell's parent when the cell first enters the queue and ignores
cheaper routes discovered later. This can happen even with the heuristic disabled.

`AStarFinderOptimal` updates the parent and cost whenever a cheaper route
reaches a cell. It queues the improved entry and skips obsolete entries
when dequeuing. It accepts `Heuristic.None` and `Heuristic.Chebyshev`.
Other estimates throw `ArgumentException` because the optimality guarantee
depends on the estimate never exceeding the remaining cost.

## Build and test

Use the .NET 10 SDK to build the `.slnx` solution and the .NET 8 runtime to
run the projects. Run these commands from the repository root.

```sh
dotnet build AStar.slnx -c Release
dotnet test AStar.slnx -c Release --no-build --logger "trx;LogFileName=baseline.trx" --results-directory TestResults
```

The [GitHub Actions workflow](.github/workflows/ci.yml) runs on pushes and
pull requests. It checks the original finder and heuristic source files against
commit `ee112f7`, builds the solution, runs the tests on Ubuntu, and uploads
the TRX report as `baseline-results`.

## Find a path

Reference [ClassLibraryAstar](ClassLibraryAstar/ClassLibraryAstar.csproj) and
provide a callback that returns `true` for passable cells.

```csharp
using System;
using System.Threading;
using ClassLibraryAstar;

var finder = new AStarFinderOptimal();
var path = finder.FindPath(
    1, 1, 5, 5, Heuristic.Chebyshev,
    (x, y) => x >= 1 && x <= 5 && y >= 1 && y <= 5 && (x, y) != (3, 3),
    CancellationToken.None);

if (path is not null)
    foreach (var point in path)
        Console.WriteLine($"({point.Item1}, {point.Item2})");
```

- The grid is 2048 × 2048. Each coordinate ranges from 0 to 2047, with
  `(0, 0)` reserved.
- Axial moves cost 10 and diagonal moves cost 14. A diagonal move can pass
  between two blocked cells.
- A blocked start is allowed if the destination is different and passable.
  A successful route includes both endpoints. Identical passable endpoints
  produce an empty array.
- Invalid coordinates, a blocked or unreachable destination, and cancellation
  during the search return `null`.
- Reuse a finder for sequential searches. Concurrent searches need separate
  instances because the queue and parent array are mutable.
- Keep passability stable throughout each search. The optional discovery
  callback fires once per newly discovered cell, excluding the start.
- Both finders retain a 16 MiB parent array and reuse queue capacity.
  The optimal finder retains an additional 16 MiB array for best costs.
  The search stamp determines which costs are valid, so resetting the
  stamp only requires clearing the parent array.

## Regression results

[AStar.Tests](AStar.Tests) compares direct calls and calls through a test
adapter on the same 10,000 random 5 × 5 maps for each heuristic. The generator
uses seed 42, a 65% chance of passability, and open endpoints at (1, 1) and
(5, 5). An independent Dijkstra search checks reachability and minimum cost.

All four heuristics agree with Dijkstra on reachability. Of the 8,327 maps
with a route, the following counts have a higher cost than the optimum.

| Heuristic | Routes above minimum cost | Share of reachable maps |
| --- | ---: | ---: |
| None | 8 | 0.10% |
| Chebyshev | 379 | 4.55% |
| Euclidean | 475 | 5.70% |
| Manhattan | 668 | 8.02% |

These counts describe the preserved implementation on this dataset.
`AStarFinderOptimal` matches Dijkstra on all 10,000 maps for both supported
heuristics, including all 1,673 unreachable goals. The tests
also check route validity, boundaries, cancellation, recovery after callback
exceptions, and reuse after the search stamp wraps. Timing and allocation
samples in the TRX report are diagnostic only.

## Reproduce the performance baseline

[AStar.Benchmarks](AStar.Benchmarks) uses BenchmarkDotNet to measure one
`FindPath` call with the original Manhattan heuristic. It reuses the finder
and passability delegate. Route construction and periodic stamp resets are
part of the workload. Map generation, graphics, and diagnostic callbacks
are outside the measurement. CI builds the project and checks its inputs.
Run the full suite separately on an idle machine without a debugger.

From the repository root, use PowerShell to export the maps and run two
independent series on the same machine.

```powershell
Set-Location AStar.Benchmarks
dotnet build -c Release
dotnet run -c Release --no-build -- --export-maps BenchmarkDotNet.Artifacts/maps
dotnet run -c Release --no-build -- --filter '*' --artifacts BenchmarkDotNet.Artifacts/series1
dotnet run -c Release --no-build -- --filter '*' --artifacts BenchmarkDotNet.Artifacts/series2
./Compare-Runs.ps1 | Format-Table -AutoSize
Set-Location ..
```

Each series has 14 cases. Short routes run from (1, 1) to (25, 25) and long
routes from (1, 1) to (201, 201). Cells outside those squares are blocked.
Both sizes include an empty map, random obstacles at 10%, 30%, and 45%,
a wall with one gap, a maze with alternating gaps, and an unreachable
goal behind a solid wall. The [generator](AStar.Benchmarks/Scenario.cs)
uses seed 42 for random maps except the short 30% and 45% cases, which
use 43 and 44 to keep both goals reachable. Exported files contain the
seed, endpoints, and rows of open (`.`) and blocked (`#`) cells.

Each case runs in a fresh process with a 500 ms preheat before calibration,
four warmup iterations and 15 measured iterations targeting 180 ms each.
Outliers are retained. The comparison script reads the full JSON reports
and shows median and P95 in microseconds, the signed change in median
relative to series 1, and managed bytes allocated per operation. Percentiles
describe iteration averages, not individual request latencies. The reused
finder's 16 MiB parent array is allocated during setup.

## Compare the two finders

From the repository root, run the paired suite in Release mode.

```sh
cd AStar.Benchmarks
dotnet run -c Release -- --compare --filter '*' --artifacts BenchmarkDotNet.Artifacts/stage3
```

The suite pairs the two finders on each of the 14 maps, first with
`Chebyshev` and then with `None`. Each pair uses the same heuristic.
The original Manhattan suite remains available without `--compare`.
See `BenchmarkDotNet.Artifacts/stage3/results` for JSON, Markdown, HTML
and CSV reports. The test log reports constructor allocations separately
from the per-query allocations measured by BenchmarkDotNet.

## Run the visualizer

```sh
dotnet run --project Console/Console.csproj -c Release
```

The demo runs 10,000 Manhattan searches on one randomly generated map and
overwrites `output.png` in the working directory. Green cells are passable,
yellow cells are blocked, blue cells were discovered during the first search,
and red marks the returned route.

![Example path across a generated Perpetuum grid](untitle.png)
