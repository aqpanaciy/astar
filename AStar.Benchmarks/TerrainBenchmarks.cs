using AStar.Maps;
using BenchmarkDotNet.Attributes;
using ClassLibraryAstar;
using System.Diagnostics;

[MemoryDiagnoser]
[JsonExporterAttribute.Full]
public class TerrainBenchmarks
{
    public record Route(string Map, int X, int Y, int GoalX, int GoalY, int? Minimum);

    // Independent Dijkstra costs on the two static terrain snapshots.
    public static readonly Dictionary<string, Route> Routes = new()
    {
        ["0000-Npc"] = new("0000", 973, 298, 988, 281, 256),
        ["0000-Detour"] = new("0000", 973, 298, 1163, 297, 2460),
        ["0000-Unreachable"] = new("0000", 767, 1073, 973, 298, null),
        ["0022-Npc"] = new("0022", 1363, 363, 1384, 384, 320),
        ["0022-Detour"] = new("0022", 1363, 363, 1554, 389, 2166),
        ["0022-Unreachable"] = new("0022", 645, 968, 1363, 363, null)
    };

    public IEnumerable<string> Names => Routes.Keys;
    [ParamsSource(nameof(Names))]
    public string Case { get; set; } = null!;
    private Route route = null!;
    private AStarFinderReusable.PathFinderNodePassableHandler open = null!;
    private readonly AStarFinderReusable original = new();
    private readonly AStarFinderOptimal optimal = new();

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
        var result = Optimal();
        if (!open(route.X, route.Y) || !open(route.GoalX, route.GoalY) ||
            result.Status != (route.Minimum.HasValue ? PathStatus.Found : PathStatus.NoPath) ||
            result.Cost != route.Minimum || (Original() is null) != (result.Path is null))
            throw new InvalidDataException($"Unexpected route for {Case}");
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 500)
        {
            Original();
            Optimal();
        }
    }

    [Benchmark(Baseline = true)]
    public Tuple<int, int>[]? Original() => original.FindPath(route.X, route.Y, route.GoalX, route.GoalY,
        Heuristic.Manhattan, open, CancellationToken.None);

    [Benchmark]
    public PathResult Optimal() => optimal.FindPathDetailed(route.X, route.Y, route.GoalX, route.GoalY, open);
}
