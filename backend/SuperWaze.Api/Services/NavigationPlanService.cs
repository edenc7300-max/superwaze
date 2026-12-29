using Microsoft.EntityFrameworkCore;
using Serilog;
using SuperWaze.Api.Data;
using SuperWaze.Api.Dtos;
using SuperWaze.Api.Middleware;

namespace SuperWaze.Api.Services;

public sealed class NavigationPlanService
{
    private readonly AppDbContext _db;
    private readonly RouteOptimizer _opt;
    public NavigationPlanService(AppDbContext db, RouteOptimizer opt){_db=db; _opt=opt;}

    public async Task<NavigationResponse> BuildPlanAsync(int storeId, int userId, int listId, CancellationToken ct)
    {
        var store = await _db.Stores.AsNoTracking().FirstOrDefaultAsync(s=>s.StoreId==storeId, ct);
        if(store is null) throw new DomainNotFoundException("Store not found.");
        var zones = await _db.StoreZones.AsNoTracking().Where(z=>z.StoreId==storeId).OrderBy(z=>z.DisplayOrder).ToListAsync(ct);
        var entrance = zones.FirstOrDefault(z=>z.ZoneCode=="ENTRANCE");
        var cashier  = zones.FirstOrDefault(z=>z.ZoneCode=="CASHIER");
        if(entrance is null || cashier is null) throw new DomainValidationException("Store map missing ENTRANCE/CASHIER.");
        var list = await _db.ShoppingLists.AsNoTracking().FirstOrDefaultAsync(l=>l.ListId==listId && l.UserId==userId, ct);
        if(list is null) throw new DomainNotFoundException("Shopping list not found.");
        var items = await _db.ShoppingListItems.AsNoTracking().Where(i=>i.ListId==listId).ToListAsync(ct);
        if(items.Count==0) throw new DomainValidationException("Shopping list is empty.");
        var productIds = items.Select(i=>i.ProductId).ToArray();
        var prodInfo = await _db.Products.AsNoTracking().Where(p=>productIds.Contains(p.ProductId)).Select(p=>new{p.ProductId,p.ProductName,p.CategoryId}).ToListAsync(ct);
        var catIds = prodInfo.Where(p=>p.CategoryId.HasValue).Select(p=>p.CategoryId!.Value).Distinct().ToArray();
        var cats = await _db.Categories.AsNoTracking().Where(c=>catIds.Contains(c.CategoryId)).Select(c=>new{c.CategoryId,c.ZoneId}).ToListAsync(ct);
        var zoneByProduct = (from p in prodInfo join c in cats on p.CategoryId equals c.CategoryId into cj from c in cj.DefaultIfEmpty()
                             select new {p.ProductId,p.ProductName,ZoneCode=c?.ZoneId}).ToDictionary(x=>x.ProductId,x=>(x.ProductName,x.ZoneCode));
        var requiredCodes = new HashSet<string>(zoneByProduct.Values.Select(v=>v.ZoneCode).Where(z=>!string.IsNullOrWhiteSpace(z))!.Select(z=>z!));
        requiredCodes.Remove("ENTRANCE"); requiredCodes.Remove("CASHIER");
        var requiredZones = zones.Where(z=>requiredCodes.Contains(z.ZoneCode)).ToList();
        var route = _opt.Solve(entrance, cashier, requiredZones);
        var itemsByZone = new Dictionary<string,List<string>>();
        foreach(var it in items)
        {
            if(!zoneByProduct.TryGetValue(it.ProductId,out var info)) continue;
            var zc = info.ZoneCode ?? "";
            if(!itemsByZone.TryGetValue(zc,out var arr)){arr=new List<string>(); itemsByZone[zc]=arr;}
            arr.Add(info.ProductName);
        }
        var steps = new List<NavigationStepDto>();
        for(int i=0;i<route.OrderedZones.Count;i++)
        {
            var z = route.OrderedZones[i];
            var its = itemsByZone.TryGetValue(z.ZoneCode,out var arr)?arr:new List<string>();
            int walk=0;
            if(i>0){ var prev=route.OrderedZones[i-1]; double dx=z.MapX-prev.MapX, dy=z.MapY-prev.MapY; walk=(int)Math.Round(Math.Sqrt(dx*dx+dy*dy)/1.2); }
            steps.Add(new NavigationStepDto(i+1,z.ZoneCode,z.ZoneName,its,walk));
        }
        double pickSeconds = prodInfo.Count * 28;
        double totalMinutes = (route.TotalWalkSeconds + pickSeconds)/60.0;
        Log.Information("Navigation built storeId={StoreId} userId={UserId} listId={ListId}", storeId, userId, listId);
        return new NavigationResponse(storeId, $"{store.City} · {store.BranchName}", Math.Round(totalMinutes,1), steps);
    }
}
