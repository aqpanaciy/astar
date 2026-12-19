namespace ClassLibraryAstar;

/// <summary>Independent movement options for a single search.</summary>
[Flags]
public enum MovementRules
{
    /// <summary>Reserve (0,0), allow leaving a blocked start and allow diagonal corner cutting.</summary>
    Compatibility = 0,
    /// <summary>Use the server's coordinate range, including (0,0).</summary>
    AllowOrigin = 1,
    /// <summary>Reject a blocked start even when it differs from the goal.</summary>
    RequireOpenStart = 2,
    /// <summary>Both orthogonal neighbors must be open for a diagonal move.</summary>
    NoCornerCutting = 4
}

public enum PathEstimate { Octile, None, Chebyshev }

public enum PathStatus { InvalidInput, Found, NoPath, Cancelled }

/// <summary>One grid coordinate stored inline in a detailed route.</summary>
public readonly record struct GridPoint(int X, int Y);

/// <summary>Only Found has a path and a cost. A zero-length trip has an empty path and cost zero.</summary>
public readonly struct PathResult
{
    public PathStatus Status { get; }
    public GridPoint[]? Path { get; }
    public int? Cost { get; }

    internal PathResult(PathStatus status) => Status = status;

    internal PathResult(GridPoint[] path, int cost)
    {
        Status = PathStatus.Found;
        Path = path;
        Cost = cost;
    }
}
