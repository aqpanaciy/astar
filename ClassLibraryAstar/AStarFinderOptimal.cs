namespace ClassLibraryAstar;

/// <summary>
/// Reusable minimum-cost search. Use one instance per worker, sequentially.
/// Do not start a search on the same instance from a callback.
/// The passability callback must describe a stable map throughout the search.
/// </summary>
public sealed class AStarFinderOptimal
{
    public const int HW = AStarFinderReusable.HW;
    // Packed parent, high to low: search stamp (10), Y (11), X (11).
    private const int CoordinateBits = 11;
    private const int CoordinateMask = (1 << CoordinateBits) - 1;
    private const int IndexBits = 2 * CoordinateBits;
    private const int IndexMask = (1 << IndexBits) - 1;
    private const int StampMask = ~IndexMask;
    private const int StampLimit = 1 << (sizeof(int) * 8 - IndexBits);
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
        => FindTuplePath(startX, startY, endX, endY, PathEstimate.Octile, passableHandler, cancellationToken);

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

        return FindTuplePath(startX, startY, endX, endY,
            heuristic == Heuristic.None ? PathEstimate.None : PathEstimate.Chebyshev,
            passableHandler, cancellationToken);
    }

    private Tuple<int, int>[]? FindTuplePath(int startX, int startY, int endX, int endY,
        PathEstimate estimate, AStarFinderReusable.PathFinderNodePassableHandler passableHandler,
        CancellationToken cancellationToken)
    {
        var outcome = Search(startX, startY, endX, endY, estimate, MovementRules.Compatibility,
            passableHandler, cancellationToken);
        if (outcome.Status != PathStatus.Found) return null;
        return outcome.Cost == 0 ? Array.Empty<Tuple<int, int>>() :
            Backtrace(Index(endX, endY), static (x, y) => Tuple.Create(x, y));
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

        var outcome = Search(startX, startY, endX, endY, estimate, rules, passableHandler, cancellationToken,
            checkEarlyCancellation: true);
        if (outcome.Status != PathStatus.Found) return new(outcome.Status);
        var path = outcome.Cost == 0 ? Array.Empty<GridPoint>() :
            Backtrace(Index(endX, endY), static (x, y) => new GridPoint(x, y));
        return new(path, outcome.Cost);
    }

    private readonly record struct SearchOutcome(PathStatus Status, int Cost = 0);

    private SearchOutcome Search(int startX, int startY, int endX, int endY,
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
            return new(PathStatus.Found);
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
                    return new(PathStatus.Found, current.G);

                int cx = current.X, cy = current.Y;
                for (int i = 0; i < 8; i++)
                {
                    int dx = Directions[i, 0], dy = Directions[i, 1];
                    int x = cx + dx, y = cy + dy;
                    if (!Valid(x, y, rules) || !passableHandler(x, y))
                        continue;
                    bool diagonal = dx != 0 && dy != 0;
                    if (diagonal && (rules & MovementRules.NoCornerCutting) != 0 &&
                        (!Valid(x, cy, rules) || !Valid(cx, y, rules) ||
                         !passableHandler(x, cy) || !passableHandler(cx, y)))
                        continue;

                    var next = new Node(Index(x, y), current.G + (diagonal ? Diagonal : Straight));
                    bool seen = (_parents[next.Index] & StampMask) == tag;
                    if (seen && next.G >= _bestG[next.Index])
                        continue;

                    _parents[next.Index] = tag | current.Index;
                    _bestG[next.Index] = next.G;
                    if (!seen)
                        _onNewPoint?.Invoke(x, y);

                    int h = estimate switch
                    {
                        PathEstimate.Octile => OctileCost(x, y, endX, endY),
                        PathEstimate.Chebyshev => Straight * Heuristic.Chebyshev.Calculate(x, y, endX, endY),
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

    private T[] Backtrace<T>(int index, Func<int, int, T> create)
    {
        // Each parent has a lower G until the start points to itself.
        int length = 1;
        int cursor = index;
        while (true)
        {
            int parent = _parents[cursor] & IndexMask;
            if (cursor == parent) break;
            cursor = parent;
            length++;
        }

        var path = new T[length];
        for (int i = length - 1; i >= 0; i--)
        {
            path[i] = create(index & CoordinateMask, index >> CoordinateBits);
            index = _parents[index] & IndexMask;
        }
        return path;
    }

    private static bool Valid(int x, int y, MovementRules rules) =>
        (uint)x < HW && (uint)y < HW && (x != 0 || y != 0 || (rules & MovementRules.AllowOrigin) != 0);

    private static int Index(int x, int y) => (y << CoordinateBits) | x;

    private static readonly int[,] Directions =
    {
        { -1, -1 }, { 0, -1 }, { 1, -1 }, { -1, 0 },
        { 1, 0 }, { -1, 1 }, { 0, 1 }, { 1, 1 }
    };

    private readonly record struct Node(int Index, int G)
    {
        public int X => Index & CoordinateMask;
        public int Y => Index >> CoordinateBits;
    }
}
