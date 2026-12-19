using AStar.Maps;
using ClassLibraryAstar;
using ProgramAstar;
using SkiaSharp;
using Xunit;

namespace AStar.Tests;

public sealed class TerrainTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("astar-");
    private const int Size = TerrainMap.Size;
    private string FileName(string name) => Path.Combine(directory.FullName, name);
    public void Dispose() => directory.Delete(recursive: true);

    [Fact]
    public void LayersUseRowMajorCoordinatesLowByteFlagsAndStrictSlopeLimit()
    {
        var data = new byte[Size * Size * 2];
        data[2 * (7 * Size + 13)] = 8;
        data[2 * (13 * Size + 7) + 1] = 255;
        data[2 * (Size - 1)] = 2;
        File.WriteAllBytes(FileName("blocks.0022.bin"), data);
        Array.Clear(data);
        // Two 2x2 patches with integer heights (2,3,0,0) and (1,4,0,0).
        data[2 * (10 * Size + 30)] = 95;
        data[2 * (10 * Size + 31)] = 96;
        data[2 * (20 * Size + 30)] = 32;
        data[2 * (20 * Size + 31)] = 128;
        data[^1] = 42;
        File.WriteAllBytes(FileName("altitude.0022.bin"), data);

        var map = TerrainMap.LoadLayers(directory.FullName, "0022");
        Assert.False(map.Open(13, 7));
        Assert.True(map.Open(7, 13));
        Assert.False(map.Open(2047, 0));
        Assert.True(map.Open(0, 2047));
        Assert.True(map.Open(2047, 2047));
        Assert.True(map.Open(30, 10)); // slope 14
        Assert.False(map.Open(30, 20)); // slope 16
    }

    [Fact]
    public void RejectsMalformedMasksAndLayers()
    {
        var file = FileName("blocks.0000.bin");
        File.WriteAllBytes(file, [1]);
        Assert.Throws<InvalidDataException>(() => TerrainMap.LoadMask(file));
        Assert.Throws<InvalidDataException>(() => TerrainMap.LoadLayers(directory.FullName, "0000"));
        var data = new byte[Size * Size];
        data[^1] = 2;
        File.WriteAllBytes(file, data);
        Assert.Throws<InvalidDataException>(() => TerrainMap.LoadMask(file));
    }

    [Fact]
    public void PngMarksExactlyTheReturnedRouteIncludingEndpoints()
    {
        var data = new byte[Size * Size];
        for (int x = 5; x <= 20; x++) data[9 * Size + x] = 1;
        data[10 * Size + 19] = 1;
        data[15 * Size + 13] = 1;
        var file = FileName("test.mask");
        File.WriteAllBytes(file, data);
        var map = TerrainMap.LoadMask(file);
        var visited = new List<GridPoint>();
        var finder = new AStarFinderOptimal((x, y) => visited.Add(new(x, y)));
        var result = finder.FindPathDetailed(5, 9, 20, 9, map.Open, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(result.Path);
        var png = FileName("test.png");
        Demo.SavePng(png, map, visited, result.Path);
        using var bitmap = SKBitmap.Decode(png);
        Assert.Equal((Size, Size), (bitmap.Width, bitmap.Height));
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(19, 10));
        Assert.Equal(SKColors.Lime, bitmap.GetPixel(13, 15));
        Assert.Equal(SKColors.Yellow, bitmap.GetPixel(15, 13));
        var red = new HashSet<GridPoint>();
        var pixels = bitmap.Pixels;
        for (int i = 0; i < pixels.Length; i++)
            if (pixels[i] == SKColors.Red) red.Add(new GridPoint(i % Size, i / Size));
        Assert.True(red.SetEquals(result.Path));
    }

    [Fact]
    public void SeedIsReproducibleAndEndpointsAreOpen()
    {
        GridPoint from = new(7, 5), to = new(16, 30);
        var map = TerrainMap.Generate(42, from, to);
        Assert.True(map.Open(7, 5) && map.Open(16, 30));
        Assert.Equal(map.Fingerprint, TerrainMap.Generate(42, from, to).Fingerprint);
        Assert.NotEqual(map.Fingerprint, TerrainMap.Generate(43, from, to).Fingerprint);
    }
}
