using AStar.Replay;
using Xunit;

public class ConnectivityTests
{
    [Fact]
    public void AllowsDiagonalAndLeavingBlockedCellButNeverEnteringOne()
    {
        var index = new Connectivity(4, (x, y) => x == y && x != 2);
        Assert.Equal(2, index.Components);
        Assert.True(index.CanReach(0, 0, 1, 1));
        Assert.False(index.CanReach(0, 0, 3, 3));
        Assert.True(index.CanReach(2, 2, 3, 3));
        Assert.True(index.CanReach(2, 2, 0, 0));
        Assert.False(index.CanReach(2, 2, 2, 2));
        Assert.False(index.CanReach(-1, -1, 0, 0));
    }

    [Fact]
    public void ReplaysOnlyMatchingRevisionsAndDistinguishesFailedPrimary()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var mask = new byte[2048 * 2048];
            mask[0] = mask[2049] = mask[4] = 1;
            File.WriteAllBytes(Path.Combine(folder.FullName, "1-0.mask"), mask);
            File.WriteAllLines(Path.Combine(folder.FullName, "requests.csv"), new[]
            {
                "id,submittedTicks,zone,x,y,goalX,goalY,profile,revision,reason,expanded,outcome,worker,queueTicks,primaryTicks,fallbackTicks,responseTicks,manhattan",
                "1,1,22,0,0,1,1,1,0,Found,1,Found,0,0,1,0,1,True",
                "2,2,22,0,0,4,0,1,0,Exhausted,2,FallbackFound,0,0,1,1,2,True",
                "3,3,22,0,0,1,1,1,1,Found,1,Found,0,0,1,0,1,True",
                "4,4,22,0,0,1,1,1,-1,Found,1,Found,0,0,1,0,1,True",
                "5,5,22,0,0,1,1,1,0,Unknown,0,Rejected,-1,0,0,0,0,True"
            });
            var output = Path.Combine(folder.FullName, "results.csv");
            Assert.Equal(0, ReplayRunner.Run(new[] { folder.FullName, output }));
            var rows = File.ReadAllLines(output);
            Assert.Equal(3, rows.Length);
            Assert.Contains(",True,14,14,", rows[1]);
            Assert.Contains(",False,,,", rows[2]);
        }
        finally { folder.Delete(true); }
    }
}
