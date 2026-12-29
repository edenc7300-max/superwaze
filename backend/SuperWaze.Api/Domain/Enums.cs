namespace SuperWaze.Api.Domain;
public enum VehicleType { Petrol=0, Electric=1, Hybrid=2, Pedestrian=3 }
public enum SortMode { Net=0, PriceOnly=1, TimeOnly=2 }
public enum WaitLevel { None=0, Short=1, Medium=2, Long=3 }
public enum ScenarioMinutes { Now=0, Plus60=60, Plus120=120 }
public enum QueueReportSource { Manual=0, Geofence=1, Admin=2 }

// Promo stacking modes
public enum StackingMode
{
    Exclusive = 0,  // מבצע בלעדי — לא ניתן לשלב
    Additive  = 1   // מבצע נוסף — מוחל על גבי מבצע קיים
}
