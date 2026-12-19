namespace ClassLibraryAstar;

/// <summary>
/// Reusable minimum-cost search. Use one instance per worker, sequentially.
/// Do not start a search on the same instance from a callback.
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
        => Search(startX, startY, endX, endY, PathEstimate.Octile, MovementRules.Compatibility,
            passableHandler, cancellationToken).Path;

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
            heuristic == Heuristic.None ? PathEstimate.None : PathEstimate.Chebyshev,
            MovementRules.Compatibility, passableHandler, cancellationToken).Path;
    }

    /// <summary>
    /// Returns a status and, on success, the minimum cost and route. Invalid arguments
    /// take precedence over cancellation. Exceptions from callbacks propagate.
    /// </summary>
    public PathResult FindPathDetailed(int startX, int startY, int endX, int endY,
        AStarFinderReusable.PathFinderNodePassableHandler? passableHandler,
        MovementRules rules = MovementRules.Compatibility, PathEstimate estimate = PathEstimate.Octile,
        CancellationToken cancellationToken = default)
    {
        const MovementRules supported = MovementRules.AllowOrigin | MovementRules.RequireOpenStart |
                                        MovementRules.NoCornerCutting;
        if (passableHandler is null || (rules & ~supported) != 0 ||
            estimate is not (PathEstimate.Octile or PathEstimate.None or PathEstimate.Chebyshev))
            return new(PathStatus.InvalidInput);

        return Search(startX, startY, endX, endY, estimate, rules, passableHandler, cancellationToken,
            checkEarlyCancellation: true);
    }

    private PathResult Search(int startX, int startY, int endX, int endY,
        PathEstimate estimate, MovementRules rules, AStarFinderReusable.PathFinderNodePassableHandler passableHandler,
        CancellationToken cancellationToken, bool checkEarlyCancellation = false)
    {
        if (!Valid(startX, startY, rules) || !Valid(endX, endY, rules))
            return new(PathStatus.InvalidInput);
        // Legacy calls check a coincident endpoint before observing cancellation.
        if (checkEarlyCancellation && cancellationToken.IsCancellationRequested)
            return new(PathStatus.Cancelled);
        bool open = passableHandler(endX, endY);
        if (checkEarlyCancellation && cancellationToken.IsCancellationRequested)
            return new(PathStatus.Cancelled);
        if (!open)
            return new(PathStatus.NoPath);
        if (startX == endX && startY == endY)
            return new(Array.Empty<Tuple<int, int>>(), 0);
        if ((rules & MovementRules.RequireOpenStart) != 0 && !passableHandler(startX, startY))
            return new(cancellationToken.IsCancellationRequested ? PathStatus.Cancelled : PathStatus.NoPath);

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
                    return new(Backtrace(goal), current.G);

                // Each expansion needs one pass. Avoid retaining a second copy of the
                // iterator arguments for restarting an IEnumerable.
                using var neighbors = Neighbors(current, passableHandler, rules);
                while (neighbors.MoveNext())
                {
                    var next = neighbors.Current;
                    bool seen = (_parents[next.Index] >>> IndexBits) == _stamp;
                    if (seen && next.G >= _bestG[next.Index])
                        continue;

                    _parents[next.Index] = tag | current.Index;
                    _bestG[next.Index] = next.G;
                    if (!seen)
                        _onNewPoint?.Invoke(next.X, next.Y);

                    int h = estimate switch
                    {
                        PathEstimate.Octile => OctileCost(next.X, next.Y, endX, endY),
                        PathEstimate.Chebyshev => Straight * Heuristic.Chebyshev.Calculate(next.X, next.Y, endX, endY),
                        PathEstimate.None => 0,
                        _ => throw new ArgumentOutOfRangeException(nameof(estimate))
                    };
                    _open.Enqueue(next, next.G + h);
                }
            }
            return new(cancellationToken.IsCancellationRequested ? PathStatus.Cancelled : PathStatus.NoPath);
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

    private static bool Valid(int x, int y, MovementRules rules) =>
        (uint)x < HW && (uint)y < HW && (x != 0 || y != 0 || (rules & MovementRules.AllowOrigin) != 0);

    private static int Index(int x, int y) => (y << CoordinateBits) | x;

    private static readonly int[,] Directions =
    {
        { -1, -1 }, { 0, -1 }, { 1, -1 }, { -1, 0 },
        { 1, 0 }, { -1, 1 }, { 0, 1 }, { 1, 1 }
    };

    private static IEnumerator<Node> Neighbors(Node node,
        AStarFinderReusable.PathFinderNodePassableHandler passable, MovementRules rules)
    {
        for (int i = 0; i < 8; i++)
        {
            int dx = Directions[i, 0], dy = Directions[i, 1];
            int x = node.X + dx, y = node.Y + dy;
            if (!Valid(x, y, rules) || !passable(x, y))
                continue;
            bool diagonal = dx != 0 && dy != 0;
            if (diagonal && (rules & MovementRules.NoCornerCutting) != 0 &&
                (!Valid(x, node.Y, rules) || !Valid(node.X, y, rules) ||
                 !passable(x, node.Y) || !passable(node.X, y)))
                continue;
            yield return new Node(Index(x, y), node.G + (diagonal ? Diagonal : Straight));
        }
    }

    private readonly record struct Node(int Index, int G)
    {
        public int X => Index & (HW - 1);
        public int Y => Index >> CoordinateBits;
    }
}
