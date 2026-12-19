namespace ClassLibraryAstar;

/// <summary>
/// Reusable minimum-cost search on the baseline grid. Use one instance per worker.
/// The passability callback must describe a stable map throughout the search.
/// </summary>
public sealed class AStarFinderOptimal
{
    public const int HW = AStarFinderReusable.HW;
    private const int CoordinateBits = 11;
    private const int IndexBits = 2 * CoordinateBits;
    private const int IndexMask = HW * HW - 1;
    private const int StampLimit = 1 << (32 - IndexBits);
    private const int Straight = 10;
    private const int Diagonal = 14;

    private readonly int[] _parents = new int[HW * HW];
    private readonly int[] _bestG = new int[HW * HW];
    private readonly PriorityQueue<Node, int> _open = new(500);
    private readonly Action<int, int>? _onNewPoint;
    private int _stamp;

    /// <param name="onNewPoint">Called on first discovery of each cell except the start.</param>
    public AStarFinderOptimal(Action<int, int>? onNewPoint = null)
    {
        _onNewPoint = onNewPoint;
    }

    /// <summary>Exact cost on an obstacle-free grid, in the same units as G.</summary>
    public static int OctileCost(int x, int y, int endX, int endY)
    {
        int dx = Math.Abs(x - endX), dy = Math.Abs(y - endY);
        return Straight * Math.Max(dx, dy) + (Diagonal - Straight) * Math.Min(dx, dy);
    }

    /// <summary>Finds a minimum-cost path using the octile distance.</summary>
    public Tuple<int, int>[]? FindPath(int startX, int startY, int endX, int endY,
        AStarFinderReusable.PathFinderNodePassableHandler passableHandler, CancellationToken cancellationToken)
        => Search(startX, startY, endX, endY, Estimate.Octile, passableHandler, cancellationToken);

    private enum Estimate { None, Chebyshev, Octile }

    /// <summary>
    /// Returns both endpoints in traversal order, an empty array for a passable
    /// start equal to the goal, or null for invalid, unreachable or cancelled searches.
    /// </summary>
    /// <exception cref="ArgumentException">Only None and Chebyshev are supported.</exception>
    public Tuple<int, int>[]? FindPath(int startX, int startY, int endX, int endY,
        Heuristic heuristic, AStarFinderReusable.PathFinderNodePassableHandler passableHandler,
        CancellationToken cancellationToken)
    {
        if (heuristic != Heuristic.None && heuristic != Heuristic.Chebyshev)
            throw new ArgumentException("Expected Heuristic.None or Heuristic.Chebyshev.", nameof(heuristic));

        return Search(startX, startY, endX, endY,
            heuristic == Heuristic.None ? Estimate.None : Estimate.Chebyshev, passableHandler, cancellationToken);
    }

    private Tuple<int, int>[]? Search(int startX, int startY, int endX, int endY,
        Estimate estimate, AStarFinderReusable.PathFinderNodePassableHandler passableHandler,
        CancellationToken cancellationToken)
    {
        if (!Valid(startX, startY) || !Valid(endX, endY) || !passableHandler(endX, endY))
            return null;
        if (startX == endX && startY == endY)
            return Array.Empty<Tuple<int, int>>();

        if (++_stamp == StampLimit)
        {
            // A G score is valid only when its parent carries the current stamp.
            Array.Clear(_parents);
            _stamp = 1;
        }

        int tag = _stamp << IndexBits;
        int start = Index(startX, startY);
        int goal = Index(endX, endY);
        _parents[start] = tag | start;
        _bestG[start] = 0;
        _open.Enqueue(new Node(start, 0), 0);
        try
        {
            while (_open.TryDequeue(out var current, out _) && !cancellationToken.IsCancellationRequested)
            {
                // A cheaper entry for this cell superseded the queued one.
                if (current.G != _bestG[current.Index])
                    continue;
                if (current.Index == goal)
                    return Backtrace(goal);

                foreach (var next in Neighbors(current, passableHandler))
                {
                    bool seen = (_parents[next.Index] >>> IndexBits) == _stamp;
                    if (seen && next.G >= _bestG[next.Index])
                        continue;

                    _parents[next.Index] = tag | current.Index;
                    _bestG[next.Index] = next.G;
                    if (!seen)
                        _onNewPoint?.Invoke(next.X, next.Y);

                    int h = estimate switch
                    {
                        Estimate.Octile => OctileCost(next.X, next.Y, endX, endY),
                        Estimate.Chebyshev => Straight * Heuristic.Chebyshev.Calculate(next.X, next.Y, endX, endY),
                        Estimate.None => 0,
                        _ => throw new ArgumentOutOfRangeException(nameof(estimate))
                    };
                    _open.Enqueue(next, next.G + h);
                }
            }
            return null;
        }
        finally
        {
            _open.Clear();
        }
    }

    private Tuple<int, int>[] Backtrace(int index)
    {
        var path = new Stack<Tuple<int, int>>();
        while (true)
        {
            path.Push(Tuple.Create(index & (HW - 1), index >> CoordinateBits));
            int parent = _parents[index] & IndexMask;
            if (index == parent)
                return path.ToArray();
            index = parent;
        }
    }

    private static bool Valid(int x, int y) =>
        (uint)x < HW && (uint)y < HW && (x != 0 || y != 0);

    private static int Index(int x, int y) => (y << CoordinateBits) | x;

    private static readonly int[,] Directions =
    {
        { -1, -1 }, { 0, -1 }, { 1, -1 }, { -1, 0 },
        { 1, 0 }, { -1, 1 }, { 0, 1 }, { 1, 1 }
    };

    private static IEnumerable<Node> Neighbors(Node node,
        AStarFinderReusable.PathFinderNodePassableHandler passable)
    {
        for (int i = 0; i < 8; i++)
        {
            int dx = Directions[i, 0], dy = Directions[i, 1];
            int x = node.X + dx, y = node.Y + dy;
            if (Valid(x, y) && passable(x, y))
                yield return new Node(Index(x, y), node.G + (dx == 0 || dy == 0 ? Straight : Diagonal));
        }
    }

    private readonly record struct Node(int Index, int G)
    {
        public int X => Index & (HW - 1);
        public int Y => Index >> CoordinateBits;
    }
}
