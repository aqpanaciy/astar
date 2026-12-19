using BenchmarkDotNet.Attributes;
using ClassLibraryAstar;
using ServerHeuristic = Perpetuum.PathFinders.Heuristic;

[MemoryDiagnoser]
[JsonExporterAttribute.Full]
public class OctileBenchmarks : SearchSetup
{
    protected override ServerHeuristic ServerEstimate => ServerHeuristic.Manhattan;

    private AStarFinderReusable original = null!;
    private AStarFinderOptimal optimal = null!;

    private void PrepareOriginal(Func<Tuple<int, int>[]?> search)
    {
        original = new AStarFinderReusable();
        Prepare(search);
    }

    private void PrepareOptimal(Func<Tuple<int, int>[]?> search)
    {
        optimal = new AStarFinderOptimal();
        Prepare(search);
    }

    [GlobalSetup(Target = nameof(OriginalNone))]
    public void SetupOriginalNone() => PrepareOriginal(OriginalNone);

    [GlobalSetup(Target = nameof(OriginalChebyshev))]
    public void SetupOriginalChebyshev() => PrepareOriginal(OriginalChebyshev);

    [GlobalSetup(Target = nameof(OriginalEuclidean))]
    public void SetupOriginalEuclidean() => PrepareOriginal(OriginalEuclidean);

    [GlobalSetup(Target = nameof(OriginalManhattan))]
    public void SetupOriginalManhattan() => PrepareOriginal(OriginalManhattan);

    [GlobalSetup(Target = nameof(OptimalNone))]
    public void SetupOptimalNone() => PrepareOptimal(OptimalNone);

    [GlobalSetup(Target = nameof(OptimalChebyshev))]
    public void SetupOptimalChebyshev() => PrepareOptimal(OptimalChebyshev);

    [GlobalSetup(Target = nameof(OptimalOctile))]
    public void SetupOptimalOctile() => PrepareOptimal(OptimalOctile);

    [Benchmark]
    public Tuple<int, int>[]? OriginalNone() =>
        original.FindPath(1, 1, end, end, Heuristic.None, passable, CancellationToken.None);

    [Benchmark]
    public Tuple<int, int>[]? OriginalChebyshev() =>
        original.FindPath(1, 1, end, end, Heuristic.Chebyshev, passable, CancellationToken.None);

    [Benchmark]
    public Tuple<int, int>[]? OriginalEuclidean() =>
        original.FindPath(1, 1, end, end, Heuristic.Euclidean, passable, CancellationToken.None);

    [Benchmark]
    public Tuple<int, int>[]? OriginalManhattan() =>
        original.FindPath(1, 1, end, end, Heuristic.Manhattan, passable, CancellationToken.None);

    [Benchmark]
    public Tuple<int, int>[]? OptimalNone() =>
        optimal.FindPath(1, 1, end, end, Heuristic.None, passable, CancellationToken.None);

    [Benchmark]
    public Tuple<int, int>[]? OptimalChebyshev() =>
        optimal.FindPath(1, 1, end, end, Heuristic.Chebyshev, passable, CancellationToken.None);

    [Benchmark(Baseline = true)]
    public Tuple<int, int>[]? OptimalOctile() =>
        optimal.FindPath(1, 1, end, end, passable, CancellationToken.None);
}
