using AStar.Maps;
using AStar.Replay;
using ClassLibraryAstar;
using Perpetuum.Services.PathFind;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using Server = Perpetuum.PathFinders.AStarFinderReusable;
using Heuristic = Perpetuum.PathFinders.Heuristic;

namespace AStar.Replay;

public static class ReplayRunner
{
    public static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        return Run(args);
    }

    public static int Run(string[] args)
    {
        if (args.Length != 2 && args.Length != 4)
        {
            Console.Error.WriteLine("Usage: AStar.Replay <capture-folder> <new-results.csv> [fixture-zone fixture.mask]");
            return 2;
        }

        var folder = args[0];
        int? fixtureZone = args.Length == 4 ? int.Parse(args[2]) : null;
        using var input = File.OpenText(Path.Combine(folder, "requests.csv"));
        if (input.ReadLine() != "id,submittedTicks,zone,x,y,goalX,goalY,profile,revision,reason,expanded,outcome,worker,queueTicks,primaryTicks,fallbackTicks,responseTicks,manhattan")
            throw new InvalidDataException("Unexpected capture format.");

        using var output = new StreamWriter(new FileStream(args[1], FileMode.CreateNew));
        output.WriteLine("id,submittedTicks,zone,profile,revision,reason,expanded,connected,serverCost,optimalCost,serverUs,optimalUs,serverBytes,optimalBytes");
        var server = new Server();
        var optimal = new AStarFinderOptimal();
        var maps = new Dictionary<string, (TerrainMap Map, Connectivity Index)>();
        int pairs = 0, shorter = 0, disagreements = 0, drift = 0, disconnected = 0, missing = 0, excluded = 0;
        double indexMs = 0;
        int builds = 0;
        while (input.ReadLine() is { } line)
        {
            var fields = line.Split(',');
            if (fields.Length != 18) throw new InvalidDataException("Incomplete request row.");
            int Number(int i) => int.Parse(fields[i]);
            int zone = Number(2), profile = Number(7);
            long revision = long.Parse(fields[8]);
            if (fields[11] is not ("Found" or "FallbackFound" or "NoPath") || !bool.Parse(fields[17]))
            {
                excluded++;
                continue;
            }
            string path;
            if (profile == 0 && fixtureZone == zone) path = args[3];
            else if (profile > 0 && revision >= 0) path = Path.Combine(folder, $"{profile}-{revision}.mask");
            else { missing++; continue; }

            if (!maps.TryGetValue(path, out var entry))
            {
                if (!File.Exists(path)) { missing++; continue; }
                if (maps.Count == 8) maps.Remove(maps.Keys.First());
                var map = TerrainMap.LoadMask(path);
                long start = Stopwatch.GetTimestamp();
                entry = (map, new Connectivity(TerrainMap.Size, map.Open));
                indexMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                builds++;
                maps.Add(path, entry);
            }

            int x = Number(3), y = Number(4), gx = Number(5), gy = Number(6);
            bool connected = entry.Index.CanReach(x, y, gx, gy);
            var request = new PathFindInfo(new(x, y), new(gx, gy), Heuristic.Manhattan, entry.Map.Open, zone);
            AStarFinderReusable.PathFinderNodePassableHandler open = entry.Map.Open;
            Point[]? ServerSearch() => server.FindPathHome(request, CancellationToken.None);
            PathResult OptimalSearch() => optimal.FindPathDetailed(x, y, gx, gy, open, MovementRules.AllowOrigin, PathEstimate.Octile);
            if (pairs == 0)
            {
                ServerSearch();
                OptimalSearch();
            }

            // Alternate order. Exclude input parsing, component lookup and route scoring.
            (Point[]? Value, double Us, long Bytes) baseline;
            (PathResult Value, double Us, long Bytes) candidate;
            if (pairs % 2 == 0)
            {
                baseline = Measure(ServerSearch);
                candidate = Measure(OptimalSearch);
            }
            else
            {
                candidate = Measure(OptimalSearch);
                baseline = Measure(ServerSearch);
            }
            int? cost = Cost(baseline.Value);
            int? best = candidate.Value.Cost;
            if (connected != cost.HasValue || connected != best.HasValue || best > cost) disagreements++;
            if (cost.HasValue != (fields[9] == "Found")) drift++;
            if (best < cost) shorter++;
            if (!connected && fields[9] == "Exhausted") disconnected++;
            pairs++;
            output.WriteLine($"{fields[0]},{fields[1]},{zone},{profile},{revision},{fields[9]},{fields[10]},{connected},{cost},{best},{baseline.Us:F3},{candidate.Us:F3},{baseline.Bytes},{candidate.Bytes}");
        }
        Console.WriteLine($"pairs={pairs} missingMask={missing} excluded={excluded} shorter={shorter} disagreements={disagreements} captureDrift={drift} disconnectedExhausted={disconnected} indexBuilds={builds} indexMs={indexMs:F1} fixture={fixtureZone.HasValue}");
        return pairs > 0 && disagreements == 0 && drift == 0 ? 0 : 1;
    }

    private static (T, double, long) Measure<T>(Func<T> search)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        T value = search();
        return (value, Stopwatch.GetElapsedTime(start).TotalMicroseconds, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static int? Cost(Point[]? path)
    {
        if (path == null) return null;
        int cost = 0;
        for (int i = 1; i < path.Length; i++)
            cost += path[i].X == path[i-1].X || path[i].Y == path[i-1].Y ? 10 : 14;
        return cost;
    }

}
