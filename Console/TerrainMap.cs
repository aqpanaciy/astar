using System.Buffers.Binary;
using System.Security.Cryptography;
using ClassLibraryAstar;

namespace AStar.Maps;

public sealed class TerrainMap
{
    public const int Size = AStarFinderReusable.HW;
    private const int Count = Size * Size;
    private readonly byte[] cells;

    private TerrainMap(byte[] cells) => this.cells = cells;

    public bool Open(int x, int y) => cells[y * Size + x] != 0;
    public string Fingerprint => Convert.ToHexString(SHA256.HashData(cells));

    public static TerrainMap Generate(int seed, GridPoint start, GridPoint end)
    {
        var random = new Random(seed);
        var data = new byte[Count];
        for (int i = 0; i < Count; i++)
            data[i] = (byte)(random.NextDouble() < 0.65 ? 1 : 0);
        data[start.Y * Size + start.X] = data[end.Y * Size + end.X] = 1;
        return new TerrainMap(data);
    }

    private static byte[] Read(string path, int length)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length != length)
            throw new InvalidDataException($"Expected {length} bytes in {path}.");
        var data = new byte[length];
        stream.ReadExactly(data);
        return data;
    }

    public static TerrainMap LoadMask(string path)
    {
        var data = Read(path, Count);
        if (data.Any(value => value > 1))
            throw new InvalidDataException("A mask must contain only 0 (blocked) and 1 (open).");
        return new TerrainMap(data);
    }

    public static TerrainMap LoadLayers(string directory, string id)
    {
        if (id.Length != 4 || !id.All(char.IsAsciiDigit))
            throw new ArgumentException("Expected a four-digit map ID.");
        var blocks = Read(Path.Combine(directory, $"blocks.{id}.bin"), Count * 2);
        var altitude = Read(Path.Combine(directory, $"altitude.{id}.bin"), Count * 2);
        var cells = new byte[Count];
        int Height(int index) => BinaryPrimitives.ReadUInt16LittleEndian(altitude.AsSpan(index * 2)) >> 5;

        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            int p = y * Size + x;
            if (blocks[2 * p] != 0) continue; // Low byte: flags. High byte: height.
            int right = x == Size - 1 ? 0 : 1;
            int down = y == Size - 1 ? 0 : Size;
            int a = Height(p), b = Height(p + right), c = Height(p + down + right), d = Height(p + down);
            int center = (a + b + c + d) >> 2;
            int top = (a + b) >> 1;
            // Match SlopeLayer.CalculateSlope, including its use of top in the last midpoint.
            int slope = 2 * (Math.Abs(center - a) + Math.Abs(center - b) +
                Math.Abs(center - c) + Math.Abs(center - d) + Math.Abs(center - top) +
                Math.Abs(center - ((b + c) >> 1)) + Math.Abs(center - ((c + d) >> 1)) +
                Math.Abs(center - ((d + top) >> 1)));
            if (slope < 16) cells[p] = 1;
        }
        return new TerrainMap(cells);
    }
}
