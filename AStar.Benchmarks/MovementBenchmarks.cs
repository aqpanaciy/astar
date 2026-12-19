using BenchmarkDotNet.Attributes;
using ClassLibraryAstar;
using ServerHeuristic = Perpetuum.PathFinders.Heuristic;

[MemoryDiagnoser]
[JsonExporterAttribute.Full]
public class MovementBenchmarks : SearchSetup
{
    protected override ServerHeuristic ServerEstimate => ServerHeuristic.Manhattan;
    private AStarFinderReusable original = null!;
    private AStarFinderOptimal optimal = null!;

    [GlobalSetup(Target = nameof(Original))]
    public void SetupOriginal()
    {
        original = new AStarFinderReusable();
        Prepare(Original);
    }

    [GlobalSetup(Target = nameof(LegacyOctile))]
    public void SetupLegacy()
    {
        optimal = new AStarFinderOptimal();
        Prepare(LegacyOctile);
    }

    [GlobalSetup(Target = nameof(Compatibility))]
    public void SetupCompatibility() => PrepareDetailed(Compatibility);

    [GlobalSetup(Target = nameof(ServerRules))]
    public void SetupServerRules() => PrepareDetailed(ServerRules);

    [GlobalSetup(Target = nameof(NoCornerCutting))]
    public void SetupNoCornerCutting() => PrepareDetailed(NoCornerCutting);

    private void PrepareDetailed(Func<PathResult> search)
    {
        optimal = new AStarFinderOptimal();
        PrepareMap();
        // Restricting diagonal moves can disconnect otherwise reachable endpoints.
        if (search().Status is not (PathStatus.NoPath or PathStatus.Found))
            throw new InvalidOperationException($"Unexpected status for {Map}");
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 500)
            search();
    }

    [Benchmark]
    public Tuple<int, int>[]? Original() =>
        original.FindPath(1, 1, end, end, Heuristic.Manhattan, passable, CancellationToken.None);

    [Benchmark]
    public Tuple<int, int>[]? LegacyOctile() =>
        optimal.FindPath(1, 1, end, end, passable, CancellationToken.None);

    [Benchmark(Baseline = true)]
    public PathResult Compatibility() => optimal.FindPathDetailed(1, 1, end, end, passable);

    [Benchmark]
    public PathResult ServerRules() =>
        optimal.FindPathDetailed(1, 1, end, end, passable, MovementRules.AllowOrigin);

    [Benchmark]
    public PathResult NoCornerCutting() =>
        optimal.FindPathDetailed(1, 1, end, end, passable, MovementRules.NoCornerCutting);
}
