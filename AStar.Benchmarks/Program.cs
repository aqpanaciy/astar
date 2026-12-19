using AStar.Benchmarks;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using ClassLibraryAstar;
using Perfolizer.Mathematics.OutlierDetection;
using Perfolizer.Horology;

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

var config = ManualConfig.Create(DefaultConfig.Instance)
    .AddColumn(StatisticColumn.Median, StatisticColumn.P95)
    .AddJob(Job.Default.WithId("Baseline").WithLaunchCount(1)
        .WithWarmupCount(4).WithIterationCount(15)
        .WithIterationTime(TimeInterval.FromMilliseconds(180))
        .WithOutlierMode(OutlierMode.DontRemove));
var summaries = BenchmarkSwitcher.FromAssembly(typeof(PathBenchmarks).Assembly).Run(args, config);
return summaries.Any(s => s.HasCriticalValidationErrors || s.Reports.Any(r => !r.Success)) ? 1 : 0;

[MemoryDiagnoser]
[JsonExporterAttribute.Full]
public class PathBenchmarks
{
    public IEnumerable<Scenario> Cases => Scenario.All;

    [ParamsSource(nameof(Cases))]
    public Scenario Map { get; set; } = null!;

    private AStarFinderReusable finder = null!;
    private AStarFinderReusable.PathFinderNodePassableHandler passable = null!;
    private int end;

    [GlobalSetup]
    public void Setup()
    {
        var rows = Map.Rows();
        end = Map.Size;
        passable = (x, y) => x >= 1 && x <= end && y >= 1 && y <= end && rows[y - 1][x - 1] == '.';
        finder = new AStarFinderReusable();
        if ((Original() is null) != (Map.Terrain == Terrain.Unreachable))
            throw new InvalidOperationException($"Unexpected reachability for {Map}");

        // Let tiered compilation settle before the pilot estimates the batch size.
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 500)
            Original();
    }

    [Benchmark(Baseline = true)]
    public Tuple<int, int>[]? Original() =>
        finder.FindPath(1, 1, end, end, Heuristic.Manhattan, passable, CancellationToken.None);
}
