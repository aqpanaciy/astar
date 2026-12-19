using AStar.Maps;
using BenchmarkDotNet.Attributes;
using ClassLibraryAstar;
using System.Diagnostics;
using System.Drawing;
using Perpetuum.Services.PathFind;
using ServerFinder = Perpetuum.PathFinders.AStarFinderReusable;
using ServerHeuristic = Perpetuum.PathFinders.Heuristic;

[MemoryDiagnoser]
[JsonExporterAttribute.Full]
public class TerrainBenchmarks
{
    public record Route(string Map, int X, int Y, int GoalX, int GoalY, int? Minimum, int? ManhattanCost);

    // Independent Dijkstra costs on the two static terrain snapshots.
    public static readonly Dictionary<string, Route> Routes = new()
    {
        ["0000-Npc"] = new("0000", 973, 298, 988, 281, 256, 264),
        ["0000-Detour"] = new("0000", 973, 298, 1163, 297, 2460, 2592),
        ["0000-Unreachable"] = new("0000", 767, 1073, 973, 298, null, null),
        ["0022-Npc"] = new("0022", 1363, 363, 1384, 384, 320, 320),
        ["0022-Detour"] = new("0022", 1363, 363, 1554, 389, 2166, 2316),
        ["0022-Unreachable"] = new("0022", 645, 968, 1363, 363, null, null)
    };

    public IEnumerable<string> Names => Routes.Keys;
    [ParamsSource(nameof(Names))]
    public string Case { get; set; } = null!;
    private Route route = null!;
    private AStarFinderReusable.PathFinderNodePassableHandler open = null!;
    private readonly AStarFinderReusable original = new();
    private readonly AStarFinderOptimal optimal = new();
    private readonly ServerFinder server = new();
    private PathFindInfo request = null!;

    [GlobalSetup]
    public void Setup()
    {
        route = Routes[Case];
        var directory = Environment.GetEnvironmentVariable("ASTAR_LAYERS")
            ?? throw new InvalidOperationException("Set ASTAR_LAYERS to the absolute path of the local Layers directory.");
        var map = TerrainMap.LoadLayers(directory, route.Map);
        string expected = route.Map == "0000"
            ? "C07CA72C4C4011FB30B02A5F698B583377A81F5B3CADFA5DA156B9504A2EB5E1"
            : "09F6820FA5DC118DC4B22007F5F21ED8C8440F2BF0D2B37FB82D7CEA2CA5F3D4";
        if (map.Fingerprint != expected) throw new InvalidDataException($"Unexpected mask for {Case}");
        open = map.Open;
        request = new PathFindInfo(new(route.X, route.Y), new(route.GoalX, route.GoalY),
            ServerHeuristic.Manhattan, map.Open, int.Parse(route.Map));
        var result = Optimal();
        if (!open(route.X, route.Y) || !open(route.GoalX, route.GoalY) ||
            result.Status != (route.Minimum.HasValue ? PathStatus.Found : PathStatus.NoPath) ||
            result.Cost != route.Minimum)
            throw new InvalidDataException($"Unexpected route for {Case}");
        Check(Original()?.Select(p => new Point(p.Item1, p.Item2)).ToArray(), route.ManhattanCost);
        Check(Server(), route.ManhattanCost);
        Check(result.Path?.Select(p => new Point(p.X, p.Y)).ToArray(), route.Minimum);
        Check(OptimalPoints(), route.Minimum);
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 500)
        {
            Original();
            Optimal();
            Server();
            OptimalPoints();
        }
    }

    // Validate outside the timed call. Equal-cost routes can use different cells.
    private void Check(Point[]? path, int? expected)
    {
        if (path is null && expected is null) return;
        if (path is not { Length: > 1 } || path[0] != request.Start || path[^1] != request.End)
            throw new InvalidDataException($"Unexpected endpoints for {Case}");
        int cost = 0;
        for (int i = 1; i < path.Length; i++)
        {
            int dx = Math.Abs(path[i].X - path[i - 1].X);
            int dy = Math.Abs(path[i].Y - path[i - 1].Y);
            if (Math.Max(dx, dy) != 1 || !open(path[i].X, path[i].Y))
                throw new InvalidDataException($"Illegal step for {Case}");
            cost += dx + dy == 2 ? 14 : 10;
        }
        if (cost != expected) throw new InvalidDataException($"Unexpected cost {cost} for {Case}");
    }

    [Benchmark(Baseline = true)]
    public Tuple<int, int>[]? Original() => original.FindPath(route.X, route.Y, route.GoalX, route.GoalY,
        Heuristic.Manhattan, open, CancellationToken.None);

    [Benchmark]
    public PathResult Optimal() => optimal.FindPathDetailed(route.X, route.Y, route.GoalX, route.GoalY, open);

    [Benchmark]
    public Point[]? Server() => server.FindPathHome(request, CancellationToken.None);

    // Include conversion to the worker callback's Point[] contract in the measured call.
    [Benchmark]
    public Point[]? OptimalPoints()
    {
        var result = optimal.FindPathDetailed(route.X, route.Y, route.GoalX, route.GoalY,
            open, MovementRules.AllowOrigin);
        if (result.Path is not { } path) return null;
        var points = new Point[path.Length];
        for (int i = 0; i < path.Length; i++)
            points[i] = new Point(path[i].X, path[i].Y);
        return points;
    }
}
