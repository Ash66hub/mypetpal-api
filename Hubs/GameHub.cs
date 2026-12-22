using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using mypetpal.Auth;
using mypetpal.Services.Contracts;

namespace mypetpal.Hubs
{
    [Authorize]
    public class GameHub : Hub
    {
        private readonly IExperienceService _experienceService;
        private readonly HubConnections _connections;

        public GameHub(IExperienceService experienceService, HubConnections connections)
        {
            _experienceService = experienceService;
            _connections = connections;
        }

        public override async Task OnConnectedAsync()
        {
            _connections.Add(Context, Context.GetCallerId());
            await base.OnConnectedAsync();
        }

        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            _connections.Remove(Context.ConnectionId);
            await base.OnDisconnectedAsync(exception);
        }

        public async Task JoinPlayerGroup(string userId)
        {
            userId = Context.RequireSelf(userId);
            await Groups.AddToGroupAsync(Context.ConnectionId, userId);
        }

        public async Task LeavePlayerGroup(string userId)
        {
            userId = Context.RequireSelf(userId);
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, userId);
        }

        public async Task UpdateLastActive(string userId)
        {
            userId = Context.RequireSelf(userId);
            if (!long.TryParse(userId, out var parsedUserId))
            {
                return;
            }

            await _experienceService.TouchLastActiveAsync(parsedUserId);
        }
    }
}
