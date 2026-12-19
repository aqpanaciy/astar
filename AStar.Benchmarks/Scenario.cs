namespace AStar.Benchmarks;

public enum Terrain { Empty, Random10, Random30, Random45, Wall, Maze, Unreachable }

public sealed record Scenario(Terrain Terrain, int Size, uint Seed = 0)
{
    public static IEnumerable<Scenario> All =>
        from size in new[] { 25, 201 }
        from terrain in Enum.GetValues<Terrain>()
        select new Scenario(terrain, size, terrain switch
        {
            Terrain.Random30 when size == 25 => 43u,
            Terrain.Random45 when size == 25 => 44u,
            Terrain.Random10 or Terrain.Random30 or Terrain.Random45 => 42u,
            _ => 0u
        });

    public override string ToString() => $"{(Size == 25 ? "Short" : "Long")}-{Terrain}";

    // Row-major generation with a fixed 32-bit LCG, independent of System.Random.
    public string[] Rows()
    {
        uint state = Seed;
        bool Blocked(int percent)
        {
            state = unchecked(1664525u * state + 1013904223u);
            return (ulong)state * 100 < ((ulong)percent << 32);
        }

        var rows = new string[Size];
        int spacing = Size / 5;
        for (int y = 0; y < Size; y++)
        {
            var row = new char[Size];
            for (int x = 0; x < Size; x++)
            {
                bool blocked = Terrain switch
                {
                    Terrain.Empty => false,
                    Terrain.Random10 => Blocked(10),
                    Terrain.Random30 => Blocked(30),
                    Terrain.Random45 => Blocked(45),
                    Terrain.Wall => x == Size / 2 && y != 0,
                    Terrain.Maze => x > 0 && x < Size - 1 && x % spacing == 0 &&
                        y != ((x / spacing) % 2 == 1 ? Size - 1 : 0),
                    Terrain.Unreachable => x == Size / 2,
                    _ => throw new ArgumentOutOfRangeException()
                };
                row[x] = blocked ? '#' : '.';
            }
            if (y == 0) row[0] = '.';
            if (y == Size - 1) row[^1] = '.';
            rows[y] = new string(row);
        }
        return rows;
    }
}
