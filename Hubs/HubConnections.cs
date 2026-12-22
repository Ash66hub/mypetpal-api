using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;

namespace mypetpal.Hubs
{
    // Live connections of both hubs, so access can be withdrawn while they are open
    public class HubConnections
    {
        private sealed record Connection(string UserId, HubCallerContext Context, ConcurrentDictionary<string, byte> Rooms);

        private readonly ConcurrentDictionary<string, Connection> _connections = new();
        private readonly IHubContext<SocialHub> _socialHub;

        public HubConnections(IHubContext<SocialHub> socialHub)
        {
            _socialHub = socialHub;
        }

        public void Add(HubCallerContext context, string userId) =>
            _connections[context.ConnectionId] = new Connection(userId, context, new());

        public void Remove(string connectionId) => _connections.TryRemove(connectionId, out _);

        public void JoinRoom(string connectionId, string roomOwnerId)
        {
            if (_connections.TryGetValue(connectionId, out var connection))
            {
                connection.Rooms[roomOwnerId] = 0;
            }
        }

        public bool LeaveRoom(string connectionId, string roomOwnerId) =>
            _connections.TryGetValue(connectionId, out var connection) && connection.Rooms.TryRemove(roomOwnerId, out _);

        public bool IsInRoom(string connectionId, string roomOwnerId) =>
            _connections.TryGetValue(connectionId, out var connection) && connection.Rooms.ContainsKey(roomOwnerId);

        public async Task EvictFromRoomAsync(string roomOwnerId, string userId)
        {
            var evicted = _connections
                .Where(c => c.Value.UserId == userId && c.Value.Rooms.TryRemove(roomOwnerId, out _))
                .Select(c => c.Key)
                .ToList();

            if (evicted.Count == 0)
            {
                return;
            }

            var room = SocialHub.RoomGroup(roomOwnerId);
            foreach (var connectionId in evicted)
            {
                await _socialHub.Groups.RemoveFromGroupAsync(connectionId, room);
            }

            await _socialHub.Clients.Clients(evicted).SendAsync("KickedFromRoom", roomOwnerId);
            await _socialHub.Clients.Group(room).SendAsync("UserLeftRoom", userId);
        }

        public void DisconnectUser(long userId)
        {
            var id = userId.ToString();
            foreach (var connection in _connections.Values.Where(c => c.UserId == id))
            {
                connection.Context.Abort();
            }
        }
    }
}
