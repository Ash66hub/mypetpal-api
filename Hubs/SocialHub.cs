using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using mypetpal.Auth;
using mypetpal.Models;

namespace mypetpal.Hubs
{
    [Authorize]
    public class SocialHub : Hub
    {
        public class RoomDecorSyncItem
        {
            public string DecorId { get; set; } = string.Empty;
            public float X { get; set; }
            public float Y { get; set; }
            public string Rotation { get; set; } = "SE";
            public int Floor { get; set; } = 1;
        }

        private const string UsernameItem = "username";
        private const string LastChatAtItem = "lastChatAtUtc";
        private const int MaxChatMessageLength = 200;
        private static readonly TimeSpan MinChatInterval = TimeSpan.FromMilliseconds(250);

        private readonly mypetpal.dbContext.ApplicationDbContext _db;
        private readonly HubConnections _connections;
        private readonly ILogger<SocialHub> _logger;

        public SocialHub(
            mypetpal.dbContext.ApplicationDbContext db,
            HubConnections connections,
            ILogger<SocialHub> logger)
        {
            _db = db;
            _connections = connections;
            _logger = logger;
        }

        public static string RoomGroup(string roomOwnerId) => $"room_{roomOwnerId}";

        public override async Task OnConnectedAsync()
        {
            var callerId = Context.GetCallerId();
            var uid = long.Parse(callerId);
            Context.Items[UsernameItem] = await _db.Users.Where(u => u.UserId == uid).Select(u => u.Username).FirstOrDefaultAsync();
            _connections.Add(Context, callerId);
            await base.OnConnectedAsync();
        }

        // Tracks active connections per user
        private static readonly ConcurrentDictionary<string, int> UserPresence = new();
        // Tracks which userId is associated with a connectionId for disconnection cleanup
        private static readonly ConcurrentDictionary<string, string> ConnectionToUser = new();

        public static bool IsUserConnected(string userId) => UserPresence.TryGetValue(userId, out var count) && count > 0;

        public static bool IsUserOnline(string userId) => IsUserConnected(userId);

        public static IReadOnlyCollection<string> GetConnectedUserIds()
        {
            return UserPresence
                .Where(kvp => kvp.Value > 0)
                .Select(kvp => kvp.Key)
                .ToArray();
        }

        public async Task JoinUserGroup(string userId)
        {
            userId = Context.RequireSelf(userId);
            await Groups.AddToGroupAsync(Context.ConnectionId, userId);
            
            // Track Presence
            ConnectionToUser[Context.ConnectionId] = userId;
            UserPresence.AddOrUpdate(userId, 1, (_, count) => count + 1);

            if (long.TryParse(userId, out var uid))
            {
                var now = DateTime.UtcNow;
                await _db.Users
                    .Where(u => u.UserId == uid)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(u => u.LastActive, now));

                // Only broadcast to friends
                var friendIds = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                    _db.Friendships
                        .Where(f => (f.UserId == uid || f.FriendId == uid) && f.Status == mypetpal.Models.FriendshipStatus.Accepted)
                        .Select(f => f.UserId == uid ? f.FriendId.ToString() : f.UserId.ToString())
                );

                await Clients.Groups(friendIds).SendAsync("UserStatusChanged", userId, true);
            }
        }

        public async Task LeaveUserGroup(string userId)
        {
            userId = Context.RequireSelf(userId);
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, userId);
        }

        public override async Task OnDisconnectedAsync(System.Exception? exception)
        {
            _connections.Remove(Context.ConnectionId);

            if (ConnectionToUser.TryRemove(Context.ConnectionId, out var userId))
            {
                UserPresence.AddOrUpdate(userId, 0, (_, count) => Math.Max(0, count - 1));
                
                // Always notify all rooms the user might be in that they went offline/disconnected
                // Since we don't track rooms per connection easily here, it's safer to just let the client handle it
                // We'll broadcast a global UserStatusChanged offline event

                if (!IsUserConnected(userId) && long.TryParse(userId, out var uid))
                {
                    // Only broadcast to friends
                    var friendIds = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                        _db.Friendships
                            .Where(f => (f.UserId == uid || f.FriendId == uid) && f.Status == mypetpal.Models.FriendshipStatus.Accepted)
                            .Select(f => f.UserId == uid ? f.FriendId.ToString() : f.UserId.ToString())
                    );

                    await Clients.Groups(friendIds).SendAsync("UserStatusChanged", userId, false);
                }
            }

            await base.OnDisconnectedAsync(exception);
        }

        public async Task JoinRoom(string roomOwnerId, string userId)
        {
            userId = Context.RequireSelf(userId);
            if (roomOwnerId != userId && !await IsInvited(roomOwnerId, userId))
            {
                _logger.LogWarning(
                    "Unauthorized room join attempt: UserId={UserId}, Username={Username}, RoomOwnerId={RoomOwnerId}",
                    userId,
                    Context.Items.TryGetValue(UsernameItem, out var un) ? un : null,
                    roomOwnerId);
                throw new HubException("You have not been invited to this room.");
            }

            await Groups.AddToGroupAsync(Context.ConnectionId, RoomGroup(roomOwnerId));
            _connections.JoinRoom(Context.ConnectionId, roomOwnerId);
            _logger.LogInformation(
                "User joined room: UserId={UserId}, Username={Username}, RoomOwnerId={RoomOwnerId}",
                userId,
                Context.Items.TryGetValue(UsernameItem, out var username) ? username : null,
                roomOwnerId);
            
            // Notify everyone already in the room (especially the host) that a new user joined
            await Clients.GroupExcept(RoomGroup(roomOwnerId), Context.ConnectionId)
                .SendAsync("UserJoinedRoom", userId);
        }

        public async Task LeaveRoom(string roomOwnerId)
        {
            if (!_connections.LeaveRoom(Context.ConnectionId, roomOwnerId)) return;

            var callerId = Context.GetCallerId();
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, RoomGroup(roomOwnerId));
            await Clients.Group(RoomGroup(roomOwnerId)).SendAsync("UserLeftRoom", callerId);
            _logger.LogInformation("User left room: UserId={UserId}, RoomOwnerId={RoomOwnerId}", callerId, roomOwnerId);
        }

        public async Task SyncPetPosition(string roomOwnerId, double x, double y, string userId, int floor)
        {
            userId = Context.RequireSelf(userId);
            RequireInRoom(roomOwnerId);
            await Clients.Group(RoomGroup(roomOwnerId)).SendAsync("PetPositionSynced", userId, x, y, Math.Clamp(floor, 1, 2));
        }

        // The username argument is ignored, as the client could claim any name
        public async Task SendRoomMessage(string roomOwnerId, string message, string userId, string username)
        {
            userId = Context.RequireSelf(userId);
            RequireInRoom(roomOwnerId);

            var trimmed = message?.Trim();
            if (string.IsNullOrEmpty(trimmed)) return;
            if (trimmed.Length > MaxChatMessageLength)
            {
                trimmed = trimmed[..MaxChatMessageLength];
            }

            var now = DateTime.UtcNow;
            if (Context.Items.TryGetValue(LastChatAtItem, out var lastObj)
                && lastObj is DateTime lastAt
                && now - lastAt < MinChatInterval)
            {
                return;
            }
            Context.Items[LastChatAtItem] = now;

            await Clients.Group(RoomGroup(roomOwnerId))
                .SendAsync("RoomMessageReceived", userId, Context.Items[UsernameItem], trimmed);
        }

        public async Task SyncRoomDecor(string roomOwnerId, string userId, List<RoomDecorSyncItem> instances)
        {
            userId = Context.RequireSelf(userId);
            RequireOwner(roomOwnerId);
            if (instances == null || instances.Count > Services.DecorService.MaxDecorInstances)
            {
                throw new HubException("Too many decor items.");
            }
            await Clients.Group(RoomGroup(roomOwnerId)).SendAsync("RoomDecorSynced", userId, instances);
        }

        public async Task KickUser(string roomOwnerId, string userIdToKick)
        {
            RequireOwner(roomOwnerId);
            if (!long.TryParse(userIdToKick, out var guestId) || userIdToKick == roomOwnerId) return;

            var ownerId = long.Parse(roomOwnerId);
            await _db.VisitInvitations
                .Where(v => v.SenderId == ownerId && v.ReceiverId == guestId && v.Status == InvitationStatus.Accepted)
                .ExecuteUpdateAsync(s => s.SetProperty(v => v.Status, InvitationStatus.Expired));

            await _connections.EvictFromRoomAsync(roomOwnerId, guestId.ToString());
            _logger.LogInformation("Guest kicked from room: RoomOwnerId={RoomOwnerId}, GuestUserId={GuestUserId}", roomOwnerId, guestId);
        }

        private void RequireInRoom(string roomOwnerId)
        {
            if (!_connections.IsInRoom(Context.ConnectionId, roomOwnerId))
            {
                throw new HubException("You are not in this room.");
            }
        }

        private void RequireOwner(string roomOwnerId)
        {
            if (Context.GetCallerId() != roomOwnerId)
            {
                throw new HubException("Only the room owner can do that.");
            }
        }

        private async Task<bool> IsInvited(string roomOwnerId, string userId)
        {
            if (!long.TryParse(roomOwnerId, out var ownerId) || ownerId.ToString() != roomOwnerId) return false;

            var guestId = long.Parse(userId);
            return await _db.VisitInvitations.AnyAsync(v =>
                    v.SenderId == ownerId && v.ReceiverId == guestId && v.Status == InvitationStatus.Accepted)
                && await _db.Friendships.AnyAsync(f => f.Status == FriendshipStatus.Accepted
                    && ((f.UserId == ownerId && f.FriendId == guestId) || (f.UserId == guestId && f.FriendId == ownerId)));
        }
    }
}
