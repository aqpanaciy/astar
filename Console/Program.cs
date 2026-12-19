using AStar.Maps;
using ClassLibraryAstar;
using System.Diagnostics;
using System.Globalization;
using SkiaSharp;

namespace ProgramAstar;

public static class Demo
{
    private const string Usage = """
        Usage: Console [--layers DIR --map 0022 | --mask FILE | --seed 42]
          [--start X,Y] [--end X,Y] [--repeat 5] [--png output.png]
          [--algorithm optimal|original] [--heuristic NAME]
        optimal: octile (default), chebyshev, none
        original: manhattan (default), euclidean, chebyshev, none
        Coordinates: 0..2047, excluding 0,0. Defaults: 100,100 to 300,300.
        """;

    public static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args is ["--help"]) { Console.WriteLine(Usage); return 0; }
        try
        {
            Run(args);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(ex.Message);
            Console.Error.WriteLine(Usage);
            return 2;
        }
    }

    private static GridPoint Point(string value)
    {
        if (value.Split(',') is [var a, var b] && int.TryParse(a, out int x) && int.TryParse(b, out int y)
            && (uint)x < TerrainMap.Size && (uint)y < TerrainMap.Size && (x != 0 || y != 0))
            return new(x, y);
        throw new ArgumentException($"Invalid endpoint: {value}");
    }

    private static void Run(string[] args)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i += 2)
            if (i + 1 == args.Length || !options.TryAdd(args[i], args[i + 1]))
                throw new ArgumentException($"Missing value or duplicate option: {args[i]}");

        string? Take(string key) => options.Remove(key, out var value) ? value : null;
        var start = Point(Take("--start") ?? "100,100");
        var end = Point(Take("--end") ?? "300,300");
        var png = Take("--png") ?? "output.png";
        if (!png.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Expected a .png output file.");
        if (!int.TryParse(Take("--repeat") ?? "5", out int repeat) || repeat is < 1 or > 1000000)
            throw new ArgumentException("Repeat must be in 1..1000000.");
        string algorithm = Take("--algorithm") ?? "optimal";
        string heuristic = Take("--heuristic") ?? (algorithm == "optimal" ? "octile" : "manhattan");
        string? layers = Take("--layers"), id = Take("--map"), mask = Take("--mask"), seed = Take("--seed");
        if (options.Count != 0) throw new ArgumentException($"Unknown option: {options.Keys.First()}");
        TerrainMap map;
        string source;
        if (layers != null && id != null && mask == null && seed == null)
        {
            map = TerrainMap.LoadLayers(layers, id);
            source = $"map={id} flags=0 slope<16";
        }
        else if (mask != null && layers == null && id == null && seed == null)
        {
            map = TerrainMap.LoadMask(mask);
            source = $"mask={mask}";
        }
        else if (mask == null && layers == null && id == null && int.TryParse(seed ?? "42", out int number))
        {
            map = TerrainMap.Generate(number, start, end);
            source = $"seed={number}";
        }
        else throw new ArgumentException("Choose one valid map source.");

        Console.WriteLine($"{source} sha256={map.Fingerprint}");
        Console.WriteLine($"{algorithm}/{heuristic} start={start.X},{start.Y} end={end.X},{end.Y} repeat={repeat}");
        var visited = new HashSet<GridPoint>();
        void Discover(int x, int y) => visited.Add(new(x, y));
        AStarFinderReusable.PathFinderNodePassableHandler open = map.Open;
        GridPoint[]? path;
        if (algorithm == "optimal")
        {
            var estimate = heuristic switch
            {
                "octile" => PathEstimate.Octile,
                "chebyshev" => PathEstimate.Chebyshev,
                "none" => PathEstimate.None,
                _ => throw new ArgumentException("Unsupported optimal heuristic.")
            };
            PathResult Search(AStarFinderOptimal finder) =>
                finder.FindPathDetailed(start.X, start.Y, end.X, end.Y, open, estimate: estimate);
            path = Search(new AStarFinderOptimal(Discover)).Path;
            var worker = new AStarFinderOptimal();
            Measure(() => Search(worker), repeat);
        }
        else if (algorithm == "original")
        {
            var estimate = heuristic switch
            {
                "manhattan" => Heuristic.Manhattan,
                "euclidean" => Heuristic.Euclidean,
                "chebyshev" => Heuristic.Chebyshev,
                "none" => Heuristic.None,
                _ => throw new ArgumentException("Unsupported original heuristic.")
            };
            Tuple<int, int>[]? Search(AStarFinderReusable finder) =>
                finder.FindPath(start.X, start.Y, end.X, end.Y, estimate, open, CancellationToken.None);
            path = Search(new AStarFinderReusable(Discover))?.Select(p => new GridPoint(p.Item1, p.Item2)).ToArray();
            var worker = new AStarFinderReusable();
            Measure(() => Search(worker), repeat);
        }
        else throw new ArgumentException("Unknown algorithm.");

        int cost = 0;
        if (path != null)
            for (int i = 1; i < path.Length; i++)
                cost += path[i].X == path[i - 1].X || path[i].Y == path[i - 1].Y ? 10 : 14;
        Console.WriteLine($"status={(path == null ? "NoPath" : "Found")} points={path?.Length ?? 0} " +
            $"cost={(path == null ? "n/a" : cost.ToString())} discovered={visited.Count}");
        SavePng(png, map, visited, path);
        Console.WriteLine($"{png} | green: open, yellow: blocked, blue: discovered, red: route");
    }

    private static void Measure<T>(Func<T> search, int repeat)
    {
        search();
        var times = new double[repeat];
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < repeat; i++)
        {
            long start = Stopwatch.GetTimestamp();
            search();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Array.Sort(times);
        double median = (times[(repeat - 1) / 2] + times[repeat / 2]) / 2;
        Console.WriteLine($"median_us={median:F2} p95_us={times[(int)Math.Ceiling(0.95 * repeat) - 1]:F2} bytes/query={(double)bytes / repeat:F1}");
    }

    public static void SavePng(string file, TerrainMap map, IEnumerable<GridPoint> visited, GridPoint[]? path)
    {
        const int size = TerrainMap.Size;
        using var bitmap = new SKBitmap(size, size);
        var pixels = new SKColor[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            pixels[y * size + x] = map.Open(x, y) ? SKColors.Lime : SKColors.Yellow;
        foreach (var p in visited) pixels[p.Y * size + p.X] = SKColors.Blue;
        if (path != null)
            foreach (var p in path) pixels[p.Y * size + p.X] = SKColors.Red;
        bitmap.Pixels = pixels;
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(file);
        encoded.SaveTo(stream);
    }
}
