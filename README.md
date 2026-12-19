# Perpetuum A*

This repository compares three reusable pathfinders for the Perpetuum grid.

| Benchmark method | Implementation | Result | Supported estimates |
| --- | --- | --- | --- |
| Server | [Perpetuum.PathFinders.AStarFinderReusable](AStar.Server/Services/PathFind/AStarFinderReusable.cs) | `Point[]` | None, Chebyshev, Manhattan, Euclidean |
| Original | [ClassLibraryAstar.AStarFinderReusable](ClassLibraryAstar/AStarFinderReusable.cs) | `Tuple<int, int>[]` | None, Chebyshev, Manhattan, Euclidean |
| Optimal | [ClassLibraryAstar.AStarFinderOptimal](ClassLibraryAstar/AStarFinderOptimal.cs) | `GridPoint[]` in detailed results, `Tuple<int, int>[]` from `FindPath` | Octile (default), None, Chebyshev |

**The server and baseline can return a route that costs more than the shortest path.**
Both record a cell's parent when the cell first enters the queue and ignore
cheaper routes discovered later. This can happen even with the heuristic disabled.

`AStarFinderOptimal` updates the parent and cost whenever a cheaper route
reaches a cell. It queues the improved entry and skips obsolete entries
when dequeuing. Omit the heuristic argument to use octile distance.
The existing overload still accepts `Heuristic.None` and `Heuristic.Chebyshev`
and rejects other heuristic objects with `ArgumentException`.

For absolute coordinate differences dx and dy, `AStarFinderOptimal.OctileCost`
returns `10 * max(dx, dy) + 4 * min(dx, dy)`. The shortest unobstructed
route takes as many diagonal steps as possible at cost 14, then straight
steps at cost 10. Obstacles can only increase the cost. The estimate uses
the same units as G and enters the priority directly, without rescaling.

## Server snapshot

[AStar.Server](AStar.Server) contains the four unmodified files used by the
worker's `FindPathHome` search from `src/Perpetuum` in
[aqpanaciy/perpetuum-opp-server-v2 at 1fe0879](https://github.com/aqpanaciy/perpetuum-opp-server-v2/tree/1fe0879c2d00f5d557de3e31a015c49bcf3331c3/src/Perpetuum).
The standalone .NET 8 project preserves the namespaces, heuristic functions,
request types and search code. CI checks the Git blob IDs of all four
files without fetching the server repository.

The server accepts (0, 0). The local implementations reserve it by default.
Optimal can enable it per request. All 14 benchmark maps block that cell.
Server nodes are reference types
allocated for each passable neighbor before the visited check. The local
finders use value types. All three reuse queue capacity between searches.
The server clears its queue at the start of the next nontrivial search.
The local finders clear theirs on exit.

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

## Find a path with the local library

Reference [ClassLibraryAstar](ClassLibraryAstar/ClassLibraryAstar.csproj) and
provide a callback that returns `true` for passable cells.

```csharp
using System;
using System.Threading;
using ClassLibraryAstar;

var finder = new AStarFinderOptimal();
var path = finder.FindPath(
    1, 1, 5, 5,
    (x, y) => x >= 1 && x <= 5 && y >= 1 && y <= 5 && (x, y) != (3, 3),
    CancellationToken.None);

if (path is not null)
    foreach (var point in path)
        Console.WriteLine($"({point.Item1}, {point.Item2})");
```

The existing `FindPath` overloads keep these rules.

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
  instances because the queue and parent array are mutable. A callback must
  never start another search on the same instance.
- Keep passability stable throughout each search. The optional discovery
  callback fires once per newly discovered cell, excluding the start.
- Both finders retain a 16 MiB parent array and reuse queue capacity.
  The optimal finder retains an additional 16 MiB array for best costs.
  A parent entry stores X and Y in 11 bits each and a search stamp in the
  upper 10 bits. Only costs with the current stamp are valid. After stamp
  1023 the finder clears the parent array before reusing stamp 1.

## Choose movement rules and inspect the outcome

`AStarFinderOptimal.FindPathDetailed` takes options per call. The default
is `MovementRules.Compatibility` with `PathEstimate.Octile`. The available
estimates are Octile, Chebyshev and None. Each uses the same movement rules.

```csharp
var result = finder.FindPathDetailed(
    0, 0, 2, 2,
    (x, y) => x <= 2 && y <= 2 && (x, y) != (1, 0),
    rules: MovementRules.AllowOrigin | MovementRules.NoCornerCutting,
    cancellationToken: CancellationToken.None);

if (result.Status == PathStatus.Found)
{
    Console.WriteLine($"Cost {result.Cost}"); // 34
    foreach (var point in result.Path!)
        Console.WriteLine($"({point.X}, {point.Y})");
}
```

**API change from stage 5.** `PathResult.Path` now has type `GridPoint[]?`.
Rebuild callers and replace `Item1` and `Item2` with `X` and `Y` for detailed
results. Both `FindPath` overloads keep their tuple arrays.

| Flag | Effect |
| --- | --- |
| `Compatibility` (0) | Match the original movement rules. Optimal can return a cheaper route. |
| `AllowOrigin` | Allow (0, 0) as an endpoint, neighbor or side cell, subject to passability. Used alone, this matches server movement rules. |
| `RequireOpenStart` | A blocked start yields NoPath. By default a search can leave a blocked start. |
| `NoCornerCutting` | A diagonal requires both adjacent orthogonal cells to be valid and open. One blocked side forces a detour. Two blocked sides can disconnect the goal. |

Combine flags with `|`. A reserved origin never reaches the passability
callback. Strict diagonal checks may query side cells more than once.

| Status | Meaning |
| --- | --- |
| `Found` | Path includes both endpoints and Cost is the sum of step costs. Equal open endpoints return an empty array and zero. |
| `InvalidInput` | Out-of-range or reserved endpoint, null callback, unknown flag or unsupported estimate. |
| `Cancelled` | Cancellation observed before or during a valid search. |
| `NoPath` | Blocked goal (including an equal blocked start), disallowed blocked start or exhausted search. |

All non-success results have null Path and Cost. Invalid input takes precedence
over cancellation. A pre-cancelled valid request skips the map callback, even
for equal endpoints. Legacy calls still return an empty array for equal open
endpoints with a pre-cancelled token. Exceptions from callbacks propagate.

The movement tests enumerate all 512 obstacle layouts on a 3 × 3 grid,
seven endpoint pairs, eight flag combinations and three estimates. They
check cost and route legality against Dijkstra and compare reachability
with the baseline and server for their respective rules.

## Regression results

[AStar.Tests](AStar.Tests) checks the server and original baseline for
identical routes on the same 10,000 random 5 × 5 maps for each heuristic.
The generator
uses seed 42, a 65% chance of passability, and open endpoints at (1, 1) and
(5, 5). An independent Dijkstra search checks reachability and minimum cost.

All four heuristics agree with Dijkstra on reachability. Of the 8,327 maps
with a route, the following counts have a higher cost than the optimum.

| Heuristic | Routes above minimum cost per finder (Server and Original) | Share of reachable maps |
| --- | ---: | ---: |
| None | 8 | 0.10% |
| Chebyshev | 379 | 4.55% |
| Euclidean | 475 | 5.70% |
| Manhattan | 668 | 8.02% |

These counts describe the preserved implementation on this dataset.
`AStarFinderOptimal` matches Dijkstra on all 10,000 maps for all three supported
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
dotnet run -c Release --no-build -- --filter '*Original*' --artifacts BenchmarkDotNet.Artifacts/series1
dotnet run -c Release --no-build -- --filter '*Original*' --artifacts BenchmarkDotNet.Artifacts/series2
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

## Compare the three finders

From the repository root, run the two suites in Release mode.

```sh
cd AStar.Benchmarks
dotnet run -c Release -- --compare --filter '*' --artifacts BenchmarkDotNet.Artifacts/server-three
dotnet run -c Release -- --filter '*' --artifacts BenchmarkDotNet.Artifacts/server-homing
```

The first command runs all three finders on 14 maps with both Chebyshev and
None (84 cases). The second runs Server and Original with Manhattan, the
estimate used by the server's HomingAI (28 cases). Optimal rejects Manhattan.
The baseline for the reported ratios is Original.

Each measurement covers a single search with a reused finder, including
construction of the native result. Server requests are created during setup.
The worker's channel, callbacks, fallback search and actual game-world
passability checks are outside the benchmark. Each suite writes JSON,
Markdown, HTML and CSV under its own `results` directory. The test log
records constructor allocations and counts server node creations separately
from the timed runs.

After running the tests and both suites on the same revision, execute
`./Compare-Finders.ps1 | Export-Csv BenchmarkDotNet.Artifacts/finders.csv`
in PowerShell from `AStar.Benchmarks`. Each row includes the common server
and baseline cost, reference minimum, server node count, times in microseconds
and bytes allocated per query. Empty costs indicate unreachable goals.
Optimal timing and allocation fields are empty for Manhattan.

## Compare Octile with the other estimates

After running the tests above, use PowerShell from the repository root.

```powershell
Set-Location AStar.Benchmarks
dotnet run -c Release -- --octile --filter '*' --artifacts BenchmarkDotNet.Artifacts/stage4
./Compare-Octile.ps1 | Export-Csv BenchmarkDotNet.Artifacts/stage4/comparison.csv
Set-Location ..
```

The suite measures eight methods on each of 14 maps. It includes all four
Original estimates, all three Optimal estimates, and Server with Manhattan.
BenchmarkDotNet uses OptimalOctile as the reference for ratios. The script
joins the full JSON report with test diagnostics for the same revision.
An expansion means the search enumerated a cell's neighbors. The count
excludes the goal and stale queue entries. Unreachable goals have blank
cost fields. Excess cost is the route cost minus the reference minimum.

## Compare movement rules

After running the tests, use PowerShell from the repository root.

```powershell
Set-Location AStar.Benchmarks
dotnet run -c Release -- --movement --filter '*' --artifacts BenchmarkDotNet.Artifacts/movement
./Compare-Movement.ps1 | Export-Csv BenchmarkDotNet.Artifacts/movement/comparison.csv
Set-Location ..
```

The 84 cases cover Original and Server with Manhattan, the existing
Optimal Octile overload, and three detailed Octile calls. Compatibility
is the reference for timing ratios. ServerRules enables AllowOrigin.
NoCornerCutting may change reachability and minimum cost. Check the Status
and Minimum columns before comparing times across movement rules. The
14 maps use open starts and exclude the origin, so the small-grid tests
cover the differences at those cells.

### Compare per-query allocations

For a shorter comparison, run the tests above to generate `baseline.trx`,
then measure Original Manhattan and detailed Optimal Octile with the same
movement rules on all 14 maps.

```powershell
Set-Location AStar.Benchmarks
dotnet run -c Release -- --movement --filter '*Original*' '*Compatibility*' --artifacts BenchmarkDotNet.Artifacts/pair
./Compare-Movement.ps1 -OriginalAndCompatibilityOnly -Report BenchmarkDotNet.Artifacts/pair/results/MovementBenchmarks-report-full.json | Export-Csv BenchmarkDotNet.Artifacts/pair/comparison.csv
Set-Location ..
```

The TRX output records constructor allocations separately. The queue retains
its capacity between calls and can grow when a search needs more space.
The benchmark reuses the callback and warms the queue before measurement.

Optimal iterates over neighbors directly. It counts the parent chain once,
then fills an exact-size array from the goal back to the start. With a warm
queue and cached delegates, a nonempty detailed path of N points costs
`24 + 8 * N` managed bytes on .NET 8 x64. An unreachable goal requires no
result array. Legacy calls also allocate one tuple object per point.

## Run the visualizer

```sh
dotnet run --project Console -c Release -- --seed 42 --repeat 20 --png output.png
dotnet run --project Console -c Release -- --algorithm original --heuristic manhattan --seed 42 --png original.png
dotnet run --project Console -c Release -- --help
```

The default is Optimal with Octile on a generated 2048 × 2048 grid, from
(100,100) to (300,300), with five timed calls. The generator opens both
endpoints. Use the same seed and endpoints to repeat a comparison.
Original supports Manhattan (default), Euclidean, Chebyshev and None.
Optimal supports Octile, Chebyshev and None. Use lowercase option values.
Both use compatibility movement, including diagonal corner cutting and
the reserved origin. Coordinates are zero-based, with X increasing right
and Y increasing down. Each cell maps to one pixel in the output PNG.

| Color | Meaning |
| --- | --- |
| Green | Open terrain |
| Yellow | Blocked terrain |
| Blue | Discovered during the diagnostic search, excluding the start |
| Red | Returned path, including both endpoints of a nonempty route |

The demo overwrites the selected PNG. It prints the mask SHA-256, status,
point count, cost, discovered cells, median, P95 and managed bytes per call.
Timing excludes loading, diagnostics, rendering and one warmup call.
Use BenchmarkDotNet for performance comparisons.

![Example path across a generated Perpetuum grid](untitle.png)

## Local Perpetuum terrain

Use one source per run. A raw `--mask` is exactly 4,194,304 bytes with
one byte per cell at `y * 2048 + x` (0 blocked, 1 open). Alternatively,
`--layers` and `--map` read `blocks.NNNN.bin` and `altitude.NNNN.bin`
as row-major little-endian 16-bit values. The static mask requires zero
block flags in the low byte and a slope below 16. Heights are shifted
right five bits before applying the server slope formula with clamped
edges. This approximates default terrain passability. It excludes live
updates, unit-specific rules and the optional server Passable layer.
Local endpoints remain unchanged even when blocked.

```powershell
dotnet run --project Console -c Release -- --mask LocalMaps/zone.mask --start 973,298 --end 988,281
$env:ASTAR_LAYERS = (Resolve-Path ../perpetuum-opp-data/Layers).Path
dotnet run --project Console -c Release -- --layers "$env:ASTAR_LAYERS" --map 0022 --start 1363,363 --end 1554,389 --repeat 15 --png output.png
Set-Location AStar.Benchmarks
dotnet run -c Release -- --terrain --filter '*' --artifacts BenchmarkDotNet.Artifacts/terrain
Set-Location ..
```

The local suite compares Original Manhattan and detailed Optimal Octile.
[TerrainBenchmarks.cs](AStar.Benchmarks/TerrainBenchmarks.cs) pins the two
mask fingerprints and checks reachability and independent Dijkstra costs
before timing. Each unreachable case starts in an isolated component and
targets an open cell. NPC cases are representative short trips.

| Map | Case | Start | Goal | Minimum cost |
| --- | --- | --- | --- | ---: |
| 0000 | NPC | 973,298 | 988,281 | 256 |
| 0000 | Detour | 973,298 | 1163,297 | 2460 |
| 0000 | Unreachable | 767,1073 | 973,298 | — |
| 0022 | NPC | 1363,363 | 1384,384 | 320 |
| 0022 | Detour | 1363,363 | 1554,389 | 2166 |
| 0022 | Unreachable | 645,968 | 1363,363 | — |

Keep local layers, masks and rendered maps outside Git or under the ignored
`LocalMaps/` directory. CI uses synthetic layers and PNG round-trip tests
and does not require the Perpetuum data directory.
