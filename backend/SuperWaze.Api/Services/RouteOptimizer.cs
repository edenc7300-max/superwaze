using SuperWaze.Api.Domain;

namespace SuperWaze.Api.Services;

public sealed class RouteOptimizer
{
    public sealed record RouteResult(List<StoreZone> OrderedZones, int TotalWalkSeconds);

    public RouteResult Solve(StoreZone entrance, StoreZone cashier, List<StoreZone> requiredZones, double metersPerSecond = 1.2)
    {
        if (requiredZones.Count == 0) return new RouteResult(new List<StoreZone>{entrance,cashier}, 0);
        int n = requiredZones.Count;
        if (n > 15) return Greedy(entrance, cashier, requiredZones, metersPerSecond);

        double Dist(StoreZone a, StoreZone b) { double dx=a.MapX-b.MapX, dy=a.MapY-b.MapY; return Math.Sqrt(dx*dx+dy*dy)/metersPerSecond; }

        int full=(1<<n)-1; const double INF=1e18;
        var dp=new double[1<<n,n]; var parent=new int[1<<n,n];
        for(int m=0;m<=full;m++) for(int i=0;i<n;i++){dp[m,i]=INF; parent[m,i]=-1;}
        for(int i=0;i<n;i++) dp[1<<i,i]=Dist(entrance,requiredZones[i]);

        for(int mask=1;mask<=full;mask++)
            for(int last=0;last<n;last++)
            {
                if((mask&(1<<last))==0) continue;
                var cur=dp[mask,last]; if(cur>=INF) continue;
                for(int next=0;next<n;next++)
                {
                    if((mask&(1<<next))!=0) continue;
                    int nm=mask|(1<<next);
                    double cand=cur+Dist(requiredZones[last],requiredZones[next]);
                    if(cand<dp[nm,next]){dp[nm,next]=cand; parent[nm,next]=last;}
                }
            }

        double best=INF; int bestLast=-1;
        for(int last=0;last<n;last++) { double cand=dp[full,last]+Dist(requiredZones[last],cashier); if(cand<best){best=cand; bestLast=last;} }

        var path=new List<StoreZone>(); int cm=full, cl=bestLast;
        while(cl!=-1) { path.Add(requiredZones[cl]); int prev=parent[cm,cl]; cm &= ~(1<<cl); cl=prev; }
        path.Reverse();

        var ordered=new List<StoreZone>{entrance}; ordered.AddRange(path); ordered.Add(cashier);
        return new RouteResult(ordered,(int)Math.Round(best));
    }

    private static RouteResult Greedy(StoreZone entrance, StoreZone cashier, List<StoreZone> requiredZones, double metersPerSecond)
    {
        double Dist(StoreZone a, StoreZone b) { double dx=a.MapX-b.MapX, dy=a.MapY-b.MapY; return Math.Sqrt(dx*dx+dy*dy)/metersPerSecond; }
        var rem=new List<StoreZone>(requiredZones); var ordered=new List<StoreZone>{entrance}; var cur=entrance; double total=0;
        while(rem.Count>0) { var next=rem.MinBy(z=>Dist(cur,z))!; total+=Dist(cur,next); ordered.Add(next); rem.Remove(next); cur=next; }
        total+=Dist(cur,cashier); ordered.Add(cashier);
        return new RouteResult(ordered,(int)Math.Round(total));
    }
}
