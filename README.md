# Perpetuum A*

This repository preserves a reusable A* pathfinder adapted from the Perpetuum
MMORPG server. It includes a console visualizer and a regression suite for
comparing future implementations with the [original baseline](https://github.com/aqpanaciy/astar/tree/ee112f7c5151e14c7a3f611d377854d3d8d32acc).

**The baseline can return a route that costs more than the shortest path.**
It records a cell's parent when the cell first enters the queue and ignores
cheaper routes discovered later. This can happen even with the heuristic disabled.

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

var finder = new AStarFinderReusable();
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

These counts describe the preserved implementation on this dataset. The tests
also check route validity, boundaries, cancellation, recovery after callback
exceptions, and reuse after the search stamp wraps. Timing and allocation
samples in the TRX report are diagnostic only.

## Run the visualizer

```sh
dotnet run --project Console/Console.csproj -c Release
```

The demo runs 10,000 Manhattan searches on one randomly generated map and
overwrites `output.png` in the working directory. Green cells are passable,
yellow cells are blocked, blue cells were discovered during the first search,
and red marks the returned route.

![Example path across a generated Perpetuum grid](untitle.png)
