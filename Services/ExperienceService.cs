using Microsoft.EntityFrameworkCore;
using mypetpal.dbContext;
using mypetpal.Hubs;
using mypetpal.Services.Contracts;
using Microsoft.AspNetCore.SignalR;

namespace mypetpal.Services
{
    public class ExperienceService : IExperienceService
    {
        private readonly ApplicationDbContext _db;
        private readonly IHubContext<SocialHub> _socialHubContext;
        private readonly IHubContext<GameHub> _gameHubContext;
        private readonly ILogger<ExperienceService> _logger;
        private static readonly TimeSpan OnlineThreshold = TimeSpan.FromMinutes(1);

        public ExperienceService(
            ApplicationDbContext db,
            IHubContext<SocialHub> socialHubContext,
            IHubContext<GameHub> gameHubContext,
            ILogger<ExperienceService> logger)
        {
            _db = db;
            _socialHubContext = socialHubContext;
            _gameHubContext = gameHubContext;
            _logger = logger;
        }

        public async Task<long?> AwardAsync(long userId, int amount, CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(amount);

            // Added in the database, as PlayerExperienceWorker may be adding to it at the same time
            var updated = await _db.Users
                .Where(u => u.UserId == userId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(u => u.TotalExperience, u => u.TotalExperience + amount), cancellationToken);
            if (updated == 0)
            {
                return null;
            }

            var total = await _db.Users
                .Where(u => u.UserId == userId)
                .Select(u => u.TotalExperience)
                .FirstAsync(cancellationToken);

            var player = userId.ToString();
            var game = _gameHubContext.Clients.Group(player);
            await game.SendAsync("ExperienceUpdated", player, total, cancellationToken);

            var level = Models.User.CalculateLevel(total);
            if (level > Models.User.CalculateLevel(total - amount))
            {
                _logger.LogInformation("User leveled up: UserId={UserId}, NewLevel={Level}, TotalExperience={TotalExperience}", userId, level, total);
                await game.SendAsync("LeveledUp", player, level, total, cancellationToken);
            }
            return total;
        }

        public async Task<bool> TouchLastActiveAsync(long userId, CancellationToken cancellationToken = default)
        {
            var before = await _db.Users
                .Where(u => u.UserId == userId)
                .Select(u => new { u.UserId, u.LastActive })
                .FirstOrDefaultAsync(cancellationToken);

            if (before == null)
            {
                return false;
            }

            var now = DateTime.UtcNow;
            var threshold = now - OnlineThreshold;
            var wasOnline = before.LastActive >= threshold && SocialHub.IsUserConnected(userId.ToString());

            await _db.Users
                .Where(u => u.UserId == userId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(u => u.LastActive, now), cancellationToken);

            var isOnline = SocialHub.IsUserConnected(userId.ToString());
            if (!wasOnline && isOnline)
            {
                var friendIds = await _db.Friendships
                    .Where(f => (f.UserId == userId || f.FriendId == userId) && f.Status == Models.FriendshipStatus.Accepted)
                    .Select(f => f.UserId == userId ? f.FriendId.ToString() : f.UserId.ToString())
                    .ToListAsync(cancellationToken);

                if (friendIds.Count > 0)
                {
                    await _socialHubContext.Clients.Groups(friendIds)
                        .SendAsync("UserStatusChanged", userId.ToString(), true, cancellationToken);
                }
            }

            return true;
        }
    }
}
