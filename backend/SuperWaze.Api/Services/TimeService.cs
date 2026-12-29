using SuperWaze.Api.Domain;

namespace SuperWaze.Api.Services;

public sealed class TimeService
{
    private const double BaseSeconds=120, PerItemSeconds=28, WeightedSeconds=55, CheckoutPerItemSeconds=4;

    public double EstimateInStoreMinutes(int regular, int weighted, double speed)
    {
        var seconds = BaseSeconds + regular * PerItemSeconds + weighted * WeightedSeconds;
        return (seconds/60.0) * Math.Clamp(speed, 0.4, 2.5);
    }

    public double EstimateCheckoutServiceMinutes(int itemCount) => (itemCount*CheckoutPerItemSeconds)/60.0;

    public double EstimateTravelMinutesOneWay(double distKm, ScenarioMinutes scenario, DateTimeOffset depUtc)
    {
        // Convert to Israel local time before evaluating rush-hour windows
        var depIL = IsraelTimeHelper.ToIsrael(depUtc);
        double factor = TrafficFactor(depIL.DayOfWeek, depIL.Hour);
        double scenarioFactor = scenario switch { ScenarioMinutes.Plus60 => 1.08, ScenarioMinutes.Plus120 => 0.95, _ => 1.0 };
        double speed = 30.0 / factor;
        return ((distKm / speed) * 60.0) * scenarioFactor;
    }

    public double AdjustQueueByScenario(double baseQueue, ScenarioMinutes scenario) => scenario switch
    {
        ScenarioMinutes.Plus60 => baseQueue * 1.15,
        ScenarioMinutes.Plus120 => baseQueue * 0.85,
        _ => baseQueue
    };

    // Traffic factors reflect Israeli reality (all times in Israel local time):
    // - Saturday: most supermarkets closed, very low traffic → 0.7 (light roads)
    // - Friday: peak grocery shopping day, heavy traffic before Shabbat starts
    // - Sunday–Thursday: standard Israeli workweek peak hours
    private static double TrafficFactor(DayOfWeek day, int hour)
    {
        if (day == DayOfWeek.Saturday) return 0.7;    // most stores closed, light traffic
        if (day == DayOfWeek.Friday)
        {
            if (hour is >= 7 and <= 14) return 2.2;   // peak: Friday morning/midday grocery rush
            if (hour is >= 15) return 1.6;             // pre-Shabbat afternoon
            return 1.2;                                // Friday early morning
        }
        // Sunday–Thursday standard weekday
        if (hour is >= 7 and <= 9)  return 1.8;       // morning commute rush
        if (hour is >= 16 and <= 19) return 2.0;      // evening rush
        if (hour is >= 12 and <= 14) return 1.3;      // lunch hour
        return 1.0;
    }
}
