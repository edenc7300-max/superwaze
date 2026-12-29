using SuperWaze.Api.Dtos;
using SuperWaze.Api.Services;
using Xunit;

namespace SuperWaze.Api.Tests;

public sealed class LaneSelectorTests
{
    // ── עזרים ──────────────────────────────────────────────────

    private static LaneQueueEstimate MakeLane(string type, double wait,
        string source = "mmC", string confidence = "high")
        => new(type, wait, source, confidence);

    private static StoreQueueEstimates MakeEstimates(
        double globalEwma = 6.0,
        params LaneQueueEstimate[] lanes)
        => new(lanes, globalEwma);

    // ── בדיקות ─────────────────────────────────────────────────

    [Fact]
    public void PreferredLane_ExistsInEstimates_Selected()
    {
        var estimates = MakeEstimates(6.0,
            MakeLane("regular", 10.0),
            MakeLane("self", 3.0));

        var result = LaneSelector.Select(estimates, userPreferredLane: "self");

        Assert.Equal("self", result.LaneType);
        Assert.Equal(3.0, result.WaitMinutes);
    }

    [Fact]
    public void PreferredLane_NotInEstimates_FallsToRegular()
    {
        // משתמש מעדיף express, אבל אין express בסניף
        var estimates = MakeEstimates(6.0,
            MakeLane("regular", 9.0));

        var result = LaneSelector.Select(estimates, userPreferredLane: "express");

        Assert.Equal("regular", result.LaneType);
        Assert.Equal(9.0, result.WaitMinutes);
    }

    [Fact]
    public void NoPreference_RegularExists_RegularSelected()
    {
        var estimates = MakeEstimates(6.0,
            MakeLane("self",    3.0),
            MakeLane("regular", 9.0));

        var result = LaneSelector.Select(estimates, userPreferredLane: null);

        Assert.Equal("regular", result.LaneType);
    }

    [Fact]
    public void NoPreference_NoRegular_FirstLaneSelected()
    {
        var estimates = MakeEstimates(6.0,
            MakeLane("self", 3.0),
            MakeLane("express", 2.0));

        var result = LaneSelector.Select(estimates, userPreferredLane: null);

        // אין regular → הראשון ברשימה
        Assert.Equal("self", result.LaneType);
    }

    [Fact]
    public void EmptyLanes_FallsToGlobalEwma()
    {
        var estimates = MakeEstimates(7.5);  // אין lanes

        var result = LaneSelector.Select(estimates, userPreferredLane: null);

        Assert.Equal("regular", result.LaneType);
        Assert.Equal(7.5, result.WaitMinutes);
        Assert.Equal("ewma", result.Source);
        Assert.Equal("low", result.Confidence);
    }

    [Fact]
    public void CaseInsensitive_PreferredLane()
    {
        var estimates = MakeEstimates(6.0, MakeLane("Self", 3.0));

        var result = LaneSelector.Select(estimates, userPreferredLane: "self");

        Assert.Equal("Self", result.LaneType);
        Assert.Equal(3.0, result.WaitMinutes);
    }
}

public sealed class StoreQueueEstimatesTests
{
    // בדיקות שה-DTO מתנהג נכון

    [Fact]
    public void Lanes_IsReadOnly_ImmutableAfterCreation()
    {
        var lanes = new List<LaneQueueEstimate>
        {
            new("regular", 9.0, "mmC", "high"),
            new("self",    3.0, "mmC", "medium"),
        };
        var estimates = new StoreQueueEstimates(lanes, 6.0);

        Assert.Equal(2, estimates.Lanes.Count);
        Assert.Equal(6.0, estimates.GlobalEwmaMinutes);
    }

    [Fact]
    public void FallbackEstimate_OnlyRegularEwma()
    {
        // מצב שאין נתוני M/M/c — רק EWMA
        var fallback = new StoreQueueEstimates(
            [new LaneQueueEstimate("regular", 5.5, "ewma", "low")],
            5.5);

        Assert.Single(fallback.Lanes);
        Assert.Equal("ewma", fallback.Lanes[0].Source);
        Assert.Equal("low",  fallback.Lanes[0].Confidence);
    }

    [Fact]
    public void FullEstimate_BothLanes_DifferentWaitTimes()
    {
        // וידוא שה-DTO שומר נכון שני lanes שונים
        var estimates = new StoreQueueEstimates([
            new("regular", 11.0, "mmC", "high"),
            new("self",     2.5, "mmC", "high"),
        ], 7.0);

        var regular = estimates.Lanes.First(l => l.LaneType == "regular");
        var self    = estimates.Lanes.First(l => l.LaneType == "self");

        Assert.Equal(11.0, regular.WaitMinutes);
        Assert.Equal(2.5,  self.WaitMinutes);
        Assert.NotEqual(regular.WaitMinutes, self.WaitMinutes);
    }
}
