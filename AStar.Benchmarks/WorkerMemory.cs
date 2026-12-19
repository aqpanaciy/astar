using AStar.Benchmarks;
using ClassLibraryAstar;
using Perpetuum.Services.PathFind;
using ServerFinder = Perpetuum.PathFinders.AStarFinderReusable;
using ServerHeuristic = Perpetuum.PathFinders.Heuristic;

// Run separately from BenchmarkDotNet. Full collections perturb timing measurements.
internal static class WorkerMemory
{
    public static void Report()
    {
        const int end = 201;
        var rows = new Scenario(Terrain.Maze, end).Rows();
        bool Open(int x, int y) => x >= 1 && x <= end && y >= 1 && y <= end && rows[y - 1][x - 1] == '.';
        AStarFinderReusable.PathFinderNodePassableHandler open = Open;
        var request = new PathFindInfo(new(1, 1), new(end, end), ServerHeuristic.Manhattan, Open, 0);

        Console.WriteLine("Finder,Workers,ConstructorBytes,RetainedBytesAfterLongMaze");
        Measure("Server", () => new ServerFinder(), f => f.FindPathHome(request, CancellationToken.None) != null);
        Measure("Original", () => new AStarFinderReusable(), f =>
            f.FindPath(1, 1, end, end, Heuristic.Manhattan, open, CancellationToken.None) != null);
        Measure("Optimal", () => new AStarFinderOptimal(), f =>
            f.FindPathDetailed(1, 1, end, end, open, MovementRules.AllowOrigin).Cost == 10800);
    }

    private static void Measure<T>(string name, Func<T> create, Func<T, bool> search) where T : class
    {
        // Initialize the runtime and thread pool before taking the first sample.
        Sample(1, create, search);
        foreach (int count in new[] { 1, 4, 5, 8 })
        {
            var (allocated, retained) = Sample(count, create, search);
            Console.WriteLine($"{name},{count},{allocated},{retained}");
        }
    }

    private static (long Allocated, long Retained) Sample<T>(int count, Func<T> create, Func<T, bool> search)
        where T : class
    {
        var workers = new T[count];
        long initial = GC.GetTotalMemory(true);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < count; i++) workers[i] = create();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Parallel.For(0, count, i =>
        {
            if (!search(workers[i])) throw new InvalidOperationException("Long-Maze search failed.");
        });
        // This process-wide estimate includes retained queue capacity and runtime noise.
        long retained = GC.GetTotalMemory(true) - initial;
        GC.KeepAlive(workers);
        return (allocated, retained);
    }
}
