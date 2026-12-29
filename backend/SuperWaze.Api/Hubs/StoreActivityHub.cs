using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace SuperWaze.Api.Hubs;

[Authorize]
public sealed class StoreActivityHub : Hub
{
    public Task JoinStoreGroup(int storeId) => Groups.AddToGroupAsync(Context.ConnectionId, $"store:{storeId}");
    public Task LeaveStoreGroup(int storeId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, $"store:{storeId}");
}
