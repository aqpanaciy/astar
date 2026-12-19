using ClassLibraryAstar;
using Xunit;

namespace AStar.Tests;

public sealed class PathStorageTests
{
    [Fact]
    public void FullWidthSnakeSurvivesLongBacktraceAndFinderReuse()
    {
        const int rows = 32;
        const int last = AStarFinderOptimal.HW - 1;
        const int bottom = (rows - 1) * 2;
        const int steps = rows * last + bottom;
        static bool Open(int x, int y) =>
            y <= bottom && (y % 2 == 0 || x == (y % 4 == 1 ? last : 0));
        var finder = new AStarFinderOptimal();
        var token = TestContext.Current.CancellationToken;
        var result = finder.FindPathDetailed(0, 0, 0, bottom, Open,
            MovementRules.AllowOrigin | MovementRules.NoCornerCutting, cancellationToken: token);
        Assert.Equal(PathStatus.Found, result.Status);
        Assert.Equal(steps * 10, result.Cost);
        Assert.NotNull(result.Path);
        Assert.Equal(steps + 1, result.Path.Length);
        Assert.Equal(14, finder.FindPathDetailed(1, 1, 2, 2, (_, _) => true, cancellationToken: token).Cost);
        for (int i = 0; i <= steps; i++)
        {
            int row = i / (last + 2), offset = i % (last + 2);
            int x = Math.Min(offset, last);
            int y = row * 2 + (offset > last ? 1 : 0);
            Assert.Equal(new GridPoint(row % 2 == 0 ? x : last - x, y), result.Path[i]);
        }
    }

    [Fact]
    public void PackedParentsRoundTripAcrossThreeStampResets()
    {
        var finder = new AStarFinderOptimal();
        var token = TestContext.Current.CancellationToken;
        for (int i = 0; i < 3 * 1023 + 1; i++)
        {
            // Leave stamp 1 untouched until rollover so a missing clear would
            // suppress the next visit. Stamp 1023 packs all bits into the parent.
            int stamp = i % 1023 + 1;
            var (x, y) = stamp switch
            {
                1 => (1024, 1024),
                511 => (2047, 0),
                512 or 1023 => (2047, 2047),
                513 => (0, 2047),
                _ => (0, 0)
            };
            var result = finder.FindPathDetailed(x, y, x ^ 1, y ^ 1, (_, _) => true,
                MovementRules.AllowOrigin, cancellationToken: token);
            Assert.Equal(14, result.Cost);
            Assert.NotNull(result.Path);
            Assert.Equal(new GridPoint(x, y), result.Path[0]);
            Assert.Equal(new GridPoint(x ^ 1, y ^ 1), result.Path[1]);
        }
    }
}
