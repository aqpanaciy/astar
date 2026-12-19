using AStar.Benchmarks;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using ClassLibraryAstar;
using Perfolizer.Mathematics.OutlierDetection;
using Perfolizer.Horology;
using Perpetuum.Services.PathFind;
using ServerFinder = Perpetuum.PathFinders.AStarFinderReusable;
using ServerHeuristic = Perpetuum.PathFinders.Heuristic;

if (args is ["--worker-memory"])
{
    WorkerMemory.Report();
    return 0;
}

if (args is ["--export-maps", var directory])
{
    Directory.CreateDirectory(directory);
    foreach (var scenario in Scenario.All)
    {
        var file = Path.Combine(directory, $"{scenario}.txt");
        File.WriteAllLines(file, new[] { $"seed={scenario.Seed} start=1,1 end={scenario.Size},{scenario.Size}" }
            .Concat(scenario.Rows()));
    }
    return 0;
}

var suite = args switch
{
    ["--compare", ..] => typeof(ComparisonBenchmarks),
    ["--octile", ..] => typeof(OctileBenchmarks),
    ["--movement", ..] => typeof(MovementBenchmarks),
    ["--terrain", ..] => typeof(TerrainBenchmarks),
    _ => typeof(PathBenchmarks)
};
var config = ManualConfig.Create(DefaultConfig.Instance)
    .AddColumn(StatisticColumn.Median, StatisticColumn.P95)
    .AddJob(Job.Default.WithId(suite.Name).WithLaunchCount(1)
        .WithWarmupCount(4).WithIterationCount(15)
        .WithIterationTime(TimeInterval.FromMilliseconds(180))
        .WithOutlierMode(OutlierMode.DontRemove));
var summaries = BenchmarkSwitcher.FromTypes([suite]).Run(suite == typeof(PathBenchmarks) ? args : args[1..], config);
return summaries.Any(s => s.HasCriticalValidationErrors || s.Reports.Any(r => !r.Success)) ? 1 : 0;

[MemoryDiagnoser]
[JsonExporterAttribute.Full]
public class PathBenchmarks : SearchSetup
{
    private AStarFinderReusable finder = null!;

    [GlobalSetup(Target = nameof(Original))]
    public void Setup()
    {
        finder = new AStarFinderReusable();
        Prepare(Original);
    }

    [Benchmark(Baseline = true)]
    public Tuple<int, int>[]? Original() =>
        finder.FindPath(1, 1, end, end, Heuristic.Manhattan, passable, CancellationToken.None);

    protected override ServerHeuristic ServerEstimate => ServerHeuristic.Manhattan;
}

[MemoryDiagnoser]
[JsonExporterAttribute.Full]
public class ComparisonBenchmarks : SearchSetup
{
    [Params("None", "Chebyshev")]
    public string Estimate { get; set; } = null!;

    protected override ServerHeuristic ServerEstimate =>
        Estimate == "None" ? ServerHeuristic.None : ServerHeuristic.Chebyshev;

    private Heuristic heuristic = null!;
    private AStarFinderReusable original = null!;
    private AStarFinderOptimal optimal = null!;

    [GlobalSetup(Target = nameof(Original))]
    public void SetupOriginal()
    {
        original = new AStarFinderReusable();
        Setup(Original);
    }

    [GlobalSetup(Target = nameof(Optimal))]
    public void SetupOptimal()
    {
        optimal = new AStarFinderOptimal();
        Setup(Optimal);
    }

    private void Setup(Func<Tuple<int, int>[]?> search)
    {
        heuristic = Estimate == "None" ? Heuristic.None : Heuristic.Chebyshev;
        Prepare(search);
    }

    [Benchmark(Baseline = true)]
    public Tuple<int, int>[]? Original() =>
        original.FindPath(1, 1, end, end, heuristic, passable, CancellationToken.None);

    [Benchmark]
    public Tuple<int, int>[]? Optimal() =>
        optimal.FindPath(1, 1, end, end, heuristic, passable, CancellationToken.None);
}

public abstract class SearchSetup
{
    public IEnumerable<Scenario> Cases => Scenario.All;

    [ParamsSource(nameof(Cases))]
    public Scenario Map { get; set; } = null!;

    protected AStarFinderReusable.PathFinderNodePassableHandler passable = null!;
    protected int end;

    private ServerFinder server = null!;
    private PathFindInfo request = null!;
    private string[] rows = null!;
    protected abstract ServerHeuristic ServerEstimate { get; }

    [GlobalSetup(Target = nameof(Server))]
    public void SetupServer()
    {
        server = new ServerFinder();
        PrepareMap();
        request = new PathFindInfo(new(1, 1), new(end, end), ServerEstimate, Open, 0);
        WarmUp(Server);
    }

    [Benchmark]
    public System.Drawing.Point[]? Server() => server.FindPathHome(request, CancellationToken.None);

    private bool Open(int x, int y) =>
        x >= 1 && x <= end && y >= 1 && y <= end && rows[y - 1][x - 1] == '.';

    protected void PrepareMap()
    {
        rows = Map.Rows();
        end = Map.Size;
        passable = Open;
    }

    protected void Prepare(Func<Tuple<int, int>[]?> search)
    {
        PrepareMap();
        WarmUp(search);
    }

    private void WarmUp<T>(Func<T[]?> search)
    {
        if ((search() is null) != (Map.Terrain == Terrain.Unreachable))
            throw new InvalidOperationException($"Unexpected reachability for {Map}");

        // Let tiered compilation settle before the pilot estimates the batch size.
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 500)
            search();
    }
}
