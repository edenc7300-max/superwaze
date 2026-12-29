using SuperWaze.Api.Domain;
using SuperWaze.Api.Services;
using Xunit;

namespace SuperWaze.Api.Tests;

public sealed class RouteOptimizerTests
{
    private static StoreZone Zone(string code, double x, double y)
        => new StoreZone { StoreId = 1, ZoneCode = code, ZoneName = code, MapX = x, MapY = y };

    private static readonly StoreZone Entrance = Zone("ENTRANCE", 0, 0);
    private static readonly StoreZone Cashier   = Zone("CASHIER", 10, 0);

    [Fact]
    public void NoRequiredZones_ReturnsEntranceToCashier()
    {
        var opt = new RouteOptimizer();
        var result = opt.Solve(Entrance, Cashier, new List<StoreZone>());
        Assert.Equal(2, result.OrderedZones.Count);
        Assert.Equal("ENTRANCE", result.OrderedZones[0].ZoneCode);
        Assert.Equal("CASHIER",  result.OrderedZones[^1].ZoneCode);
    }

    [Fact]
    public void SingleZone_VisitedBetweenEntranceAndCashier()
    {
        var opt = new RouteOptimizer();
        var middle = Zone("DAIRY", 5, 0);
        var result = opt.Solve(Entrance, Cashier, new List<StoreZone> { middle });
        Assert.Equal(3, result.OrderedZones.Count);
        Assert.Equal("ENTRANCE", result.OrderedZones[0].ZoneCode);
        Assert.Equal("DAIRY",    result.OrderedZones[1].ZoneCode);
        Assert.Equal("CASHIER",  result.OrderedZones[2].ZoneCode);
    }

    [Fact]
    public void TwoZones_BothVisited()
    {
        var opt = new RouteOptimizer();
        var zones = new List<StoreZone>
        {
            Zone("PRODUCE", 2, 0),
            Zone("BAKERY",  8, 0)
        };
        var result = opt.Solve(Entrance, Cashier, zones);
        Assert.Equal(4, result.OrderedZones.Count);
        Assert.Contains(result.OrderedZones, z => z.ZoneCode == "PRODUCE");
        Assert.Contains(result.OrderedZones, z => z.ZoneCode == "BAKERY");
        Assert.Equal("ENTRANCE", result.OrderedZones[0].ZoneCode);
        Assert.Equal("CASHIER",  result.OrderedZones[^1].ZoneCode);
    }

    [Fact]
    public void OptimalOrder_ShortestPathChosen()
    {
        var opt = new RouteOptimizer();
        // Near entrance: A at (1,0), far from entrance: B at (9,0)
        // Optimal: ENTRANCE → A → B → CASHIER
        var zones = new List<StoreZone>
        {
            Zone("B", 9, 0),
            Zone("A", 1, 0)
        };
        var result = opt.Solve(Entrance, Cashier, zones);
        Assert.Equal("A", result.OrderedZones[1].ZoneCode);
        Assert.Equal("B", result.OrderedZones[2].ZoneCode);
    }

    [Fact]
    public void GreedyUsedForMoreThan15Zones()
    {
        var opt = new RouteOptimizer();
        // 16 zones > 15 threshold — should use greedy without throwing
        var zones = Enumerable.Range(0, 16)
            .Select(i => Zone($"Z{i}", i, 0))
            .ToList();
        var result = opt.Solve(Entrance, Cashier, zones);
        Assert.Equal(18, result.OrderedZones.Count); // 16 + entrance + cashier
        Assert.Equal("ENTRANCE", result.OrderedZones[0].ZoneCode);
        Assert.Equal("CASHIER",  result.OrderedZones[^1].ZoneCode);
    }

    [Fact]
    public void WalkSeconds_IsPositive()
    {
        var opt = new RouteOptimizer();
        var zones = new List<StoreZone> { Zone("MID", 5, 0) };
        var result = opt.Solve(Entrance, Cashier, zones);
        Assert.True(result.TotalWalkSeconds > 0);
    }
}
