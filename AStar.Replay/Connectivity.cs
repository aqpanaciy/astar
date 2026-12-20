namespace AStar.Replay;

// Immutable eight-neighbor components. A blocked origin can leave via any open neighbor.
public sealed class Connectivity
{
    private readonly int[] labels;
    private readonly int size;
    public int Components { get; private set; }

    public Connectivity(int size, Func<int, int, bool> open)
    {
        this.size = size;
        labels = new int[checked(size * size)];
        var queue = new Queue<int>();
        for (int i = 0; i < labels.Length; i++)
            if (!open(i % size, i / size)) labels[i] = -1;

        for (int i = 0; i < labels.Length; i++)
        {
            if (labels[i] != 0) continue;
            labels[i] = ++Components;
            queue.Enqueue(i);
            while (queue.TryDequeue(out int cell))
            {
                int x = cell % size, y = cell / size;
                for (int b = Math.Max(0, y - 1); b <= Math.Min(size - 1, y + 1); b++)
                for (int a = Math.Max(0, x - 1); a <= Math.Min(size - 1, x + 1); a++)
                {
                    int next = b * size + a;
                    if (labels[next] != 0) continue;
                    labels[next] = Components;
                    queue.Enqueue(next);
                }
            }
        }
    }

    private int Label(int x, int y) =>
        (uint)x < size && (uint)y < size ? labels[y * size + x] : -1;

    public bool CanReach(int x, int y, int gx, int gy)
    {
        int goal = Label(gx, gy);
        if (goal < 1 || (uint)x >= size || (uint)y >= size) return false;
        int start = Label(x, y);
        if (start > 0) return start == goal;
        for (int b = y - 1; b <= y + 1; b++)
        for (int a = x - 1; a <= x + 1; a++)
            if (Label(a, b) == goal) return true;
        return false;
    }
}
